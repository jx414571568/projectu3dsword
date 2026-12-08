using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>节点类型：触发（输入起点）/ 行为（斩击等）/ 效果（结果）。</summary>
    public enum SkillNodeType { Trigger = 0, Action = 1, Effect = 2 }

    /// <summary>
    /// 触发类型（行为起点）：
    /// - LeftTap / RightTap：按键释放且蓄力进度 &lt; tapThreshold（轻击 0 蓄力）
    /// - LeftChargeFull / RightChargeFull：按键释放且蓄力进度 ≥ 1（蓄力完成时）
    /// - LeftLayerGate：左键释放且当前斩击层数 ≥ layerGate（不同层数对应不同斩击能力）
    /// - LeftChargeTick / OnDamaged：占位（第一版运行时未实现，仅编排放置）
    /// </summary>
    public enum SkillTriggerType
    {
        LeftTap = 0,
        LeftChargeFull = 1,
        LeftLayerGate = 2,
        RightTap = 3,
        RightChargeFull = 4,
        LeftChargeTick = 5,
        OnDamaged = 6,
    }

    /// <summary>
    /// 图节点（单类 union 字段，序列化最稳；type 决定读哪些字段）：
    /// - Trigger：triggerType + 触发条件参数（tapThreshold / layerGate）
    /// - Action：action（斩击参数：伤害/距离/耗层/曲线…）
    /// - Effect：module（模块资产）+ role（Replacer/Addon）
    /// </summary>
    [Serializable]
    public sealed class SkillGraphNode
    {
        public string guid = Guid.NewGuid().ToString("N");
        public SkillNodeType type = SkillNodeType.Trigger;
        public float x = 500f, y = 120f;      // 画布位置（编辑器）
        public bool expanded = true;          // 节点参数展开（编辑器）

        // ---- Trigger ----
        public SkillTriggerType triggerType = SkillTriggerType.LeftTap;
        [Tooltip("轻击判定阈值：释放时蓄力进度低于此值=轻击")]
        public float tapThreshold = 0.25f;
        [Tooltip("层数门：当前斩击层数达到此值才触发")]
        public int layerGate = 2;

        // ---- Action ----
        public SlashActionConfig action = new SlashActionConfig();

        // ---- Effect ----
        public SlashModule module;
        public ModuleRole role = ModuleRole.Addon;

        // ---- Tick/OnDamaged 触发器携带的临时数值效果（实验） ----
        public List<StatModifier> statMods = new List<StatModifier>();
    }

    /// <summary>图边：fromGuid.fromPort → toGuid。端口约定：触发节点"out"；行为节点"in" 与 "bullet/enemy/destructible/solid/end"。</summary>
    [Serializable]
    public sealed class SkillGraphEdge
    {
        public string fromGuid;
        public string fromPort;
        public string toGuid;
    }

    /// <summary>
    /// 技能图资产（行为→行为→效果 的完整组合载体）：
    /// 武器持有一张图（WeaponConfig.graph，空=走 legacy 底子兼容旧资产）。
    /// 运行时由 SkillGraphRuntime 编译成 CompiledGraphAction 列表驱动战斗。
    /// 数据为纯 List 序列化——可随时导出 JSON 做外部配置表（可视化编辑器是强制的）。
    /// </summary>
    [CreateAssetMenu(fileName = "SkillGraph_New", menuName = "SWORD/技能图 SkillGraph", order = 3)]
    public sealed class SkillGraph : ScriptableObject
    {
        public List<SkillGraphNode> nodes = new List<SkillGraphNode>();
        public List<SkillGraphEdge> edges = new List<SkillGraphEdge>();

        public SkillGraphNode FindNode(string guid)
        {
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].guid == guid) return nodes[i];
            return null;
        }

        /// <summary>该 Action 节点的效果边（fromGuid=actionGuid 且端口为五槽位）。</summary>
        public List<SkillGraphEdge> EffectEdgesOf(string actionGuid)
        {
            var list = new List<SkillGraphEdge>();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.fromGuid != actionGuid) continue;
                // 五槽位端口判定：端口字符串唯一定义在 SlashHookRegistry（"out" 等非槽位端口自然不匹配）。
                if (SlashHookRegistry.ByPort(e.fromPort) != null)
                    list.Add(e);
            }
            return list;
        }

        /// <summary>连到该 Action 节点的触发器（决定此行为何时执行）。</summary>
        public List<SkillGraphNode> TriggersOf(string actionGuid)
        {
            var list = new List<SkillGraphNode>();
            for (int i = 0; i < edges.Count; i++)
                if (edges[i].toGuid == actionGuid && edges[i].fromPort == "out")
                {
                    var n = FindNode(edges[i].fromGuid);
                    if (n != null && n.type == SkillNodeType.Trigger) list.Add(n);
                }
            return list;
        }
    }
}
