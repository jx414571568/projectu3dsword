using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;
using Sword.Core.Replay;

namespace Sword.Presentation
{
    /// <summary>
    /// 回放导演（真实资产重演 + 时间轴同步）：
    /// 通关 → 短暂定格（齐爆时刻）→ 用「真实实体」按剪辑时间轴重演战斗
    /// （玩家/敌人/箱子以录制时外观与位姿重现；碎块/子弹等短命物体由其轨道与事件特效重放）。
    /// 时间轴规则（2026-11-15 用户定稿）：回放按真实时间播放，只为演出让步——
    /// 被加速压缩的只有「玩家未操作的时间」（静止跳剪）与「蓄力时间」（10 倍速）；
    /// 移动/斩击/流斩全部原速。击杀/破墙顿帧以「烧录进位置轨道的真实静止段」原样保留
    /// （顿帧优先级覆盖回放剪辑；不重触发——重触发会双重冻结）。命中演出已由
    /// SlashExecutor 的「冲击延迟到达」对齐刀头——特效与角色同步到达。
    /// 镜头走正式跟随运镜（与战斗一致）。回放中按 R 跳过。
    /// </summary>
    public class ReplayDirector : MonoBehaviour
    {
        [SerializeField] private float clearHoldSeconds = 1.1f; // 通关定格（齐爆演出时间）
        [SerializeField] private float endHoldSeconds = 1.0f;   // 回放末尾停留

        private readonly ReplayBuilder builder = new ReplayBuilder();
        private ReplayData data;
        private int playerTrackIndex = -1;
        private PlayerController player;

        private bool playing;
        private float dstTime;
        private float replayDuration;

        /// <summary>
        /// 回放进行中（2026-11-26 用户反馈：回放闪光过强）。表现层据此把一次性闪光/屏幕闪白降级——
        /// 暗场静止世界里同帧重演大量事件，原强度会盖住重演动作本身。
        /// </summary>
        public static bool IsReplaying { get; private set; }

        private int nextSlash, nextShatter, nextDeath, nextBulletSlash, nextCast, nextSeam;
        private float[] slashDst, shatterDst, deathDst, bulletSlashDst, castDst, seamDst;
        private int nextChargeDone;
        private float[] chargeDoneDst;
        private float[] chargeWinStartDst, chargeWinEndDst;
        private Vector3[] chargeWinPos;
        private ChargeAura chargeAura;

        // 幽灵重演：短命实体（碎块/能量弹/玩家投射物）录制期已被 Destroy，
        // 用纯视觉替身（无碰撞/无物理）按位姿轨道重演；回放结束销毁
        private GameObject ghostRoot;
        private readonly Dictionary<int, GameObject> ghosts = new Dictionary<int, GameObject>();

        private void OnEnable() { EventBus.Subscribe<LevelComplete>(OnLevelComplete); }
        private void OnDisable() { EventBus.Unsubscribe<LevelComplete>(OnLevelComplete); IsReplaying = false; }

        private void OnLevelComplete(LevelComplete evt)
        {
            // 录制器自行在下一帧停录（通关事件链中最后一击的 Shattered 还要入库，
            // 此处直接禁用会丢最后一击的碎裂重放）
            ReplayRecorder rec = ReplayRecorder.Instance;

            // 齐爆时刻 + 回放全程常速：世界立即恢复 1x（悬浮碎块/子弹齐爆），
            // 回放不再重放流速变化——时停滤镜/慢镜是战斗演出，回放里不出现；请求由 TimeSystem 消费
            EventBus.Publish(new ForcedFlowRequested(1f));

            data = rec != null ? rec.Data : null;
            playerTrackIndex = rec != null ? rec.PlayerTrackIndex : -1;
            player = (PlayerController)FindObjectOfType(typeof(PlayerController));
            StartCoroutine(ReplayFlow());
        }

        private IEnumerator ReplayFlow()
        {
            yield return new WaitForSecondsRealtime(clearHoldSeconds);

            if (data == null || player == null) { FinishReplay(); yield break; }

            builder.Build(data);
            if (builder.Duration < 0.2f)
            {
                FinishReplay(); // 无有效回放内容（如全程静止）：直接结算
                yield break;
            }
            replayDuration = builder.Duration;

            PrepareWorld();
            MapEvents();
            dstTime = 0f;
            nextSlash = nextShatter = nextDeath = nextBulletSlash = nextCast = nextSeam = 0;
            nextChargeDone = 0;
            chargeAura = (ChargeAura)FindObjectOfType(typeof(ChargeAura));
            playing = true;
            IsReplaying = true;
        }

        private void Update()
        {
            if (!playing) return;

            if (Input.GetKeyDown(KeyCode.R)) { FinishReplay(); return; } // 跳过回放

            dstTime += PresentationClock.Unscaled;
            FireEvents();
            DriveChargeAura();

            float src = builder.MapToSource(Mathf.Min(dstTime, replayDuration));
            DriveActors(src);

            if (dstTime >= replayDuration + endHoldSeconds)
                FinishReplay();
        }

        // ---- 世界准备与真实实体重演 ----

        /// <summary>
        /// 冻结现实、交出实体：短命物体隐藏（由事件特效重放其爆散表现）；
        /// 玩家/敌人/箱子保留真实外观，逻辑停用、transform 交给轨道驱动。
        /// </summary>
        private void PrepareWorld()
        {
            // 波次内容根（战役 stage 绑定）在通关帧被全部收起（阶段完成=Active=false）——
            // 回放必须重新展开容器，否则敌人个体被轨道激活也因父节点失活而不可见
            //（2026-11-24 实测「回放没有怪物」根因）
            foreach (CampaignStageBinding binding in FindObjectsOfType<CampaignStageBinding>(true))
                if (binding.contentRoot != null) binding.contentRoot.SetActive(true);

            HideAll<DebrisPiece>();
            HideAll<EnemyBullet>();
            HideAll<PlayerProjectile>();
            // 战斗结束时仍在飞行/躺地的切割两半（短命但可能存活到通关）——回放开场必须隐藏；
            // 其表现由网格快照幽灵按轨道重演（此前缺失=「回放开始看到砍开东西的残留」根因）
            HideAll<SlicedHalfPiece>();

            // 玩家：保留本体（重演主角），停用逻辑（输入/移动/出刀/朝向）
            if (player != null) player.enabled = false;

            // 敌人：全部停用逻辑（死亡实例已保留，重演窗口内由轨道激活/驱动）。
            // 刻意保留全场景扫描（含失活）：需覆盖已死/初始失活的敌人，注册表只含启用中实体，语义不等价。
            // 仅在回放开始时执行一次，不在热路径上。
            EnemyBase[] enemies = FindObjectsOfType<EnemyBase>(true);
            for (int i = 0; i < enemies.Length; i++)
            {
                MonoBehaviour mb = enemies[i] as MonoBehaviour;
                if (mb != null) mb.enabled = false;
            }

            BuildGhosts();
        }

        /// <summary>
        /// 为幽灵轨道（短命实体：录制期被 Destroy，或即便存活也不该在回放里跑物理的弹体）
        /// 构建纯视觉替身：形状/尺度/材质还原录制时外观，无碰撞无 Rigidbody，只由轨道驱动。
        /// </summary>
        private void BuildGhosts()
        {
            if (ghostRoot != null) Destroy(ghostRoot);
            ghostRoot = new GameObject("ReplayGhosts");
            ghosts.Clear();

            for (int i = 0; i < data.Actors.Count; i++)
            {
                ReplayData.ActorTrack t = data.Actors[i];
                if (!t.GhostReplay && t.Source != null) continue; // 长命实体走真实实例重演
                if (t.Positions.Count == 0) continue;             // 从未采到样本：不构建

                GameObject g;
                if (t.GhostParts != null && t.GhostParts.Count > 0)
                {
                    // 组合式网格快照幽灵（切割两半保真）：半体可能多件子网格（身体+枪管+眼），
                    // 每件一个子 MeshFilter/Renderer，局部单位变换（切片已含真实几何）；
                    // 根缩放必须 =1：Primitive 幽灵要 t.Scale 撑尺寸，网格幽灵再乘会畸变。
                    g = new GameObject("ReplayGhostMesh");
                    for (int p = 0; p < t.GhostParts.Count; p++)
                    {
                        ReplayData.GhostPart part = t.GhostParts[p];
                        if (part.Mesh == null) continue;
                        GameObject sub = new GameObject("part" + p);
                        sub.transform.SetParent(g.transform, false);
                        var mf = sub.AddComponent<MeshFilter>();
                        mf.sharedMesh = part.Mesh;
                        var mr = sub.AddComponent<MeshRenderer>();
                        if (part.Materials != null && part.Materials.Length > 0) mr.sharedMaterials = part.Materials;
                        else mr.sharedMaterial = t.Material != null ? t.Material : GhostFallback;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                    }
                    g.transform.SetParent(ghostRoot.transform, false);
                    g.transform.localScale = Vector3.one;
                }
                else
                {
                    g = GameObject.CreatePrimitive(t.Shape == ReplayShape.Capsule
                        ? PrimitiveType.Capsule
                        : t.Shape == ReplayShape.Sphere ? PrimitiveType.Sphere : PrimitiveType.Cube);
                    g.name = "ReplayGhost";
                    Collider col = g.GetComponent<Collider>();
                    if (col != null) Destroy(col); // 纯视觉：绝不参与物理
                    g.transform.SetParent(ghostRoot.transform, false);
                    g.transform.localScale = t.Scale;
                    g.GetComponent<Renderer>().sharedMaterial = t.Material != null ? t.Material : GhostFallback;
                }
                g.SetActive(false);
                ghosts[i] = g;
            }
        }

        /// <summary>幽灵兜底材质：轨道未捕获材质（实体材质槽缺失）时绝不裸用引擎默认白（2026-11-15 用户反馈白块）。</summary>
        private static Material ghostFallback;
        private static Material GhostFallback
        {
            get
            {
                if (ghostFallback == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                    if (sh == null) sh = Shader.Find("Standard");
                    ghostFallback = new Material(sh);
                    Color c = new Color(0.16f, 0.17f, 0.20f); // 暗哑废铁色
                    if (ghostFallback.HasProperty("_BaseColor")) ghostFallback.SetColor("_BaseColor", c);
                    if (ghostFallback.HasProperty("_Color")) ghostFallback.SetColor("_Color", c);
                }
                return ghostFallback;
            }
        }

        /// <summary>真实实体/幽灵按轨道重演：窗口内激活+按时间戳插值位姿，窗口外隐藏（已死/未登场）。</summary>
        private void DriveActors(float src)
        {
            for (int i = 0; i < data.Actors.Count; i++)
            {
                ReplayData.ActorTrack t = data.Actors[i];
                if (t.Positions.Count == 0) continue; // 从未采到样本：跳过

                ghosts.TryGetValue(i, out GameObject ghost);
                Transform drive = ghost != null ? ghost.transform : t.Source;
                if (drive == null) continue; // 无幽灵且实例已亡：放弃

                bool visible = src >= t.StartTime && src <= t.EndTime;
                if (drive.gameObject.activeSelf != visible)
                    drive.gameObject.SetActive(visible);
                if (!visible) continue;

                SampleTrack(t, src, out Vector3 pos, out Quaternion rot);
                drive.position = pos;
                drive.rotation = rot;
            }
        }

        /// <summary>按显式时间戳插值（二分查找样本区间）——与事件共用同一真实时间轴，无漂移。</summary>
        private static void SampleTrack(ReplayData.ActorTrack t, float src, out Vector3 pos, out Quaternion rot)
        {
            var times = t.Times;
            int hi = times.Count - 1;
            if (src <= times[0]) { pos = t.Positions[0]; rot = t.Rotations[0]; return; }
            if (src >= times[hi]) { pos = t.Positions[hi]; rot = t.Rotations[hi]; return; }

            int lo = 0;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (times[mid] <= src) lo = mid; else hi = mid;
            }
            float span = times[hi] - times[lo];
            float f = span > 1e-6f ? (src - times[lo]) / span : 0f;
            pos = Vector3.Lerp(t.Positions[lo], t.Positions[hi], f);
            rot = Quaternion.Slerp(t.Rotations[lo], t.Rotations[hi], f);
        }

        // ---- 事件重放（刀光/碎裂特效/死亡；不重放流速变化） ----

        private void MapEvents()
        {
            slashDst = new float[data.Slashes.Count];
            for (int i = 0; i < slashDst.Length; i++) slashDst[i] = builder.MapToDest(data.Slashes[i].Time);
            shatterDst = new float[data.Shatters.Count];
            for (int i = 0; i < shatterDst.Length; i++) shatterDst[i] = builder.MapToDest(data.Shatters[i].Time);
            deathDst = new float[data.Deaths.Count];
            for (int i = 0; i < deathDst.Length; i++) deathDst[i] = builder.MapToDest(data.Deaths[i].Time);
            bulletSlashDst = new float[data.BulletSlashes.Count];
            for (int i = 0; i < bulletSlashDst.Length; i++) bulletSlashDst[i] = builder.MapToDest(data.BulletSlashes[i].Time);
            castDst = new float[data.Casts.Count];
            for (int i = 0; i < castDst.Length; i++) castDst[i] = builder.MapToDest(data.Casts[i].Time);
            seamDst = new float[data.Seams.Count];
            for (int i = 0; i < seamDst.Length; i++) seamDst[i] = builder.MapToDest(data.Seams[i].Time);
            chargeDoneDst = new float[data.ChargeCompletes.Count];
            for (int i = 0; i < chargeDoneDst.Length; i++) chargeDoneDst[i] = builder.MapToDest(data.ChargeCompletes[i].Time);
            chargeWinStartDst = new float[data.ChargeWindows.Count];
            chargeWinEndDst = new float[data.ChargeWindows.Count];
            chargeWinPos = new Vector3[data.ChargeWindows.Count];
            for (int i = 0; i < chargeWinStartDst.Length; i++)
            {
                chargeWinStartDst[i] = builder.MapToDest(data.ChargeWindows[i].Start);
                chargeWinEndDst[i] = builder.MapToDest(data.ChargeWindows[i].End);
                chargeWinPos[i] = data.ChargeWindows[i].A;
            }
            // 顿帧不重放：击杀/破墙顿帧已作为「录制期内真实的静止段」烧录进位置轨道
            // （真实时长原样保留——顿帧优先级覆盖回放剪辑；重触发会造成双重冻结）
        }

        /// <summary>
        /// 回放蓄力光环：玩家控制器在回放里是停用的，ChargeAura 读不到实时蓄力状态——
        /// 按录制的蓄力窗口（真实时间映射到回放时间轴）驱动它。
        /// </summary>
        private void DriveChargeAura()
        {
            if (chargeAura == null) return;
            for (int i = 0; i < chargeWinStartDst.Length; i++)
            {
                if (dstTime < chargeWinStartDst[i] || dstTime > chargeWinEndDst[i]) continue;
                float len = Mathf.Max(0.0001f, chargeWinEndDst[i] - chargeWinStartDst[i]);
                chargeAura.SetReplayCharge((dstTime - chargeWinStartDst[i]) / len, chargeWinPos[i]);
                return;
            }
            chargeAura.ClearReplayCharge();
        }

        private void FireEvents()
        {
            while (nextSlash < slashDst.Length && slashDst[nextSlash] <= dstTime)
            {
                ReplayData.SlashRec s = data.Slashes[nextSlash];
                EventBus.Publish(new SlashTraced(new List<Vector3>(s.Points), s.Color, s.Final,
                    s.TrailWidth, s.TrailLifetime, isReplay: true));
                nextSlash++;
            }
            while (nextShatter < shatterDst.Length && shatterDst[nextShatter] <= dstTime)
            {
                ReplayData.Vec3Rec r = data.Shatters[nextShatter];
                EventBus.Publish(new Shattered(r.A, r.B, r.C, isReplay: true));
                nextShatter++;
            }
            while (nextDeath < deathDst.Length && deathDst[nextDeath] <= dstTime)
            {
                EventBus.Publish(new EnemyDied(data.Deaths[nextDeath].A, isReplay: true));
                nextDeath++;
            }
            while (nextBulletSlash < bulletSlashDst.Length && bulletSlashDst[nextBulletSlash] <= dstTime)
            {
                EventBus.Publish(new BulletSlashed(data.BulletSlashes[nextBulletSlash].A, isReplay: true));
                nextBulletSlash++;
            }
            while (nextCast < castDst.Length && castDst[nextCast] <= dstTime)
            {
                ReplayData.CastRec c = data.Casts[nextCast];
                EventBus.Publish(new SlashCast(c.A, c.B, c.P, c.Full, isReplay: true));
                nextCast++;
            }
            while (nextChargeDone < chargeDoneDst.Length && chargeDoneDst[nextChargeDone] <= dstTime)
            {
                ReplayData.ChargeRec cr = data.ChargeCompletes[nextChargeDone];
                EventBus.Publish(new ChargeCompleted(cr.A, cr.Full, isReplay: true));
                nextChargeDone++;
            }
            while (nextSeam < seamDst.Length && seamDst[nextSeam] <= dstTime)
            {
                ReplayData.SeamRec s = data.Seams[nextSeam];
                EventBus.Publish(new CutSeam(s.A, s.B, s.C, s.L, s.H, s.T, isReplay: true));
                nextSeam++;
            }
        }

        // ---- 世界还原 / 收尾 ----

        private void HideAll<T>() where T : Component
        {
            T[] found = FindObjectsOfType<T>(true);
            for (int i = 0; i < found.Length; i++)
                if (found[i].gameObject.activeSelf)
                    found[i].gameObject.SetActive(false);
        }

        private void FinishReplay()
        {
            playing = false;
            IsReplaying = false;
            if (chargeAura != null) chargeAura.ClearReplayCharge();

            // 已死实体强制收回隐藏态：按 R 跳过回放时 DriveActors 停在任意时刻，
            // 复活中的死亡实例（箱子/敌人）无人再驱动——立即路径击破的碰撞体仍 enabled，
            // 残留会挡玩家去路、还能被再次砍碎（守卫之外的最后一道收容）
            if (data != null)
            {
                for (int i = 0; i < data.Actors.Count; i++)
                {
                    ReplayData.ActorTrack t = data.Actors[i];
                    if (!t.Ended || t.Source == null) continue;
                    if (player != null && t.Source == player.transform) continue;
                    if (t.Source.gameObject.activeSelf)
                        t.Source.gameObject.SetActive(false);
                }
            }

            // 幽灵替身清理（重演完毕不再出现在结算画面）
            if (ghostRoot != null)
            {
                Destroy(ghostRoot);
                ghostRoot = null;
                ghosts.Clear();
            }

            // 网格快照清理：切割两半的保真幽灵网格/材质是注册时的 Instantiate 副本，
            // 原件早已随半体销毁——这里必须回收（否则网格与溶解材质泄漏）
            if (data != null)
            {
                for (int i = 0; i < data.Actors.Count; i++)
                {
                    if (data.Actors[i].GhostParts == null) continue;
                    for (int p = 0; p < data.Actors[i].GhostParts.Count; p++)
                    {
                        ReplayData.GhostPart part = data.Actors[i].GhostParts[p];
                        if (part.Mesh != null) Destroy(part.Mesh);
                        if (part.Materials == null) continue;
                        for (int m = 0; m < part.Materials.Length; m++)
                            if (part.Materials[m] != null) Destroy(part.Materials[m]);
                    }
                }
            }

            // 玩家：位置=重演终点（=通关时刻），逻辑恢复（等 R 重载）
            if (player != null) player.enabled = true;

            // 死亡实体保持隐藏（现实状态：已死）；生存实体（未破坏箱子）维持重演末态
            // ⚠ forcedFlow(1) 保持到场景重载——玩家恢复后静止(Idle=0x)不能把结算画面冻住
            EventBus.Publish(new FlowRateChanged(1f)); // 滤镜还原常速色
            EventBus.Publish(new ReplayFinished()); // LevelDirector/UI 各自订阅，表现层不反向调用
        }
    }
}
