using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;
using Sword.Core.Skills;

namespace Sword.Editor
{
    /// <summary>
    /// 阶段 1 结构改造的静态/生命周期自检（2026-12-02）。
    /// 覆盖：敌人存活注册表、NpcAgent 禁用退订、PlayerLoadout.ApplyLoadout、
    /// LevelDirector 对 IsReplay 击杀的忽略。不进入 Play Mode，不重建场景。
    /// </summary>
    public static class StageOneSelfTest
    {
        private static int pass, fail;

        [MenuItem("Tools/SWORD/阶段1自检")]
        public static void RunMenu() => RunBatch();

        public static void RunBatchAndExit() => EditorApplication.Exit(RunBatch() ? 0 : 1);

        public static bool RunBatch()
        {
            pass = 0; fail = 0;
            try
            {
                TestEnemyRegistry();
                TestNpcAgentUnsubscribe();
                TestApplyLoadout();
                TestReplayDeathIgnored();
                TestSlashHookRegistry();
                TestShatterVisualServices();
            }
            catch (Exception e)
            {
                fail++;
                Debug.LogError("[SWORD 阶段1自检] 异常：" + e);
            }
            Debug.Log($"[SWORD 阶段1自检] 通过 {pass} / 失败 {fail}");
            return fail == 0;
        }

        private static void Check(bool ok, string name)
        {
            if (ok) { pass++; return; }
            fail++;
            Debug.LogError("[SWORD 阶段1自检] 失败：" + name);
        }

        private static void TestEnemyRegistry()
        {
            var go = new GameObject("Stage1_Registry_Enemy");
            var agent = go.AddComponent<NpcAgent>();
            // EditMode 不会自动跑 Awake，用 RebuildRegistry 模拟场景加载扫描
            EnemyBase.RebuildRegistry();
            Check(EnemyBase.All.Contains(agent), "活跃敌人进入注册表");

            go.SetActive(false);
            Check(EnemyBase.All.Contains(agent), "失活敌人仍留在注册表（总数口径）");
            EnemyBase.RebuildRegistry();
            Check(EnemyBase.All.Count(e => e == agent) == 1, "重建注册表不重复登记");
            go.SetActive(true);
            Check(EnemyBase.All.Contains(agent), "重新激活后仍在注册表");

            UnityEngine.Object.DestroyImmediate(go);
            EnemyBase.RebuildRegistry();
            Check(!EnemyBase.All.Contains(agent), "销毁后移出注册表");

            var inactive = new GameObject("Stage1_Registry_Inactive");
            inactive.SetActive(false);
            var hidden = inactive.AddComponent<NpcAgent>();
            EnemyBase.RebuildRegistry();
            Check(EnemyBase.All.Contains(hidden), "RebuildRegistry 包含失活敌人");
            UnityEngine.Object.DestroyImmediate(inactive);
            EnemyBase.RebuildRegistry();
            Check(!EnemyBase.All.Contains(hidden), "销毁失活敌人后移出注册表");
        }

        private static void TestNpcAgentUnsubscribe()
        {
            int baseline = HandlerCount<Shattered>();
            var go = new GameObject("Stage1_Unsubscribe_Enemy");
            var agent = go.AddComponent<NpcAgent>();
            // EditMode 不自动触发生命周期，手动调用与运行时同名的回调
            Invoke(agent, "OnEnable");
            Check(HandlerCount<Shattered>() == baseline + 1, "OnEnable 订阅 Shattered");

            Invoke(agent, "OnDisable");
            Check(HandlerCount<Shattered>() == baseline, "OnDisable 退订 Shattered（禁用即停止听声）");

            Invoke(agent, "OnEnable");
            Check(HandlerCount<Shattered>() == baseline + 1, "重新启用只订阅一次");
            Invoke(agent, "OnDestroy"); // EditMode 的 DestroyImmediate 不保证触发 OnDestroy
            UnityEngine.Object.DestroyImmediate(go);
            Check(HandlerCount<Shattered>() == baseline, "销毁后退订干净");
        }

        private static void TestApplyLoadout()
        {
            CharacterConfig character = AssetDatabase.LoadAssetAtPath<CharacterConfig>("Assets/Data/Characters/Char_RIN.asset");
            WeaponConfig weapon = AssetDatabase.LoadAssetAtPath<WeaponConfig>("Assets/Data/Weapons/DefaultKatana.asset");
            AccessoryConfig a1 = AssetDatabase.LoadAssetAtPath<AccessoryConfig>("Assets/Data/Accessories/DeflectShot.asset");
            AccessoryConfig a2 = AssetDatabase.LoadAssetAtPath<AccessoryConfig>("Assets/Data/Accessories/RingSlashRelic.asset");
            Check(character != null && weapon != null && a1 != null && a2 != null, "配装测试资产齐全");
            if (character == null || weapon == null || a1 == null || a2 == null) return;

            var go = new GameObject("Stage1_Loadout");
            var loadout = go.AddComponent<PlayerLoadout>();
            loadout.ApplyLoadout(character, weapon, new[] { a1, a2, a1 });
            Check(loadout.Accessories.Count == 2, "ApplyLoadout 去重并按槽位裁剪");
            Check(loadout.Accessories[0] == a1 && loadout.Accessories[1] == a2, "ApplyLoadout 保持装备顺序");

            loadout.ApplyLoadout(null, null, new[] { a2 });
            Check(loadout.Character == character && loadout.Weapon == weapon, "null 角色/武器表示保持当前值");
            Check(loadout.Accessories.Count == 1 && loadout.Accessories[0] == a2, "再次 ApplyLoadout 整体替换饰品");

            UnityEngine.Object.DestroyImmediate(go);
        }

        private static void TestReplayDeathIgnored()
        {
            var go = new GameObject("Stage1_ReplayFlag_Director");
            var director = go.AddComponent<LevelDirector>();
            SetAutoProperty(director, "State", LevelDirector.LevelState.Playing);
            SetAutoProperty(director, "RemainingEnemies", 2);
            SetAutoProperty(director, "TotalEnemies", 2);

            var handler = typeof(LevelDirector).GetMethod("OnEnemyDied",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (handler == null) { Check(false, "找到 LevelDirector.OnEnemyDied"); UnityEngine.Object.DestroyImmediate(go); return; }

            handler.Invoke(director, new object[] { new EnemyDied(Vector3.zero, isReplay: true) });
            Check(director.Kills == 0 && director.RemainingEnemies == 2, "IsReplay 击杀不改计分/剩余数");

            handler.Invoke(director, new object[] { new EnemyDied(Vector3.zero, isReplay: false) });
            Check(director.Kills == 1 && director.RemainingEnemies == 1, "真实击杀正常计分");

            UnityEngine.Object.DestroyImmediate(go);
        }

        private static void TestSlashHookRegistry()
        {
            Check(SlashHookRegistry.Ports.Length == 5, "注册表提供 5 个图端口");

            var legacy = new ModuleBinding { hook = SlashHook.OnEnemyHit, hookId = "" };
            Check(SlashHookRegistry.ResolveHook(legacy) == SlashHook.OnEnemyHit, "旧资产空 hookId 回落枚举");

            var stable = new ModuleBinding { hook = SlashHook.OnEnemyHit, hookId = "solid-hit" };
            Check(SlashHookRegistry.ResolveHook(stable) == SlashHook.OnSolidHit, "稳定 hookId 优先于枚举");
            Check(SlashHookRegistry.BaseTypeOf(SlashHook.OnEnemyHit) == typeof(EnemyHitModule), "槽位基类映射唯一");

            var table = AssetDatabase.LoadAssetAtPath<SlashHookTable>("Assets/Data/Skills/SlashHookRegistry.asset");
            Check(table != null && table.hooks.Count == 5, "槽位注册表资产存在且 5 条");
        }

        private static void TestShatterVisualServices()
        {
            Sword.Presentation.ShatterVisualFactory.Register();

            Shader shader = Shader.Find("Sprites/Default");
            Check(shader != null, "Sprites/Default shader 可用");
            if (shader == null) return;

            var source = new Material(shader) { name = "Stage1_VisualSource" };
            Material hot = ShatterVisualServices.GetHotDebrisVariant(source);
            Check(hot != null && hot.name.EndsWith("_DebrisHot"), "碎块白热变体走表现层工厂");

            Material unlit = ShatterVisualServices.GetUnlitMaterial(
                "Universal Render Pipeline/Particles/Unlit", "Sprites/Default");
            Check(unlit != null, "无光照材质工厂可用");

            Material cut = ShatterVisualServices.GetCutFaceMaterial(null,
                "Universal Render Pipeline/Unlit", "Sprites/Default");
            Check(cut != null, "切面材质工厂可用");

            UnityEngine.Object.DestroyImmediate(source);
            if (hot != null) UnityEngine.Object.DestroyImmediate(hot);
            if (unlit != null) UnityEngine.Object.DestroyImmediate(unlit);
            if (cut != null) UnityEngine.Object.DestroyImmediate(cut);
        }

        private static int HandlerCount<T>() where T : struct
        {
            FieldInfo field = typeof(EventBus).GetField("Handlers", BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null) return -1;
            var map = field.GetValue(null) as Dictionary<Type, Delegate>;
            if (map == null || !map.TryGetValue(typeof(T), out Delegate d) || d == null) return 0;
            return d.GetInvocationList().Length;
        }

        private static void SetAutoProperty(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField("<" + name + ">k__BackingField",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new Exception("missing backing field: " + name);
            field.SetValue(target, value);
        }

        private static void Invoke(object target, string name)
        {
            MethodInfo method = target.GetType().GetMethod(name,
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (method == null) throw new Exception("missing method: " + name);
            method.Invoke(target, null);
        }
    }
}
