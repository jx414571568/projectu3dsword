using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Combat;
using Sword.Core.Skills;

namespace Sword.Core
{
    /// <summary>
    /// 移动平面（Core 抽象，M4）：关卡相机档案映射出的「玩家在哪个平面移动与瞄准」。
    /// Core 不读相机档案——由 Presentation（CameraProfileApplier）按档案设置本枚举（ARCH §7）。
    /// </summary>
    public enum MovementPlane
    {
        /// <summary>俯视：XZ 平面移动，鼠标瞄准打在水平面上（M1 既有行为）。</summary>
        TopDown = 0,
        /// <summary>平视侧视：X 轴移动 + Y 轴重力/斩击突进，鼠标瞄准打在 XY 竖直面上（平台跳跃元素）。</summary>
        SideView = 1,
    }

    /// <summary>
    /// 玩家控制器：行为状态机（静止 / 移动 / 蓄力 / 流斩 / 斩击推进）→ 驱动 TimeSystem 流速。
    /// 输入读取实时，移动/转身/重力/蓄力走 WorldDelta；斩击层数回充走游戏时间（scaled）。
    /// M2 起斩击参数（伤害/距离/蓄力/层数/突进速度…）全部读自 PlayerLoadout（武器+饰品合并）；
    /// 组件上的序列化数值退化为「无配装时的角色域兜底值」——灰盒场景零改动即兼容。
    /// 顿帧（IsHitStopped）期间输入/移动/蓄力全部定格（世界本已冻结）。
    /// M4：MovementPlane 区分俯视/侧视移动瞄准平面；重力模式下 CC 重力积分（世界时间）替代贴地钳制；突进/流斩期间身体由斩击系统接管，重力让位。
    /// </summary>
    [DefaultExecutionOrder(-900)]
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(SlashExecutor))]
    public class PlayerController : MonoBehaviour
    {
        public enum Behavior { Idle, Moving, Charging, FlowSlide, Slashing }

        [Header("配装（武器+饰品）")]
        [SerializeField] private PlayerLoadout loadout;

        [Header("流速表（角色域兜底值——M5 起角色档案 CharacterConfig 优先，此处仅无角色时兜底）")]
        [SerializeField] private float idleFlowRate = 0.00f;
        [SerializeField] private float chargingFlowRate = 0.10f;
        [SerializeField] private float movingFlowRate = 1.00f;

        [Header("移动（世界时间驱动）")]
        [SerializeField] private float moveSpeed = 8f;

        [Header("朝向（世界时间驱动）")]
        [Tooltip("转身面向鼠标的速度（度/秒）")]
        [SerializeField] private float turnSpeed = 720f;

        [Header("瞄准")]
        [Tooltip("射线判定高度：相对玩家中心向上的偏移（腰部高度）")]
        [SerializeField] private float aimHeight = 0.5f;

        [Header("地面锁定（重力关档时由 GravityProfile 接管，见 SetGravity）")]
        [Tooltip("玩家高度钳制值（胶囊中心）")]
        [SerializeField] private float groundHeight = 1.0f;

        [Header("移动平面（M4：CameraProfileApplier 按相机档案设置）")]
        [Tooltip("本关玩家移动/瞄准所在平面；SideView 时竖直位移只来自重力与斩击突进")]
        [SerializeField] private MovementPlane movementPlane = MovementPlane.TopDown;

        // ---- 外部输入/瞄准（Presentation 注入；未注入时无输入、朝向 forward） ----
        private IPlayerInput input;
        private IAimProjector aimProjector;
        public bool HasInput => input != null;
        public IPlayerInput Input => input;
        public void BindInput(IPlayerInput source, IAimProjector projector)
        {
            input = source;
            aimProjector = projector;
        }

        /// <summary>当前移动平面（俯视 XZ / 侧视 XY）。</summary>
        public MovementPlane Plane => movementPlane;

        // ---- 重力（M4；LevelDirector 按重力档案设置；真实时间——玩家免于世界时间） ----
        private bool gravityOn;
        private Vector3 gravityVec;
        private float verticalVelocity;
        private Vector3 lastGroundedPos; // 越界自救参考点

        [Header("重力（M4）")]
        [Tooltip("终端下落速度：长时间下坠速度无界会放大步长穿透薄地板")]
        [SerializeField] private float maxFallSpeed = 45f;
        [Tooltip("单帧位移步长上限（秒）：编辑器后台/掉帧环境 unscaledDeltaTime 可达秒级，钳制防穿透")]
        [SerializeField] private float maxStepDt = 0.05f;

        public int CurrentLayers { get; private set; }
        public int MaxLayers => loadout.Current.GetInt(StatKey.MaxLayers);
        public float ChargeProgress { get; private set; }
        /// <summary>当前瞄准方向（只读；表现层瞄准线用，不改变任何判定）。</summary>
        public Vector3 AimDirectionNow => AimDirection();
        /// <summary>腰际瞄准高度偏移（只读；表现层瞄准线原点用）。</summary>
        public float AimHeightOffset => aimHeight;
        public Behavior CurrentBehavior { get; private set; }
        public PlayerLoadout Loadout => loadout;
        public ResolvedAction ChargeAction => activeAction == 1
            ? loadout.Current.Right : loadout.Current.Left;
        /// <summary>图模式：武器带技能图（出刀由图触发器选择斩击）。</summary>
        public bool GraphMode => loadout.HasGraph;
        /// <summary>蓄力条总时长：图模式统一用武器左键底子的蓄力满时间（各斩击节点只在释放时按 progress 匹配触发器）。</summary>
        private float ChargeTime => GraphMode
            ? Mathf.Max(0.0001f, loadout.Current.Left.ChargeFullTime)
            : Mathf.Max(0.0001f, ChargeAction.ChargeFullTime);

        [Header("动作衔接")]
        [SerializeField, Range(0f, 1f)] private float actionBufferWindow = 0.25f;
        [SerializeField, Range(0f, 1f)] private float chargeMoveMultiplier = 0.5f;
        private readonly Sword.Core.Timing.LatestActionBuffer actionBuffer = new Sword.Core.Timing.LatestActionBuffer();
        private Vector3 controlledVelocity;
        private float controlledRemaining;

        // ---- 演出接管（阶段3 街头伏击；行为语义参考 fw SampleIntro：一次性交接 + fresh-key） ----
        /// <summary>
        /// 演出接管：true = 输入全不读（攻击/移动/瞄准），位置由演出组件经 CharacterController 直接驱动；
        /// 行为流速固定上报移动档（世界恒流 1x——真实首发弹要飞）；交接时演出方负责清缓冲与 fresh-key。
        /// </summary>
        public bool IntroControlled { get; set; }
        /// <summary>交接瞬间仍按住的移动键位掩码（D=1 A=2 W=4 S=8）。</summary>
        /// <summary>街头交接（设计纪律：仍持有的走路键不得把时间马上推走）——由输入实现登记当前按住的键。</summary>
        public void SuppressHeldMovementUntilRelease() => input?.SuppressHeldMovementUntilRelease();
        /// <summary>移动输入统一入口：意图由 IPlayerInput 提供；未注入时无移动。</summary>
        private void ReadMoveInput(out float h, out float v)
        {
            if (input == null) { h = 0f; v = 0f; return; }
            Vector2 move = input.Move;
            h = move.x;
            v = movementPlane == MovementPlane.SideView ? 0f : move.y;
        }
        public bool IsSkillActive => slash != null && (slash.IsDashing || slash.IsFlowSliding);
        private float WorldDt => TimeSystem.Require.WorldDelta;
        /// <summary>受控移动以世界秒计时，优先于蓄力/移动，强制世界流速 1。</summary>
        public void SetControlledMovement(Vector3 velocity, float duration)
        { controlledVelocity = velocity; controlledRemaining = Mathf.Max(0f, duration); }
        public void CancelBufferedAction() => actionBuffer.Clear();
        public void CancelCurrentAction()
        { CancelCharge(); actionBuffer.Clear(); slash.CancelAction(); }
        /// <summary>供帧首仲裁直接读本帧输入；绝不依赖上一帧实际位移，顶墙同样解冻。</summary>
        public float SampleTimeIntent()
        {
            if (loadout == null) return 0f;
            int? pressed = ReadSlashButtonDown();
            bool chargeIntent = charging || (pressed.HasValue && CurrentLayers >= CostOf(pressed.Value));
            ReadMoveInput(out float hAxis, out float vAxis);
            bool moving = hAxis != 0f ||
                (movementPlane != MovementPlane.SideView && vAxis != 0f);
            // 流速全部取自角色配置（数据驱动）：流斩沿用蓄力流速（斩击延时镜语义），其余按 StatKey。
            float chargingFlow = loadout.Current.Get(StatKey.ChargingFlowRate);
            return Sword.Core.Timing.TimePolicy.Behavior(IsSkillActive,
                slash.IsFlowSliding ? chargingFlow : loadout.Current.Get(StatKey.SlashFlowRate),
                controlledRemaining > 0f, chargeIntent, chargingFlow, moving,
                loadout.Current.Get(StatKey.MovingFlowRate), loadout.Current.Get(StatKey.IdleFlowRate));
        }

        private CharacterController cc;
        private SlashExecutor slash;
        private float regenAccumulator;
        private float chargeTimer;
        private bool charging;
        private bool chargeWasFull;
        private int activeAction; // 0=左键 1=右键
        private object chargeEffectsToken;
        private PlayerLoadout chargeEffectsOwner;

        private void Awake()
        {
            cc = GetComponent<CharacterController>();
            slash = GetComponent<SlashExecutor>();

            // 自愈挂载配装容器（灰盒场景零改动即工作）；角色域基础值由 PlayerLoadout 按角色档案/本组件序列化值解析
            if (loadout == null) loadout = GetComponent<PlayerLoadout>();
            if (loadout == null) loadout = gameObject.AddComponent<PlayerLoadout>();
            loadout.Initialize(this);

            CurrentLayers = MaxLayers;
        }

        /// <summary>
        /// 角色域兜底基础值（PlayerLoadout 未设角色档案时使用 = M1 灰盒手感基准）。
        /// M5 起优先走 CharacterConfig.BuildDefaults——流速表差异化的数据源。
        /// </summary>
        public Dictionary<StatKey, float> BuildCharacterDefaults()
        {
            return new Dictionary<StatKey, float>
            {
                { StatKey.MoveSpeed, moveSpeed },
                { StatKey.TurnSpeed, turnSpeed },
                { StatKey.IdleFlowRate, idleFlowRate },
                { StatKey.ChargingFlowRate, chargingFlowRate },
                { StatKey.MovingFlowRate, movingFlowRate },
            };
        }

        private void Start()
        {
            lastGroundedPos = transform.position; // 越界自救参考点初始化（出生位）
            EventBus.Publish(new LayersChanged(CurrentLayers, MaxLayers));
        }

        private void OnEnable()
        {
            EventBus.Subscribe<LoadoutChanged>(OnLoadoutChanged);
            EventBus.Subscribe<MovementPlaneRequested>(OnMovementPlaneRequested);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<LoadoutChanged>(OnLoadoutChanged);
            EventBus.Unsubscribe<MovementPlaneRequested>(OnMovementPlaneRequested);
            CancelCharge();
            actionBuffer.Clear();
            if (slash != null) slash.CancelAction();
        }

        private void OnMovementPlaneRequested(MovementPlaneRequested request)
            => SetMovementPlane(request.Plane);

        /// <summary>换武器/饰品导致层数上限变化时钳制当前层数（饰品可加层）。</summary>
        private void OnLoadoutChanged(LoadoutChanged evt)
        {
            int max = MaxLayers;
            if (CurrentLayers > max)
            {
                CurrentLayers = max;
                EventBus.Publish(new LayersChanged(CurrentLayers, max));
            }
        }

        private void Update()
        {
            bool frozen = TimeSystem.Require.IsFrozen;
            // 开局配装阶段：输入全部锁定（世界冻结中，等 LoadoutScreen 出击）
            bool preparing = LevelDirector.Instance != null
                && LevelDirector.Instance.State == LevelDirector.LevelState.Preparing;

            if (input != null && input.CancelPressed) CancelCurrentAction();
            if (!preparing && !IntroControlled && !TimeSystem.Require.IsPaused)
                CaptureBufferedAction();
            if (frozen)
            {
                // 顿帧中漏读鼠标释放会让蓄力永久卡死——安全网：仅取消蓄力（不消耗层数）
                if (charging && ReadSlashButtonUp(activeAction))
                {
                    CancelCharge();
                }
            }
            else if (!preparing && !IntroControlled)
            {
                HandleLayerRegen();
                HandleAimAndSlash();
                HandleMovement();
                HandleFacing();
            }

            // 竖直方向：重力关档走 CC 重力积分（突进/流斩期间身体由斩击系统接管，重力让位）；
            // 非重力关档维持贴地钳制（M1 俯视行为不变）
            if (!frozen && !preparing && gravityOn)
            {
                if (!slash.IsDashing && !slash.IsFlowSliding)
                {
                    ApplyGravity();
                    // 越界自救：极端情况穿透地板/走出世界（长帧穿透已被子步防御，此处为最后安全网）
                    if (transform.position.y < -30f)
                    {
                        verticalVelocity = 0f;
                        transform.position = lastGroundedPos;
                        Physics.SyncTransforms();
                    }
                }
            }
            else if (!frozen && !preparing) ClampToGround();

            CurrentBehavior = preparing ? Behavior.Idle : ResolveBehavior();
            // 演出接管期（阶段3 街头伏击）固定报移动档：世界恒流推进（真实首发弹在飞）；
            // 交接后 IntroControlled=false，回到 SampleTimeIntent 的正常仲裁
            TimeSystem.Require.SetBehaviorFlow(IntroControlled && loadout != null
                ? loadout.Current.Get(StatKey.MovingFlowRate)
                : SampleTimeIntent());
        }

        // ---- 朝向：始终面向鼠标瞄准方向（转向不改变流速——GDD：静止含转向观察） ----
        private void HandleFacing()
        {
            float turn = loadout.Current.Get(StatKey.TurnSpeed);
            Vector3 dir = AimDirection();
            if (dir.sqrMagnitude < 0.0001f) return;
            if (movementPlane == MovementPlane.SideView)
            {
                // 侧视：只分左右（经典侧面像），身体保持直立——竖直瞄准由刀线表达，不由身体俯仰表达
                float yaw = dir.x >= 0f ? 90f : -90f;
                transform.rotation = Quaternion.RotateTowards(
                    transform.rotation, Quaternion.Euler(0f, yaw, 0f), turn * WorldDt);
                return;
            }
            Quaternion target = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation, target, turn * WorldDt);
        }

        // ---- 地面锁定：任何来源的高度漂移（CC 推挤/推挤外推异常）都强制按回地面 ----
        private void ClampToGround()
        {
            Vector3 p = transform.position;
            if (Mathf.Abs(p.y - groundHeight) > 0.01f)
            {
                transform.position = new Vector3(p.x, groundHeight, p.z);
                Physics.SyncTransforms();
            }
        }

        /// <summary>
        /// CC 重力积分（世界时间，静止时下落冻结）。
        /// 防穿透三保险（M4 实测教训：编辑器后台长帧 dt 可达秒级，单步位移几十单位直接穿过 1u 地板）：
        /// ① 帧长钳制 maxStepDt；② 终端速度 maxFallSpeed；③ 位移按 ≤0.5u 子步推进，每步落定即停。
        /// 档案重力取竖直分量（GDD：重力沿 -Y）。
        /// </summary>
        private void ApplyGravity()
        {
            float dt = Mathf.Min(WorldDt, maxStepDt);
            if (cc.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f; // 贴地小额下压：isGrounded 稳定
            verticalVelocity = Mathf.Max(verticalVelocity + gravityVec.y * dt, -maxFallSpeed);

            float step = verticalVelocity * dt;
            if (Mathf.Abs(step) < 0.0001f) return;
            int substeps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(step) / 0.5f)); // 每子步 ≤0.5u
            Vector3 moveStep = Vector3.up * (step / substeps);
            for (int i = 0; i < substeps; i++)
            {
                cc.Move(moveStep);
                if (cc.isGrounded && verticalVelocity < 0f) { verticalVelocity = -2f; break; } // 落定即停
            }
            if (cc.isGrounded) lastGroundedPos = transform.position;
        }

        /// <summary>设置移动平面（CameraProfileApplier 按相机档案调用）。</summary>
        public void SetMovementPlane(MovementPlane plane) => movementPlane = plane;

        /// <summary>设置重力模式（LevelDirector 按重力档案调用；开启后替代贴地钳制）。</summary>
        public void SetGravity(bool enabled, Vector3 gravity)
        {
            gravityOn = enabled;
            gravityVec = gravity;
            verticalVelocity = 0f;
        }

        // ---- 层数回充：走游戏时间（Time.deltaTime）→ 静止(0x)永不回层；顿帧时 deltaTime=0 自动暂停 ----
        private void HandleLayerRegen()
        {
            int max = MaxLayers;
            if (CurrentLayers >= max)
            {
                regenAccumulator = 0f;
                return;
            }
            regenAccumulator += WorldDt;
            float interval = loadout.Current.Get(StatKey.LayerRegenInterval);
            if (interval > 0f && regenAccumulator >= interval)
            {
                regenAccumulator -= interval;
                CurrentLayers++;
                EventBus.Publish(new LayersChanged(CurrentLayers, max));
            }
        }

        // ---- 蓄力 / 出刀 / 流斩取消（世界时间蓄力；左右键 = 武器两个底子） ----
        private void HandleAimAndSlash()
        {
            if (actionBuffer.TryPeek(Time.unscaledTime, out int buffered, out bool released)
                && (!IsSkillActive || slash.CanChain))
            {
                if (CurrentLayers >= CostOf(buffered))
                {
                    slash.CancelAction();
                    actionBuffer.Clear();
                    BeginCharge(buffered);
                    if (released) { ReleaseSlash(); return; }
                }
                else actionBuffer.Clear();
            }
            if (slash.IsDashing) return;

            // 滑行衔接也只能经过配置的 CanChain，禁用衔接时输入只能等待动作结束。
            if (slash.IsFlowSliding) return;

            int? pressed = ReadSlashButtonDown();
            if (pressed.HasValue && !charging && CurrentLayers >= CostOf(pressed.Value))
                BeginCharge(pressed.Value);

            if (!charging) return;

            chargeTimer += WorldDt;
            ChargeProgress = Mathf.Clamp01(chargeTimer / ChargeTime);

            // 蓄满的那一帧只报一次（环/闪光/推镜的「满了」提示）；离开满档后重新武装
            if (ChargeProgress >= 1f)
            {
                if (!chargeWasFull)
                {
                    chargeWasFull = true;
                    EventBus.Publish(new ChargeCompleted(transform.position + Vector3.up * aimHeight, true));
                }
            }
            else chargeWasFull = false;

            if (ReadSlashButtonUp(activeAction))
                ReleaseSlash();
        }

        private void CaptureBufferedAction()
        {
            if (!IsSkillActive) return;
            int? pressed = ReadSlashButtonDown();
            if (pressed.HasValue && CurrentLayers >= CostOf(pressed.Value))
                actionBuffer.Store(pressed.Value, Time.unscaledTime, actionBufferWindow);
            if (actionBuffer.TryPeek(Time.unscaledTime, out int pending, out bool ignored)
                && ReadSlashButtonUp(pending)) actionBuffer.MarkReleased();
        }

        /// <summary>读斩击键按下：0=左键底子 1=右键底子；无效动作返回 null。</summary>
        private int? ReadSlashButtonDown()
        {
            if (input == null) return null;
            if (GraphMode)
            {
                if (input.AttackDown(0) && loadout.HasLeftTrigger) return 0;
                if (input.AttackDown(1) && loadout.HasRightTrigger) return 1;
                return null;
            }
            if (input.AttackDown(0) && loadout.Current.Left.IsUsable) return 0;
            if (input.AttackDown(1) && loadout.Current.Right.IsUsable) return 1;
            return null;
        }

        private bool ReadSlashButtonUp(int actionIndex)
        {
            return input != null && input.AttackUp(actionIndex);
        }

        private int CostOf(int actionIndex)
        {
            if (GraphMode) return 1; // 图模式起步最低 1 层；层门/耗层在释放选择斩击时结算
            ResolvedAction a = actionIndex == 0 ? loadout.Current.Left : loadout.Current.Right;
            return Mathf.Max(0, a.LayerCost);
        }

        private void BeginCharge(int actionIndex)
        {
            activeAction = actionIndex;
            charging = true;
            chargeTimer = 0f;
            ChargeProgress = 0f;
            chargeWasFull = false;
            if (GraphMode)
            {
                chargeEffectsOwner = loadout;
                chargeEffectsToken = loadout.PushTempModsTracked(loadout.CollectChargeTickMods());
            }
        }

        /// <summary>蓄力中效果结束（释放/取消时）。</summary>
        private void EndChargeEffects()
        {
            // 释放时武器/技能图可能已变化，不能再用 GraphMode 判断是否需要清理。
            PlayerLoadout effectsOwner = chargeEffectsOwner;
            object token = chargeEffectsToken;
            chargeEffectsOwner = null;
            chargeEffectsToken = null;
            if (effectsOwner != null) effectsOwner.RemoveTempMods(token);
        }

        private void CancelCharge()
        {
            charging = false;
            ChargeProgress = 0f;
            chargeWasFull = false;
            EndChargeEffects();
        }

        private void ReleaseSlash()
        {
            float progress = Mathf.Clamp01(chargeTimer / ChargeTime);

            ResolvedAction action;
            ResolvedLoadout actionLoadout;
            if (GraphMode)
            {
                // 图模式：按释放时机（轻击/蓄力完成）与当前层数（层数门）选择斩击
                var chosen = SkillGraphRuntime.SelectTriggerAction(
                    loadout.GraphActions, progress, CurrentLayers, activeAction == 1)
                    ?? SkillGraphRuntime.FallbackAction(loadout.GraphActions, activeAction == 1);
                if (chosen == null)
                {
                    CancelCharge();
                    return;
                }
                action = chosen.Action;
                actionLoadout = chosen.Loadout;
            }
            else
            {
                action = ChargeAction;
                actionLoadout = loadout.Current;
            }
            EndChargeEffects();

            if (!action.IsUsable || CurrentLayers < Mathf.Max(0, action.LayerCost))
            { CancelCharge(); return; }
            float worldDistance = action.EvaluateDistance(progress);
            CurrentLayers = Mathf.Max(0, CurrentLayers - action.LayerCost);
            EventBus.Publish(new LayersChanged(CurrentLayers, MaxLayers));

            Vector3 origin = transform.position + Vector3.up * aimHeight;
            Vector3 slashDir = AimDirection();
            // 起手反馈（环/火花/闪光/推镜）与刀光分开：这一下发生在人物身上、出刀之前
            EventBus.Publish(new SlashCast(origin, slashDir, progress, progress >= 0.999f));
            slash.ExecuteSlash(origin, slashDir, worldDistance, actionLoadout, this, action.Damage);

            charging = false;
            ChargeProgress = 0f;
            chargeWasFull = false;
        }

        // ---- 常规移动：世界时间驱动；蓄力可慢移，流斩/推进接管身体 ----
        private void HandleMovement()
        {
            if (slash.IsFlowSliding || slash.IsDashing) return;
            if (controlledRemaining > 0f)
            {
                float dtControl = Mathf.Min(WorldDt, controlledRemaining);
                cc.Move(controlledVelocity * dtControl);
                controlledRemaining -= dtControl;
                return;
            }
            float h;
            float v;
            ReadMoveInput(out h, out v);
            // 平面映射（M4）：俯视 = XZ 双轴；侧视 = 只水平走（竖直位移交给重力与斩击突进）
            Vector3 move = movementPlane == MovementPlane.SideView
                ? new Vector3(h, 0f, 0f)
                : new Vector3(h, 0f, v);
            if (move.sqrMagnitude > 1f) move.Normalize();
            if (move.sqrMagnitude < 0.0001f) return; // 零输入不调 cc.Move：避免 CC 内部推挤参与拉锯
            float speed = loadout.Current.Get(StatKey.MoveSpeed) * (charging ? chargeMoveMultiplier : 1f);
            // 帧长钳制：后台/掉帧环境 dt 可达秒级，单步十几单位会穿透薄墙（同重力防御）
            float dt = Mathf.Min(WorldDt, maxStepDt);
            cc.Move(move * (speed * dt));
        }

        private Behavior ResolveBehavior()
        {
            if (slash.IsDashing) return Behavior.Slashing;
            if (slash.IsFlowSliding) return Behavior.FlowSlide;
            if (charging) return Behavior.Charging;
            float h;
            float v;
            ReadMoveInput(out h, out v);
            // 侧视下竖直键不产生位移，也不应误报「移动中」（世界解冻）——只认水平轴
            bool moving = movementPlane == MovementPlane.SideView ? h != 0f : (h != 0f || v != 0f);
            if (moving) return Behavior.Moving;
            return Behavior.Idle;
        }

        // ---- 瞄准：Core 只消费 IAimProjector 返回的世界方向，不假设相机角度 ----
        private Vector3 AimDirection()
        {
            if (aimProjector == null) return transform.forward;
            Vector3 dir = aimProjector.ProjectAim(transform.position, aimHeight);
            return dir.sqrMagnitude > 0.0001f ? dir.normalized : transform.forward;
        }
    }
}
