using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;

namespace Sword.Editor
{
    /// <summary>仅供 Edit Mode：验证事件分发契约与临时效果所有权，不依赖 NUnit 包。</summary>
    public static class CoreLifecycleSelfTest
    {
        private readonly struct Probe { }

        [MenuItem("Tools/SWORD/Core 生命周期自检（静态）")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请退出 Play Mode 后运行 Core 生命周期自检。");
            TestEventBus();
            TestChargeEffectOwnership();
            Debug.Log("[SWORD Core 自检] 事件契约与蓄力效果所有权断言通过。");
        }

        public static void RunBatch() => Run();

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[SWORD Core 自检] " + message);
        }

        private static void TestEventBus()
        {
            int calls = 0;
            Action<Probe> second = _ => calls++;
            Action<Probe> first = _ => EventBus.Unsubscribe(second);
            try
            {
                EventBus.Subscribe(first);
                EventBus.Subscribe(second);
                EventBus.Publish(new Probe());
                Check(calls == 1, "发布期间退订不应改变本次委托快照。");
                EventBus.Publish(new Probe());
                Check(calls == 1, "下次发布应采用退订后的委托。");
                EventBus.Unsubscribe(first);
                EventBus.Subscribe(second);
                EventBus.Subscribe(second);
                EventBus.Publish(new Probe());
                Check(calls == 3, "应保留重复订阅逐次调用的兼容行为。");
                EventBus.Unsubscribe(second);
                EventBus.Publish(new Probe());
                Check(calls == 4, "一次退订只移除一个重复委托。");
            }
            finally
            {
                EventBus.Unsubscribe(first);
                EventBus.Unsubscribe(second);
                EventBus.Unsubscribe(second);
            }
        }

        private static void TestChargeEffectOwnership()
        {
            var go = new GameObject("CoreLifecycleSelfTest");
            go.SetActive(false); // 不运行玩家 Awake/Update，不要求场景时钟、相机或输入。
            var weapon = ScriptableObject.CreateInstance<WeaponConfig>();
            var graph = ScriptableObject.CreateInstance<SkillGraph>();
            try
            {
                var loadout = go.AddComponent<PlayerLoadout>();
                var player = go.AddComponent<PlayerController>();
                weapon.graph = graph;
                graph.nodes.Add(new SkillGraphNode
                {
                    type = SkillNodeType.Trigger,
                    triggerType = SkillTriggerType.LeftChargeTick,
                    statMods = new List<StatModifier>
                    {
                        new StatModifier { key = StatKey.SlashDamage, value = 2f },
                    },
                });
                loadout.SetWeapon(weapon);
                SetField(player, "loadout", loadout);
                Invoke(player, "BeginCharge", 0);
                Check(Mathf.Approximately(loadout.Current.Left.Damage, 3f), "蓄力效果应压入。");
                loadout.PushTempMods(new[]
                {
                    new StatModifier { key = StatKey.SlashDamage, value = 5f },
                }, 3f);
                Check(Mathf.Approximately(loadout.Current.Left.Damage, 8f), "受击效果应后续叠加。");

                weapon.graph = null; // 模拟蓄力中从图模式切出；不能依赖释放时的 GraphMode。
                Invoke(player, "OnDisable");
                Check(Mathf.Approximately(loadout.Current.Left.Damage, 6f), "禁用仅清理蓄力组，受击组必须保留。");
                Check(player.ChargeProgress == 0f, "禁用应清除蓄力进度。");
                Invoke(player, "OnDisable");
                Check(Mathf.Approximately(loadout.Current.Left.Damage, 6f), "重复清理应幂等。");
                loadout.PopTempMods();
                Check(Mathf.Approximately(loadout.Current.Left.Damage, 1f), "旧 Pop 接口仍保持 LIFO 语义。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(graph);
                UnityEngine.Object.DestroyImmediate(weapon);
            }
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(target, value);
        }

        private static void Invoke(object target, string name, params object[] args)
        {
            target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(target, args);
        }
    }
}
