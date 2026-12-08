using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core.Combat
{
    /// <summary>动作时间驱动的增量刀头；每次只查询本帧可达距离，命中立即结算与执行模块。</summary>
    [DefaultExecutionOrder(-800)]
    public class SlashExecutor : MonoBehaviour
    {
        [Header("判定")]
        [Tooltip("可被斩击命中的层（应排除玩家/玩家投射物；碎块可再斩——命中走碎裂让路穿透，不反弹）")]
        [SerializeField] private LayerMask slashMask = ~0;
        [SerializeField] private float skin = 0.05f;
        [Tooltip("子弹斩击宽容半径：刀线从子弹旁擦过此距离内仍算斩中——受击框比视觉大，切子弹更跟手；只放大斩击命中，不放大子弹的物理碰撞（玩家不会更容易挨弹）。0=关闭")]
        [SerializeField] private float bulletHitTolerance = 0.35f;

        public bool IsFlowSliding { get; private set; }
        public float FlowSlideRemaining { get; private set; }
        public bool IsDashing { get; private set; }

        private CharacterController cc;
        private float surfaceOffset;
        private float playerYOffset;
        private LayerMask solidMask;
        private LayerMask bulletMask; // 仅 Projectile 层（宽容 SphereCast 专用）

        private ResolvedLoadout loadout;   // 当前（或最近一次）斩击所用配装；流斩期间持续使用
        private SlashContext ctx;          // 活动斩击上下文（dash/流斩期间仍存活）
        private Vector3 lastSurfaceNormal; // 最近一次表面命中法线（落点外推提示）
        private static int slashCounter;   // 斩击代计数：本刀衍生的小碎块对本刀穿透免疫的依据

        [SerializeField, Range(0f, 1f)] private float chainOpenProgress = 0.8f;
        [SerializeField] private bool allowDashChain = true;
        [SerializeField] private bool allowSlideChain = true;
        [SerializeField] private int chainBudget = 128;
        [SerializeField] private float instantFallbackSpeed = 120f;
        private float dashSpeed;
        private float initialDistance;

        // ---- 身体位移不变量（2026-12-01 修「蓄力斩击命中子弹后偶现被瞬移回出生点」） ----
        // 反弹（BounceRule）会让刀头 180° 反向继续推进，身体按设计跟随刀头——于是「剩余距离」整段
        // 变成一次反向拖行：一张 8u 的蓄力刀在 2.5u 处正撞柱/墙，就有 0.8×5.5=4.4u 反向位移，
        // dashSpeed 95~110u/s 下只要 0.05s，读感就是瞬移；出生点贴着西墙（内表面 x≈-24，出生 x=-21.5），
        // 一次近距离反弹就会把人送回出生点区域。允许反弹把身体往回带一小段（保留贴身反弹的顿挫感），
        // 但不允许越过起刀点继续后退。
        private const float BodyBacktrackHardCap = 1.2f;
        /// <summary>
        /// 刀头回退硬上限（2026-12-01 用户二次反馈「人没回去，刀回到了出生点」）：
        /// 身体被钳住了，但刀光/刀痕是照 ctx.Cursor 画的——正撞反弹后刀头会带着剩余距离
        /// 一路反向扫过去（实测：起刀点 -6 朝东撞 2.5u 处的墙，刀头扫到 -9.5，比起点还靠后 3.5u），
        /// 在出生点附近出刀就表现为「刀瞬移回出生点」。这里把刀头的回退也钳住：
        /// 不越过起刀点所在的横截面（沿起刀轴的回退上限 = 0），刀光最多弹回脚下就收刀。
        /// 横向擦墙 / 流斩贴面滑行不带后退分量，完全不受影响。
        /// </summary>
        private const float CursorBacktrackHardCap = 0f;
        private Vector3 launchPoint;    // 起刀点（水平面）——回退参照
        private Vector3 launchAxis;     // 起刀初始水平方向（零向量=退化，如侧视竖直出刀，不判回退）
        private float backtrackLimit;   // 本刀允许的最大反向回退（身体）
        private float bodyStepBudget = float.PositiveInfinity; // 本步允许的最大身体位移
        private float bodyStepMoved;    // 本步已发生的身体位移累计
        private bool bodyStepAborted;   // 本步判定异常后放弃剩余移动（下一帧重算）
#if UNITY_EDITOR
        private Vector3 bodyStepStart;     // 本步开始时的身体位置（诊断用）
        private int bodyAnomalyLogs;       // 本刀已打印的诊断条数（防刷屏）
        private bool backtrackClampLogged; // 本刀是否已打印「回退被钳制」
        private float lastBodyLogTime = -999f; // 上次打印时间（全局节流：正常运行不刷屏）
#endif

        private readonly List<Vector3> revealBuf = new List<Vector3>(24);
        private readonly HashSet<Collider> passed = new HashSet<Collider>();
        public bool CanChain => (allowSlideChain && IsFlowSliding) || (allowDashChain && IsDashing &&
            (initialDistance <= 0f || ctx.Traveled / initialDistance >= chainOpenProgress));
        public SlashContext ActiveContext => ctx;

        private void Awake()
        {
            cc = GetComponent<CharacterController>();
            surfaceOffset = cc != null ? cc.radius + 0.06f : 0.56f;

            // 玩家自己的投射物不挡刀（偏转弹打出去就别再拦自己的刀线）
            int pproj = ProjectLayers.PlayerProjectileLayer;
            if (pproj >= 0) slashMask &= ~(1 << pproj);
            // 落点/滑行的"实体"判定额外排除碎块与能量弹：
            // 碎块不是墙（M1 实测：落点外推最多 1.8u > 墙厚 1u → 穿墙）、子弹不是墙
            solidMask = slashMask;
            int debris = ProjectLayers.DebrisLayer;
            if (debris >= 0) solidMask &= ~(1 << debris);
            int proj = ProjectLayers.ProjectileLayer;
            if (proj >= 0) solidMask &= ~(1 << proj);
            // 子弹宽容判定专用掩码：仅 Projectile 层
            bulletMask = ProjectLayers.MaskOf(ProjectLayers.Projectile);
        }

        private void OnDisable() => CancelAction();

        // 保留原公开签名；dashSpeed=0 不再瞬间预结算，改用可配置的快速动作。
        public void ExecuteSlash(Vector3 origin, Vector3 direction, float distance,
            ResolvedLoadout loadout, Component owner, float damage)
        {
            if (loadout == null || direction.sqrMagnitude < 0.0001f || distance <= 0f) return;
            CancelAction();
            this.loadout = loadout;
            playerYOffset = origin.y - transform.position.y;
            lastSurfaceNormal = Vector3.zero;
            passed.Clear();
            ctx = new SlashContext
            {
                Loadout = loadout, Owner = owner, Origin = origin, Direction = direction.normalized,
                Damage = damage, Skin = skin, HitMask = slashMask, SlashId = ++slashCounter,
                Cursor = origin, CurrentDir = direction.normalized, RemainingDistance = distance,
                Chain = new ChainContext(chainBudget)
            };
            // 旧模块调用点已经是真实到达点；保留 delegate API，立即执行而非事后排演。
            ctx.DeferImpact = fire => fire?.Invoke();
            ctx.Trace.Add(origin);
            initialDistance = distance;
            // 身体位移不变量参照系：起刀点 + 起刀水平方向 + 允许回退量（短刀按比例收紧）
            launchPoint = new Vector3(origin.x, 0f, origin.z);
            Vector3 flatLaunch = new Vector3(direction.x, 0f, direction.z);
            launchAxis = flatLaunch.sqrMagnitude > 0.0001f ? flatLaunch.normalized : Vector3.zero;
            backtrackLimit = Mathf.Clamp(distance * 0.15f, 0.3f, BodyBacktrackHardCap);
#if UNITY_EDITOR
            bodyAnomalyLogs = 0;
            backtrackClampLogged = false;
#endif
            dashSpeed = loadout.Get(StatKey.DashSpeed);
            if (dashSpeed <= 0f) dashSpeed = Mathf.Max(1f, instantFallbackSpeed);
            nearMissLogged = false; // 每刀重置诊断哨兵（整刀零命中才报）
            hitAnyThisSlash = false;
            firstQueryDone = false; // 新一刀第一次命中查询允许起刀回退（贴身目标不被穿漏）
            IsDashing = true;
            TimeSystem.Require.NotifyActionStarted();
            EventBus.Publish(new SlashDashWindow(true));
        }

        private bool FindNextHit(float distance, out RaycastHit nearest)
        {
            nearest = default;
            float best = float.PositiveInfinity;

            // 起刀回退（2026-11-30 用户反馈「距离目标太近有概率直接回弹而不会击杀」）：
            // 贴身时刀线原点可能已经在目标碰撞体内部，而 Physics.Raycast 从碰撞体内部出发
            // **不会产生命中**（实测 0 hits）→ 刀线穿过去打到后墙、按入射角回弹、目标零伤害。
            // 第一次查询把起点后退一个身位、从体外汇入；回退段内的命中（身后/脚下的墙）一律忽略，
            // 避免退进墙里反而误判反弹。
            float backoff = firstQueryDone ? 0f : Mathf.Max(0.15f, surfaceOffset);
            firstQueryDone = true;
            Vector3 from = backoff > 0f ? ctx.Cursor - ctx.CurrentDir * backoff : ctx.Cursor;
            float castLength = distance + backoff;

            RaycastHit[] hits = Physics.RaycastAll(from, ctx.CurrentDir, castLength,
                slashMask, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit raw in hits)
            {
                RaycastHit h = raw;
                if (backoff > 0f && raw.distance < backoff - 0.02f)
                {
                    // 回退段内的命中：只有「刀线原点本来就在它体内」的碰撞体算数（贴身的那个目标），
                    // 身后的墙/道具一律忽略——否则退步会把背后墙面当成命中、立刻误反弹。
                    Vector3 cp = raw.collider.ClosestPoint(ctx.Cursor);
                    if ((cp - ctx.Cursor).sqrMagnitude > 0.0001f) continue;
                    h.distance = 0f;
                    h.point = ctx.Cursor;
                    h.normal = -ctx.CurrentDir;
                }
                else if (backoff > 0f) h.distance = Mathf.Max(0f, raw.distance - backoff);
                ConsiderHit(h, ref nearest, ref best);
            }
            if (bulletHitTolerance > 0f && bulletMask != 0)
                foreach (RaycastHit raw in Physics.SphereCastAll(from, bulletHitTolerance,
                    ctx.CurrentDir, castLength, bulletMask, QueryTriggerInteraction.Ignore))
                {
                    RaycastHit h = raw;
                    if (backoff > 0f && raw.distance < backoff - 0.02f)
                    {
                        Vector3 cp = raw.collider.ClosestPoint(ctx.Cursor);
                        if ((cp - ctx.Cursor).sqrMagnitude > 0.0001f) continue;
                        h.distance = 0f;
                        h.point = ctx.Cursor;
                        h.normal = -ctx.CurrentDir;
                    }
                    else if (backoff > 0f) h.distance = Mathf.Max(0f, raw.distance - backoff);
                    ConsiderHit(h, ref nearest, ref best);
                }
            return best < float.PositiveInfinity;
        }

        /// <summary>本刀是否已做过第一次命中查询（起刀回退只用一次）。</summary>
        private bool firstQueryDone;

        /// <summary>每刀最多触发一次的诊断标记（ExecuteSlash 重置）。</summary>
        private bool nearMissLogged;

        /// <summary>本刀是否命中过任何目标（整刀口径，供诊断哨兵判断）。</summary>
        private bool hitAnyThisSlash;

        /// <summary>
        /// 斩击诊断哨兵（2026-11-26 修正口径）：**整刀零命中**时才把本刀轨迹按段回看，
        /// 找 1.5u 内擦过的存活敌人并打印其碰撞盒世界上下界。
        /// 旧实现在每个 1u 刀头分段各判一次「本段没命中」，命中前一帧必然误报
        ///（实测把一次正常击杀报成「无命中」），故改为刀结束时的整刀判定。
        /// </summary>
        private void LogNearMissAtEnd()
        {
#if UNITY_EDITOR
            if (nearMissLogged || hitAnyThisSlash || ctx == null || ctx.Trace.Count < 2) return;
            EnemyBase[] enemies = FindObjectsOfType<EnemyBase>();
            for (int i = 1; i < ctx.Trace.Count; i++)
            {
                Vector3 a = ctx.Trace[i - 1], b = ctx.Trace[i];
                if ((b - a).sqrMagnitude < 0.0001f) continue;
                foreach (EnemyBase enemy in enemies)
                {
                    if (enemy == null || !enemy.IsAlive || !enemy.gameObject.activeInHierarchy) continue;
                    Vector3 closest = ClosestOnSegment(a, b, enemy.transform.position);
                    if (Vector3.Distance(closest, enemy.transform.position) > 1.5f) continue;
                    Collider col = enemy.GetComponent<Collider>();
                    Debug.LogWarning(
                        $"[斩击诊断] 整刀零命中，轨迹擦过 {enemy.name}——刀线y≈{closest.y:0.00} 敌GO.y={enemy.transform.position.y:0.00} " +
                        (col != null
                            ? $"碰撞盒世界上下=[{col.bounds.min.y:0.00},{col.bounds.max.y:0.00}] enabled={col.enabled}"
                            : "敌无碰撞体"),
                        enemy);
                    nearMissLogged = true;
                    return;
                }
            }
#endif
        }

        private static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
            return a + ab * t;
        }
        private void ConsiderHit(RaycastHit hit, ref RaycastHit nearest, ref float best)
        {
            Collider col = hit.collider;
            if (col == null || hit.distance >= best || passed.Contains(col)) return;
            if (ctx.Owner != null && (col.transform == ctx.Owner.transform ||
                col.transform.IsChildOf(ctx.Owner.transform))) return;
            if (ctx.ProcessedBullets.Contains(col) || ctx.ProcessedDebris.Contains(col)) return;
            DebrisPiece debris = col.GetComponentInParent<DebrisPiece>();
            if (debris != null && debris.BornSlash == ctx.SlashId) return;
            SlicedHalfPiece slicedHalf = col.GetComponentInParent<SlicedHalfPiece>();
            if (slicedHalf != null && slicedHalf.BornSlash == ctx.SlashId) return;
            nearest = hit; best = hit.distance;
        }
        private void AdvanceDash() => AdvanceAction(TimeSystem.Require.ActionDelta);
        /// <summary>可确定性驱动/测试的动作步；调用者不得在同一帧与 Update 重复推进。</summary>
        public void AdvanceAction(float dt)
        {
            if (!IsDashing || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)
                || TimeSystem.Require.IsFrozen) return;
            BeginBodyStep(dt);
            float budget = dashSpeed * dt;
            int guard = 0;
            while (IsDashing && budget > 0.00001f && guard++ < 128)
            {
                if (ctx.StopRequested || ctx.RemainingDistance <= 0.001f ||
                    ctx.BouncesUsed > loadout.GetInt(StatKey.MaxBounces)) { FinishDash(); break; }
                float reach = Mathf.Min(budget, ctx.RemainingDistance);
                // 刀头回退上限（2026-12-01 二次反馈）：正撞反弹会把刀头带着剩余距离反向扫过起刀点，
                // 在出生点一带出刀就表现为「刀回到了出生点」。这里把本步的可达距离截到起刀横截面为止，
                // 走到该处直接收刀——刀光/刀痕（都按 Cursor 画）不会再越过起刀点往后拉。
                float cursorLimit = CursorReachLimit();
                if (cursorLimit <= 0.0001f) { ctx.StopRequested = true; FinishDash(); break; }
                reach = Mathf.Min(reach, cursorLimit);
                if (!FindNextHit(reach, out RaycastHit hit))
                {
                    ctx.Cursor += ctx.CurrentDir * reach;
                    ctx.Traveled += reach;
                    ctx.RemainingDistance -= reach;
                    budget -= reach;
                    MoveHead();
                }
                else
                {
                    hitAnyThisSlash = true;
                    // 身体先到达，再发生伤害/模块/顿帧；几何上下文暂保留段起点兼容 BounceRule。
                    Vector3 start = ctx.Cursor;
                    Vector3 incoming = ctx.CurrentDir;
                    float beforeTravel = ctx.Traveled;
                    MoveBodyToward(start + incoming * hit.distance - Vector3.up * playerYOffset);
                    DispatchHit(hit);
                    if (!IsDashing) return; // 同步事件可卸载/禁用宿主（通关进入回放）
                    budget -= hit.distance;
                    if (ctx.BounceRequested) ApplyModuleBounce();
                    if (ctx.Traveled == beforeTravel && ctx.Cursor == start)
                    {
                        ctx.Cursor = start + incoming * hit.distance;
                        ctx.Traveled += hit.distance;
                        ctx.RemainingDistance = Mathf.Max(0f, ctx.RemainingDistance - hit.distance);
                    }
                    // 无表面响应的穿透目标仅处理一次；不以大步跳过它，避免穿漏后面的薄墙。
                    if (ctx.CurrentDir == incoming && !ctx.FlowSlideRequested && !ctx.StopRequested)
                        passed.Add(hit.collider);
                    MoveHead();
                    if (ctx.FlowSlideRequested) { FinishDash(); break; }
                    // 命中顿帧即丢弃本帧剩余动作步长，禁止越过命中点继续伤害。
                    if (TimeSystem.Require.IsHitStopped) break;
                }
                if (ctx.RemainingDistance <= 0.001f || ctx.StopRequested) { FinishDash(); break; }
            }
            if (guard >= 128 && IsDashing)
            {
                Debug.LogWarning("[SlashExecutor] 单帧命中预算耗尽，取消异常动作。", this);
                CancelAction();
            }
        }
        private void MoveHead()
        {
            MoveBodyToward(ctx.Cursor - Vector3.up * playerYOffset);
            revealBuf.Clear(); revealBuf.AddRange(ctx.Trace);
            revealBuf.Add(ctx.Cursor);
            PublishSlash(revealBuf, false);
        }
        private void FinishDash()
        {
            IsDashing = false;
            ctx.Trace.Add(ctx.Cursor);
            LogNearMissAtEnd();
            if (ctx.FlowSlideRequested)
            {
                BeginFlowSlide(ctx.SlidePoint, ctx.CurrentDir, ctx.SlideNormal, ctx.RemainingDistance);
                MoveBodyToward(ctx.SlidePoint - Vector3.up * playerYOffset);
            }
            else
            {
                RunSlashEndHook(ctx.Cursor);
                PublishSlash(ctx.Trace, true);
                // 过程计算落点（2026-11-23 用户定稿）：身体全程已由 CC 扫掠跟随，被挡即停在墙前——
                // 不再「算结果」传送（旧直放在反弹贴墙路径上必然视觉嵌墙）。
                MoveBodyToward(ctx.Cursor - Vector3.up * playerYOffset);
                EventBus.Publish(new SlashDashWindow(false));
            }
        }
        public void CancelAction()
        {
            if (!IsDashing && !IsFlowSliding) return;
            IsDashing = IsFlowSliding = false;
            FlowSlideRemaining = 0f;
            if (ctx != null) { ctx.Trace.Add(ctx.Cursor); PublishSlash(ctx.Trace, true); }
            EventBus.Publish(new SlashDashWindow(false));
        }
        private void DeferImpactAt(float distance, System.Action fire) => fire?.Invoke();
        private void PublishSlash(List<Vector3> points, bool final)
        {
            EventBus.Publish(new SlashTraced(points, loadout.TrailColor, final,
                loadout.Weapon != null ? loadout.Weapon.trailWidth : 0f,
                loadout.Weapon != null ? loadout.Weapon.trailLifetime : 0f));
        }

        /// <summary>按命中目标类型分发到对应槽位。</summary>
        private bool RunModule(SlashModule module, System.Action run)
        {
            if (module == null) return false;
            return ctx.Chain.TryRun(module.GetInstanceID().ToString(), run);
        }

        private void DispatchHit(RaycastHit hit)
        {
            ctx.CurrentHitDistance = hit.distance; // 模块 DeferImpact 的落点基准

            EnemyBullet bullet = hit.collider.GetComponentInParent<EnemyBullet>();
            if (bullet != null) { RunBulletHitHook(hit, bullet); return; }

            EnemyBase enemy = hit.collider.GetComponentInParent<EnemyBase>();
            if (enemy != null) { RunEnemyHitHook(hit, enemy); return; }

            IDestructible destructible = hit.collider.GetComponentInParent<IDestructible>();
            if (destructible != null) { RunDestructibleHitHook(hit, destructible); return; }

            DebrisPiece piece = hit.collider.GetComponentInParent<DebrisPiece>();
            if (piece != null) { RunDebrisHitHook(hit, piece); return; }

            SlicedHalfPiece slicedHalf = hit.collider.GetComponentInParent<SlicedHalfPiece>();
            if (slicedHalf != null) { RunSlicedHalfHitHook(hit, slicedHalf); return; }

            RunSolidHitHook(hit);
        }

        // ---- 五个槽位的执行器（默认保底 + Replacer/Addon 链） ----

        private void RunBulletHitHook(RaycastHit hit, EnemyBullet bullet)
        {
            ctx.ProcessedBullets.Add(hit.collider); // 弹反等"不碎"模式防重复命中（穿透跳过依据）

            ModuleChain<BulletHitModule> chain = loadout.BulletHit;
            if (chain.HasReplacer)
            {
                for (int i = 0; i < chain.Replacers.Count; i++)
                    RunModule(chain.Replacers[i], () => chain.Replacers[i].Handle(ctx, bullet, hit));
            }
            else
            {
                // 默认保底：碰撞体即刻失效（刀线穿透），斩碎演出在刀头到达时立即触发
                bullet.PrepareSlashDestroy();
                ctx.BulletsSlashed++;
                EnemyBullet b = bullet;
                Vector3 cutDir = ctx.CurrentDir;
                DeferImpactAt(ctx.Traveled + hit.distance, () => b.SlashDestroy(cutDir));
            }
            for (int i = 0; i < chain.Addons.Count; i++)
                RunModule(chain.Addons[i], () => chain.Addons[i].Handle(ctx, bullet, hit));
        }

        private void RunEnemyHitHook(RaycastHit hit, EnemyBase enemy)
        {
            ModuleChain<EnemyHitModule> chain = loadout.EnemyHit;
            if (chain.HasReplacer)
            {
                for (int i = 0; i < chain.Replacers.Count; i++)
                    RunModule(chain.Replacers[i], () => chain.Replacers[i].Handle(ctx, enemy, hit));
            }
            else
            {
                // 默认保底：伤害即刻结算；击杀→到达时视觉死亡+击杀顿帧；未死→到达时命中顿帧+入射角规则
                if (enemy.ApplyHitDeferred(ctx.Damage, hit.point, ctx.CurrentDir))
                {
                    ctx.Kills++;
                    Vector3 pt = hit.point; Vector3 dir = ctx.CurrentDir;
                    float stop = loadout.Get(StatKey.HitStopOnKill);
                    Color blade = loadout.TrailColor; // 先取快照：延迟到达时 loadout 字段可能已被下一刀替换
                    DeferImpactAt(ctx.Traveled + hit.distance, () =>
                    {
                        enemy.VisualDie(pt, dir, ctx.SlashId, blade);
                        ctx.RequestHitStop(stop, HitStopPriority.Kill);
                    });
                }
                else
                {
                    float stop = loadout.Get(StatKey.HitStopOnHit);
                    DeferImpactAt(ctx.Traveled + hit.distance, () =>
                        ctx.RequestHitStop(stop, HitStopPriority.Hit));
                    ApplySurfaceRule(hit);
                }
            }
            for (int i = 0; i < chain.Addons.Count; i++)
                RunModule(chain.Addons[i], () => chain.Addons[i].Handle(ctx, enemy, hit));
        }

        private void RunDestructibleHitHook(RaycastHit hit, IDestructible target)
        {
            ModuleChain<DestructibleHitModule> chain = loadout.DestructibleHit;
            if (chain.HasReplacer)
            {
                for (int i = 0; i < chain.Replacers.Count; i++)
                    RunModule(chain.Replacers[i], () => chain.Replacers[i].Handle(ctx, target, hit));
            }
            else
            {
                // 默认保底：伤害即刻结算；击破→到达时视觉碎裂+破墙顿帧；未破→入射角规则
                Destructible ds = target as Destructible;
                bool broke = ds != null
                    ? ds.ApplyHitDeferred(ctx.Damage, hit.point, ctx.CurrentDir)
                    : target.ApplyHit(ctx.Damage, hit.point, ctx.CurrentDir);
                if (broke)
                {
                    ctx.Breaks++;
                    Vector3 pt = hit.point; Vector3 dir = ctx.CurrentDir;
                    float stop = loadout.Get(StatKey.HitStopOnBreak);
                    Color blade = loadout.TrailColor;
                    DeferImpactAt(ctx.Traveled + hit.distance, () =>
                    {
                        if (ds != null) ds.VisualShatter(pt, dir, ctx.SlashId, blade);
                        ctx.RequestHitStop(stop, HitStopPriority.Break);
                    });
                }
                else
                {
                    ApplySurfaceRule(hit);
                }
            }
            for (int i = 0; i < chain.Addons.Count; i++)
                RunModule(chain.Addons[i], () => chain.Addons[i].Handle(ctx, target, hit));
        }

        /// <summary>碎块槽：再斩——大块再分成小块、小块化齑粉；刀线穿透继续（演出在刀头到达时立即触发）。</summary>
        private void RunDebrisHitHook(RaycastHit hit, DebrisPiece piece)
        {
            ctx.ProcessedDebris.Add(hit.collider);
            Vector3 pt = hit.point; Vector3 dir = ctx.CurrentDir;
            int slashId = ctx.SlashId;
            DeferImpactAt(ctx.Traveled + hit.distance, () =>
            {
                if (piece != null) piece.SlashShatter(pt, dir, slashId);
            });
        }

        /// <summary>半块槽：再斩——继续一分为二（继承剩余寿命），过小则消散；刀线穿透继续。</summary>
        private void RunSlicedHalfHitHook(RaycastHit hit, SlicedHalfPiece half)
        {
            ctx.ProcessedDebris.Add(hit.collider);
            Vector3 pt = hit.point; Vector3 dir = ctx.CurrentDir;
            int slashId = ctx.SlashId;
            DeferImpactAt(ctx.Traveled + hit.distance, () =>
            {
                if (half != null) half.SlashShatter(pt, dir, slashId);
            });
        }

        private void RunSolidHitHook(RaycastHit hit)        {
            ModuleChain<SolidHitModule> chain = loadout.SolidHit;
            if (chain.HasReplacer)
            {
                for (int i = 0; i < chain.Replacers.Count; i++)
                    RunModule(chain.Replacers[i], () => chain.Replacers[i].Handle(ctx, hit));
            }
            else
            {
                // 默认保底：入射角规则（GDD 3.3）
                ApplySurfaceRule(hit);
            }
            for (int i = 0; i < chain.Addons.Count; i++)
                RunModule(chain.Addons[i], () => chain.Addons[i].Handle(ctx, hit));
        }

        /// <summary>终点槽：刀头到达终点时触发（FinalizeSlash/FinishDash 调用；环形斩=到达绽放）。</summary>
        private void RunSlashEndHook(Vector3 endPoint)
        {
            ModuleChain<SlashEndModule> chain = loadout.SlashEnd;
            if (chain.HasReplacer)
            {
                for (int i = 0; i < chain.Replacers.Count; i++)
                    RunModule(chain.Replacers[i], () => chain.Replacers[i].Handle(ctx, endPoint));
            }
            // 默认保底：无效果（终点槽保底为空）
            for (int i = 0; i < chain.Addons.Count; i++)
                RunModule(chain.Addons[i], () => chain.Addons[i].Handle(ctx, endPoint));
        }

        /// <summary>入射角规则：推进到命中点并按角度反弹/流斩/停止。默认保底与模块共用同一实现。</summary>
        private void ApplySurfaceRule(RaycastHit hit)
        {
            lastSurfaceNormal = hit.normal;
            BounceRule.ApplySurfaceRule(ctx, hit);
        }

        /// <summary>模块请求的反弹（斩碎子弹/击破墙壁也触发反弹的饰品走这里）。</summary>
        private void ApplyModuleBounce()
        {
            Vector3 from = ctx.Cursor;
            float traveled = Vector3.Distance(from, ctx.BouncePoint);
            ctx.Traveled += traveled;
            ctx.Cursor = ctx.BouncePoint - ctx.CurrentDir * skin;
            ctx.RemainingDistance = Mathf.Max(0f, ctx.RemainingDistance - traveled);
            lastSurfaceNormal = ctx.BounceNormal;

            ctx.CurrentDir = Vector3.Reflect(ctx.CurrentDir, ctx.BounceNormal).normalized;
            ctx.RemainingDistance *= loadout.Get(StatKey.BounceFactor);
            ctx.BouncesUsed++;
            ctx.Trace.Add(ctx.Cursor);

            ctx.BounceRequested = false;
        }

        /// <summary>
        /// 过程计算移动（2026-11-23 用户定稿「所有冲刺不得算结果移动」）：
        /// 身体经 CharacterController 子步扫掠跟随刀头光标——CC 碰撞解算保证胶囊永不嵌墙
        ///（旧直放：反弹后光标贴墙 skin 距离，半径 0.5 的胶囊沿几何路径必然视觉出墙）；
        /// 被几何挡住即停在墙前，光标（刀刃判定/刀光）照常走完全程。
        /// 子步 ≤0.5u：长帧防御与重力管线同款纪律。
        /// </summary>
        private void MoveBodyToward(Vector3 world)
        {
            world = ClampBacktrack(world);
            if (bodyStepAborted) return; // 本步已判定位移异常：放弃剩余移动，下一帧按新位置重算
            Vector3 delta = world - transform.position;
            float dist = delta.magnitude;
            if (dist < 0.0005f) return;
            // 单帧位移硬上限（dashSpeed×dt×1.5，下限 2u）：正常一帧最多走 dashSpeed×dt（多段命中分几次走完），
            // 撞上这条只会是路径异常；此时不移动身体并告警，避免「一帧瞬移」。
            if (bodyStepMoved + dist > bodyStepBudget)
            {
                bodyStepAborted = true;
                LogBodyAnomaly(world, dist);
                return;
            }
            Vector3 before = transform.position;
            if (cc == null)
            {
                transform.position = world;
                Physics.SyncTransforms();
            }
            else
            {
                int substeps = Mathf.Max(1, Mathf.CeilToInt(dist / 0.5f));
                Vector3 step = delta / substeps;
                for (int i = 0; i < substeps; i++) cc.Move(step);
            }
            bodyStepMoved += (transform.position - before).magnitude;
        }

        /// <summary>
        /// 每动作步（一帧）重置位移记账：dt 与推进/滑行共用同一动作时钟，
        /// 所以「正常一帧」的身体位移上限就是 dashSpeed×dt（多段命中时分几次走完）。
        /// </summary>
        private void BeginBodyStep(float dt)
        {
#if UNITY_EDITOR
            bodyStepStart = transform.position;
#endif
            bodyStepMoved = 0f;
            bodyStepAborted = false;
            bodyStepBudget = Mathf.Max(2f, dashSpeed * Mathf.Max(0f, dt) * 1.5f);
        }

        /// <summary>
        /// 本步刀头还能往回走多远（2026-12-01 二次反馈「刀回到了出生点」）。
        /// 身体有 ClampBacktrack，刀光/刀痕却是按 ctx.Cursor 画的——不钳刀头的话，
        /// 正撞反弹会把刀头带着剩余距离反向扫过起刀点（实测 8u 刀在 2.5u 处撞墙，刀头扫到起点后 3.5u），
        /// 出生点一带出刀就表现为刀瞬移回出生点。返回 float.MaxValue = 本步不受限。
        /// </summary>
        private float CursorReachLimit()
        {
            if (ctx == null || launchAxis.sqrMagnitude < 0.5f) return float.MaxValue;
            float dirAlong = Vector3.Dot(new Vector3(ctx.CurrentDir.x, 0f, ctx.CurrentDir.z), launchAxis);
            if (dirAlong >= -0.0001f) return float.MaxValue; // 不往回走：不设限（横向反弹/前向推进）

            float along = Vector3.Dot(
                new Vector3(ctx.Cursor.x - launchPoint.x, 0f, ctx.Cursor.z - launchPoint.z), launchAxis);
            // 沿反方向每前进 1u，along 减少 |dirAlong|；走到 -CursorBacktrackHardCap 还剩多少步
            return Mathf.Max(0f, (-CursorBacktrackHardCap - along) / dirAlong);
        }

        /// <summary>
        /// 回退钳制（2026-12-01）：反弹把「剩余距离」整段变成反向拖行是物理模型的直译，但落到玩家身上
        /// 就是一次 0.1s 内的瞬移；出生点旁西墙仅 2.5u，一次近距离反弹即回到出生点区域。
        /// 只钳「沿起刀方向的水平分量」：横向擦墙反弹、竖直重力与斜向流斩的表现都不变；
        /// 起刀轴退化（侧视竖直出刀）时不钳制。
        /// </summary>
        private Vector3 ClampBacktrack(Vector3 world)
        {
            if (launchAxis.sqrMagnitude < 0.5f) return world;
            Vector3 flat = new Vector3(world.x - launchPoint.x, 0f, world.z - launchPoint.z);
            float along = Vector3.Dot(flat, launchAxis);
            if (along >= -backtrackLimit) return world;
            Vector3 lateral = flat - launchAxis * along; // 起刀方向的横向分量保持原样
            Vector3 clamped = lateral - launchAxis * backtrackLimit;
#if UNITY_EDITOR
            // 只报「会被拖到起刀点后方 1.5u 以上」的大回退（普通贴墙反弹的轻微回退不报），并全局节流 3s
            if (ctx != null && !backtrackClampLogged && along < -(backtrackLimit + 1.5f)
                && Time.unscaledTime - lastBodyLogTime > 3f)
            {
                backtrackClampLogged = true;
                lastBodyLogTime = Time.unscaledTime;
                bodyAnomalyLogs++;
                Vector3 now = transform.position;
                Vector3 clampedWorld = new Vector3(launchPoint.x + clamped.x, world.y, launchPoint.z + clamped.z);
                Debug.LogWarning(
                    $"[斩击位移哨兵] 反弹把身体往回带已超过上限——钳制在起刀点后 {backtrackLimit:0.00}u 内" +
                    $"（目标回退 {along:0.00}u）。\n" +
                    $"  起刀点 ({launchPoint.x:0.00},{launchPoint.z:0.00}) 刀轴 ({launchAxis.x:0.00},{launchAxis.z:0.00})" +
                    $" 身体 ({now.x:0.00},{now.y:0.00},{now.z:0.00})→({clampedWorld.x:0.00},{clampedWorld.y:0.00},{clampedWorld.z:0.00})\n" +
                    $"  刀头 ({ctx.Cursor.x:0.00},{ctx.Cursor.z:0.00}) 剩余 {ctx.RemainingDistance:0.00}u 反弹 {ctx.BouncesUsed} 次" +
                    $" 推进={IsDashing} 流斩={IsFlowSliding}",
                    this);
            }
#endif
            return new Vector3(launchPoint.x + clamped.x, world.y, launchPoint.z + clamped.z);
        }

        /// <summary>位移异常诊断（仅编辑器打印）：前后位置、ctx 与动作状态；每刀最多 3 条，正常运行不刷屏。</summary>
        private void LogBodyAnomaly(Vector3 target, float planned)
        {
#if UNITY_EDITOR
            if (ctx == null || bodyAnomalyLogs >= 3 || Time.unscaledTime - lastBodyLogTime <= 3f) return;
            bodyAnomalyLogs++;
            lastBodyLogTime = Time.unscaledTime;
            Vector3 now = transform.position;
            Vector3 flat = new Vector3(now.x - launchPoint.x, 0f, now.z - launchPoint.z);
            Debug.LogWarning(
                $"[斩击位移哨兵] 单帧身体位移异常：预算 {bodyStepBudget:0.00}u 已走 {bodyStepMoved:0.00}u，" +
                $"本次请求 {planned:0.00}u（目标 ({target.x:0.00},{target.y:0.00},{target.z:0.00})）→ 放弃本帧剩余移动\n" +
                $"  身体 ({now.x:0.00},{now.y:0.00},{now.z:0.00})  本帧起点 ({bodyStepStart.x:0.00},{bodyStepStart.y:0.00},{bodyStepStart.z:0.00})" +
                $"  相对起刀点沿刀轴 {Vector3.Dot(flat, launchAxis):0.00}u / 上限 {backtrackLimit:0.00}u\n" +
                $"  刀头 ({ctx.Cursor.x:0.00},{ctx.Cursor.y:0.00},{ctx.Cursor.z:0.00})" +
                $" 方向 ({ctx.CurrentDir.x:0.00},{ctx.CurrentDir.y:0.00},{ctx.CurrentDir.z:0.00})" +
                $" 已走 {ctx.Traveled:0.00}u 剩余 {ctx.RemainingDistance:0.00}u 反弹 {ctx.BouncesUsed} 次\n" +
                $"  状态 推进={IsDashing} 流斩={IsFlowSliding} 流斩请求={ctx.FlowSlideRequested} 停止={ctx.StopRequested}",
                this);
#endif
        }

        // ---- 流斩状态机（动作时间驱动） ----

        private Vector3 slidePos;
        private Vector3 slideDir;
        private Vector3 slideNormal;

        private void BeginFlowSlide(Vector3 pos, Vector3 inDir, Vector3 normal, float remaining)
        {
            IsFlowSliding = true;
            FlowSlideRemaining = remaining;
            slidePos = pos;
            slideNormal = normal;

            // 切线方向 = 入射方向在表面上的投影（M4 起保留完整 3D 投影：俯视刀线水平投影后 Y 本为 0
            // 行为不变；侧视竖直墙面滑行不再被压成零向量）
            Vector3 tangent = inDir - Vector3.Dot(inDir, normal) * normal;
            slideDir = tangent.sqrMagnitude > 0.0001f
                ? tangent.normalized
                : Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
        }

        private void Update()
        {
            if (IsDashing)
            {
                AdvanceDash();
                return;
            }
            if (!IsFlowSliding) return;

            // 顿帧期间滑行也定格
            if (TimeSystem.Require.IsFrozen) return;

            float slideDt = TimeSystem.Require.ActionDelta;
            BeginBodyStep(slideDt); // 滑行也走同一套单帧位移记账（贴墙死角由 CC 自然解算，超限即告警）
            float slideSpeed = loadout != null ? loadout.Get(StatKey.FlowSlideSpeed) : 30f;
            float step = slideSpeed * slideDt;
            if (step <= 0f) return;
            float consume = Mathf.Min(step, FlowSlideRemaining);

            if (Physics.Raycast(slidePos, slideDir, out RaycastHit hit, consume + skin, solidMask, QueryTriggerInteraction.Ignore))
            {
                // M1 简化：滑行撞到任何东西即死角，停止
                slidePos = hit.point - slideDir * skin;
                EndFlowSlide(hit.normal);
                return;
            }

            slidePos += slideDir * consume;
            FlowSlideRemaining -= consume;

            // 贴面保持：滑出墙端（表面消失）即流斩自然结束，避免悬空滑行
            if (!Physics.Raycast(slidePos, -slideNormal, out RaycastHit wallHit, surfaceOffset + 0.3f, solidMask, QueryTriggerInteraction.Ignore))
            {
                EndFlowSlide(slideNormal);
                return;
            }
            slidePos = wallHit.point + slideNormal * skin;

            ctx.Cursor = slidePos;
            MoveBodyToward(slidePos - Vector3.up * playerYOffset);
            PublishSlideReveal(); // 刀光跟随滑行逐步展开

            if (FlowSlideRemaining <= 0.01f)
                EndFlowSlide(slideNormal);
        }

        /// <summary>流斩揭示帧：已走折线 + 当前滑行位置。</summary>
        private void PublishSlideReveal()
        {
            revealBuf.Clear();
            for (int i = 0; i < ctx.Trace.Count; i++) revealBuf.Add(ctx.Trace[i]);
            revealBuf.Add(slidePos);
            PublishSlash(revealBuf, false);
        }

        private void EndFlowSlide(Vector3 exitNormal)
        {
            IsFlowSliding = false;
            EventBus.Publish(new SlashDashWindow(false));
            FlowSlideRemaining = 0f;
            if (ctx != null) ctx.Trace.Add(slidePos);
            PublishSlash(ctx != null ? ctx.Trace : new List<Vector3> { slidePos }, true);

            // 流斩终点也走终点槽（环形斩等饰品对整次斩击生效）。
            // 落点走过程计算：身体已逐帧扫掠至碰撞解算位置（死角由 CC 自然推挤出内凹角）——不再传送。
            if (ctx != null) RunSlashEndHook(slidePos);

            MoveBodyToward(slidePos - Vector3.up * playerYOffset);
        }

        /// <summary>主动取消流斩（玩家开新刀前调用）；被取消的刀光立即定版开始衰减。</summary>
        public void CancelFlowSlide()
        {
            if (!IsFlowSliding) return;
            IsFlowSliding = false;
            EventBus.Publish(new SlashDashWindow(false));
            FlowSlideRemaining = 0f;
            if (ctx != null)
            {
                ctx.Trace.Add(slidePos);
                PublishSlash(ctx.Trace, true);
            }
        }
    }
}
