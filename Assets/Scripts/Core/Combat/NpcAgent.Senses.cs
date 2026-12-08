using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent · 感知模块（2026-12-01）：视觉（扇形）/ 听觉 / 呼叫 三通道。
    ///
    /// 分工约定：
    /// - 本文件是 Alert / LastKnownPosition / SeesPlayerNow 的唯一写入方；行为模块（Simple / Graph）
    ///   只消费不回写 Alert（见 NpcAgent.Simple.cs 的分工注释）。
    /// - 可读性铁律：只有视觉能升到 Alert；听觉与呼叫只提供「最后已知位置」。
    /// - 降级的职责也在本文件：锁定超宽限 → Suspicious（去查可疑点）；再超一段 → Unaware（回巡逻）。
    /// - 一切计时走传入的 dt（WorldDelta），本文件不自己取 Time.deltaTime，时停中自然凝固。
    /// - EventBus 是静态总线，订阅与退订必须配对（本文件：OnEnable 订、OnDestroy 退，原因见文件末尾）。
    /// </summary>
    public sealed partial class NpcAgent
    {
        /// <summary>
        /// 搜索放弃系数：Alert 掉落成 Suspicious 后，再等「宽限 × 该系数」仍无线索就回 Unaware。
        /// 主文件没有第二段时间字段，故复用 loseSightGrace 分段；取 3 是为了留够
        /// 「锁定宽限 + 走到可疑点 + 原地观察」一整个调查回合（默认 2s × 3 = 6s），
        /// 不能让 Senses 早于行为模块自己的调查回合把状态收回 Unaware。
        /// </summary>
        private const float SearchGiveUpFactor = 3f;

        // ================= 主循环入口 =================

        partial void TickSenses(float dt)
        {
            // 无视野的哨戒单位（炮台型）：没有扇形视野可扫，但仍要在射程内锁定玩家，
            // 否则永远进不了 Alert，行为层的射击分支就永远不会执行。
            // 半径取「射程」与「视野距离」的较大者；视线仍要求通畅。
            if (!useVision)
            {
                bool inRange = Player != null && (PlayerHealth == null || !PlayerHealth.IsDead)
                    && FlatDistance(transform.position, Player.position) <= Mathf.Max(shootRange, visionRange);
                if (inRange && HasClearLine(Player.position + Vector3.up * 0.9f))
                {
                    Alert = AlertState.Alert;
                    LastKnownPosition = Player.position;
                    SeesPlayerNow = true;
                    LostSightTimer = 0f;
                    DetectTimer = 0f;
                    return;
                }
                SeesPlayerNow = false;
                Alert = AlertState.Unaware;
                return;
            }

            bool seen = TickVision(dt);
            SeesPlayerNow = seen;

            if (seen)
            {
                // 看得见：宽限清零（DetectTimer 已在 TickVision 里累加）
                LostSightTimer = 0f;
                return;
            }

            // 连续看见中断：锁定进度归零，重新从 0 累计 detectTime
            DetectTimer = 0f;
            TickLoseSight(dt);
        }

        // ================= 视觉（扇形） =================

        /// <summary>本帧视觉判定；返回是否看得见，并负责累加 DetectTimer / 刷新最后已知位置 / 升警。</summary>
        private bool TickVision(float dt)
        {
            if (!useVision || Player == null) return false;
            // 玩家已死：不再索敌（尸体不算目标，避免敌人围着尸体转圈）
            if (PlayerHealth != null && PlayerHealth.IsDead) return false;

            Vector3 playerPos = Player.position;
            if (!CanSeePlayer(playerPos)) return false;

            // 每次看见都刷新最后已知位置：追击 / 调查都只认这个点
            LastKnownPosition = playerPos;

            if (Alert == AlertState.Alert) return true; // 已锁定：本帧只做位置刷新，不再累计锁定进度

            DetectTimer += dt;
            if (DetectTimer >= Mathf.Max(0.0001f, detectTime))
            {
                // 连续看见达标：升 Alert（视觉是唯一能锁定的通道），并喊一次同伴
                Alert = AlertState.Alert;
                BroadcastCall(Mathf.Max(0, callChainDepth));
            }
            else if (Alert == AlertState.Unaware)
            {
                // 看见但还没到锁定时间：先起疑
                Alert = AlertState.Suspicious;
            }
            return true;
        }

        /// <summary>扇形视野（含近身全向）。判定顺序：近身 → 距离 → 角度 → 遮挡射线（由便宜到贵）。</summary>
        private bool CanSeePlayer(Vector3 playerPos)
        {
            float dist = FlatDistance(transform.position, playerPos);

            // 近身全向：贴脸时不看扇形、也不看遮挡（呼吸 / 体感），0 = 关闭
            if (nearSenseRadius > 0f && dist <= nearSenseRadius) return true;

            if (dist > visionRange) return false;
            if (!IsInsideVisionCone(playerPos)) return false;

            // 遮挡射线瞄胸口：瞄脚容易被地面 / 矮掩体误判成看不见
            Vector3 chest = playerPos + Vector3.up * 0.9f;
            return HasClearLine(chest);
        }

        /// <summary>失去视线的宽限计时：Alert → Suspicious → Unaware 两级回落。</summary>
        private void TickLoseSight(float dt)
        {
            if (Alert == AlertState.Unaware)
            {
                LostSightTimer = 0f;
                return;
            }

            LostSightTimer += dt;
            float grace = Mathf.Max(0.01f, loseSightGrace);

            if (Alert == AlertState.Alert)
            {
                // 宽限耗尽：从锁定退回「去最后已知位置查一查」
                if (LostSightTimer >= grace) Alert = AlertState.Suspicious;
                return;
            }

            // 已经是 Suspicious：再等一段仍无新线索（声音 / 呼叫会刷新计时）就彻底放弃
            if (LostSightTimer >= grace * SearchGiveUpFactor)
            {
                Alert = AlertState.Unaware;
                LostSightTimer = 0f;
                DetectTimer = 0f;
            }
        }

        // ================= 听觉 =================

        /// <summary>响动入口。所有「战斗响动」事件都收敛到这里，只产出位置线索。</summary>
        private void HearNoise(Vector3 source)
        {
            if (!useHearing || !IsAlive) return;
            if (!isActiveAndEnabled) return;               // 已禁用（死亡隐藏 / 波次回收）：不听
            if (WorldFrozen) return;                       // 时停 / 顿帧中不听（你不动，世界不动）
            if (SeesPlayerNow) return;                     // 看得见时视觉优先，不被响动拉走
            if (Alert == AlertState.Alert) return;         // 已锁定：不需要新线索
            if (FlatDistance(transform.position, source) > hearingRadius) return;

            // 现有战斗事件只带位置、不带响度：一律按满响度 1.0 处理，
            // 于是 hearingSensitivity（阈值 0~1）对它们恒成立；事件补 Loudness 字段后这里就是过滤点。
            float loudness = 1f;
            if (loudness < hearingSensitivity) return;

            // 听觉只给位置、不给身份：Unaware → Suspicious，绝不直接升 Alert
            Alert = AlertState.Suspicious;
            LastKnownPosition = source;
            LostSightTimer = 0f; // 新线索：宽限重新计
        }

        private void OnShatteredNoise(Shattered evt) { if (!evt.IsReplay) HearNoise(evt.Position); }
        private void OnBulletFiredNoise(BulletFired evt) => HearNoise(evt.Position);
        private void OnEnemyHitNoise(EnemyHit evt) => HearNoise(evt.Position);
        private void OnDebrisSlashedNoise(DebrisSlashed evt) => HearNoise(evt.Position);
        private void OnSlashCastNoise(SlashCast evt) { if (!evt.IsReplay) HearNoise(evt.Position); } // 挥空也算（设计稿 §2.1.2）

        // ================= 呼叫 =================

        /// <summary>向同伴广播一次呼救（一次事件，不是每帧广播）。remainingDepth = 收到后还能再传几层。</summary>
        private void BroadcastCall(int remainingDepth)
        {
            if (!useCall || callRadius <= 0f) return;
            if (remainingDepth < 0) return;
            if (CallTimer > 0f) return; // 冷却由主文件统一倒计时
            CallTimer = Mathf.Max(0f, callCooldown);
            EventBus.Publish(new NpcCallAlert(transform.position, LastKnownPosition, callRadius, remainingDepth, this));
        }

        /// <summary>被同伴呼叫：只升 Suspicious 并记下最后已知位置，绝不直接升 Alert。</summary>
        private void OnCalledByAlly(NpcCallAlert evt)
        {
            if (evt.Sender == null || evt.Sender == this) return; // 自己的广播自己不听
            if (!IsAlive || !isActiveAndEnabled) return;
            if (WorldFrozen) return;
            if (Alert == AlertState.Alert) return;                // 已锁定：不需要同伴的旧线索
            if (FlatDistance(transform.position, evt.Origin) > evt.Radius) return; // 不在呼救半径内

            Alert = AlertState.Suspicious;
            if (!SeesPlayerNow) LastKnownPosition = evt.Target;   // 看得见时视觉坐标更权威
            DetectTimer = 0f;
            LostSightTimer = 0f;

            // 深度语义与字段 tooltip 一致：callChainDepth = 1 表示「被呼叫者还能再呼一次」；
            // 再下一层收到 0 就停止传播，防止全图雪崩。
            if (evt.ChainDepth > 0) BroadcastCall(evt.ChainDepth - 1);
        }

        /// <summary>
        /// 呼叫事件（本组件内部使用）：某个同伴刚锁定玩家，把「最后已知位置」传给半径内的其它个体。
        /// 经 EventBus 按类型静态分发，所以在本 partial 内定义即可，无需改动 EventBus.cs。
        /// </summary>
        private readonly struct NpcCallAlert
        {
            /// <summary>呼救者位置（收件人据此判半径，不用目标点判）。</summary>
            public readonly Vector3 Origin;
            /// <summary>呼救者最后已知的玩家位置——只给位置，不给实时坐标。</summary>
            public readonly Vector3 Target;
            /// <summary>本次呼叫的作用半径（呼救者的 callRadius）。</summary>
            public readonly float Radius;
            /// <summary>剩余可传播深度：0 = 收到者不再向外传。</summary>
            public readonly int ChainDepth;
            public readonly NpcAgent Sender;

            public NpcCallAlert(Vector3 origin, Vector3 target, float radius, int chainDepth, NpcAgent sender)
            {
                Origin = origin;
                Target = target;
                Radius = radius;
                ChainDepth = chainDepth;
                Sender = sender;
            }
        }

        // ================= 生命周期 · 事件订阅 =================

        /// <summary>
        /// 订阅感知事件，并把感知状态归零（池化 / 波次复用 / 回放重激活都从 Unaware 起步）。
        /// 退订配对说明：OnEnable 在这里订阅；退订由 NpcAgent.Graph.cs 的 OnDisable 统一调用
        /// UnsubscribeSenses（同一 partial 类可访问），再启用时先退后订保证幂等。
        /// </summary>
        protected override void OnEnable()
        {
            base.OnEnable(); // 回放轨道自注册 / 具现事件由基类负责，不能漏

            SeesPlayerNow = false;
            Alert = AlertState.Unaware;
            DetectTimer = 0f;
            LostSightTimer = 0f;

            SubscribeSenses();
        }

        /// <summary>兜底退订；基类同时负责从存活注册表移除。</summary>
        protected override void OnDestroy()
        {
            UnsubscribeSenses();
            base.OnDestroy();
        }

        /// <summary>先退后订：重复调用不会把同一个处理器登记两遍（否则一次响动会被处理两次）。</summary>
        private void SubscribeSenses()
        {
            UnsubscribeSenses();
            EventBus.Subscribe<Shattered>(OnShatteredNoise);
            EventBus.Subscribe<BulletFired>(OnBulletFiredNoise);
            EventBus.Subscribe<EnemyHit>(OnEnemyHitNoise);
            EventBus.Subscribe<DebrisSlashed>(OnDebrisSlashedNoise);
            EventBus.Subscribe<SlashCast>(OnSlashCastNoise);
            EventBus.Subscribe<NpcCallAlert>(OnCalledByAlly);
        }

        private void UnsubscribeSenses()
        {
            EventBus.Unsubscribe<Shattered>(OnShatteredNoise);
            EventBus.Unsubscribe<BulletFired>(OnBulletFiredNoise);
            EventBus.Unsubscribe<EnemyHit>(OnEnemyHitNoise);
            EventBus.Unsubscribe<DebrisSlashed>(OnDebrisSlashedNoise);
            EventBus.Unsubscribe<SlashCast>(OnSlashCastNoise);
            EventBus.Unsubscribe<NpcCallAlert>(OnCalledByAlly);
        }

        // ================= 小工具 =================

        /// <summary>世界是否凝固（时停 / 顿帧）：凝固中不听不叫，避免冻结期间凭空改变警觉度。</summary>
        private static bool WorldFrozen
        {
            get
            {
                return TimeSystem.TryGet(out TimeSystem ts) && ts.WorldDelta <= 0f;
            }
        }
    }
}
