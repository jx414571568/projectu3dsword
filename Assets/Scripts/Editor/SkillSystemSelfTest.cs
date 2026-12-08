using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Sword.Core.Combat;
using Sword.Core.Replay;
using Sword.Core.Skills;
using Sword.Core.Skills.Modules;

namespace Sword.Editor
{
    /// <summary>
    /// 技能系统静态自检（不进 Play，纯逻辑断言）：
    /// ① 反弹入射角数学 ② 配装合并算法（Override/Add/Multiply 顺序与 Action 键）
    /// ③ 无配置兜底（代码默认武器=灰盒手感） ④ 模块链构建与类型过滤
    /// ⑤ 回放剪辑规则（Slashing 原速 / Idle 跳剪）
    /// 运行期行为（顿帧手感/dash 表现/回放重放）请用 Demo_Level01 手动验收。
    /// </summary>
    public static class SkillSystemSelfTest
    {
        private static int pass, fail;

        [MenuItem("Tools/SWORD/技能系统自检（静态）")]
        public static void Run()
        {
            pass = fail = 0;

            TestBounceMath();
            TestResolverStats();
            TestFallback();
            TestModuleChains();
            TestReplayRates();

            Debug.Log(fail == 0
                ? $"[SWORD 自检] 全部通过 ✓  {pass} 项断言 OK"
                : $"[SWORD 自检] 失败 ✗  pass={pass} fail={fail}——看上方红字定位");
        }

        /// <summary>批处理入口：返回是否全部通过（tuanjie run --execute-method 用）。</summary>
        public static bool RunBatch()
        {
            Run();
            return fail == 0;
        }

        private static void Check(bool ok, string what)
        {
            if (ok) { pass++; return; }
            fail++;
            Debug.LogError($"[SWORD 自检] ✗ {what}");
        }

        // ---- ① 反弹数学 ----

        private static void TestBounceMath()
        {
            // 正撞墙（入射角 0°）→ 反弹，出射=镜面反射
            SurfaceResponse r0 = BounceRule.Resolve(new Vector3(1, 0, 0), new Vector3(-1, 0, 0), 45f, out Vector3 d0);
            Check(r0 == SurfaceResponse.Bounce && d0 == new Vector3(-1, 0, 0), "正撞墙应反弹且出射=(-1,0,0)");

            // 30° 擦碰（<45° 阈值）→ 反弹
            Vector3 n30 = new Vector3(-Mathf.Cos(30f * Mathf.Deg2Rad), 0f, -Mathf.Sin(30f * Mathf.Deg2Rad));
            SurfaceResponse r30 = BounceRule.Resolve(new Vector3(1, 0, 0), n30, 45f, out Vector3 d30);
            Check(r30 == SurfaceResponse.Bounce, "30° 入射应反弹");
            Check((d30 - new Vector3(-0.5f, 0f, -0.8660254f)).magnitude < 0.001f, "30° 反射向量应为 (-0.5,0,-0.866)");

            // 60°（阈值~90°）→ 流斩
            Vector3 n60 = new Vector3(-0.5f, 0f, -0.8660254f);
            SurfaceResponse r60 = BounceRule.Resolve(new Vector3(1, 0, 0), n60, 45f, out _);
            Check(r60 == SurfaceResponse.FlowSlide, "60° 入射应流斩");

            // 90° 平行面 → 流斩（贴面滑行）
            SurfaceResponse r90 = BounceRule.Resolve(new Vector3(1, 0, 0), new Vector3(0, 0, -1), 45f, out _);
            Check(r90 == SurfaceResponse.FlowSlide, "90° 入射应流斩");

            // 阈值可调（饰品把 45° 改成 30°）：45° 入射在 30° 阈值下不再反弹
            Vector3 n45 = new Vector3(-0.7071068f, 0f, -0.7071068f);
            SurfaceResponse r45b = BounceRule.Resolve(new Vector3(1, 0, 0), n45, 30f, out _);
            Check(r45b == SurfaceResponse.FlowSlide, "阈值=30° 时 45° 入射应流斩（反弹规则参数化生效）");
        }

        // ---- ② 配装合并 ----

        private static void TestResolverStats()
        {
            WeaponConfig w = ScriptableObject.CreateInstance<WeaponConfig>();
            w.leftAction.damage = 1f;
            w.leftAction.maxDistance = 800f;
            w.maxLayers = 2;

            AccessoryConfig a1 = ScriptableObject.CreateInstance<AccessoryConfig>();
            a1.statMods.Add(new StatModifier { key = StatKey.MaxDistance, op = StatOp.Multiply, value = 1.25f });
            a1.statMods.Add(new StatModifier { key = StatKey.SlashDamage, op = StatOp.Add, value = 0.5f });

            AccessoryConfig a2 = ScriptableObject.CreateInstance<AccessoryConfig>();
            a2.statMods.Add(new StatModifier { key = StatKey.MaxDistance, op = StatOp.Add, value = 100f });
            a2.statMods.Add(new StatModifier { key = StatKey.MaxLayers, op = StatOp.Override, value = 5f });

            var list = new List<AccessoryConfig> { a1, a2 };
            ResolvedLoadout l = LoadoutResolver.Resolve(w, list);

            Check(Mathf.Approximately(l.Get(StatKey.MaxDistance), 1100f), "MaxDistance 800×1.25+100=1100（装备顺序结算）");
            Check(Mathf.Approximately(l.Left.Damage, 1.5f) && Mathf.Approximately(l.Right.Damage, 1.5f),
                "SlashDamage +0.5 应同改左右底子");
            Check(l.GetInt(StatKey.MaxLayers) == 5, "MaxLayers Override=5 应覆盖武器基础 2");

            // 覆盖后再叠加（顺序语义）：第三个饰品再 +1 层
            AccessoryConfig a3 = ScriptableObject.CreateInstance<AccessoryConfig>();
            a3.statMods.Add(new StatModifier { key = StatKey.MaxLayers, op = StatOp.Add, value = 1f });
            l = LoadoutResolver.Resolve(w, new List<AccessoryConfig> { a1, a2, a3 });
            Check(l.GetInt(StatKey.MaxLayers) == 6, "Override 后再 Add 应得 6（饰品顺序语义）");

            Object.DestroyImmediate(w);
            Object.DestroyImmediate(a1);
            Object.DestroyImmediate(a2);
            Object.DestroyImmediate(a3);
        }

        // ---- ③ 无配置兜底 ----

        private static void TestFallback()
        {
            ResolvedLoadout l = LoadoutResolver.Resolve(null, null, null);
            Check(l.IsFallback, "无武器应标记 IsFallback（代码默认武器兜底）");
            Check(l.Left.IsUsable && !l.Right.IsUsable, "兜底应有左键底子、右键 None");
            Check(l.GetInt(StatKey.MaxLayers) == 2 && Mathf.Approximately(l.Get(StatKey.LayerRegenInterval), 0.5f),
                "兜底层数=2、回层间隔=0.5s（M1 灰盒基准）");
            Check(Mathf.Approximately(l.Get(StatKey.BounceAngle), 45f) && Mathf.Approximately(l.Get(StatKey.BounceFactor), 0.8f),
                "兜底反弹规则=45°×0.8（GDD 定稿）");
            Check(l.BulletHit.Count == 0, "兜底模块链全空=全默认保底行为");
        }

        // ---- ④ 模块链构建与类型过滤 ----

        private static void TestModuleChains()
        {
            RingSlashModule ring = ScriptableObject.CreateInstance<RingSlashModule>();
            BounceOnBulletShatterModule bounce = ScriptableObject.CreateInstance<BounceOnBulletShatterModule>();

            WeaponConfig w = ScriptableObject.CreateInstance<WeaponConfig>();
            AccessoryConfig acc = ScriptableObject.CreateInstance<AccessoryConfig>();
            acc.modules.Add(new ModuleBinding { hook = SlashHook.OnSlashEnd, role = ModuleRole.Addon, module = ring });
            acc.modules.Add(new ModuleBinding { hook = SlashHook.OnBulletHit, role = ModuleRole.Replacer, module = bounce });
            acc.modules.Add(new ModuleBinding { hook = SlashHook.OnEnemyHit, role = ModuleRole.Addon, module = ring }); // 类型不匹配

            ResolvedLoadout l = LoadoutResolver.Resolve(w, new List<AccessoryConfig> { acc });
            Check(l.SlashEnd.Addons.Count == 1 && l.SlashEnd.Addons[0] == ring, "OnSlashEnd Addon 应挂上 RingSlash");
            Check(l.BulletHit.Replacers.Count == 1 && l.BulletHit.HasReplacer, "OnBulletHit Replacer 应替换默认斩碎穿透");
            Check(l.EnemyHit.Count == 0, "OnEnemyHit 挂 SlashEndModule 类型不匹配应被静默过滤");

            Object.DestroyImmediate(ring);
            Object.DestroyImmediate(bounce);
            Object.DestroyImmediate(w);
            Object.DestroyImmediate(acc);
        }

        // ---- ⑤ 回放剪辑规则 ----

        private static void TestReplayRates()
        {
            ReplayData data = new ReplayData();
            // 0-1s 静止 | 1-2s 移动 | 2-3s 蓄力 | 3-5s 斩击推进 | 5-6s 静止
            int[] codes = { 0, 1, 2, 4, 0 };
            float[] times = { 0f, 1f, 2f, 3f, 5f };
            for (int i = 0; i < codes.Length; i++)
            {
                data.BehaviorTimes.Add(times[i]);
                data.BehaviorCodes.Add(codes[i]);
            }
            data.Duration = 6f;

            ReplayBuilder builder = new ReplayBuilder();
            builder.Build(data);

            // 静止段被跳剪 → 只剩 移动/蓄力/推进 三段
            Check(builder.Segments.Count == 3, $"应有 3 个保留段（静止跳剪），实际 {builder.Segments.Count}");
            if (builder.Segments.Count == 3)
            {
                Check(builder.Segments[0].Rate == 1 && builder.Segments[1].Rate == 10 && builder.Segments[2].Rate == 1,
                    "段速率应为 移动1x/蓄力10x/推进1x");
                Check(Mathf.Approximately(builder.Duration, 1f + 0.1f + 2f),
                    $"回放总长应为 3.1s（1+0.1+2），实际 {builder.Duration:0.###}");
            }
        }
    }
}
