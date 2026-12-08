using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>触发器中文标签（编辑器/HUD 共用）。</summary>
    public static class SkillTriggerNames
    {
        public static string Label(SkillTriggerType t) => t switch
        {
            SkillTriggerType.LeftTap => "左键·轻击(0蓄力)",
            SkillTriggerType.LeftChargeFull => "左键·蓄力完成",
            SkillTriggerType.LeftLayerGate => "左键·层数门",
            SkillTriggerType.RightTap => "右键·轻击(0蓄力)",
            SkillTriggerType.RightChargeFull => "右键·蓄力完成",
            SkillTriggerType.LeftChargeTick => "左键·蓄力中(实验)",
            SkillTriggerType.OnDamaged => "受击(实验)",
            _ => t.ToString(),
        };

        /// <summary>图节点标题（按节点类型；Effect 显示模块名）。</summary>
        public static string LabelSafe(SkillGraphNode n) => n == null ? "?" : n.type switch
        {
            SkillNodeType.Trigger => "触发：" + Label(n.triggerType),
            SkillNodeType.Action => "斩击行为",
            SkillNodeType.Effect => n.module != null
                ? "效果：" + n.module.GetType().Name.Replace("Module", "")
                : "效果（未绑定模块）",
            _ => n.type.ToString(),
        };
    }

    /// <summary>图编译产物：一个触发器 + 它触发的斩击参数 + 该斩击专属的效果链配装。</summary>
    public sealed class CompiledGraphAction
    {
        public SkillGraphNode Trigger;
        public ResolvedAction Action;
        public ResolvedLoadout Loadout;
    }

    /// <summary>
    /// 技能图编译器：把 SkillGraph（触发→行为→效果）编译成战斗系统可直接消费的结构。
    /// 产物 = 现有 ModuleChain / ResolvedAction —— 战斗层零改动。
    /// </summary>
    public static class SkillGraphRuntime
    {
        /// <summary>编译图：每个（触发器×行为）组合产出一个 CompiledGraphAction。效果边替换该行为的五槽链（武器/饰品全局链仍生效）。</summary>
        public static List<CompiledGraphAction> Compile(ResolvedLoadout baseLoadout, SkillGraph graph)
        {
            var result = new List<CompiledGraphAction>();
            if (baseLoadout == null || graph == null) return result;

            foreach (SkillGraphNode node in graph.nodes)
            {
                if (node.type != SkillNodeType.Action) continue;

                // per-action 效果链：从全局链出发（武器/饰品模块），叠加该行为的图边效果
                var bullet = new ModuleChain<BulletHitModule>();
                var enemy = new ModuleChain<EnemyHitModule>();
                var destructible = new ModuleChain<DestructibleHitModule>();
                var solid = new ModuleChain<SolidHitModule>();
                var end = new ModuleChain<SlashEndModule>();
                Carry(baseLoadout.BulletHit, bullet);
                Carry(baseLoadout.EnemyHit, enemy);
                Carry(baseLoadout.DestructibleHit, destructible);
                Carry(baseLoadout.SolidHit, solid);
                Carry(baseLoadout.SlashEnd, end);

                foreach (SkillGraphEdge edge in graph.EffectEdgesOf(node.guid))
                {
                    var effectNode = graph.FindNode(edge.toGuid);
                    if (effectNode == null || effectNode.type != SkillNodeType.Effect || effectNode.module == null)
                        continue;

                    // 端口字符串 → 槽位：唯一定义在 SlashHookRegistry（非五槽端口忽略）。
                    SlashHookInfo hookInfo = SlashHookRegistry.ByPort(edge.fromPort);
                    if (hookInfo == null) continue;

                    switch (hookInfo.hook)
                    {
                        case SlashHook.OnBulletHit: AddTo(bullet, effectNode); break;
                        case SlashHook.OnEnemyHit: AddTo(enemy, effectNode); break;
                        case SlashHook.OnDestructibleHit: AddTo(destructible, effectNode); break;
                        case SlashHook.OnSolidHit: AddTo(solid, effectNode); break;
                        case SlashHook.OnSlashEnd: AddTo(end, effectNode); break;
                    }
                }

                var resolvedAction = LoadoutResolver.ResolveAction(node.action, baseLoadout.Weapon.unitScale, baseLoadout.Accessories);
                var lo = baseLoadout.CloneWithChains(bullet, enemy, destructible, solid, end);

                foreach (SkillGraphNode trigger in graph.TriggersOf(node.guid))
                    result.Add(new CompiledGraphAction { Trigger = trigger, Action = resolvedAction, Loadout = lo });
            }
            return result;
        }

        private static void Carry<T>(ModuleChain<T> from, ModuleChain<T> to) where T : SlashModule
        {
            to.Replacers.AddRange(from.Replacers);
            to.Addons.AddRange(from.Addons);
        }

        private static void AddTo<T>(ModuleChain<T> chain, SkillGraphNode effectNode) where T : SlashModule
        {
            if (!(effectNode.module is T typed)) return; // 类型不匹配：静默跳过
            var target = effectNode.role == ModuleRole.Replacer ? chain.Replacers : chain.Addons;
            target.Add(typed);
        }

        /// <summary>
        /// 触发选择（释放瞬间调用）。优先级：层数门（取满足的最大层门）&gt; 蓄力完成 &gt; 轻击。
        /// right=true 时只在 Right* 触发器中选择。无匹配返回 null。
        /// </summary>
        public static CompiledGraphAction SelectTriggerAction(
            IReadOnlyList<CompiledGraphAction> actions, float progress, int layers, bool right)
        {
            CompiledGraphAction best = null;
            int bestPrio = -1, bestGate = int.MinValue;
            foreach (CompiledGraphAction a in actions)
            {
                if (a.Trigger == null || IsRight(a.Trigger.triggerType) != right) continue;
                int prio; bool match;
                int gate = 0;
                switch (a.Trigger.triggerType)
                {
                    case SkillTriggerType.LeftLayerGate:
                        match = layers >= a.Trigger.layerGate; prio = 3; gate = a.Trigger.layerGate;
                        break;
                    case SkillTriggerType.LeftChargeFull:
                    case SkillTriggerType.RightChargeFull:
                        match = progress >= 1f; prio = 2;
                        break;
                    case SkillTriggerType.LeftTap:
                    case SkillTriggerType.RightTap:
                        match = progress < a.Trigger.tapThreshold; prio = 1;
                        break;
                    default:
                        continue; // Tick/OnDamaged 非斩击触发
                }
                if (!match) continue;
                if (prio > bestPrio || (prio == 3 && gate > bestGate))
                {
                    best = a; bestPrio = prio; bestGate = gate;
                }
            }
            return best;
        }

        /// <summary>兜底：该侧第一个轻击触发（无精确匹配时使用）。</summary>
        public static CompiledGraphAction FallbackAction(IReadOnlyList<CompiledGraphAction> actions, bool right)
        {
            foreach (CompiledGraphAction a in actions)
            {
                if (a.Trigger == null || IsRight(a.Trigger.triggerType) != right) continue;
                if (a.Trigger.triggerType == SkillTriggerType.LeftTap
                    || a.Trigger.triggerType == SkillTriggerType.RightTap) return a;
            }
            return actions.Count > 0 ? actions[0] : null;
        }

        /// <summary>蓄力中效果收集（LeftChargeTick 触发节点携带的 StatModifier 集）。</summary>
        public static List<StatModifier> CollectChargeTickMods(SkillGraph graph)
        {
            var list = new List<StatModifier>();
            if (graph == null) return list;
            foreach (SkillGraphNode n in graph.nodes)
                if (n.type == SkillNodeType.Trigger && n.triggerType == SkillTriggerType.LeftChargeTick)
                    list.AddRange(n.statMods);
            return list;
        }

        /// <summary>该触发器是否属于右键侧。</summary>
        public static bool IsRight(SkillTriggerType t) =>
            t == SkillTriggerType.RightTap || t == SkillTriggerType.RightChargeFull;
    }
}
