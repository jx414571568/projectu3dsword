using UnityEngine;

namespace Sword.Core
{
    /// <summary>帧首按当前输入仲裁；玩家显式消费世界/动作时钟，普通物理仍走 scaled。</summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class TimeSystem : MonoBehaviour
    {
        public static TimeSystem Instance { get; private set; }

        /// <summary>
        /// 必需时钟访问（2026-12-02 阶段 3-6）：场景缺 TimeSystem 时立即报错并返回 null，
        /// 调用方随后会得到明确的 NullReference，而不是静默退回 Time.deltaTime 改变时间语义。
        /// </summary>
        public static TimeSystem Require
        {
            get
            {
                if (Instance != null) return Instance;
                Debug.LogError("[TimeSystem] 场景缺少 TimeSystem：时间语义无法建立。"
                    + "请在关卡场景放一个 TimeSystem 组件（LevelDirector 场景必需），不要依赖静默回退。");
                return null;
            }
        }

        public static bool TryGet(out TimeSystem time)
        {
            time = Instance;
            return time != null;
        }

        public float FlowRate { get; private set; }
        public float GameTime { get; private set; }
        public float WorldDelta { get; private set; }
        public float ActionDelta { get; private set; }
        public float ReplayDelta { get; private set; }
        /// <summary>真实帧间隔（表现层 UI/相机/粒子用）。</summary>
        public float UnscaledDelta => Time.unscaledDeltaTime;
        /// <summary>视觉帧间隔（= timeScale = VisualFlowRate，含 0.8s 减速斜坡）。</summary>
        public float VisualDelta => Time.deltaTime;
        public bool IsHitStopped => hitStopRemaining > 0f;
        public float HitStopRemaining => hitStopRemaining;
        public bool IsPaused => paused || loading || (LevelDirector.Instance != null
            && LevelDirector.Instance.State == LevelDirector.LevelState.Preparing);
        public bool IsFrozen => IsPaused || IsHitStopped || stoppedThisFrame;

        /// <summary>
        /// 表现平滑流速（2026-11-26 用户口径）：世界从流动到静止时，物理/动画/粒子
        /// 沿线性斜坡减速到 0（默认 0.16s），而不是一帧定格。只有 Time.timeScale 吃这个值——
        /// WorldDelta/ActionDelta 仍按真实 FlowRate 计算，玩法手感与判定完全不变。
        /// 顿帧/暂停/载入仍立即冻结（FreezeNow 直接清零）。
        /// </summary>
        public float VisualFlowRate { get; private set; } = 1f;

        [Header("表现平滑")]
        [Tooltip("流速下降时的减速时长（秒）：从当前流速收到目标流速的整段时间。0=立即定格（顿帧/暂停不受影响）")]
        [SerializeField] private float visualStopRamp = 0.8f;
        [Tooltip("减速曲线：横轴=减速进度 0→1，纵轴=流速比例 0→1。" +
                 "直线=匀速收；上凸(先快后慢)=急停尾音；下凹(先慢后快)=缓慢起滑再收。" +
                 "只作用于 Time.timeScale，玩法时钟不变")]
        [SerializeField] private AnimationCurve visualStopCurve = CreateDefaultStopCurve();

        /// <summary>
        /// 默认减速曲线（2026-11-26 用户实测定稿，来自 Campaign_Test 调参）：
        /// 前 71% 时间几乎保持原流速（完成度仅 0.136），末尾 ~29% 快速收到目标——
        /// 读感是「先滑一段、最后干脆利落地停住」，不是全程匀减速。
        /// </summary>
        private static AnimationCurve CreateDefaultStopCurve()
        {
            var curve = new AnimationCurve(
                new Keyframe(0f, 0f, 0.1553829f, 0.1553829f, 0f, 0.5477916f),
                new Keyframe(0.7087505f, 0.13602358f, 0.52423185f, 0.52423185f, 0.33333334f, 0.22676508f),
                new Keyframe(1f, 1f, 3.5377324f, 3.5377324f, 0.07699799f, 0f));
            curve.preWrapMode = WrapMode.ClampForever;
            curve.postWrapMode = WrapMode.ClampForever;
            return curve;
        }

        // 减速段状态（目标流速变化时从当前值重新起段，避免曲线跳变）
        private float visualRampFrom, visualRampTo, visualRampElapsed, visualRampDuration;

        private float lastPublished = -1f;
        private float? forcedFlow;
        private float behaviorFlow;
        private float hitStopRemaining;
        private HitStopPriority hitStopPriority = HitStopPriority.None;
        private bool paused, loading, stoppedThisFrame;
        private PlayerController player;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            int p = ProjectLayers.PlayerLayer, d = ProjectLayers.DebrisLayer;
            if (p >= 0 && d >= 0) Physics.IgnoreLayerCollision(p, d, true);

            // 可穿射障碍（栏栅）：只让「玩法弹道」穿过。障碍本身仍在 Default 之外的一条专用层上——
            // 视线、移动、刀线各自照常命中它，只有子弹的两条层被摘掉（六开关的 blocksShots=false，
            // 见 docs/04-AI-Obstacle-Params.md）。运行时设置每次进 Play 都要重来，所以放在这里。
            int gate = ProjectLayers.ShootThroughLayer;
            if (gate >= 0)
            {
                int enemyShot = ProjectLayers.ProjectileLayer;
                int playerShot = ProjectLayers.PlayerProjectileLayer;
                if (enemyShot >= 0) Physics.IgnoreLayerCollision(enemyShot, gate, true);
                if (playerShot >= 0) Physics.IgnoreLayerCollision(playerShot, gate, true);
            }
        }
        private void OnEnable()
        {
            EventBus.Subscribe<ForcedFlowRequested>(OnForcedFlowRequested);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<ForcedFlowRequested>(OnForcedFlowRequested);
        }

        private void OnForcedFlowRequested(ForcedFlowRequested request)
        {
            if (request.Clear) ClearForcedFlow();
            else SetForcedFlow(request.Rate);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            Time.timeScale = 1f;
        }
        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            // 已进入顿帧的这一整帧均为零；到期下一帧恢复，避免尾帧偷跑。
            bool stopped = IsHitStopped;
            stoppedThisFrame = stopped;
            if (stopped)
            {
                hitStopRemaining = Mathf.Max(0f, hitStopRemaining - dt);
                if (!IsHitStopped) hitStopPriority = HitStopPriority.None;
            }
            if (player == null) player = FindObjectOfType<PlayerController>();
            bool active = player != null && player.isActiveAndEnabled;
            float behavior = active ? player.SampleTimeIntent() : behaviorFlow;
            float target = Timing.TimePolicy.Resolve(IsPaused, stopped, forcedFlow, behavior);
            ApplyFlow(target);
            WorldDelta = dt * FlowRate;
            ActionDelta = IsPaused || stopped ? 0f : dt;
            ReplayDelta = Timing.TimePolicy.Replay(WorldDelta, ActionDelta, active && player.IsSkillActive, IsPaused || stopped);
            GameTime += WorldDelta;
        }
        private void ApplyFlow(float value)
        {
            FlowRate = SanitizeFlow(value);
            // 表现平滑：下降走可编辑曲线（物理/动画/粒子减速收尾），回升/加速立即
            if (visualStopRamp <= 0f || FlowRate >= VisualFlowRate)
            {
                VisualFlowRate = FlowRate;
                visualRampDuration = 0f;
            }
            else
            {
                // 目标变了（或上一段已走完）→ 从当前值起新的一段
                if (visualRampDuration <= 0f || !Mathf.Approximately(FlowRate, visualRampTo))
                {
                    visualRampFrom = VisualFlowRate;
                    visualRampTo = FlowRate;
                    visualRampElapsed = 0f;
                    visualRampDuration = visualStopRamp;
                }
                visualRampElapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(visualRampElapsed / visualRampDuration);
                // 曲线值钳到 0..1：负的 timeScale 是非法的
                float k = visualStopCurve != null ? Mathf.Clamp01(visualStopCurve.Evaluate(t)) : t;
                VisualFlowRate = Mathf.LerpUnclamped(visualRampFrom, visualRampTo, k);
                // 段走完必须精确落在目标值上（曲线末点没到 1 也不会残留下滑速度）
                if (t >= 1f) { VisualFlowRate = visualRampTo; visualRampDuration = 0f; }
            }
            Time.timeScale = VisualFlowRate;
            if (lastPublished < 0f || !Mathf.Approximately(lastPublished, FlowRate))
            {
                lastPublished = FlowRate;
                EventBus.Publish(new FlowRateChanged(FlowRate));
            }
        }
        private static float SanitizeFlow(float value) => float.IsNaN(value) || float.IsInfinity(value)
            ? 0f : Mathf.Clamp(value, 0f, 100f);
        public void RequestHitStop(float duration, HitStopPriority priority)
        {
            if (duration <= 0f || float.IsNaN(duration) || float.IsInfinity(duration)) return;
            if (IsHitStopped && (priority < hitStopPriority ||
                (priority == hitStopPriority && duration <= hitStopRemaining))) return;
            hitStopRemaining = duration;
            hitStopPriority = priority;
            FreezeNow();
        }
        private void FreezeNow()
        {
            bool publish = lastPublished < 0f || !Mathf.Approximately(FlowRate, 0f);
            FlowRate = 0f;
            VisualFlowRate = 0f; // 顿帧/暂停/载入：表现也立即定格（不走减速斜坡）
            visualRampDuration = 0f;
            Time.timeScale = 0f;
            WorldDelta = ActionDelta = ReplayDelta = 0f;
            if (!publish) return;
            lastPublished = 0f;
            EventBus.Publish(new FlowRateChanged(0f));
        }
        public void SetPaused(bool value) { paused = value; if (value) FreezeNow(); }
        public void SetLoading(bool value) { loading = value; if (value) FreezeNow(); }
        public void SetForcedFlow(float flowRate) { forcedFlow = SanitizeFlow(flowRate); if (!IsFrozen) ApplyFlow(forcedFlow.Value); }
        public void ClearForcedFlow() => forcedFlow = null;
        public void SetBehaviorFlow(float flowRate) => behaviorFlow = SanitizeFlow(flowRate);
        /// <summary>本帧输入释放启动动作时切换回放时钟，不叠加世界增量。</summary>
        public void NotifyActionStarted() { if (!IsFrozen) ReplayDelta = ActionDelta; }
    }
}
