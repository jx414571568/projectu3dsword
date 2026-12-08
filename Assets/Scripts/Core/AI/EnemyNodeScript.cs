using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.AI
{
    /// <summary>Shared asset: put mutable per-enemy state in context.Memory, never in this asset.</summary>
    public abstract class EnemyNodeScript : ScriptableObject
    {
        public virtual void Enter(EnemyGraphContext context) { }
        public virtual void Tick(EnemyGraphContext context, float worldDelta) { }
        public virtual void Exit(EnemyGraphContext context) { }
    }

    /// <summary>
    /// 节点能力 / 脚本条件的运行时视图（2026-12-01）：宿主由 EnemyGraphAgent 改为 NpcAgent，
    /// 图执行逻辑已并入 NpcAgent.Graph.cs。字段语义保持不变（Target / Transform / Elapsed / HpFraction / Memory）。
    /// </summary>
    public sealed class EnemyGraphContext
    {
        public NpcAgent Agent { get; }
        /// <summary>玩家（图模式的追击/射击目标）；场景里还没有玩家时为 null。</summary>
        public Transform Target => Agent != null ? Agent.Player : null;
        public Transform Transform => Agent.transform;
        /// <summary>当前状态已持续的图时间（世界秒，由 TickGraph 按 dt 累加）。</summary>
        public float Elapsed => Agent != null ? Agent.GraphStateElapsed : 0f;
        public float HpFraction => Agent != null ? Agent.HpFraction : 0f;
        public readonly Dictionary<object, object> Memory = new Dictionary<object, object>();
        internal EnemyGraphContext(NpcAgent agent) { Agent = agent; }
    }
}
