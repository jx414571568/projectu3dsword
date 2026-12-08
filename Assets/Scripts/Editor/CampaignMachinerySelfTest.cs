using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;
using Sword.Core.Combat;
using Sword.Presentation;
using Sword.UI;

namespace Sword.Editor
{
    /// <summary>
    /// 战役自检（L 型竞技场 · 无后刷版，2026-11-29）：
    /// 资产（装备目录/图）校验 + 场景结构（导演接线/单沙盒绑定/单遭遇战 stage 绑定/开局全刷敌阵/
    /// 可斩矩阵/外墙不可斩/赛博材质）断言 + 运行时语义回归（未激活敌懒判活）。
    /// 纯编辑态检查——PlayMode 手感由用户编辑器验收。
    /// </summary>
    public static class CampaignMachinerySelfTest
    {
        public static bool RunBatch()
        {
            int pass = 0, fail = 0;
            void Check(bool ok, string what)
            {
                if (ok) pass++;
                else { fail++; Debug.LogError($"[SWORD 战役自检 ✗] {what}"); }
            }

            // ---- 数据资产 ----
            var directory = AssetDatabase.LoadAssetAtPath<CampaignAssetDirectory>(CampaignAssetGenerator.DirectoryPath);
            var graph = AssetDatabase.LoadAssetAtPath<CampaignGraph>(CampaignAssetGenerator.GraphPath);
            Check(directory != null, "战役装备目录存在");
            Check(directory != null && directory.Validate().Count == 0, "装备目录校验通过（稳定 ID 无重复/缺资产）");
            Check(graph != null && graph.Validate().Count == 0, "战役图校验通过");
            Check(graph != null && graph.campaignId == CampaignAssetGenerator.CampaignId, "campaignId 一致");
            Check(graph != null && graph.assets != null, "图挂装备目录（Bootstrap 必需）");
            Check(graph != null && graph.entryLevelId == CampaignAssetGenerator.ArenaLevelId
                && graph.FindLevel(CampaignAssetGenerator.ArenaLevelId) != null, "入口关 = level-arena");

            var level = graph != null ? graph.FindLevel(CampaignAssetGenerator.ArenaLevelId) : null;
            // 关卡配置归位（2026-11-26）：战役关用自己的 Level_Arena，不再借用 Demo_Level01 配置
            var arenaConfig = AssetDatabase.LoadAssetAtPath<LevelConfig>(CampaignAssetGenerator.ArenaLevelConfigPath);
            Check(arenaConfig != null, "独立关卡配置资产存在（Level_Arena）");
            Check(arenaConfig != null && arenaConfig.scenePath == CampaignAssetGenerator.CampaignScene
                && arenaConfig.sceneName == "Campaign_L01", "Level_Arena 场景路径归位（Campaign_L01）");
            Check(level != null && level.config == arenaConfig, "战役图入口关指向 Level_Arena");
            Check(!EditorBuildSettings.scenes.Any(s => AssetDatabase.LoadAssetAtPath<SceneAsset>(s.path) == null),
                "Build Settings 无失效条目（已删场景残留已清）");
            var arena = level != null ? level.FindSandbox(CampaignAssetGenerator.ArenaSandboxId) : null;
            Check(arena != null, "单箱庭 arena-l1 存在");
            Check(arena != null && arena.exits.Count == 0, "无出口（清空全场 = 战役完成 → 回放）");
            var encounterStage = arena != null ? arena.FindStage(CampaignAssetGenerator.EncounterStageId) : null;
            Check(arena != null && arena.stages.Count == 1, $"标准关 stage 恰好 1（实际 {(arena != null ? arena.stages.Count : -1)}）——无后刷");
            Check(encounterStage != null, "单一遭遇战 stage 存在（arena-encounter）");
            Check(encounterStage != null && encounterStage.objectives.Count == 1
                && encounterStage.objectives[0].kind == CampaignObjectiveKind.ClearEnemies,
                "唯一目标 = ClearEnemies（清空全场）");

            // ---- 场景 ----
            string scenePath = CampaignAssetGenerator.CampaignScene;
            Check(System.IO.File.Exists(scenePath), "战役场景文件存在");
            Check(EditorBuildSettings.scenes.Any(s => s.path == scenePath && s.enabled), "战役场景已入 Build Settings");

            Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            try
            {
                GameObject FindRoot(string name)
                {
                    foreach (var root in scene.GetRootGameObjects())
                        if (root.name == name) return root;
                    return null;
                }

                LevelDirector director = FindInScene<LevelDirector>(scene);
                Check(director != null, "场景含 LevelDirector");
                if (director != null)
                {
                    Check(director.Campaign == graph, "导演接战役图");
                    var so = new SerializedObject(director);
                    var slot = so.FindProperty("saveSlot");
                    Check(slot != null && slot.stringValue == CampaignAssetGenerator.SlotId, "saveSlot = campaign1");
                    // 入口架构定稿（2026-11-22）：续局默认关——每次进 Play 全新一局，测试友好
                    var resume = so.FindProperty("resumeOnLoad");
                    Check(resume != null && !resume.boolValue, "存档续局默认关闭（每次新局）");
                }

                // ---- 掩体障碍（2026-11-26 用户：主关需要放障碍物） ----
                GameObject arenaRootObj = FindRoot("Sandbox_Arena");
                int coverCount = 0, crateCount = 0;
                if (arenaRootObj != null)
                {
                    foreach (Transform t in arenaRootObj.transform)
                    {
                        if (t.name.StartsWith("Cover_")) coverCount++;
                        else if (t.name.StartsWith("Crate_Mid_")) crateCount++;
                    }
                }
                Check(coverCount == 6, $"硬掩体 6 座（实际 {coverCount}）");
                Check(crateCount == 3, $"可斩箱 3 个（实际 {crateCount}）");

                // ---- 主菜单（入口：打开一个场景 → 选单 → 跳转） ----
                Check(System.IO.File.Exists(CampaignAssetGenerator.MainMenuScene), "主菜单场景文件存在");
                var buildArr = EditorBuildSettings.scenes;
                Check(buildArr.Length > 0 && buildArr[0].path == CampaignAssetGenerator.MainMenuScene && buildArr[0].enabled,
                    "主菜单是 Build Settings 首场景（游戏入口）");
                Scene menuScene = EditorSceneManager.GetSceneByPath(CampaignAssetGenerator.MainMenuScene);
                bool menuAlreadyOpen = menuScene.IsValid() && menuScene.isLoaded;
                if (!menuAlreadyOpen) menuScene = EditorSceneManager.OpenScene(CampaignAssetGenerator.MainMenuScene, OpenSceneMode.Additive);
                try
                {
                    MainMenuUI menu = null;
                    foreach (var root in menuScene.GetRootGameObjects())
                    { menu = root.GetComponentInChildren<MainMenuUI>(true); if (menu != null) break; }
                    Check(menu != null, "主菜单组件存在");
                    if (menu != null)
                    {
                        var mso = new SerializedObject(menu);
                        var entriesProp = mso.FindProperty("entries");
                        Check(entriesProp != null && entriesProp.arraySize == 2, "选单条目恰好 2（竞技场 + 测试关；旧 Demo 参照已清）");
                        if (entriesProp != null && entriesProp.arraySize >= 1)
                        {
                            var first = entriesProp.GetArrayElementAtIndex(0).FindPropertyRelative("scenePath");
                            Check(first != null && first.stringValue == CampaignAssetGenerator.CampaignScene,
                                "首条目指向 L 型竞技场");
                        }
                        if (entriesProp != null && entriesProp.arraySize >= 2)
                        {
                            var second = entriesProp.GetArrayElementAtIndex(1).FindPropertyRelative("scenePath");
                            Check(second != null && second.stringValue == CampaignAssetGenerator.TestScene,
                                "第二条目指向测试关卡");
                        }
                    }
                }
                finally
                {
                    if (!menuAlreadyOpen) CloseSceneQuietly(menuScene);
                }

                // ---- 沙盒绑定（单箱庭） ----
                var sandboxBindings = new List<CampaignSandboxBinding>();
                foreach (var root in scene.GetRootGameObjects())
                    sandboxBindings.AddRange(root.GetComponents<CampaignSandboxBinding>());
                Check(sandboxBindings.Count == 1, $"沙盒绑定恰好 1 个（实际 {sandboxBindings.Count}）");
                var arenaBinding = sandboxBindings.FirstOrDefault(b => b.sandboxId == CampaignAssetGenerator.ArenaSandboxId);
                Check(arenaBinding != null && arenaBinding.contentRoot != null && arenaBinding.spawnOverride != null,
                    "竞技场绑定完整（contentRoot+spawnOverride）");
                GameObject arenaRoot = arenaBinding != null ? arenaBinding.contentRoot : null;

                // ---- 单一遭遇战 stage 绑定 + 开局全刷敌阵 ----
                var stageBindings = new List<CampaignStageBinding>();
                foreach (var root in scene.GetRootGameObjects())
                    stageBindings.AddRange(root.GetComponents<CampaignStageBinding>());
                Check(stageBindings.Count == 1, $"stage 绑定恰好 1 个（实际 {stageBindings.Count}）——全刷单遭遇");
                Check(stageBindings.All(b => b.sandboxId == CampaignAssetGenerator.ArenaSandboxId
                        && b.stageId == CampaignAssetGenerator.EncounterStageId),
                    "stage 绑定挂 arena-l1 / arena-encounter");

                int EnemiesUnder(GameObject root)
                {
                    if (root == null) return -1;
                    return root.GetComponentsInChildren<EnemyBase>(true).Length;
                }
                var encounterRoot = stageBindings
                    .FirstOrDefault(b => b.stageId == CampaignAssetGenerator.EncounterStageId)?.contentRoot;
                Check(encounterRoot != null && encounterRoot.activeSelf, "遭遇战内容在场景中处于激活态（初始全刷）");
                Check(EnemiesUnder(encounterRoot) == 26, $"遭遇战敌数 26（实际 {EnemiesUnder(encounterRoot)}）");

                // 敌我都脆 + 运行时语义回归：未激活克隆敌必须按配置判活（防 ClearEnemies 瞬完成）
                var allEncounterEnemies = new List<EnemyBase>();
                foreach (var root in scene.GetRootGameObjects())
                    allEncounterEnemies.AddRange(root.GetComponentsInChildren<EnemyBase>(true));
                allEncounterEnemies = allEncounterEnemies.Where(e => e.gameObject.scene == scene
                    && encounterRoot != null && e.transform.IsChildOf(encounterRoot.transform)).ToList();
                Check(allEncounterEnemies.All(e => e.IsAlive), "全部遭遇战敌按配置判活——懒判活回归");
                Check(allEncounterEnemies.All(e =>
                {
                    var eso = new SerializedObject(e);
                    var hp = eso.FindProperty("maxHp");
                    // 2026-12-01 数值基线：1 刀 = 100 伤害；标准敌 100 HP、精英 200 HP（两刀）
                    return hp != null && (Mathf.Approximately(hp.floatValue, 100f) || Mathf.Approximately(hp.floatValue, 200f));
                }), "遭遇战敌 HP ∈ {100 标准, 200 精英}（1 刀 = 100 基线）");
                int eliteCount = allEncounterEnemies.Count(e =>
                {
                    var eso = new SerializedObject(e);
                    var hp = eso.FindProperty("maxHp");
                    return hp != null && hp.floatValue >= 200f;
                });
                Check(eliteCount == 2, $"精英（200 HP）恰好 2 个（重装 + 重炮；实际 {eliteCount}）");

                // ---- 克隆模板（场景内失活保存） ----
                // ---- 敌/物模板 = 独立预制体资产（2026-11-24 架构定稿：模板不进场景文件） ----
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(CampaignAssetGenerator.ChaserPrefabPath) != null,
                    "追击者模板预制体存在");
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(CampaignAssetGenerator.TurretPrefabPath) != null,
                    "炮台模板预制体存在");
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(CampaignAssetGenerator.PanelPrefabPath) != null,
                    "可斩面板模板预制体存在");
                foreach (string variant in new[]
                {
                    CampaignAssetGenerator.SentryPrefabPath, CampaignAssetGenerator.BomberPrefabPath,
                    CampaignAssetGenerator.HulkPrefabPath, CampaignAssetGenerator.SiegeTurretPrefabPath,
                    CampaignAssetGenerator.ExplosiveCratePrefabPath, CampaignAssetGenerator.GratePrefabPath,
                })
                    Check(AssetDatabase.LoadAssetAtPath<GameObject>(variant) != null,
                        $"类型变体存在：{System.IO.Path.GetFileNameWithoutExtension(variant)}");
                // 2026-12-01 回归：NavMeshAgent 会把炮台根节点吸到导航面（y≈0.08），胶囊沉到地下 → 腰高刀线打不中。
                // 炮台是固定火力点，agent 必须保持停用，位置才留在 y=1.9 校准值。
                foreach (string turretPath in new[]
                {
                    CampaignAssetGenerator.TurretPrefabPath, CampaignAssetGenerator.SiegeTurretPrefabPath,
                })
                {
                    var turret = AssetDatabase.LoadAssetAtPath<GameObject>(turretPath);
                    var turretNav = turret != null ? turret.GetComponent<UnityEngine.AI.NavMeshAgent>() : null;
                    Check(turretNav == null || !turretNav.enabled,
                        $"{System.IO.Path.GetFileNameWithoutExtension(turretPath)} 的 NavMeshAgent 已停用（否则会被吸到地面）");
                }

                // ---- 可斩矩阵（非墙皆可斩） ----
                var destructibles = new List<Destructible>();
                foreach (var root in scene.GetRootGameObjects())
                    destructibles.AddRange(root.GetComponentsInChildren<Destructible>(true));
                // 失活的克隆模板不算场景内容（面板模板在 Templates 根下保存，非沙盒物）
                destructibles = destructibles.Where(d => d.gameObject.scene == scene && d.gameObject.activeSelf).ToList();
                Check(destructibles.Count >= 28, $"可斩物 ≥ 28（C 道 12 拼段 + 北翼 7 拼段 + 柱 6 + 箱 5；实际 {destructibles.Count}）");
                // 2026-11-29 用户红线：不要长条可断障碍——超过 3.4u 的必须拆成多段拼接
                var longCuttables = destructibles.Where(d =>
                {
                    Collider c = d.GetComponent<Collider>();
                    return c != null && Mathf.Max(c.bounds.size.x, c.bounds.size.z) > 3.4f;
                }).ToList();
                Check(longCuttables.Count == 0,
                    $"无可斩长条（水平 ≤3.4u；超限 {longCuttables.Count}：{string.Join("/", longCuttables.Select(d => d.name))}）");
                Check(arenaRoot != null && destructibles.All(d => d.transform.IsChildOf(arenaRoot.transform)),
                    "可斩物全部在竞技场沙盒内");
                var cuttablesUnderEncounter = destructibles
                    .Where(d => encounterRoot != null && d.transform.IsChildOf(encounterRoot.transform)).ToList();
                Check(cuttablesUnderEncounter.Count == 0, "遭遇战根下无可斩物（遭遇战只挂敌人）");

                // ---- 新障碍层（2026-12-01）：矮掩体 / 炸药箱 / 可穿射栏栅 ----
                int lowCovers = 0;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (Transform child in root.transform)
                        if (child.name.StartsWith("LowCover_")) lowCovers++;
                Check(lowCovers == 3, $"矮掩体 3 个（实际 {lowCovers}）");
                var barrels = destructibles.Where(d => d.name.StartsWith("Barrel_")).ToList();
                Check(barrels.Count == 3, $"炸药箱 3 个（实际 {barrels.Count}）");
                Check(barrels.All(b =>
                {
                    var bso = new SerializedObject(b);
                    var explode = bso.FindProperty("explodeOnBreak");
                    return explode != null && explode.boolValue;
                }), "炸药箱全部开启「击破即爆」");
                int shootThroughLayer = LayerMask.NameToLayer(CampaignAssetGenerator.ShootThroughLayerName);
                Check(shootThroughLayer >= 0, $"层 {CampaignAssetGenerator.ShootThroughLayerName} 已定义（TagManager）");
                var grates = destructibles.Where(d => d.name.StartsWith("Grate_")).ToList();
                Check(grates.Count == 2, $"可穿射栏栅 2 个（实际 {grates.Count}）");
                Check(grates.All(g => g.gameObject.layer == shootThroughLayer),
                    "栏栅全部在 ShootThrough 层（弹道穿过、视线与刀线照常命中）");

                // ---- 外墙：唯一不可斩结构 ----
                string[] outerWalls = { "Wall_S", "Wall_E", "Wall_N_WestWing", "Wall_N_NorthWing", "Wall_E_NorthWing", "Wall_W" };
                int wallsFound = 0;
                foreach (string wallName in outerWalls)
                {
                    Transform wallTf = arenaRoot != null ? arenaRoot.transform.Find(wallName) : null;
                    if (wallTf != null)
                    {
                        wallsFound++;
                        Check(wallTf.GetComponent<Destructible>() == null, $"外墙 {wallName} 不可斩（无 Destructible）");
                    }
                }
                Check(wallsFound == 6, $"外圈六面墙齐全（实际 {wallsFound}）");

                // ---- 赛博数字化材质 ----
                Material floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Floor.mat");
                Material cuttableMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Cuttable.mat");
                Check(floorMat != null && floorMat.shader != null && floorMat.shader.name == "Sword/CyberDigital",
                    "Cyber_Floor 走 CyberDigital shader");
                Transform floorTf = arenaRoot != null ? arenaRoot.transform.Find("Arena_Floor_West") : null;
                var floorRend = floorTf != null ? floorTf.GetComponent<Renderer>() : null;
                Check(floorRend != null && floorRend.sharedMaterial != null
                    && (floorRend.sharedMaterial.shader.name == "Sword/CyberDigital"
                        || floorRend.sharedMaterial.shader.name == "Sword/CircuitFloor"),
                    "西翼地面走赛博/电路 shader（母版 CyberDigital / 第一关 CircuitFloor）");
                var sampleCut = destructibles.FirstOrDefault(d => d.name.StartsWith("Cut_"));
                var cutRend = sampleCut != null ? sampleCut.GetComponent<Renderer>() : null;
                Check(cutRend != null && cutRend.sharedMaterial != null
                    && (cutRend.sharedMaterial == cuttableMat || cutRend.sharedMaterial.name == "Cyber_CuttableL01"),
                    "可斩物走品红脉冲材质（母版 Cyber_Cuttable / 第一关 Cyber_CuttableL01）");

                // ---- 天空盒（Sword/CyberSky 渐变暗灰；内置 Gradient 在团结缺失——自写替代） ----
                GameObject camRootObj = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == "Main Camera") { camRootObj = root; break; }
                Camera cam = camRootObj != null ? camRootObj.GetComponent<Camera>() : null;
                Check(cam != null, "主相机存在");
                Check(cam != null && cam.clearFlags == CameraClearFlags.Skybox, "相机走天空盒清理（Cyber_Sky 渐变暗灰）");

                // ---- 玩家战役规则（敌我都脆） ----
                GameObject playerRoot = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == "Player") { playerRoot = root; break; }
                PlayerHealth health = playerRoot != null ? playerRoot.GetComponent<PlayerHealth>() : null;
                Check(health != null, "玩家 PlayerHealth 存在");
                if (health != null)
                {
                    var hso = new SerializedObject(health);
                    var rule = hso.FindProperty("rule");
                    Check(rule != null && rule.enumValueIndex == (int)PlayerHealth.HealthRule.CampaignPips,
                        "玩家规则 = CampaignPips（战役敌我都脆）");
                    var pips = hso.FindProperty("campaignPips");
                    Check(pips != null && pips.intValue >= 1 && pips.intValue <= 3,
                        $"生命格 1~3（实际 {(pips != null ? pips.intValue : 0)}）");
                    var burst = hso.FindProperty("burstRadius");
                    Check(burst != null && burst.floatValue > 0f, "濒死爆发半径已配置");
                }

                // ---- 测试关卡（2026-11-24 快速迭代沙盒：两波各二 + 炮台对照） ----
                Check(System.IO.File.Exists(CampaignAssetGenerator.TestScene), "测试关卡场景存在");
                Check(EditorBuildSettings.scenes.Any(s => s.path == CampaignAssetGenerator.TestScene && s.enabled),
                    "测试关卡已入 Build Settings");
                var testGraph = AssetDatabase.LoadAssetAtPath<CampaignGraph>(CampaignAssetGenerator.TestGraphPath);
                Check(testGraph != null && testGraph.Validate().Count == 0, "测试图校验通过");
                Check(testGraph != null && testGraph.campaignId == CampaignAssetGenerator.TestCampaignId
                    && testGraph.entryLevelId == CampaignAssetGenerator.TestLevelId, "测试图入口/ID 一致");
                var testLevel = testGraph != null ? testGraph.FindLevel(CampaignAssetGenerator.TestLevelId) : null;
                var testBox = testLevel != null ? testLevel.FindSandbox(CampaignAssetGenerator.TestSandboxId) : null;
                var tw1 = testBox != null ? testBox.FindStage("tw1") : null;
                var tw2 = testBox != null ? testBox.FindStage("tw2") : null;
                Check(tw1 != null && tw2 != null, "测试图两波次存在");
                Check(tw2 != null && tw2.prerequisites.Contains("tw1"), "测试波次递进（tw1→tw2）");

                Scene testScene = EditorSceneManager.GetSceneByPath(CampaignAssetGenerator.TestScene);
                bool testAlreadyOpen = testScene.IsValid() && testScene.isLoaded;
                if (!testAlreadyOpen) testScene = EditorSceneManager.OpenScene(CampaignAssetGenerator.TestScene, OpenSceneMode.Additive);
                try
                {
                    LevelDirector testDirector = FindInScene<LevelDirector>(testScene);
                    Check(testDirector != null && testDirector.Campaign == testGraph, "测试导演接测试图");
                    if (testDirector != null)
                    {
                        var tdso = new SerializedObject(testDirector);
                        var tslot = tdso.FindProperty("saveSlot");
                        Check(tslot != null && tslot.stringValue == CampaignAssetGenerator.TestSlotId, "测试 saveSlot 独立（test1）");
                    }

                    var testStageBindings = new List<CampaignStageBinding>();
                    foreach (var root in testScene.GetRootGameObjects())
                        testStageBindings.AddRange(root.GetComponents<CampaignStageBinding>());
                    Check(testStageBindings.Count == 2, $"测试 stage 绑定恰好 2 个（实际 {testStageBindings.Count}）");
                    var tw1Root = testStageBindings.FirstOrDefault(b => b.stageId == "tw1")?.contentRoot;
                    var tw2Root = testStageBindings.FirstOrDefault(b => b.stageId == "tw2")?.contentRoot;
                    Check(tw1Root != null && tw1Root.GetComponentsInChildren<EnemyBase>(true).Length == 2,
                        $"测试波1 敌数 2（实际 {tw1Root?.GetComponentsInChildren<EnemyBase>(true).Length ?? -1}）");
                    Check(tw2Root != null && tw2Root.GetComponentsInChildren<EnemyBase>(true).Length == 2,
                        $"测试波2 敌数 2（实际 {tw2Root?.GetComponentsInChildren<EnemyBase>(true).Length ?? -1}）");

                    // 炮台统一悬浮校准位（2026-11-26 定稿：贴地负对照删除——y=0.55 的胶囊顶 0.93
                    // 低于刀线 1.20，物理上永不可斩，只会把受击框测试带偏）
                    Check(tw1Root == null || tw1Root.transform.Find("T1_Turret_Grounded") == null,
                        "无贴地炮台残留（负对照已删）");
                    Transform hover1 = tw1Root != null ? tw1Root.transform.Find("T1_Turret_Hover") : null;
                    Check(hover1 != null && hover1.GetComponent<NpcAgent>() != null,
                        "波1 悬浮炮台存在且挂 EnemyTurret");
                    if (hover1 != null)
                        Check(Mathf.Abs(hover1.position.y - CampaignAssetGenerator.TurretSpawnY) < 0.01f,
                            $"波1 炮台在斩击平面校准高度（y={hover1.position.y:0.00}，期望 {CampaignAssetGenerator.TurretSpawnY:0.0}）");
                    Transform hover2 = tw2Root != null ? tw2Root.transform.Find("T2_Turret_Hover") : null;
                    Check(hover2 != null, "波2 悬浮炮台存在");
                    if (hover2 != null)
                        Check(Mathf.Abs(hover2.position.y - CampaignAssetGenerator.TurretSpawnY) < 0.01f,
                            $"波2 炮台在斩击平面校准高度（y={hover2.position.y:0.00}，期望 {CampaignAssetGenerator.TurretSpawnY:0.0}）");
                }
                finally
                {
                    if (!testAlreadyOpen) CloseSceneQuietly(testScene);
                }
                Check(FindRoot("Sandbox_Street") == null, "无街头沙盒残留（重定向后应不存在）");
                Check(FindInScene<StreetAmbushIntro>(scene) == null, "无街头演出组件残留（代码保留待将来，场景不应挂）");
            }
            finally
            {
                if (!alreadyOpen) CloseSceneQuietly(scene);
            }

            Debug.Log($"[SWORD 战役自检] 通过 {pass} / 失败 {fail}");
            return fail == 0;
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
