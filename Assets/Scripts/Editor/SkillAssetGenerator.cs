using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;
using Sword.Core.Skills;
using Sword.Core.Skills.Modules;

namespace Sword.Editor
{
    /// <summary>
    /// 技能资产一键生成（幂等：存在即跳过，可反复执行）：
    /// - 目录：Assets/Data/Weapons | Accessories | Skills/Modules
    /// - 武器：DefaultKatana（M1 灰盒手感）、SakuraBlade（樱花刀示例：快突进+樱花粉刀光）
    /// - 饰品：ShatterRebound（砍碎子弹/墙壁也反弹）、DeflectShot（斩碎子弹化为投射物）、
    ///         RingSlashRelic（终点环形斩）、SwiftSigil（数值修改示例：移速/层数）
    /// - 模块：四个示例模块资产
    /// - EditMap 登记「技能与配装」模块
    /// </summary>
    public static class SkillAssetGenerator
    {
        private const string WeaponDir = "Assets/Data/Weapons";
        private const string AccessoryDir = "Assets/Data/Accessories";
        private const string SkillDir = "Assets/Data/Skills";
        private const string ModuleDir = "Assets/Data/Skills/Modules";
        private const string HookRegistryAssetPath = SkillDir + "/SlashHookRegistry.asset";

        [MenuItem("Tools/SWORD/技能资产/生成示例资产（幂等）")]
        public static void GenerateAll()
        {
            EnsureFolders();

            // ---- 槽位注册表资产（稳定 ID / 图端口 / 显示名的集中定义落盘；按 id 幂等去重） ----
            SlashHookTable hookTable = LoadOrCreate<SlashHookTable>(HookRegistryAssetPath);
            if (hookTable.SyncFromRegistry())
            {
                EditorUtility.SetDirty(hookTable);
                AssetDatabase.SaveAssets();
            }

            // ---- 模块资产 ----
            BounceOnBulletShatterModule modBounceBullet = LoadOrCreate<BounceOnBulletShatterModule>(
                $"{ModuleDir}/Mod_BounceOnBulletShatter.asset");
            BounceOnBreakModule modBounceBreak = LoadOrCreate<BounceOnBreakModule>(
                $"{ModuleDir}/Mod_BounceOnBreak.asset");
            DeflectToProjectileModule modDeflect = LoadOrCreate<DeflectToProjectileModule>(
                $"{ModuleDir}/Mod_DeflectToProjectile.asset");
            RingSlashModule modRing = LoadOrCreate<RingSlashModule>(
                $"{ModuleDir}/Mod_RingSlash.asset");
            BulletDeflectModule modBulletDeflect = LoadOrCreate<BulletDeflectModule>(
                $"{ModuleDir}/Mod_BulletDeflect.asset");
            ChainBreakWaveModule modChainBreak = LoadOrCreate<ChainBreakWaveModule>(
                $"{ModuleDir}/Mod_ChainBreakWave.asset");

            // ---- 模块中文名（幂等：空才填，不覆盖用户命名） ----
            FillModuleName(modBounceBullet, "斩碎子弹·反弹", "斩碎子弹后刀线不再穿透，从命中点镜面反弹——连锁斩的引擎。");
            FillModuleName(modBounceBreak, "破墙·反弹", "击破可破坏物的瞬间刀线从破口反弹，未破时走入射角规则。");
            FillModuleName(modDeflect, "斩碎子弹·化樱花弹", "斩碎敌方能量弹的瞬间，弹体化作己方投射物沿刀线飞出。");
            FillModuleName(modRing, "终点环形斩切", "斩击终点额外绽开一圈环形斩切，范围内敌人/可破坏物/子弹全部被斩。");
            FillModuleName(modBulletDeflect, "弹反子弹", "不斩碎：刀面把子弹沿刀线弹回，保持原生子弹效果并归属玩家方，弹回可击杀敌人。");
            FillModuleName(modChainBreak, "连锁破障波", "击破可破坏物后，向周围障碍传播一次连锁粉碎（共享破障预算）。");

            // ---- 武器 ----
            WeaponConfig katana = LoadOrCreate<WeaponConfig>($"{WeaponDir}/DefaultKatana.asset", w =>
            {
                w.displayName = "太刀·试作";
                w.description = "M1 灰盒手感基准：斩切突进 60u/s、45°反弹、斩子弹穿透。所有武器的参数参照系。";
                w.trailColor = new Color(0.45f, 2.2f, 2.6f); // HDR 荧光青
            });
            WeaponConfig sakura = LoadOrCreate<WeaponConfig>($"{WeaponDir}/SakuraBlade.asset", w =>
            {
                w.displayName = "樱花刀·SAKURA";
                w.description = "轻快型太刀：伤害略低、斩切突进更快、蓄力更短。武器初始能力：斩碎敌方能量弹的瞬间化作樱花弹沿刀线飞出。";
                w.trailColor = new Color(2.6f, 0.55f, 1.6f); // HDR 樱花粉
                w.trailWidth = 0.4f;                           // 刀光/斩击总宽（核芯 45% + 外晕）；刀痕最宽同步
                w.trailLifetime = 0.34f;
                w.leftAction.damage = 0.8f;
                w.leftAction.minDistance = 400f;
                w.leftAction.maxDistance = 700f;
                w.leftAction.chargeFullTime = 0.12f;
                w.dashSpeed = 90f;
                w.slashFlowRate = 0.08f;
                w.hitStopOnHit = 0.04f;
                w.hitStopOnKill = 0.10f;
                w.hitStopOnBreak = 0.08f;
            });
            // 武器专属初始能力（幂等补齐：已存在但缺绑定时补上——LoadOrCreate 只在新建时跑 init）
            if (!sakura.modules.Any(b => b != null && b.module == modDeflect))
            {
                sakura.modules.Add(new ModuleBinding
                {
                    hook = SlashHook.OnBulletHit,
                    hookId = SlashHookRegistry.IdOf(SlashHook.OnBulletHit),
                    role = ModuleRole.Addon,
                    module = modDeflect,
                });
                EditorUtility.SetDirty(sakura);
            }

            // ---- 技能图（行为起点→斩击→效果；幂等：已有图不覆盖用户蓝图） ----
            EnsureGraph(katana, BuildKatanaGraph());
            EnsureGraph(sakura, BuildSakuraGraph(modDeflect));

            // ---- 饰品 ----
            AccessoryConfig rebound = LoadOrCreate<AccessoryConfig>($"{AccessoryDir}/ShatterRebound.asset", a =>
            {
                a.displayName = "碎裂回响";
                a.description = "砍碎子弹、击破墙壁的瞬间，刀线不再穿透而是从破口镜面反弹——连锁斩的引擎。";
                a.modules.Add(new ModuleBinding
                {
                    hook = SlashHook.OnBulletHit,
                    hookId = SlashHookRegistry.IdOf(SlashHook.OnBulletHit),
                    role = ModuleRole.Replacer,
                    module = modBounceBullet,
                });
                a.modules.Add(new ModuleBinding
                {
                    hook = SlashHook.OnDestructibleHit,
                    hookId = SlashHookRegistry.IdOf(SlashHook.OnDestructibleHit),
                    role = ModuleRole.Replacer,
                    module = modBounceBreak,
                });
            });

            AccessoryConfig deflect = LoadOrCreate<AccessoryConfig>($"{AccessoryDir}/DeflectShot.asset", a =>
            {
                a.displayName = "偏转星弹";
                a.description = "斩碎敌方能量弹的瞬间，弹体化作己方投射物沿刀线方向飞出。";
                a.modules.Add(new ModuleBinding
                {
                    hook = SlashHook.OnBulletHit,
                    hookId = SlashHookRegistry.IdOf(SlashHook.OnBulletHit),
                    role = ModuleRole.Addon,
                    module = modDeflect,
                });
            });

            AccessoryConfig ringRelic = LoadOrCreate<AccessoryConfig>($"{AccessoryDir}/RingSlashRelic.asset", a =>
            {
                a.displayName = "终焉环刃";
                a.description = "每次斩击的终点额外绽开一圈环形斩切（樱花刀配套遗物示例）。";
                a.modules.Add(new ModuleBinding
                {
                    hook = SlashHook.OnSlashEnd,
                    hookId = SlashHookRegistry.IdOf(SlashHook.OnSlashEnd),
                    role = ModuleRole.Addon,
                    module = modRing,
                });
            });

            LoadOrCreate<AccessoryConfig>($"{AccessoryDir}/SwiftSigil.asset", a =>
            {
                a.displayName = "疾风纹章";
                a.description = "数值修改示例：移动速度 ×1.25，斩击层数上限 +1。";
                a.statMods.Add(new StatModifier
                { key = StatKey.MoveSpeed, op = StatOp.Multiply, value = 1.25f });
                a.statMods.Add(new StatModifier
                { key = StatKey.MaxLayers, op = StatOp.Add, value = 1f });
            });

            RegisterEditMap(katana, sakura);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SWORD 技能资产] 示例资产就绪：武器 ×2（{katana.displayName} / {sakura.displayName}）、" +
                      $"饰品 ×4（{rebound.displayName}/偏转星弹/终焉环刃/疾风纹章）、模块 ×4。已登记 EditMap。");
        }

        /// <summary>把 Demo_Level01 的 Player 挂上 PlayerLoadout 并装默认太刀（可反复执行）。</summary>
        [MenuItem("Tools/SWORD/技能资产/装配 Demo_Level01（默认太刀）")]
        public static void WireDemoScene()
        {
            const string scenePath = "Assets/Scenes/Levels/Demo_Level01.unity";
            if (!System.IO.File.Exists(scenePath))
            {
                Debug.LogWarning($"[SWORD 技能资产] 找不到场景 {scenePath}");
                return;
            }
            WeaponConfig weapon = AssetDatabase.LoadAssetAtPath<WeaponConfig>($"{WeaponDir}/DefaultKatana.asset");
            if (weapon == null) { Debug.LogWarning("[SWORD 技能资产] 先执行「生成示例资产」"); return; }

            // 已打开则直接操作，避免重复加载
            UnityEngine.SceneManagement.Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool openedHere = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                openedHere = true;
            }

            PlayerController player = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                player = root.GetComponentInChildren<PlayerController>(true);
                if (player != null) break;
            }
            if (player == null)
            {
                Debug.LogWarning("[SWORD 技能资产] 场景中未找到 PlayerController");
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                return;
            }

            bool dirty = false;
            PlayerLoadout loadout = player.GetComponent<PlayerLoadout>();
            if (loadout == null)
            {
                loadout = Undo.AddComponent<PlayerLoadout>(player.gameObject);
                dirty = true;
            }

            SerializedObject so = new SerializedObject(loadout);
            SerializedProperty prop = so.FindProperty("weapon");
            if (prop != null && prop.objectReferenceValue != weapon)
            {
                prop.objectReferenceValue = weapon;
                so.ApplyModifiedProperties();
                dirty = true;
            }

            if (dirty)
            {
                if (openedHere) EditorSceneManager.SaveScene(scene);
                EditorUtility.SetDirty(loadout);
                Debug.Log("[SWORD 技能资产] Demo_Level01 已装配 PlayerLoadout + DefaultKatana"
                         + (openedHere ? "（场景已保存）" : "（场景已打开，请自行保存）"));
            }
            else Debug.Log("[SWORD 技能资产] Demo_Level01 装配无变化（已就绪）");

            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

        /// <summary>
        /// 批处理验证入口（tuanjie run --execute-method）：生成示例资产 → 静态自检。
        /// 任一环节失败以退出码 1 结束；全过退出码 0。编译错误则本方法根本不会被调用
        /// （batchmode 下脚本编译失败直接退出并写日志）。
        /// </summary>
        /// <summary>编辑器内一键构建入口（SWORD 控制台调用）：资产生成与场景接线——不含自检与退出码。</summary>
        public static void BuildAssets()
        {
            GenerateAll();
            GenerateCatalog();
            WireDemoVfx();
            WireDemoLoadoutUI();
        }

        public static void BatchVerify()
        {
            BuildAssets();
            LevelAssetGenerator.RunAll();      // M4 关卡资产：档案/Level02 场景/接线/EditMap
            CharacterAssetGenerator.RunAll();  // M5 角色资产：示例角色/目录/配装界面角色栏/EditMap
            CampaignAssetGenerator.RunAll();    // 战役阶段1竖通：装备目录/图/场景/接线/EditMap
            if (!SkillSystemSelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 技能静态自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            if (!LevelSystemSelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 关卡静态自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            if (!CharacterSystemSelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 角色静态自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            if (!CampaignMachinerySelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 战役机制自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            if (!StageOneSelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 阶段1自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            if (!FrameworkGuardSelfTest.RunBatch())
            {
                Debug.LogError("[SWORD 批量验证] 架构门禁自检失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            Debug.Log("[SWORD 批量验证] 编译 OK ✓ 资产生成 OK ✓ 场景装配 OK ✓ 技能/关卡/角色/战役/阶段1/架构门禁自检 OK ✓");
            EditorApplication.Exit(0);
        }

        /// <summary>武器缺技能图时生成默认图（已有图不覆盖用户蓝图）。</summary>
        private static void FillModuleName(SlashModule module, string name, string desc)
        {
            if (module == null) return;
            bool changed = false;
            if (string.IsNullOrEmpty(module.displayName)) { module.displayName = name; changed = true; }
            if (string.IsNullOrEmpty(module.description)) { module.description = desc; changed = true; }
            if (changed) EditorUtility.SetDirty(module);
        }

        private static void EnsureGraph(WeaponConfig weapon, SkillGraph graph)
        {
            if (weapon.graph != null || graph == null) return;
            if (!AssetDatabase.IsValidFolder("Assets/Data/SkillGraphs"))
                AssetDatabase.CreateFolder("Assets/Data", "SkillGraphs");
            AssetDatabase.CreateAsset(graph, AssetDatabase.GenerateUniqueAssetPath($"Assets/Data/SkillGraphs/{weapon.name}Graph.asset"));
            weapon.graph = graph;
            EditorUtility.SetDirty(weapon);
        }

        /// <summary>太刀默认图：轻击→基础斩 / 蓄力完成→满蓄斩（legacy 行为 1:1 迁移）。</summary>
        private static SkillGraph BuildKatanaGraph()
        {
            var g = ScriptableObject.CreateInstance<SkillGraph>();
            g.name = "DefaultKatanaGraph";
            var tap = new SkillGraphNode { type = SkillNodeType.Trigger, triggerType = SkillTriggerType.LeftTap, x = 60, y = 140, tapThreshold = 0.25f };
            var full = new SkillGraphNode { type = SkillNodeType.Trigger, triggerType = SkillTriggerType.LeftChargeFull, x = 60, y = 330 };
            var slashA = new SkillGraphNode { type = SkillNodeType.Action, x = 430, y = 120, action = new SlashActionConfig { actionType = SlashActionType.ChargeSlash, damage = 1f, minDistance = 450f, maxDistance = 600f, chargeFullTime = 0.15f, layerCost = 1 } };
            var slashB = new SkillGraphNode { type = SkillNodeType.Action, x = 430, y = 310, action = new SlashActionConfig { actionType = SlashActionType.ChargeSlash, damage = 1f, minDistance = 550f, maxDistance = 800f, chargeFullTime = 0.15f, layerCost = 1 } };
            g.nodes.AddRange(new[] { tap, full, slashA, slashB });
            g.edges.AddRange(new[]
            {
                new SkillGraphEdge { fromGuid = tap.guid, fromPort = "out", toGuid = slashA.guid },
                new SkillGraphEdge { fromGuid = full.guid, fromPort = "out", toGuid = slashB.guid },
            });
            return g;
        }

        /// <summary>樱花刀默认图：轻击/蓄力完成/层数2门三段斩击 + 满蓄斩的 bullet 端口连「化樱花弹」效果。</summary>
        private static SkillGraph BuildSakuraGraph(DeflectToProjectileModule modDeflect)
        {
            var g = ScriptableObject.CreateInstance<SkillGraph>();
            g.name = "SakuraBladeGraph";
            var tap = new SkillGraphNode { type = SkillNodeType.Trigger, triggerType = SkillTriggerType.LeftTap, x = 60, y = 140, tapThreshold = 0.25f };
            var full = new SkillGraphNode { type = SkillNodeType.Trigger, triggerType = SkillTriggerType.LeftChargeFull, x = 60, y = 330 };
            var gate = new SkillGraphNode { type = SkillNodeType.Trigger, triggerType = SkillTriggerType.LeftLayerGate, x = 60, y = 500, layerGate = 2 };
            var slashA = new SkillGraphNode { type = SkillNodeType.Action, x = 430, y = 110, action = new SlashActionConfig { actionType = SlashActionType.ChargeSlash, damage = 0.8f, minDistance = 400f, maxDistance = 550f, chargeFullTime = 0.12f, layerCost = 1 } };
            var slashB = new SkillGraphNode { type = SkillNodeType.Action, x = 430, y = 300, action = new SlashActionConfig { actionType = SlashActionType.ChargeSlash, damage = 0.8f, minDistance = 500f, maxDistance = 700f, chargeFullTime = 0.12f, layerCost = 1 } };
            var slashC = new SkillGraphNode { type = SkillNodeType.Action, x = 430, y = 490, action = new SlashActionConfig { actionType = SlashActionType.ChargeSlash, damage = 1.2f, minDistance = 550f, maxDistance = 800f, chargeFullTime = 0.12f, layerCost = 1 } };
            var effect = new SkillGraphNode { type = SkillNodeType.Effect, x = 800, y = 330, module = modDeflect, role = ModuleRole.Addon };
            g.nodes.AddRange(new[] { tap, full, gate, slashA, slashB, slashC, effect });
            g.edges.AddRange(new[]
            {
                new SkillGraphEdge { fromGuid = tap.guid, fromPort = "out", toGuid = slashA.guid },
                new SkillGraphEdge { fromGuid = full.guid, fromPort = "out", toGuid = slashB.guid },
                new SkillGraphEdge { fromGuid = gate.guid, fromPort = "out", toGuid = slashC.guid },
                new SkillGraphEdge { fromGuid = slashB.guid, fromPort = SlashHookRegistry.PortOf(SlashHook.OnBulletHit), toGuid = effect.guid },
            });
            return g;
        }

        /// <summary>生成/刷新配装目录（扫描 Weapons/Accessories 文件夹；幂等可反复执行）。</summary>
        [MenuItem("Tools/SWORD/技能资产/刷新配装目录 LoadoutCatalog")]
        public static void GenerateCatalog()
        {
            const string path = "Assets/Data/LoadoutCatalog.asset";
            EnsureFolders();
            LoadoutCatalog catalog = AssetDatabase.LoadAssetAtPath<LoadoutCatalog>(path);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<LoadoutCatalog>();
                AssetDatabase.CreateAsset(catalog, path);
            }
            catalog.weapons = FindAll<WeaponConfig>(WeaponDir);
            catalog.accessories = FindAll<AccessoryConfig>(AccessoryDir);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[SWORD 配装目录] {catalog.weapons.Count} 武器 / {catalog.accessories.Count} 饰品 → {path}");
        }

        private static List<T> FindAll<T>(string folder) where T : UnityEngine.Object
        {
            if (!AssetDatabase.IsValidFolder(folder)) return new List<T>();
            return AssetDatabase.FindAssets($"t:{typeof(T).Name}", new[] { folder })
                .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        }

        /// <summary>把 LoadoutScreen（开局配装界面）挂到 Demo_Level01 的 Systems 并接上目录（可反复执行）。</summary>
        [MenuItem("Tools/SWORD/技能资产/装配 Demo_Level01（配装界面）")]
        public static void WireDemoLoadoutUI()
        {
            const string scenePath = "Assets/Scenes/Levels/Demo_Level01.unity";
            if (!System.IO.File.Exists(scenePath))
            {
                Debug.LogWarning($"[SWORD 技能资产] 找不到场景 {scenePath}");
                return;
            }
            LoadoutCatalog catalog = AssetDatabase.LoadAssetAtPath<LoadoutCatalog>("Assets/Data/LoadoutCatalog.asset");
            if (catalog == null)
            {
                GenerateCatalog();
                catalog = AssetDatabase.LoadAssetAtPath<LoadoutCatalog>("Assets/Data/LoadoutCatalog.asset");
            }
            if (catalog == null) { Debug.LogWarning("[SWORD 技能资产] 目录生成失败"); return; }

            UnityEngine.SceneManagement.Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool openedHere = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                openedHere = true;
            }

            GameObject systems = null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == "Systems") { systems = root; break; }
            if (systems == null)
            {
                Debug.LogWarning("[SWORD 技能资产] 场景中未找到 Systems 根对象");
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                return;
            }

            var screen = systems.GetComponent<Sword.UI.LoadoutScreen>();
            bool dirty = false;
            if (screen == null)
            {
                screen = Undo.AddComponent<Sword.UI.LoadoutScreen>(systems);
                dirty = true;
            }
            var so = new SerializedObject(screen);
            var catProp = so.FindProperty("catalog");
            if (catProp != null && catProp.objectReferenceValue != catalog)
            {
                catProp.objectReferenceValue = catalog;
                so.ApplyModifiedProperties();
                dirty = true;
            }

            if (dirty)
            {
                if (openedHere) EditorSceneManager.SaveScene(scene);
                EditorUtility.SetDirty(screen);
                Debug.Log("[SWORD 技能资产] Demo_Level01 已装配 LoadoutScreen + LoadoutCatalog"
                          + (openedHere ? "（场景已保存）" : "（场景已打开，请自行保存）"));
            }
            else Debug.Log("[SWORD 技能资产] LoadoutScreen 装配无变化（已就绪）");
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

        /// <summary>把 GroundScarRenderer（地面刀痕）挂到 Demo_Level01 的 Systems（可反复执行）。</summary>
        [MenuItem("Tools/SWORD/技能资产/装配 Demo_Level01（VFX 地面刀痕）")]
        public static void WireDemoVfx()
        {
            const string scenePath = "Assets/Scenes/Levels/Demo_Level01.unity";
            if (!System.IO.File.Exists(scenePath))
            {
                Debug.LogWarning($"[SWORD 技能资产] 找不到场景 {scenePath}");
                return;
            }

            UnityEngine.SceneManagement.Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool openedHere = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                openedHere = true;
            }

            GameObject systems = null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == "Systems") { systems = root; break; }
            if (systems == null)
            {
                Debug.LogWarning("[SWORD 技能资产] 场景中未找到 Systems 根对象");
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                return;
            }

            if (systems.GetComponent<Sword.Presentation.GroundScarRenderer>() != null)
            {
                Debug.Log("[SWORD 技能资产] GroundScarRenderer 已就绪，无变化");
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                return;
            }

            Undo.AddComponent<Sword.Presentation.GroundScarRenderer>(systems);
            if (openedHere) EditorSceneManager.SaveScene(scene);
            EditorUtility.SetDirty(systems);
            Debug.Log("[SWORD 技能资产] Demo_Level01 Systems 已挂 GroundScarRenderer"
                      + (openedHere ? "（场景已保存）" : "（场景已打开，请自行保存）"));
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }

        // ---- 工具 ----

        private static void EnsureFolders()
        {
            EnsureFolder("Assets/Data", "Weapons");
            EnsureFolder("Assets/Data", "Accessories");
            EnsureFolder("Assets/Data", "Skills");
            EnsureFolder("Assets/Data/Skills", "Modules");
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{name}"))
                AssetDatabase.CreateFolder(parent, name);
        }

        private static T LoadOrCreate<T>(string path, System.Action<T> init = null) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;

            asset = ScriptableObject.CreateInstance<T>();
            init?.Invoke(asset);
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        /// <summary>EditMap 登记「技能与配装」模块（幂等：模块与条目按 title 合并，已存在则跳过）。</summary>
        private static void RegisterEditMap(WeaponConfig katana, WeaponConfig sakura)
        {
            EditMapCatalog catalog = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (catalog == null)
            {
                Debug.LogWarning("[SWORD 技能资产] EditMapCatalog.asset 不存在，跳过登记");
                return;
            }

            EditMapModule module = null;
            for (int i = 0; i < catalog.modules.Count; i++)
                if (catalog.modules[i].moduleName == "技能与配装") { module = catalog.modules[i]; break; }
            if (module == null)
            {
                module = new EditMapModule
                {
                    moduleName = "技能与配装",
                    color = new Color(0.85f, 0.5f, 1f, 1f),
                    entries = new List<EditMapEntry>(),
                };
                catalog.modules.Add(module);
            }

            MonoScript EditorScript(string path) => AssetDatabase.LoadAssetAtPath<MonoScript>(path);

            var newEntries = new List<EditMapEntry>
            {
                new EditMapEntry
                {
                    title = "技能编辑器 · SkillEditorWindow",
                    description = "武器/饰品/斩切模块的可视化编辑与配装预览：新建资产、绑定模块槽、查看合并后的最终数值与模块链。",
                    editHint = "菜单 Tools → SWORD → 技能编辑器；三个页签（武器/饰品/配装预览）。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Editor/SkillEditorWindow.cs"),
                },
                new EditMapEntry
                {
                    title = "武器蓝图编辑器 · SkillBlueprintWindow",
                    description = "节点画布式可视化编辑：拖动模块节点到槽位绑定/换槽、纵向排序=链序、Replacer/Addon 连线、右侧参数 Inspector、新建模块、配装应用（含持久化）。",
                    editHint = "菜单 Tools → SWORD → 武器蓝图编辑器；滚轮缩放、右键/Ctrl+左键平移、双击节点 ping 资产。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Editor/SkillBlueprintWindow.cs"),
                },
                new EditMapEntry
                {
                    title = "开局配装界面 · LoadoutScreen（场景）",
                    description = "游戏开始时选择武器与饰品（世界冻结）；出击后应用配装并持久化（PlayerPrefs：SWORD.Loadout.Weapon/Accessories）——R 重载关卡自动预选上次配装。",
                    editHint = "Demo_Level01 → Systems → LoadoutScreen 组件（catalog 引用 LoadoutCatalog.asset）；选中武器/勾选饰品在 OnGUI 界面操作。",
                    kind = EditMapEntryKind.SceneObject,
                    assetRef = null,
                    scenePath = "Assets/Scenes/Levels/Demo_Level01.unity",
                    objectPath = "Systems",
                    documentPath = "",
                },
                new EditMapEntry
                {
                    title = "配装目录 · LoadoutCatalog.asset",
                    description = "开局可选内容索引：全部武器+饰品（生成器扫描 Assets/Data/Weapons、Accessories 自动填充）。",
                    editHint = "菜单 Tools → SWORD → 技能资产 → 刷新配装目录；新增武器/饰品后重跑一次即进选择界面。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = AssetDatabase.LoadAssetAtPath<LoadoutCatalog>("Assets/Data/LoadoutCatalog.asset"),
                },
                new EditMapEntry
                {
                    title = "武器数据资产目录（Assets/Data/Weapons）",
                    description = "武器=左右键底子+斩切手感（突进速度/顿帧三档/反弹规则/刀光颜色）+自带模块槽。新建武器：Project 右键 → Create → SWORD → 武器。",
                    editHint = "选中 .asset 在 Inspector 直接调参；或用技能编辑器。参数含义见 WeaponConfig 字段 Tooltip。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = AssetDatabase.LoadAssetAtPath<DefaultAsset>(WeaponDir),
                },
                new EditMapEntry
                {
                    title = "默认太刀 · DefaultKatana（参数参照系）",
                    description = "M1 灰盒手感基准武器：dashSpeed=60（斩切突进）、顿帧 0.05/0.12/0.10、45°反弹×0.8、斩子弹穿透。",
                    editHint = "Inspector 直接调参；改动立即影响所有引用它的场景（运行时读资产）。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = katana,
                },
                new EditMapEntry
                {
                    title = "樱花刀 · SakuraBlade（快刀示例）",
                    description = "轻快型武器示例：伤害 0.8、蓄力 0.12s、突进 90u/s、樱花粉 HDR 刀光。",
                    editHint = "Inspector 直接调参。用于对比不同武器的斩切速度与顿帧手感。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = sakura,
                },
                new EditMapEntry
                {
                    title = "饰品数据资产目录（Assets/Data/Accessories）",
                    description = "饰品=数值修改器(statMods)+斩切模块绑定(modules)。示例：碎裂回响/偏转星弹/终焉环刃/疾风纹章。",
                    editHint = "新建饰品：Project 右键 → Create → SWORD → 饰品；数值修改用 statMods 列表（Override/Add/Multiply）。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = AssetDatabase.LoadAssetAtPath<DefaultAsset>(AccessoryDir),
                },
                new EditMapEntry
                {
                    title = "斩切模块源码与槽位契约（SlashModule.cs）",
                    description = "模块化核心：5 个槽位（命中子弹/敌人/可破坏物/墙体/终点）×Replacer/Addon 两种语义；槽空=内置默认保底。",
                    editHint = "新模块=继承对应槽位抽象类（如 SlashEndModule）+ CreateAssetMenu；模块资产放 Assets/Data/Skills/Modules。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Core/Skills/SlashModule.cs"),
                },
                new EditMapEntry
                {
                    title = "斩切槽位注册表 · SlashHookRegistry.asset",
                    description = "5 个槽位的稳定 hookId / 图端口 / 显示名集中定义（旧资产空 hookId 回落枚举，稳定 ID 优先）。",
                    editHint = "不改资产手填：运行「生成示例资产（幂等）」会按 SlashHookRegistry 代码同步；改 ID 需同时改代码端口表。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = AssetDatabase.LoadAssetAtPath<SlashHookTable>(HookRegistryAssetPath),
                },
                new EditMapEntry
                {
                    title = "示例模块资产（Assets/Data/Skills/Modules）",
                    description = "四个可参考的模块资产：斩碎子弹反弹 / 击破反弹 / 斩碎子弹化投射物 / 终点环形斩。",
                    editHint = "模块参数（投射物速度/环半径/伤害倍率）在模块资产 Inspector 调。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = AssetDatabase.LoadAssetAtPath<DefaultAsset>(ModuleDir),
                },
                new EditMapEntry
                {
                    title = "配装合并器 · LoadoutResolver（数值真值）",
                    description = "武器基础值+饰品按序叠加（Override/Add/Multiply）→ ResolvedLoadout；左右键底子同键同改；类型不匹配的模块绑定静默过滤。",
                    editHint = "配装预览页签复用此逻辑：编辑器里看到的数值=运行时真值。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Core/Skills/LoadoutResolver.cs"),
                },
                new EditMapEntry
                {
                    title = "顿帧系统 · TimeSystem.RequestHitStop",
                    description = "命中打击感：真实时间冻结（三档优先级 Hit/Kill/Break）；回放仅重放 Kill/Break 级；顿帧期间玩家推进/流斩/运镜全定格。",
                    editHint = "时长在武器资产（hitStopOnHit/Kill/Break）；仲裁逻辑在 TimeSystem（代码级）。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Core/TimeSystem.cs"),
                },
                new EditMapEntry
                {
                    title = "示例资产生成器/静态自检（SkillAssetGenerator）",
                    description = "一键生成全部示例资产（幂等）+ 装配 Demo 场景 + 技能系统静态自检（反弹数学/合并算法/保底逻辑断言）。",
                    editHint = "菜单 Tools → SWORD → 技能资产 / 技能系统自检。",
                    kind = EditMapEntryKind.Asset,
                    assetRef = EditorScript("Assets/Scripts/Editor/SkillAssetGenerator.cs"),
                },
            };

            // 幂等合并：按 title 去重
            foreach (EditMapEntry e in newEntries)
                if (!module.entries.Any(x => x.title == e.title))
                    module.entries.Add(e);

            EditorUtility.SetDirty(catalog);
        }
    }
}
