using UnityEngine;
using Sword.Core.AI;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 统一敌人（2026-12-01 整合）：取代 EnemyChaser / EnemyTurret 与悬空的 EnemyGraphAgent。
    /// 两种互斥模式，编辑面都在本组件上：
    /// - Simple：复数勾选式（感知 / 巡逻 / 追击 / 近战 / 射击 / 自爆），勾什么会什么；
    /// - Graph ：精英 / Boss 用，挂一张 EnemyGraph 行为图，勾选区只读。
    /// 行为逻辑拆分在 partial 文件：NpcAgent.Simple.cs / NpcAgent.Graph.cs / NpcAgent.Senses.cs / NpcAgent.Death.cs。
    /// 数据源唯一：本组件即运行时唯一数据源；NpcArchetype 预设只是编辑器套用工具，运行时零读取。
    /// 时间：一切行为走 WorldDelta（时停中完全凝固）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class NpcAgent : EnemyBase
    {
        public enum BrainMode { Simple = 0, Graph = 1 }

        /// <summary>警觉度。视觉是唯一能直接升到 Alert 的通道；听觉/呼叫只给位置。</summary>
        public enum AlertState { Unaware = 0, Suspicious = 1, Alert = 2 }

        [Header("模式")]
        [SerializeField] private BrainMode mode = BrainMode.Simple;
        [Tooltip("精英/Boss 行为图；仅 Graph 模式生效。Simple 模式下此槽位不参与运行")]
        [SerializeField] private EnemyGraph graph;

        [Header("感知 · 视觉（扇形）")]
        [SerializeField] private bool useVision = true;
        [Tooltip("视野距离（XZ 平面）")] [SerializeField] private float visionRange = 8f;
        [Tooltip("视野总角度（°）")] [SerializeField] private float visionAngle = 90f;
        [Tooltip("连续看见多久才锁定（世界秒）")] [SerializeField] private float detectTime = 0.2f;
        [Tooltip("失去视线后保持警觉的宽限（世界秒）")] [SerializeField] private float loseSightGrace = 2f;
        [Tooltip("近身全向感知半径（360°），0 = 关闭")] [SerializeField] private float nearSenseRadius = 1.5f;
        [Tooltip("遮挡射线起点高度")] [SerializeField] private float eyeHeight = 0.9f;

        [Header("感知 · 听觉")]
        [SerializeField] private bool useHearing;
        [SerializeField] private float hearingRadius = 6f;
        [Range(0f, 1f)] [SerializeField] private float hearingSensitivity = 0.3f;

        [Header("感知 · 呼叫")]
        [SerializeField] private bool useCall;
        [SerializeField] private float callRadius = 10f;
        [SerializeField] private float callCooldown = 3f;
        [Tooltip("呼叫传播深度：1 = 只有直接听到的可再呼一次")] [SerializeField] private int callChainDepth = 1;

        [Header("行为 · 巡逻")]
        [SerializeField] private bool doPatrol = true;
        [SerializeField] private float patrolSpeed = 1.6f;
        [SerializeField] private float patrolRadius = 4f;

        [Header("行为 · 追击")]
        [SerializeField] private bool doChase = true;
        [SerializeField] private float chaseSpeed = 3.6f;
        [Tooltip("目标超出 视野距离×该系数 后放弃追击")] [SerializeField] private float chaseGiveUpFactor = 1.3f;

        [Header("行为 · 近战")]
        [SerializeField] private bool doMelee = true;
        [SerializeField] private float meleeDamage = 100f;
        [SerializeField] private float meleeRange = 1.7f;
        [SerializeField] private float meleeWindup = 0.45f;
        [SerializeField] private float meleeInterval = 1.2f;

        [Header("行为 · 射击")]
        [SerializeField] private bool doShoot;
        [SerializeField] private float shootDamage = 100f;
        [SerializeField] private float shootRange = 16f;
        [SerializeField] private float shootInterval = 1.7f;
        [SerializeField] private float bulletSpeed = 13f;
        [SerializeField] private float bulletLifetime = 7f;
        [SerializeField] private bool shootRequireLineOfSight = true;

        [Header("行为 · 自爆（死亡触发）")]
        [SerializeField] private bool doExplode;
        [Tooltip("核心区伤害")] [SerializeField] private float coreDamage = 300f;
        [Tooltip("边缘区伤害")] [SerializeField] private float edgeDamage = 100f;
        [SerializeField] private float coreRadius = 2f;
        [SerializeField] private float edgeRadius = 4f;
        [Tooltip("死亡时向随机方向发射的子弹数，0 = 不发")] [SerializeField] private int scatterBullets = 5;

        // ---- 运行时状态 ----
        public Transform Player { get; private set; }
        public PlayerHealth PlayerHealth { get; private set; }
        public AlertState Alert { get; private set; }
        /// <summary>最后一次「看见 / 听到 / 被呼叫」的位置；Investigate 的目标点。</summary>
        public Vector3 LastKnownPosition { get; private set; }
        /// <summary>本帧是否真的看得见玩家（由 Senses 模块每帧写入）。</summary>
        public bool SeesPlayerNow { get; private set; }
        /// <summary>是否有任何已知目标（听得见 / 看得见 / 被呼叫）。</summary>
        public bool HasKnownTarget => Alert != AlertState.Unaware;
        public BrainMode Mode => mode;
        public bool UsesGraph => mode == BrainMode.Graph && graph != null;

        // 供 partial 文件共享的计时器
        private float MeleeTimer, ShootTimer, CallTimer, DetectTimer, LostSightTimer;

        protected override void Awake()
        {
            base.Awake();
            LastKnownPosition = transform.position;
            CachePlayer();
            CacheNav();
        }

        private void Start() => CachePlayer();

        private void CachePlayer()
        {
            if (Player != null) return;
            var pc = (PlayerController)FindObjectOfType(typeof(PlayerController));
            if (pc == null) return;
            Player = pc.transform;
            PlayerHealth = pc.GetComponent<PlayerHealth>();
        }

        private void Update()
        {
            // 一切行为走游戏时间：时停中 dt = 0，完全凝固
            float dt = TimeSystem.Require.WorldDelta;

            // 死亡 / 时停都不能只是「不推进行为」，必须主动刹车：
            // NavMeshAgent 的位移由 Time.timeScale 积分，而视觉减速斜坡（visualStopRamp）期间
            // timeScale 仍 > 0，上一帧留下的 destination 会让它在玩家停下后继续滑一段——
            // 这正是「停下后敌人还会动一点」的主因（用户报告）。
            if (!IsAlive) { HaltNav(); return; }
            if (dt <= 0f) { HaltNav(); return; }

            if (CallTimer > 0f) CallTimer -= dt;
            if (MeleeTimer > 0f) MeleeTimer -= dt;
            if (ShootTimer > 0f) ShootTimer -= dt;

            TickSenses(dt);

            if (UsesGraph) TickGraph(dt);
            else TickSimple(dt);

            // 移动收口：本帧没有移动意图就停住 NavMeshAgent（否则它会继续走上一帧的目标）
            LateNavUpdate();
        }

        // ---- 由 partial 文件实现 ----
        partial void TickSenses(float dt);
        partial void TickSimple(float dt);
        partial void TickGraph(float dt);

        /// <summary>外部接管（街头演出交接）用：设置下次开火倒计时（世界秒）。</summary>
        public void SetShootCooldown(float seconds)
        {
            ShootTimer = Mathf.Max(0f, seconds);
        }

        /// <summary>把预设值一次性写进本组件（编辑器按钮用）。运行时不会被调用。</summary>
        public void ApplyArchetype(NpcArchetype a)
        {
            if (a == null) return;
            mode = a.mode; graph = a.graph;
            useVision = a.useVision; visionRange = a.visionRange; visionAngle = a.visionAngle;
            detectTime = a.detectTime; loseSightGrace = a.loseSightGrace;
            nearSenseRadius = a.nearSenseRadius; eyeHeight = a.eyeHeight;
            useHearing = a.useHearing; hearingRadius = a.hearingRadius; hearingSensitivity = a.hearingSensitivity;
            useCall = a.useCall; callRadius = a.callRadius; callCooldown = a.callCooldown; callChainDepth = a.callChainDepth;
            doPatrol = a.doPatrol; patrolSpeed = a.patrolSpeed; patrolRadius = a.patrolRadius;
            doChase = a.doChase; chaseSpeed = a.chaseSpeed; chaseGiveUpFactor = a.chaseGiveUpFactor;
            doMelee = a.doMelee; meleeDamage = a.meleeDamage; meleeRange = a.meleeRange;
            meleeWindup = a.meleeWindup; meleeInterval = a.meleeInterval;
            doShoot = a.doShoot; shootDamage = a.shootDamage; shootRange = a.shootRange;
            shootInterval = a.shootInterval; bulletSpeed = a.bulletSpeed; bulletLifetime = a.bulletLifetime;
            shootRequireLineOfSight = a.shootRequireLineOfSight;
            doExplode = a.doExplode; coreDamage = a.coreDamage; edgeDamage = a.edgeDamage;
            coreRadius = a.coreRadius; edgeRadius = a.edgeRadius; scatterBullets = a.scatterBullets;
        }
    }
}
