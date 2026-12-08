using System;
using Sword.Core.AI;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent · 图模式执行器（2026-12-01）：
    /// 取代已删除的 EnemyGraphAgent——图运行时逻辑整体收进本组件，不再有第三方挂载壳。
    /// 负责：状态推进（entryId 起步）、节点动作（Wait / Chase / Melee / Shoot / Script）、
    /// 条件转换（首个匹配、每步最多一次）、节点能力 EnemyNodeScript 的 Enter/Tick/Exit 生命周期。
    /// 计时全部来自调用方传入的 dt（主文件已过滤 dt&lt;=0，时停即完全凝固）；本文件不自己取时间。
    /// 运行时状态只放本文件 private 字段，不新增序列化字段。
    /// </summary>
    public sealed partial class NpcAgent
    {
        // ---- 图运行时状态（均不序列化） ----
        private EnemyGraphContext graphContext;      // 节点能力共享的上下文（含 Memory）
        private EnemyStateNode graphState;           // 当前状态节点（null = 尚未进入图）
        private float graphElapsed;                  // 当前状态已持续的图时间
        private float graphAttackTimer;              // 攻击计时：进入状态时 = windup，之后按 interval 重置
        private bool graphValidated;                 // 图已校验过（只校验一次，避免每帧 Validate）
        private bool graphFaulted;                   // 图非法或抛异常：停止执行（OnDisable 后重置）
        private bool graphMissingEdgeWarned;         // 转换目标不存在只告警一次
        private bool graphFlowBridgeWarned;          // 缺流速桥接只告警一次
        private EnemyTimeRequestBridge graphTimeBridge; // 同体的流速请求适配器（可缺省）
        private IDisposable graphTimeLease;          // 当前状态持有的流速请求租约

        /// <summary>当前状态已持续的图时间（世界秒）。节点能力与脚本条件通过 context 读到同一值。</summary>
        public float GraphStateElapsed => graphElapsed;

        /// <summary>当前状态 id；尚未进入图或已退出时为 null。编辑器与自测用。</summary>
        public string GraphStateId => graphState != null ? graphState.id : null;

        // ---- 主文件派发的每帧入口 ----
        partial void TickGraph(float dt)
        {
            GraphTick(dt);
        }

        /// <summary>
        /// 显式世界时间步进（原 EnemyGraphAgent.TickWorld 的等价入口）：编辑器自测 / 演出演示用，
        /// 只吃传入的 dt，绝不自己取 realtime/unscaled delta。仅在 Graph 模式且挂了图时生效。
        /// </summary>
        public void TickGraphWorld(float worldDelta)
        {
            if (mode != BrainMode.Graph || graph == null) return;
            if (TimeSystem.Require.IsHitStopped) return;
            GraphTick(worldDelta);
        }

        // ---- 图执行主循环 ----
        private void GraphTick(float dt)
        {
            if (graph == null) return;
            // 零/非法增量：不进入、不推进、不移动、不攻击（与旧实现一致）
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return;
            if (!IsAlive) { ExitGraphState(); return; }

            if (graphContext == null) graphContext = new EnemyGraphContext(this);
            try
            {
                if (!graphValidated)
                {
                    graphValidated = true;
                    var issues = graph.Validate();
                    if (issues.Count > 0)
                    {
                        graphFaulted = true;
                        Debug.LogError("敌人行为图非法：" + issues[0].message, this);
                        return;
                    }
                }
                if (graphFaulted) return;

                if (Player == null) CachePlayer();
                if (graphState == null)
                {
                    EnterGraphState(graph.Find(graph.entryId));
                    if (graphState == null) return;
                }

                graphElapsed += dt;

                // 转换仲裁：按资产里的顺序取首个匹配；每步最多一次（环不会卡死一帧）
                AdvanceGraphTransitions();
                if (graphState == null) return;

                TickGraphAbilities(dt);
                GraphAct(dt);
            }
            catch (Exception exception)
            {
                // 与旧实现一致：出错即停机并退出状态，避免半状态残留
                graphFaulted = true;
                ExitGraphState();
                Debug.LogException(exception, this);
            }
        }

        // ---- 状态进出 ----
        private void EnterGraphState(EnemyStateNode next)
        {
            if (next == null) return;
            graphState = next;
            graphElapsed = 0f;
            graphAttackTimer = next.windup; // 首次攻击同样吃前摇
            if (graphContext == null) graphContext = new EnemyGraphContext(this);
            graphContext.Memory.Clear();    // 共享资产不存可变状态：每次进入都是干净的 Memory

            if (next.requestWorldFlow) AcquireGraphWorldFlow(next);

            if (next.abilities != null)
            {
                for (int i = 0; i < next.abilities.Count; i++)
                {
                    var ability = next.abilities[i];
                    if (ability != null) ability.Enter(graphContext);
                }
            }
        }

        private void ExitGraphState()
        {
            var previous = graphState;
            graphState = null;

            // 能力 Exit 必须执行：即使用户脚本抛异常，也继续释放租约、清 Memory
            if (previous != null && previous.abilities != null && graphContext != null)
            {
                for (int i = 0; i < previous.abilities.Count; i++)
                {
                    var ability = previous.abilities[i];
                    if (ability == null) continue;
                    try { ability.Exit(graphContext); }
                    catch (Exception exception) { Debug.LogException(exception, this); }
                }
            }

            var lease = graphTimeLease;
            graphTimeLease = null;
            if (lease != null)
            {
                try { lease.Dispose(); }
                catch (Exception exception) { Debug.LogException(exception, this); }
            }

            if (graphContext != null) graphContext.Memory.Clear();
            graphElapsed = 0f;
            graphAttackTimer = 0f;
        }

        /// <summary>组件被禁用 / 实体隐藏（死亡回放保留实例）时退出状态，避免能力与流速租约泄漏；
        /// 同时退订感知事件——被禁用但未销毁的 NPC 不应继续听声/接警。</summary>
        private void OnDisable()
        {
            ExitGraphState();
            UnsubscribeSenses();
            graphValidated = false;
            graphFaulted = false;
        }

        // ---- 世界流速请求（呼应旧 EnemyTimeRequestBridge 接缝） ----
        private void AcquireGraphWorldFlow(EnemyStateNode node)
        {
            if (graphTimeBridge == null) graphTimeBridge = GetComponent<EnemyTimeRequestBridge>();
            if (graphTimeBridge == null)
            {
                if (!graphFlowBridgeWarned)
                {
                    graphFlowBridgeWarned = true;
                    Debug.LogWarning("敌人阶段请求世界流速，但本体没有挂 EnemyTimeRequestBridge 适配器：本次请求不生效。", this);
                }
                return;
            }
            graphTimeLease = graphTimeBridge.RequestWorldFlow(this, node.worldFlow, node.flowPriority);
        }

        // ---- 条件转换 ----
        private void AdvanceGraphTransitions()
        {
            if (graphState == null || graph.transitions == null) return;
            for (int i = 0; i < graph.transitions.Count; i++)
            {
                var edge = graph.transitions[i];
                if (edge == null || edge.from != graphState.id) continue;
                if (!MatchesGraph(edge)) continue;

                var next = graph.Find(edge.to);
                if (next == null)
                {
                    // 目标不存在：忽略该转换并告警一次（不让一条坏边瘫痪整张图）
                    if (!graphMissingEdgeWarned)
                    {
                        graphMissingEdgeWarned = true;
                        Debug.LogWarning("敌人行为图转换目标不存在（已忽略）：" + edge.to, this);
                    }
                    continue;
                }

                ExitGraphState();
                EnterGraphState(next);
                return;
            }
        }

        /// <summary>条件语义与旧实现逐条对齐：DistanceLess 用 &lt;=（含边界），DistanceGreater 用 &gt;（严格）。</summary>
        private bool MatchesGraph(EnemyTransition edge)
        {
            switch (edge.condition)
            {
                case EnemyCondition.Always: return true;
                case EnemyCondition.Elapsed: return graphElapsed >= edge.threshold;
                case EnemyCondition.HpBelow: return HpFraction <= edge.threshold;
                case EnemyCondition.DistanceLess:
                    {
                        if (!TryGraphTarget(out Vector3 point)) return false;
                        return FlatDistance(transform.position, point) <= edge.threshold;
                    }
                case EnemyCondition.DistanceGreater:
                    {
                        if (!TryGraphTarget(out Vector3 point)) return false;
                        return FlatDistance(transform.position, point) > edge.threshold;
                    }
                case EnemyCondition.Script:
                    return edge.script != null && graphContext != null && edge.script.Evaluate(graphContext);
                default: return false;
            }
        }

        // ---- 节点能力 ----
        private void TickGraphAbilities(float dt)
        {
            if (graphState == null || graphContext == null) return;
            var abilities = graphState.abilities;
            if (abilities == null) return;
            for (int i = 0; i < abilities.Count; i++)
            {
                var ability = abilities[i];
                if (ability != null) ability.Tick(graphContext, dt);
            }
        }

        // ---- 动作 ----
        private void GraphAct(float dt)
        {
            var state = graphState;
            if (state == null) return;
            // Wait / Script 只站桩（Script 的位移交给节点能力自己决定）
            if (state.action == EnemyAction.Wait || state.action == EnemyAction.Script) return;
            if (!TryGraphTarget(out Vector3 targetPoint)) return;

            Vector3 to = targetPoint - transform.position;
            to.y = 0f;
            float distance = to.magnitude;
            if (distance > 0.001f) FaceTowards(to, dt); // 水平平滑朝向（与 Simple 模式共用转向助手）

            if (state.action == EnemyAction.Chase)
            {
                if (distance <= state.range) return;
                // 单步不越过攻击距离：等效旧实现的 min(moveSpeed*dt, distance-range)
                float step = Mathf.Min(state.moveSpeed * dt, distance - state.range);
                float speed = step / dt;
                MoveTowards(to, speed, dt); // 复用共享避障移动（被挡时分轴绕行）
                return;
            }

            // Melee / Shoot：攻击计时（进入状态时已预置前摇）
            graphAttackTimer -= dt;
            if (graphAttackTimer > 0f || distance > state.range) return;

            Vector3 aim = targetPoint + Vector3.up * 0.9f - transform.position; // 瞄胸口
            if (state.requireLineOfSight && !GraphClearSight(aim)) return;

            graphAttackTimer = Mathf.Max(0.01f, state.interval);

            if (state.action == EnemyAction.Melee)
            {
                PlayerHealth health = PlayerHealth;
                if (health == null && Player != null) health = Player.GetComponentInParent<PlayerHealth>();
                if (health != null) health.TakeDamage(state.damage, transform.position);
            }
            else if (state.action == EnemyAction.Shoot && aim.sqrMagnitude > 0.0001f)
            {
                Vector3 direction = aim.normalized;
                // 出膛点在自体碰撞体外（沿用旧图的 bodyRadius+0.5，且不小于炮台的 0.85）
                float muzzleDistance = Mathf.Max(bodyRadius + 0.5f, 0.85f);
                Vector3 muzzle = transform.position + direction * muzzleDistance;
                var bullet = EnemyBullet.Spawn(muzzle, direction, state.projectileSpeed, state.damage, state.projectileLifetime);
                if (bullet != null)
                {
                    var bulletCollider = bullet.GetComponent<Collider>();
                    if (bulletCollider != null)
                    {
                        var ownColliders = GetComponentsInChildren<Collider>();
                        for (int i = 0; i < ownColliders.Length; i++)
                            if (ownColliders[i] != null) Physics.IgnoreCollision(bulletCollider, ownColliders[i]);
                    }
                }
                EventBus.Publish(new BulletFired(muzzle, direction));
            }
        }

        /// <summary>图模式的目标点：优先玩家本体，其次感知写下的最后已知位置（听得见/被呼叫也算有目标）。</summary>
        private bool TryGraphTarget(out Vector3 point)
        {
            if (Player != null) { point = Player.position; return true; }
            if (HasKnownTarget) { point = LastKnownPosition; return true; }
            point = transform.position;
            return false;
        }

        /// <summary>视线检查：碎块/投射物层不算墙（与 Simple 模式共用 SolidMask 口径）。</summary>
        private bool GraphClearSight(Vector3 aim)
        {
            float length = aim.magnitude;
            if (length < 0.001f) return true;
            var hits = Physics.RaycastAll(transform.position, aim / length, length, SolidMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                Transform hit = hits[i].transform;
                if (hit == null) continue;
                if (hit == transform || hit.IsChildOf(transform)) continue;         // 自己
                if (Player != null && (hit == Player || hit.IsChildOf(Player))) continue; // 目标本人不算遮挡
                return false;
            }
            return true;
        }
    }
}
