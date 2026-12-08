using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.AI
{
    public enum EnemyAction { Wait, Chase, Melee, Shoot, Script }
    public enum EnemyCondition { Always, DistanceLess, DistanceGreater, Elapsed, HpBelow, Script }

    [Serializable]
    public sealed class EnemyStateNode
    {
        public string id = Guid.NewGuid().ToString("N");
        public string title = "状态";
        public Vector2 position;
        public EnemyAction action;
        [Min(0)] public float moveSpeed = 3.6f;
        [Min(0)] public float range = 1.8f;
        [Min(0)] public float damage = 10f;
        [Min(0)] public float windup = 0.4f;
        [Min(0.01f)] public float interval = 1.2f;
        [Min(0)] public float projectileSpeed = 13f;
        [Min(0.01f)] public float projectileLifetime = 7f;
        public bool requireLineOfSight = true;
        public List<EnemyNodeScript> abilities = new List<EnemyNodeScript>();
        public bool requestWorldFlow;
        [Range(0, 2)] public float worldFlow = 1f;
        public int flowPriority = 10;
    }

    [Serializable]
    public sealed class EnemyTransition
    {
        public string from;
        public string to;
        public EnemyCondition condition = EnemyCondition.Elapsed;
        public float threshold = 1f;
        public EnemyTransitionScript script;
    }

    public readonly struct EnemyGraphIssue
    {
        public readonly string nodeId;
        public readonly string message;
        public EnemyGraphIssue(string nodeId, string message) { this.nodeId = nodeId; this.message = message; }
    }

    [CreateAssetMenu(menuName = "SWORD/AI/敌人状态图", fileName = "EnemyGraph")]
    public sealed class EnemyGraph : ScriptableObject
    {
        public string entryId;
        public List<EnemyStateNode> nodes = new List<EnemyStateNode>();
        public List<EnemyTransition> transitions = new List<EnemyTransition>();

        public EnemyStateNode Find(string id) => nodes == null ? null : nodes.Find(n => n != null && n.id == id);

        public List<EnemyGraphIssue> Validate()
        {
            var issues = new List<EnemyGraphIssue>();
            var ids = new HashSet<string>();
            if (nodes == null || nodes.Count == 0) issues.Add(new EnemyGraphIssue(null, "至少需要一个状态"));
            if (nodes != null) foreach (var n in nodes)
            {
                if (n == null) { issues.Add(new EnemyGraphIssue(null, "空节点")); continue; }
                if (string.IsNullOrEmpty(n.id) || !ids.Add(n.id)) issues.Add(new EnemyGraphIssue(n.id, "节点 ID 为空或重复"));
                if (!Enum.IsDefined(typeof(EnemyAction), n.action)) issues.Add(new EnemyGraphIssue(n.id, "未知行为类型"));
                if (!Finite(n.moveSpeed) || n.moveSpeed < 0 || !Finite(n.range) || n.range < 0 ||
                    !Finite(n.damage) || n.damage < 0 || !Finite(n.windup) || n.windup < 0 ||
                    !Finite(n.interval) || n.interval <= 0 || !Finite(n.projectileSpeed) || n.projectileSpeed < 0 ||
                    !Finite(n.projectileLifetime) || n.projectileLifetime <= 0 || !Finite(n.worldFlow) || n.worldFlow < 0 || n.worldFlow > 2)
                    issues.Add(new EnemyGraphIssue(n.id, "行为数值非法（范围/间隔/非有限值）"));
                if (n.action == EnemyAction.Script && (n.abilities == null || n.abilities.Count == 0))
                    issues.Add(new EnemyGraphIssue(n.id, "脚本状态必须绑定能力"));
                if (n.abilities != null && n.abilities.Exists(a => a == null)) issues.Add(new EnemyGraphIssue(n.id, "缺失能力脚本"));
            }
            if (string.IsNullOrEmpty(entryId) || Find(entryId) == null) issues.Add(new EnemyGraphIssue(entryId, "入口不存在"));
            if (transitions == null) issues.Add(new EnemyGraphIssue(null, "转换列表为空引用"));
            else foreach (var e in transitions)
            {
                if (e == null) { issues.Add(new EnemyGraphIssue(null, "空转换")); continue; }
                if (Find(e.from) == null || Find(e.to) == null) issues.Add(new EnemyGraphIssue(e.from, "转换端点不存在"));
                if (!Enum.IsDefined(typeof(EnemyCondition), e.condition) || !Finite(e.threshold) || e.threshold < 0 ||
                    (e.condition == EnemyCondition.HpBelow && e.threshold > 1)) issues.Add(new EnemyGraphIssue(e.from, "条件阈值非法（HP 为 0~1）"));
                if (e.condition == EnemyCondition.Script && e.script == null) issues.Add(new EnemyGraphIssue(e.from, "脚本条件缺失"));
            }
            return issues;
        }
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
    }
}
