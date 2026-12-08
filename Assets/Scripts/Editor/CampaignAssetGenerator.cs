using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;
using Sword.Core.AI;
using Sword.Core.Combat;
using Sword.Core.Skills;
using Sword.Presentation;
using Sword.UI;

namespace Sword.Editor
{
    /// <summary>
    /// 战役第一关生成（L 型竞技场版，2026-11-22 用户重定向：不做新手段，核心体验优先）：
    /// - 单箱庭 arena-l1：L 型双翼房间（西横翼 44×16 + 北竖翼 16×16），三条动线——
    ///   A 西翼长轴主廊（斩击链舞台）、B 北翼可碎隔板推进、C 南缘窄道（斩开封板即捷径）。
    /// - 三波递进（stage 绑定逐波激活）：波1 西翼 5C+2T → 波2 双翼 6C+3T → 波3 角部+北翼 8C+4T，
    ///   全敌 1 HP（一刀死=高速）；无出口——终波清完即战役完成→回放结算。
    /// - 「所有非墙壁皆可斩」：动线 B/C 的隔板封板、A 的柱阵全部 Destructible（克隆母版箱模板，
    ///   M4.5 网格一分为二直接继承）；外圈六面墙为唯一不可斩结构。
    /// - 美术：CyberDigital 程序化 shader（零纹理）：深石墨底 + 世界坐标网格 + 扫描光带 +
    ///   时量化数字闪烁；结构=冰白青灰、可斩=品红脉冲；_Time 走游戏时间——时停时数字世界凝固。
    ///   时停界膜/滤镜/三色战斗特效纪律不动。
    /// - 敌人模板：母版 Chaser_0 / Turret_0 / Crate_Fragile_0 保留为克隆母体（场景内失活挂 Templates）。
    /// 删除 Campaign_L01.unity 后重跑本菜单可从母版确定性重建。
    /// </summary>
    public static partial class CampaignAssetGenerator
    {
        private const string CampaignDir = "Assets/Data/Campaign";
        private const string SceneDir = "Assets/Scenes/Levels";
        private const string MasterScene = SceneDir + "/Demo_Level01.unity";
        public const string CampaignScene = SceneDir + "/Campaign_L01.unity";
        public const string GraphPath = CampaignDir + "/CampaignGraph_V1.asset";
        public const string DirectoryPath = CampaignDir + "/CampaignAssetDirectory.asset";

        public const string CampaignId = "sword-campaign-v1";
        public const string SlotId = "campaign1";
        public const string ArenaLevelId = "level-arena";
        public const string ArenaSandboxId = "arena-l1";
        // 战役关自己的关卡配置资产（2026-11-26 归位：此前图借用 Demo_Level01 的配置，
        // 名字还是「DEMO 01 · 霓虹废墟」、场景路径指向旧 Demo——名/路径与战役关脱节）
        public const string ArenaLevelConfigPath = "Assets/Data/Levels/Level_Arena.asset";
        public const string TestLevelConfigPath = "Assets/Data/Levels/Level_Test.asset";
        // 2026-11-29 标准关定稿：无后刷——整个竞技场是单一遭遇战，全部敌人开局同时激活，
        // 清空全场即战役完成（不再有波次递进 stage）。
        public const string EncounterStageId = "arena-encounter";
        public const string MainMenuScene = SceneDir + "/MainMenu.unity";

        // ---- 测试关卡（快速迭代沙盒：两波各二敌，炮台统一悬浮校准位） ----
        public const string TestScene = SceneDir + "/Campaign_Test.unity";
        public const string TestGraphPath = CampaignDir + "/CampaignGraph_Test.asset";
        public const string TestCampaignId = "sword-campaign-test";
        public const string TestSlotId = "test1";
        public const string TestLevelId = "level-test";
        public const string TestSandboxId = "test-l1";

        // ---- 敌/物模板 = 独立预制体（2026-11-24 架构定稿：模板不进场景文件；
        //      场景内的克隆是预制体实例——改模板改资产即传导，生成管线与母版场景解耦） ----
        public const string PrefabDir = "Assets/Prefabs";
        public const string ChaserPrefabPath = PrefabDir + "/EnemyChaser.prefab";
        public const string TurretPrefabPath = PrefabDir + "/EnemyTurret.prefab";
        public const string PanelPrefabPath = PrefabDir + "/CutPanel.prefab";

        // ---- 关卡内容类型资产（2026-12-01）：怪物 4 型 + 障碍 2 型，全部是基础模板的「类型变体」 ----
        // 变体只覆盖参数/体型；视觉、碰撞盒、碎块材质仍来自基础模板——改模板即全类型同步。
        // 每个类型的唯一编辑位置就是它自己的预制体 Inspector。
        public const string SentryPrefabPath = PrefabDir + "/EnemySentry.prefab";
        public const string BomberPrefabPath = PrefabDir + "/EnemyBomber.prefab";
        public const string HulkPrefabPath = PrefabDir + "/EnemyHulk.prefab";
        public const string SiegeTurretPrefabPath = PrefabDir + "/EnemySiegeTurret.prefab";
        public const string ExplosiveCratePrefabPath = PrefabDir + "/ExplosiveCrate.prefab";
        public const string GratePrefabPath = PrefabDir + "/ShootGrate.prefab";
        /// <summary>遭遇战内容档案：敌人类型/坐标/血量（2026-12-02 阶段2-3 第一步）。</summary>
        public const string EncounterProfilePath = Sword.Core.CampaignEncounterProfile.AssetPath;
        /// <summary>第一关几何/障碍布局 Prefab（2026-12-02 阶段2-3 第二步）：生成器优先实例化它。</summary>
        public const string ArenaLaytoutPrefabPath = "Assets/Prefabs/Levels/Campaign_Arena_Layout.prefab";
        /// <summary>测试关几何布局 Prefab（2026-12-02 阶段2-3 收尾）。</summary>
        public const string TestLaytoutPrefabPath = "Assets/Prefabs/Levels/Campaign_Test_Layout.prefab";
        /// <summary>可穿射障碍层（ProjectSettings/TagManager，层 12）：子弹穿过、其余照常命中。</summary>
        public const string ShootThroughLayerName = ProjectLayers.ShootThrough;

        // ---- 校准出生高度（显式常量，2026-11-25：预制体资产根位置语义不可靠，绝不依赖它） ----
        // 炮台 1.9 = M4.5 落地胶囊（center-0.72/h2.2/r0.55 → 世界 [0.08,2.28]）的校准位，
        // 斩击射线 y=1.5 穿胶囊中部；追击者 1.0 = 母版胶囊站立高度。
        public const float ChaserSpawnY = 1.0f;
        public const float TurretSpawnY = 1.9f;

        // L 型几何基准（世界坐标；西横翼 x∈[-24,20] z∈[-8,8]，北竖翼 x∈[-24,-8] z∈[8,24]）
        private const float WallHeight = 3.4f;
        private const float WallThick = 1.0f;

        public static void RunAll()
        {
            EnsureCyberMaterials();
            EnsureEnemyPrefabs();
            EnsureContentPrefabs();
            EnsureEncounterProfile();
            EnsureMainMenuScene();
            GenerateCampaignAssets();
            BuildCampaignScene();
            WireCampaignScene();
            WireCampaignRules();
            EnsureTestScene();
            PruneBuildSettings();
            RegisterCampaignEditMap();
            RegisterAiEditMap();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>
        /// 只重建第一关的沙盒内容层（Campaign_L01 的 Sandbox_Arena 与其绑定），
        /// Systems / 相机 / 环境装饰 / NavMeshSurface 保持原样——BuildArenaContent 本身是「删旧建新」幂等流程。
        /// 用途：改了怪物/障碍布局又不想从母版重造整关（整关重建会丢掉后续手工调整）。
        /// </summary>
        [MenuItem("Tools/SWORD/关卡/重建第一关内容（Campaign_L01）")]
        public static void RebuildArenaContentMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureCyberMaterials();
            EnsureEnemyPrefabs();
            EnsureContentPrefabs();
            EnsureEncounterProfile();

            Scene scene = EditorSceneManager.GetSceneByPath(CampaignScene);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(CampaignScene, OpenSceneMode.Single);

            Scene prevActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            try
            {
                BuildArenaContent(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[SWORD 战役资产] 第一关内容已重建（26 敌 · 6 型 + 矮掩体/炸药箱/栏栅）→ {CampaignScene}");
            }
            finally
            {
                if (prevActive.IsValid() && prevActive.isLoaded) SceneManager.SetActiveScene(prevActive);
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Build Settings 卫生（2026-11-26）：删掉指向已删除场景文件的失效条目
        ///（Demo_Level02 于 2026-11-21 删除，条目一直残留 → 打包警告）。
        /// </summary>
        private static void PruneBuildSettings()
        {
            var list = EditorBuildSettings.scenes.ToList();
            int removed = list.RemoveAll(s => AssetDatabase.LoadAssetAtPath<SceneAsset>(s.path) == null);
            if (removed <= 0) return;
            EditorBuildSettings.scenes = list.ToArray();
            Debug.Log($"[SWORD 战役资产] Build Settings 清理：移除 {removed} 条指向不存在场景的条目");
        }

        // ================================ 敌/物模板预制体（独立文件） ================================

        /// <summary>
        /// 模板预制体（幂等）：从母版场景一次性提取三类模板为独立 Prefab 资产
        ///（SaveAsPrefabAsset 只读源对象，母版不被修改）。此后场景构建从资产实例化——
        /// 模板编辑=改资产（零场景打开）、克隆保持预制体连接（模板改动实时传导）、
        /// 生成管线与 Demo 母版解耦。
        /// </summary>
        private static void GenerateCampaignAssets()
        {
            EnsureFolder();

            CampaignAssetDirectory directory = LoadOrCreate<CampaignAssetDirectory>(DirectoryPath, null);
            EnsureWeapon(directory, "katana-default", "Assets/Data/Weapons/DefaultKatana.asset");
            EnsureWeapon(directory, "sakura-blade", "Assets/Data/Weapons/SakuraBlade.asset");
            EnsureAccessory(directory, "swift-sigil", "Assets/Data/Accessories/SwiftSigil.asset");
            EnsureAccessory(directory, "shatter-rebound", "Assets/Data/Accessories/ShatterRebound.asset");
            EnsureAccessory(directory, "deflect-shot", "Assets/Data/Accessories/DeflectShot.asset");
            EnsureAccessory(directory, "ring-slash-relic", "Assets/Data/Accessories/RingSlashRelic.asset");
            EnsureCharacter(directory, "rin", "Assets/Data/Characters/Char_RIN.asset");
            EnsureCharacter(directory, "kage", "Assets/Data/Characters/Char_KAGE.asset");

            CampaignGraph graph = LoadOrCreate<CampaignGraph>(GraphPath, BuildArenaGraph);
            if (graph.assets == null) { graph.assets = directory; EditorUtility.SetDirty(graph); }
            // 关卡配置归位（2026-11-26）：已存在的图此前借用 Demo_Level01 配置，迁移到独立资产
            LevelConfig arenaConfig = EnsureArenaLevelConfig();
            CampaignLevel arenaLevel = graph.FindLevel(ArenaLevelId);
            if (arenaLevel != null && arenaLevel.config != arenaConfig)
            { arenaLevel.config = arenaConfig; EditorUtility.SetDirty(graph); }

            var problems = directory.Validate().Concat(graph.Validate()).ToList();
            if (problems.Count > 0)
                Debug.LogWarning("[SWORD 战役资产] 校验问题：\n" + string.Join("\n", problems));
            Debug.Log($"[SWORD 战役资产] 装备目录 + L 型竞技场图就绪 → {CampaignDir}");
        }

        /// <summary>
        /// 战役关独立关卡配置（2026-11-26）：以前图直接借用 Demo_Level01 的配置资产，
        /// 名/路径都指向旧 Demo。现在每关一份自己的配置——名、场景路径、相机/重力档案、出生点归位。
        /// 幂等：存在即不改（用户参数优先）。
        /// </summary>
        private static void BuildCampaignScene()
        {
            if (!System.IO.File.Exists(MasterScene))
            { Debug.LogWarning($"[SWORD 战役资产] 找不到母版场景 {MasterScene}"); return; }
            if (System.IO.File.Exists(CampaignScene))
            { Debug.Log("[SWORD 战役资产] Campaign_L01 已存在——跳过重建（删除该文件后重跑本菜单可从母版重新生成）"); return; }

            System.IO.File.Copy(MasterScene, CampaignScene, overwrite: false);
            AssetDatabase.Refresh();

            Scene scene = EditorSceneManager.OpenScene(CampaignScene, OpenSceneMode.Additive);
            Scene prevActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene); // ⚠ 新对象必须落进副本——构建期间切活动场景，finally 恢复
            try
            {
                BuildArenaContent(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[SWORD 战役资产] Campaign_L01 已从母版生成（L 型竞技场）→ {CampaignScene}");
            }
            finally
            {
                if (prevActive.IsValid() && prevActive.isLoaded) SceneManager.SetActiveScene(prevActive);
                CloseSceneQuietly(scene);
            }
        }

        // ---- L 型竞技场内容 ----

        private static bool SetEnum(SerializedObject so, string prop, int index)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.enumValueIndex == index) return false;
            p.enumValueIndex = index;
            so.ApplyModifiedProperties();
            return true;
        }

        private static bool SetInt(SerializedObject so, string prop, int value)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.intValue == value) return false;
            p.intValue = value;
            so.ApplyModifiedProperties();
            return true;
        }

        private static bool SetBool(SerializedObject so, string prop, bool value)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.boolValue == value) return false;
            p.boolValue = value;
            so.ApplyModifiedProperties();
            return true;
        }

        private static bool SetFloat(SerializedObject so, string prop, float value)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || Mathf.Approximately(p.floatValue, value)) return false;
            p.floatValue = value;
            so.ApplyModifiedProperties();
            return true;
        }

        // ================================ 测试关卡（快速迭代沙盒） ================================

        /// <summary>
        /// 测试关卡（幂等，2026-11-24 用户要求）：两波各二敌的小房间——回放/受击框快速迭代专用。
        /// 2026-11-26 定稿：删除贴地负对照（y=0.55 低于斩击平面 1.20，物理上永不可斩，
        /// 只会误导测试），两波炮台统一放在 y=1.9 校准位（胶囊 [0.08,2.28] 覆盖刀线）。
        /// 独立图资产 + 独立存档槽（test1）——不污染主战役进度。
        /// </summary>
        private static void EnsureTestScene()
        {
            CampaignGraph graph = EnsureTestGraph();

            if (System.IO.File.Exists(TestScene))
            { Debug.Log("[SWORD 战役资产] Campaign_Test 已存在——跳过重建（删文件后重跑可重建）"); }
            else
            {
                if (!System.IO.File.Exists(MasterScene))
                { Debug.LogWarning($"[SWORD 战役资产] 找不到母版场景 {MasterScene}"); return; }
                System.IO.File.Copy(MasterScene, TestScene, overwrite: false);
                AssetDatabase.Refresh();

                Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Additive);
                Scene prevActive = SceneManager.GetActiveScene();
                SceneManager.SetActiveScene(scene);
                try
                {
                    BuildTestContent(scene, graph);
                    EditorSceneManager.SaveScene(scene);
                    Debug.Log($"[SWORD 战役资产] 测试关卡已生成（两波各二 + 悬浮炮台校准位）→ {TestScene}");
                }
                finally
                {
                    if (prevActive.IsValid() && prevActive.isLoaded) SceneManager.SetActiveScene(prevActive);
                    CloseSceneQuietly(scene);
                }
            }

            List<EditorBuildSettingsScene> buildList = EditorBuildSettings.scenes.ToList();
            if (!buildList.Any(s => s.path == TestScene))
            { buildList.Add(new EditorBuildSettingsScene(TestScene, true)); EditorBuildSettings.scenes = buildList.ToArray(); }
        }

        private static T LoadOrCreate<T>(string path, Action<T> init) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset; // 幂等：存在即跳过（用户参数不覆盖）
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            init?.Invoke(asset);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder(CampaignDir))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Data"))
                    AssetDatabase.CreateFolder("Assets", "Data");
                AssetDatabase.CreateFolder("Assets/Data", "Campaign");
            }
        }

        private static T FindInScene<T>(Scene scene) where T : UnityEngine.Object
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        private static void CloseSceneQuietly(Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded)
                EditorSceneManager.CloseScene(scene, true);
        }
    }
}
