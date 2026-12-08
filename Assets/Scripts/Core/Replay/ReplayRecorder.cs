using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Replay
{
    /// <summary>
    /// 回放录制器：按帧采样（间隔 ≥ MinSampleInterval，真实时间轴）玩家/敌人/碎块/能量弹位姿，
    /// 离散事件（斩击轨迹/碎裂/死亡/流速变化）按时间戳记录。通关即停录。
    /// 玩家/敌人在 Start 注册；碎块/能量弹动态生成时自注册。
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class ReplayRecorder : MonoBehaviour
    {
        public static ReplayRecorder Instance { get; private set; }

        public ReplayData Data { get; private set; }
        public bool Recording { get; private set; }
        /// <summary>Data.Actors 中玩家轨道的下标（-1 = 无玩家）。</summary>
        public int PlayerTrackIndex { get; private set; } = -1;

        private struct LiveTrack { public Transform Transform; public ReplayData.ActorTrack Track; }
        private readonly List<LiveTrack> live = new List<LiveTrack>();

        private PlayerController player;
        private float realTime;
        private int advancedFrame = -1;
        private bool wasCharging;
        private float chargeStartTime;
        private float ClockDelta => TimeSystem.Require.ReplayDelta;
        private float Timestamp => realTime + (advancedFrame == Time.frameCount ? 0f : ClockDelta);

        private void Awake()
        {
            Instance = this;
            Data = new ReplayData { UsesResolvedClock = true };
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            player = (PlayerController)FindObjectOfType(typeof(PlayerController));
            Recording = true; // 先开录，再注册静态实体

            // 静态实体：玩家 + 场上所有敌人 + 可破坏物（真实外观重演）
            if (player != null)
            {
                PlayerTrackIndex = Data.Actors.Count;
                RegisterDynamic(player.transform, ReplayShape.Capsule,
                    new Vector3(0.5f, 1.0f, 0.5f));
            }
            foreach (EnemyBase e in FindObjectsOfType<EnemyBase>())
                RegisterDynamic(e.transform, ReplayShape.Capsule, new Vector3(0.55f, 0.95f, 0.55f));
            foreach (Destructible d in FindObjectsOfType<Destructible>())
                RegisterDynamic(d.transform, ReplayShape.Cube, d.transform.localScale);

            EventBus.Subscribe<SlashTraced>(OnSlash);
            EventBus.Subscribe<SlashCast>(OnSlashCast);
            EventBus.Subscribe<CutSeam>(OnCutSeam);
            EventBus.Subscribe<Shattered>(OnShattered);
            EventBus.Subscribe<EnemyDied>(OnEnemyDied);
            EventBus.Subscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Subscribe<FlowRateChanged>(OnFlow);
            EventBus.Subscribe<HitStopTriggered>(OnHitStop);
            EventBus.Subscribe<LevelComplete>(OnLevelComplete);
            EventBus.Subscribe<SlashDashWindow>(OnSlashDashWindow);
            EventBus.Subscribe<ChargeCompleted>(OnChargeCompleted);

        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<SlashTraced>(OnSlash);
            EventBus.Unsubscribe<SlashCast>(OnSlashCast);
            EventBus.Unsubscribe<CutSeam>(OnCutSeam);
            EventBus.Unsubscribe<Shattered>(OnShattered);
            EventBus.Unsubscribe<EnemyDied>(OnEnemyDied);
            EventBus.Unsubscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Unsubscribe<FlowRateChanged>(OnFlow);
            EventBus.Unsubscribe<HitStopTriggered>(OnHitStop);
            EventBus.Unsubscribe<LevelComplete>(OnLevelComplete);
            EventBus.Unsubscribe<SlashDashWindow>(OnSlashDashWindow);
            EventBus.Unsubscribe<ChargeCompleted>(OnChargeCompleted);
            Recording = false;
        }

        /// <summary>注册实体轨道（玩家/敌人 Start 时；碎块/能量弹生成时）。
        /// ghostReplay：短命实体（录制期内会被 Destroy）——回放改用幽灵替身重演，不依赖实例存活。
        /// ghostParts：网格快照幽灵（切割两半保真）——半体每件子网格一个快照副本；
        /// 无快照的短命实体走 Primitive 幽灵（按 Shape/Scale 重建）。</summary>
        public void RegisterDynamic(Transform t, ReplayShape shape, Vector3 ghostScale, bool ghostReplay = false,
            List<ReplayData.GhostPart> ghostParts = null)
        {
            if (Data == null || t == null || !Recording) return;
            Renderer r = t.GetComponent<Renderer>();
            var track = new ReplayData.ActorTrack
            {
                Shape = shape,
                Scale = ghostScale,
                Source = t, // 真实外观重演：轨道持有实体引用
                Material = r != null ? r.sharedMaterial : null, // 幽灵重演的材质还原
                GhostReplay = ghostReplay,
                GhostParts = ghostParts,
                StartTime = Timestamp
            };
            Data.Actors.Add(track);
            live.Add(new LiveTrack { Transform = t, Track = track });
        }

        /// <summary>实体死亡/消散时结束其轨道（EndTime=此刻；实例保留供回放重演）。</summary>
        public void EndTrack(Transform t)
        {
            if (Data == null || t == null || !Recording) return;
            for (int i = 0; i < live.Count; i++)
            {
                if (live[i].Transform == t)
                {
                    live[i].Track.EndTime = Timestamp;
                    live[i].Track.Times.Add(Timestamp);
                    live[i].Track.Positions.Add(t.position);
                    live[i].Track.Rotations.Add(t.rotation);
                    live[i].Track.Ended = true;
                    live.RemoveAt(i);
                    return;
                }
            }
        }

        private void Update()
        {
            if (!Recording) return;
            realTime += ClockDelta;
            advancedFrame = Time.frameCount;

            // 行为轨道（剪辑规则的输入）逐帧采样：帧级分辨率——
            // 短于一个采样间隔的斩击推进也不会被误判为静止而剪掉
            if (player != null)
            {
                Data.BehaviorTimes.Add(Timestamp);
                Data.BehaviorCodes.Add((int)player.CurrentBehavior);

                // 蓄力窗口（回放重演蓄力光环）：轮询 Charging 的起止
                bool chargingNow = player.CurrentBehavior == PlayerController.Behavior.Charging
                                   && player.ChargeProgress > 0.001f;
                if (chargingNow && !wasCharging)
                {
                    chargeStartTime = Timestamp;
                }
                else if (!chargingNow && wasCharging)
                {
                    Data.ChargeWindows.Add(new ReplayData.ChargeWindow
                    {
                        Start = chargeStartTime,
                        End = Timestamp,
                        A = player.transform.position,
                    });
                }
                wasCharging = chargingNow;
            }

            // 位姿轨道：按帧采样 + 显式时间戳（≥MinSampleInterval 一次）。
            // ⚠ 不能用固定节拍器补发：长帧内补发的多个样本共用同帧位置却按均匀间隔索引，
            // 轨道时间轴会相对事件轴漂移（回放里特效先于角色到达的根源之一）。
            if (realTime - lastSampleTime >= ReplayData.MinSampleInterval)
            {
                lastSampleTime = Timestamp;
                SampleAll(realTime);
            }
            Data.Duration = realTime;
        }

        private float lastSampleTime = -1f;

        /// <summary>采一帧位姿（每个样本带真实时间戳）。</summary>
        private void SampleAll(float t)
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                LiveTrack lt = live[i];
                if (lt.Transform == null)
                {
                    lt.Track.EndTime = t;
                    lt.Track.Ended = true;
                    live.RemoveAt(i);
                    continue;
                }
                if (lt.Track.Positions.Count == 0) lt.Track.StartTime = t; // 首样本对齐
                lt.Track.Times.Add(t);
                lt.Track.Positions.Add(lt.Transform.position);
                lt.Track.Rotations.Add(lt.Transform.rotation);
            }
        }

        // ---- 通关停录：下一帧自停（不丢最后一击） ----

        private bool stopPending;

        private void OnLevelComplete(LevelComplete evt)
        {
            // 通关事件在 EnemyDied → LevelComplete 同链发布：本帧的最后一击事件
            // （Shattered/碎块注册）还要继续入库，下一帧再停。
            if (stopPending) return;
            stopPending = true;
            StartCoroutine(StopNextFrame());
        }

        private System.Collections.IEnumerator StopNextFrame()
        {
            yield return null;
            Recording = false;
        }

        private void OnSlash(SlashTraced evt)
        {
            // 只录定版轨迹：dash/流斩期间的揭示帧（Final=false）不是独立斩击
            if (!Recording || evt.IsReplay) return;
            Data.Slashes.Add(new ReplayData.SlashRec
            {
                Time = Timestamp,
                Points = evt.Points.ToArray(),
                Final = evt.Final,
                Color = evt.Color,
                TrailWidth = evt.TrailWidth,
                TrailLifetime = evt.TrailLifetime,
            });
        }

        private void OnShattered(Shattered evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.Shatters.Add(new ReplayData.Vec3Rec
            { Time = Timestamp, A = evt.Position, B = evt.ImpactPoint, C = evt.Direction });
        }

        private void OnSlashCast(SlashCast evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.Casts.Add(new ReplayData.CastRec
            {
                Time = Timestamp, A = evt.Position, B = evt.Direction,
                P = evt.ChargeProgress, Full = evt.Charged,
            });
        }

        /// <summary>蓄满爆发（回放重放多圈环/闪光/推镜）。</summary>
        private void OnChargeCompleted(ChargeCompleted evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.ChargeCompletes.Add(new ReplayData.ChargeRec
            {
                Time = Timestamp, A = evt.Position, Full = evt.Full,
            });
        }

        private void OnCutSeam(CutSeam evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.Seams.Add(new ReplayData.SeamRec
            {
                Time = Timestamp, A = evt.Center, B = evt.PlaneNormal, C = evt.CutDir,
                L = evt.Length, H = evt.Height, T = evt.Tint,
            });
        }

        private void OnEnemyDied(EnemyDied evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.Deaths.Add(new ReplayData.Vec3Rec { Time = Timestamp, A = evt.Position });
        }

        private void OnBulletSlashed(BulletSlashed evt)
        {
            if (!Recording || evt.IsReplay) return;
            Data.BulletSlashes.Add(new ReplayData.Vec3Rec { Time = Timestamp, A = evt.Position });
        }

        private void OnFlow(FlowRateChanged evt)
        {
            if (!Recording) return;
            Data.Flows.Add(new ReplayData.FlowRec { Time = Timestamp, Rate = evt.FlowRate });
        }

        private void OnHitStop(HitStopTriggered evt)
        {
            if (!Recording) return;
            Data.HitStops.Add(new ReplayData.HitStopRec
            { Time = Timestamp, Duration = evt.Duration, Priority = (int)evt.Priority });
        }

        /// <summary>
        /// 斩击窗口（权威边界）：帧内完成的短 dash 会被行为轮询漏判为 Idle 而遭跳剪——
        /// 窗口事件强制落 Slashing 段，保证斩击时间在回放中原速保留。
        /// </summary>
        private void OnSlashDashWindow(SlashDashWindow evt)
        {
            if (!Recording) return;
            Data.BehaviorTimes.Add(Timestamp);
            Data.BehaviorCodes.Add(evt.Open
                ? 4 // Slashing
                : (player != null ? (int)player.CurrentBehavior : 0));
        }
    }
}
