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
    public static partial class CampaignAssetGenerator
    {
        private static void EnsureEnemyPrefabs()
        {
            bool allExist = AssetDatabase.LoadAssetAtPath<GameObject>(ChaserPrefabPath) != null
                && AssetDatabase.LoadAssetAtPath<GameObject>(TurretPrefabPath) != null
                && AssetDatabase.LoadAssetAtPath<GameObject>(PanelPrefabPath) != null;
            if (allExist) { Debug.Log("[SWORD 战役资产] 模板预制体已就绪 → Assets/Prefabs/"); return; }

            if (!AssetDatabase.IsValidFolder(PrefabDir))
            {
                if (!AssetDatabase.IsValidFolder("Assets"))
                    AssetDatabase.CreateFolder("Assets", "Prefabs");
                else AssetDatabase.CreateFolder("Assets", "Prefabs");
            }

            if (!System.IO.File.Exists(MasterScene))
            { Debug.LogWarning($"[SWORD 战役资产] 找不到母版场景 {MasterScene}——无法提取模板"); return; }

            Scene scene = EditorSceneManager.OpenScene(MasterScene, OpenSceneMode.Additive);
            try
            {
                GameObject FindRoot(string name)
                {
                    foreach (var root in scene.GetRootGameObjects())
                        if (root.name == name) return root;
                    return null;
                }

                void Extract(GameObject source, string path, string what)
                {
                    if (source == null) { Debug.LogWarning($"[SWORD 战役资产] 母版缺 {what}——预制体跳过"); return; }
                    if (System.IO.File.Exists(path)) return;
                    PrefabUtility.SaveAsPrefabAsset(source, path);
                    Debug.Log($"[SWORD 战役资产] 模板预制体已提取：{what} → {path}");
                }

                Extract(FindRoot("Enemy_Chaser_0"), ChaserPrefabPath, "Enemy_Chaser_0（追击者）");
                Extract(FindRoot("Enemy_Turret_0"), TurretPrefabPath, "Enemy_Turret_0（炮台）");
                Extract(FindRoot("Crate_Fragile_0"), PanelPrefabPath, "Crate_Fragile_0（可斩面板）");
            }
            finally
            {
                CloseSceneQuietly(scene); // 只读提取：未保存改动随内存副本丢弃——母版保护
            }
        }

        // ======================== 关卡内容类型资产（怪物 4 型 + 障碍 2 型） ========================

        /// <summary>
        /// 内容类型资产（幂等，只补缺失）：怪物与障碍的「类型变体」预制体。
        /// 变体只覆盖参数与体型——视觉/碰撞盒/碎块材质仍来自基础模板，改模板即全类型同步；
        /// 每个类型的唯一编辑位置就是它自己的预制体 Inspector（项目宪法第 6 条）。
        /// 在预览场景里生成并保存：不污染用户当前打开的场景，也不留下未保存改动。
        /// </summary>
        private static void EnsureContentPrefabs()
        {
            // ---- 怪物 · 哨兵：听觉 + 呼叫的预警网络。砍它、砍同伴、甚至挥空都会把它拉过来 ----
            EnsureVariant(ChaserPrefabPath, SentryPrefabPath, go =>
            {
                var npc = new SerializedObject(go.GetComponent<NpcAgent>());
                SetFloat(npc, "visionRange", 9f);
                SetFloat(npc, "visionAngle", 120f);
                SetFloat(npc, "detectTime", 0.25f);
                SetFloat(npc, "loseSightGrace", 2.5f);
                SetBool(npc, "useHearing", true);
                SetFloat(npc, "hearingRadius", 9f);
                SetFloat(npc, "hearingSensitivity", 0.15f);
                SetBool(npc, "useCall", true);
                SetFloat(npc, "callRadius", 14f);
                SetFloat(npc, "callCooldown", 2.5f);
                SetFloat(npc, "patrolSpeed", 2f);
                SetFloat(npc, "patrolRadius", 5f);
                SetFloat(npc, "chaseSpeed", 5.6f);
                SetFloat(npc, "meleeRange", 1.8f);
                SetFloat(npc, "meleeWindup", 0.45f);
                SetFloat(npc, "meleeInterval", 1.1f);
                go.transform.localScale = new Vector3(0.85f, 1.05f, 0.85f);
            });

            // ---- 怪物 · 爆裂体：贴脸最快，死亡即爆 + 散射弹幕（玩家免疫爆炸本体，威胁来自弹幕） ----
            EnsureVariant(ChaserPrefabPath, BomberPrefabPath, go =>
            {
                var npc = new SerializedObject(go.GetComponent<NpcAgent>());
                SetFloat(npc, "visionRange", 8f);
                SetFloat(npc, "visionAngle", 80f);
                SetFloat(npc, "detectTime", 0.15f);
                SetBool(npc, "useHearing", true);
                SetFloat(npc, "hearingRadius", 5f);
                SetFloat(npc, "hearingSensitivity", 0.4f);
                SetBool(npc, "useCall", false);
                SetFloat(npc, "patrolSpeed", 2.4f);
                SetFloat(npc, "patrolRadius", 3.5f);
                SetFloat(npc, "chaseSpeed", 8.2f);
                SetBool(npc, "doMelee", false); // 不挥刀：唯一的行为就是贴上来
                SetBool(npc, "doExplode", true);
                SetFloat(npc, "coreRadius", 2.2f);
                SetFloat(npc, "edgeRadius", 4.2f);
                SetFloat(npc, "coreDamage", 300f);
                SetFloat(npc, "edgeDamage", 100f);
                SetInt(npc, "scatterBullets", 5);
                SetFloat(npc, "bulletSpeed", 11f); // 慢一点：散射弹要留出可斩窗口
                SetFloat(npc, "bulletLifetime", 5f);
                go.transform.localScale = new Vector3(1.05f, 0.9f, 1.05f);
            });

            // ---- 怪物 · 重装：两刀才会死（200 HP），慢速压迫 + 短冷却横扫 ----
            EnsureVariant(ChaserPrefabPath, HulkPrefabPath, go =>
            {
                var npc = new SerializedObject(go.GetComponent<NpcAgent>());
                SetBool(npc, "useCall", true);
                SetFloat(npc, "callRadius", 9f);
                SetInt(npc, "callChainDepth", 0);
                SetFloat(npc, "visionRange", 7.5f);
                SetFloat(npc, "visionAngle", 130f);
                SetFloat(npc, "detectTime", 0.25f);
                SetFloat(npc, "patrolSpeed", 1.5f);
                SetFloat(npc, "patrolRadius", 3f);
                SetFloat(npc, "chaseSpeed", 3.4f);
                SetFloat(npc, "meleeRange", 2.2f);
                SetFloat(npc, "meleeWindup", 0.65f);
                SetFloat(npc, "meleeInterval", 0.8f);
                go.transform.localScale = new Vector3(1.3f, 1.15f, 1.3f);
                var nav = go.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (nav != null) { nav.radius = 0.62f; nav.height = 2.1f; }
            });

            // ---- 怪物 · 重炮：两刀、超远射程、慢重弹（远程压制点，优先斩） ----
            EnsureVariant(TurretPrefabPath, SiegeTurretPrefabPath, go =>
            {
                var npc = new SerializedObject(go.GetComponent<NpcAgent>());
                SetFloat(npc, "shootRange", 22f);
                SetFloat(npc, "shootInterval", 2.6f);
                SetFloat(npc, "bulletSpeed", 26f);
                SetFloat(npc, "bulletLifetime", 6f);
                SetFloat(npc, "shootDamage", 100f);
                SetFloat(npc, "visionRange", 12f);
                go.transform.localScale = new Vector3(1.25f, 1.25f, 1.25f);
                var nav = go.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (nav != null) nav.radius = 0.62f;
            });

            // ---- 障碍 · 炸药箱：可斩、击破即爆（与敌人自爆共用 ExplosionSource 分段规则） ----
            EnsureVariant(PanelPrefabPath, ExplosiveCratePrefabPath, go =>
            {
                var ds = new SerializedObject(go.GetComponent<Destructible>());
                SetBool(ds, "explodeOnBreak", true);
                SetFloat(ds, "coreRadius", 2f);
                SetFloat(ds, "edgeRadius", 3.5f);
                SetFloat(ds, "coreDamage", 200f);
                SetFloat(ds, "edgeDamage", 80f);
                SetFloat(ds, "explosionForce", 7f);
                go.transform.localScale = Vector3.one;
            });

            // ---- 障碍 · 可穿射栏栅：挡人 + 可斩；不挡视线、不挡子弹（铁丝网语义） ----
            EnsureVariant(PanelPrefabPath, GratePrefabPath, go =>
            {
                SetBool(new SerializedObject(go.GetComponent<Destructible>()), "explodeOnBreak", false);
                int shootThrough = LayerMask.NameToLayer(ShootThroughLayerName);
                if (shootThrough >= 0) go.layer = shootThrough;
                else Debug.LogWarning($"[SWORD 战役资产] 缺少层 {ShootThroughLayerName}——栏栅会变成普通挡弹障碍");
                go.transform.localScale = Vector3.one;
            });

            EnsureTurretVerticalCalibration();
            EnsureTypeBadges();
        }

        // ---------------- 类型可读性标记（2026-12-01 用户反馈「没看到新内容，感觉都是老的」） ----------------
        // 六种敌人共用同一个角色模型，只靠体型差在俯视角下读不出来；这里给每种类型加一件俯视可见的
        // 「身份标记」：白色/红色纯色几何（三色板内），每种类型一个固定形状，进关一眼可分。
        // 障碍则改材质：矮掩体=纯白（低矮白块）、炸药箱=品红 + 红色顶标（危险）、栏栅=白热边框（光栅）。

        /// <summary>给四类变体加身份标记（幂等：同名子物体已存在就跳过）。</summary>
        private static void EnsureTypeBadges()
        {
            Material white = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_SH_White.mat");
            Material red = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_SH_Red.mat");

            // 哨兵：头顶一枚白色小圆盘（俯视只读形状：一个点 = 哨）
            EnsureBadge(SentryPrefabPath, "Badge_Sentry", white, PrimitiveType.Cylinder,
                new Vector3(0f, 2.18f, 0f), new Vector3(0.34f, 0.02f, 0.34f), Quaternion.identity);

            // 爆裂体：头顶红色圆盘（红=威胁）。刻意不用球体——炮台本体就是「红球+环」，
            // 俯视下红球会和炮台混淆（实测录屏已经撞车）；圆盘与哨兵的白色圆盘同形不同色，一眼分「白哨/红爆」。
            EnsureBadge(BomberPrefabPath, "Badge_Bomber", red, PrimitiveType.Cylinder,
                new Vector3(0f, 2.12f, 0f), new Vector3(0.46f, 0.02f, 0.46f), Quaternion.identity);

            // 重装：肩部双白圆盘（两个点 = 大块头）
            EnsureBadge(HulkPrefabPath, "Badge_Hulk_L", white, PrimitiveType.Cylinder,
                new Vector3(-0.40f, 2.36f, 0f), new Vector3(0.30f, 0.02f, 0.30f), Quaternion.identity);
            EnsureBadge(HulkPrefabPath, "Badge_Hulk_R", white, PrimitiveType.Cylinder,
                new Vector3(0.40f, 2.36f, 0f), new Vector3(0.30f, 0.02f, 0.30f), Quaternion.identity);

            // 重炮：两根白色炮管朝 +Z（与射击方向一致，俯视是两条长条）
            EnsureBadge(SiegeTurretPrefabPath, "Barrel_L", white, PrimitiveType.Cylinder,
                new Vector3(-0.26f, 1.9f, 0.85f), new Vector3(0.22f, 0.7f, 0.22f), Quaternion.Euler(90f, 0f, 0f));
            EnsureBadge(SiegeTurretPrefabPath, "Barrel_R", white, PrimitiveType.Cylinder,
                new Vector3(0.26f, 1.9f, 0.85f), new Vector3(0.22f, 0.7f, 0.22f), Quaternion.Euler(90f, 0f, 0f));

            // 炸药箱：顶面一枚红色圆盘（品红箱体=可斩，红顶=会炸）
            EnsureBadge(ExplosiveCratePrefabPath, "Badge_Explosive", red, PrimitiveType.Cylinder,
                new Vector3(0f, 0.52f, 0f), new Vector3(0.5f, 0.02f, 0.5f), Quaternion.identity);
        }

        /// <summary>两个材质是否指向同一份资产（按资产路径；均为空视为相同，任一为空视为不同）。</summary>
        private static bool SameMaterialAsset(Material a, Material b)
        {
            if (a == b) return true;
            if (a == null || b == null) return false;
            string pa = AssetDatabase.GetAssetPath(a);
            string pb = AssetDatabase.GetAssetPath(b);
            return !string.IsNullOrEmpty(pa) && pa == pb;
        }

        /// <summary>
        /// 在预制体里补一个纯视觉标记子物体（无碰撞、不投影）。
        /// 已存在时按传入参数**回写**位姿/材质（方便后续调大小与高度），有变化才保存。
        /// </summary>
        private static void EnsureBadge(string prefabPath, string childName, Material mat, PrimitiveType shape,
            Vector3 localPos, Vector3 localScale, Quaternion localRot)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null) return;
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null) return;
            bool dirty = false;
            Transform child = root.transform.Find(childName);
            // 形状变了（例如红球改成红盘）就整个重建：基本体的网格名即形状名
            string wantedMesh = shape == PrimitiveType.Sphere ? "Sphere"
                : shape == PrimitiveType.Cylinder ? "Cylinder"
                : shape == PrimitiveType.Cube ? "Cube" : "";
            if (child != null && wantedMesh != "")
            {
                var existingFilter = child.GetComponent<MeshFilter>();
                if (existingFilter == null || existingFilter.sharedMesh == null
                    || existingFilter.sharedMesh.name != wantedMesh)
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                    child = null;
                }
            }
            if (child == null)
            {
                GameObject created = GameObject.CreatePrimitive(shape);
                created.name = childName;
                // 基本体自带碰撞体：标记只做读法，绝不参与判定/挡刀
                var collider = created.GetComponent<Collider>();
                if (collider != null) UnityEngine.Object.DestroyImmediate(collider);
                child = created.transform;
                child.SetParent(root.transform, false);
                dirty = true;
            }
            // 诊断（只读）：记录每个字段是否判脏，定位「每次都重写」的根因
            var why = new System.Text.StringBuilder();
            if (child.localPosition != localPos) { why.Append(" pos"); child.localPosition = localPos; dirty = true; }
            if (child.localRotation != localRot) { why.Append(" rot"); child.localRotation = localRot; dirty = true; }
            if (child.localScale != localScale) { why.Append(" scale"); child.localScale = localScale; dirty = true; }
            var renderer = child.GetComponent<Renderer>();
            if (renderer != null)
            {
                // 按材质资产路径判等：Object 引用比较在预制体往返加载后会误判为不同，导致每次都重写
                if (!SameMaterialAsset(renderer.sharedMaterial, mat))
                { why.Append(" mat"); renderer.sharedMaterial = mat; dirty = true; }
                if (renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                { why.Append(" shadowCast"); renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; dirty = true; }
                if (renderer.receiveShadows) { why.Append(" receiveShadows"); renderer.receiveShadows = false; dirty = true; }
            }
            if (dirty)
            {
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[SWORD 战役资产] 类型身份标记已更新：{childName} → {prefabPath}（判脏字段:{why}）");
            }
            PrefabUtility.UnloadPrefabContents(root);
        }

        /// <summary>
        /// 悬浮炮台的竖向校准（2026-12-01 回归修复，必须每次生成都跑）：
        /// 炮台按 y=1.9 校准（胶囊 [0.08,2.28] 才覆盖腰高 1.5 的刀线）。但 12-01 接 NavMeshAgent 之后，
        /// agent 启用时会把自己的根节点吸附到导航面（y≈0.08）——胶囊整段沉到地下，腰高刀线**完全打不中炮台**。
        /// 这正是 2026-11-24「砍不到炮台」的同一病根，只是换了条路径复发（当时是克隆高度，这次是 agent 吸附）。
        /// 炮台是固定火力点、从不移动，所以直接停用它的 NavMeshAgent + useNavMesh：位置回到作者校准值。
        /// </summary>
        private static void EnsureTurretVerticalCalibration()
        {
            foreach (string path in new[] { TurretPrefabPath, SiegeTurretPrefabPath })
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                if (root == null) continue;
                bool dirty = false;
                var nav = root.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (nav != null && nav.enabled) { nav.enabled = false; dirty = true; }
                var npc = root.GetComponent<NpcAgent>();
                if (npc != null && SetBool(new SerializedObject(npc), "useNavMesh", false)) dirty = true;
                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Debug.Log($"[SWORD 战役资产] 炮台竖向校准：停用 NavMeshAgent（否则会被吸到地面，刀线打不中）→ {path}");
                }
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// 从基础模板派生一个类型变体（幂等）。变体保存后与基础模板保持 Prefab Variant 关系：
        /// 基础模板的视觉/组件改动会自动传导，变体只保留自己的参数覆盖。
        /// </summary>
        private static GameObject EnsureVariant(string basePath, string variantPath, Action<GameObject> configure)
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(variantPath);
            if (existing != null) return existing;

            GameObject basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
            if (basePrefab == null)
            {
                Debug.LogWarning($"[SWORD 战役资产] 基础模板缺失 {basePath}——无法派生 {variantPath}");
                return null;
            }

            Scene preview = EditorSceneManager.NewPreviewScene();
            GameObject instance = null;
            try
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, preview);
                instance.name = System.IO.Path.GetFileNameWithoutExtension(variantPath);
                configure(instance);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
                Debug.Log($"[SWORD 战役资产] 类型变体已生成 → {variantPath}");
                return saved;
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        // ================================ 主菜单场景（入口架构：进入→选单→跳转场景） ================================

        /// <summary>
        /// 主菜单场景（幂等）：MainMenu.unity = 唯一游戏入口（Build Settings 首位）。
        /// 选单条目指向各关卡场景；战役续局默认关（LevelDirector.resumeOnLoad=false）——每次全新一局。
        /// </summary>
        private static void EnsureMainMenuScene()
        {
            if (!System.IO.File.Exists(MainMenuScene))
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                GameObject camGo = new GameObject("Menu Camera");
                Camera cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.028f, 0.045f, 1f);
                cam.orthographic = true;

                GameObject menuGo = new GameObject("MainMenu");
                var ui = menuGo.AddComponent<MainMenuUI>();
                SerializedObject so = new SerializedObject(ui);
                SerializedProperty entries = so.FindProperty("entries");
                entries.arraySize = 2;
                SetMenuEntry(entries.GetArrayElementAtIndex(0), "L 型竞技场 · 第一关", CampaignScene);
                SetMenuEntry(entries.GetArrayElementAtIndex(1), "测试关卡 · 两波各二", TestScene);
                so.ApplyModifiedProperties();

                EditorSceneManager.SaveScene(scene, MainMenuScene);
                Debug.Log($"[SWORD 战役资产] 主菜单场景已生成 → {MainMenuScene}");
            }
            else
            {
                Debug.Log("[SWORD 战役资产] MainMenu 已存在——就地对齐选单条目（删旧 Demo 参照、补测试关）");
                Scene menu = EditorSceneManager.GetSceneByPath(MainMenuScene);
                bool menuAlreadyOpen = menu.IsValid() && menu.isLoaded;
                if (!menuAlreadyOpen) menu = EditorSceneManager.OpenScene(MainMenuScene, OpenSceneMode.Additive);
                if (!menuAlreadyOpen || !menu.isDirty)
                {
                    MainMenuUI ui = null;
                    foreach (var root in menu.GetRootGameObjects())
                    { ui = root.GetComponentInChildren<MainMenuUI>(true); if (ui != null) break; }
                    if (ui != null)
                    {
                        SerializedObject so = new SerializedObject(ui);
                        SerializedProperty entries = so.FindProperty("entries");
                        entries.arraySize = 2;
                        SetMenuEntry(entries.GetArrayElementAtIndex(0), "L 型竞技场 · 第一关", CampaignScene);
                        SetMenuEntry(entries.GetArrayElementAtIndex(1), "测试关卡 · 两波各二", TestScene);
                        so.ApplyModifiedProperties();
                        EditorSceneManager.SaveScene(menu);
                        Debug.Log("[SWORD 战役资产] 主菜单条目已对齐（竞技场 + 测试关两行）");
                    }
                    else Debug.LogWarning("[SWORD 战役资产] MainMenu 场景里找不到 MainMenuUI——删场景文件重跑可重建");
                }
                else Debug.LogWarning("[SWORD 战役资产] MainMenu 有未保存改动——保存后重跑可对齐条目");
                if (!menuAlreadyOpen) CloseSceneQuietly(menu);
            }

            // Build Settings：主菜单永远排首位（游戏入口）
            List<EditorBuildSettingsScene> buildList = EditorBuildSettings.scenes.ToList();
            buildList.RemoveAll(s => s.path == MainMenuScene);
            buildList.Insert(0, new EditorBuildSettingsScene(MainMenuScene, true));
            EditorBuildSettings.scenes = buildList.ToArray();
        }

        private static void SetMenuEntry(SerializedProperty entry, string title, string scenePath)
        {
            entry.FindPropertyRelative("title").stringValue = title;
            entry.FindPropertyRelative("scenePath").stringValue = scenePath;
        }

        // ================================ 赛博数字化材质 ================================

        /// <summary>CyberDigital 材质组（幂等）：结构/墙/可斩/信标。唯一编辑位置 Assets/Art/Materials/Cyber_*.mat。</summary>
        private static void EnsureCyberMaterials()
        {
            Shader sh = Shader.Find("Sword/CyberDigital");
            if (sh == null) { Debug.LogWarning("[SWORD 战役资产] 找不到 Sword/CyberDigital shader——先让引擎导入 Assets/Art/Shaders/CyberDigital.shader"); return; }

            // 结构地面：近乎纯黑 + 极弱轮廓辉光 + 近乎不可见的单条扫描带（v2 极简轮廓方案）
            LoadOrCreateMaterial("Assets/Art/Materials/Cyber_Floor.mat", sh, m =>
            {
                m.SetColor("_BaseCol", new Color(0.010f, 0.013f, 0.018f, 1f));
                m.SetColor("_RimCol", new Color(0.22f, 0.42f, 0.50f, 1f));
                m.SetFloat("_RimStrength", 0.40f);
                m.SetFloat("_RimPower", 3.0f);
                m.SetFloat("_PulseSpeed", 1.4f);
                m.SetFloat("_PulseAmount", 0.15f);
                m.SetFloat("_SweepStrength", 0.08f);
                m.SetFloat("_SweepSpeed", 0.15f);
            });

            // 外墙：深黑 + 略强轮廓（结构边缘读法；无扫描）
            LoadOrCreateMaterial("Assets/Art/Materials/Cyber_Wall.mat", sh, m =>
            {
                m.SetColor("_BaseCol", new Color(0.014f, 0.018f, 0.024f, 1f));
                m.SetColor("_RimCol", new Color(0.26f, 0.46f, 0.54f, 1f));
                m.SetFloat("_RimStrength", 0.55f);
                m.SetFloat("_RimPower", 3.5f);
                m.SetFloat("_PulseSpeed", 1.2f);
                m.SetFloat("_PulseAmount", 0.12f);
                m.SetFloat("_SweepStrength", 0f);
            });

            // 可斩物：品红轮廓呼吸（HDR 过 Bloom 微辉——「我能被切开」的唯一信号）
            LoadOrCreateMaterial("Assets/Art/Materials/Cyber_Cuttable.mat", sh, m =>
            {
                m.SetColor("_BaseCol", new Color(0.016f, 0.008f, 0.016f, 1f));
                m.SetColor("_RimCol", new Color(1.05f, 0.22f, 0.62f, 1f));
                m.SetFloat("_RimStrength", 0.85f);
                m.SetFloat("_RimPower", 2.5f);
                m.SetFloat("_PulseSpeed", 2.2f);
                m.SetFloat("_PulseAmount", 0.5f);
                m.SetFloat("_SweepStrength", 0f);
            });

            // 终波信标：白热轮廓呼吸（非可斩，聚合点读法）
            LoadOrCreateMaterial("Assets/Art/Materials/Cyber_Beacon.mat", sh, m =>
            {
                m.SetColor("_BaseCol", new Color(0.02f, 0.025f, 0.03f, 1f));
                m.SetColor("_RimCol", new Color(1.1f, 1.1f, 1.15f, 1f));
                m.SetFloat("_RimStrength", 1.0f);
                m.SetFloat("_RimPower", 2.5f);
                m.SetFloat("_PulseSpeed", 1.6f);
                m.SetFloat("_PulseAmount", 0.4f);
                m.SetFloat("_SweepStrength", 0f);
            });

            // 矮掩体：暗底 + 亮白轮廓（2026-12-01）——不可斩、1u 高，刀线能越过去。
            // 只给轮廓不给白底：纯白实心块会和「白色玩家小人」混淆（实测录屏误读）。
            LoadOrCreateMaterial("Assets/Art/Materials/Cyber_LowCover.mat", sh, m =>
            {
                m.SetColor("_BaseCol", new Color(0.030f, 0.034f, 0.042f, 1f));
                m.SetColor("_RimCol", new Color(0.95f, 0.97f, 1.00f, 1f));
                m.SetFloat("_RimStrength", 1.15f);
                m.SetFloat("_RimPower", 2.2f);
                m.SetFloat("_PulseSpeed", 1.0f);
                m.SetFloat("_PulseAmount", 0.10f);
                m.SetFloat("_SweepStrength", 0f);
            });

            // 天空盒（2026-11-23 用户要求）：自写 Sword/CyberSky 渐变暗灰（内置 Skybox/Gradient
            // 在团结缺失——Shader.Find 实测返回 null，勿再用）
            Shader skySh = Shader.Find("Sword/CyberSky");
            if (skySh != null)
                LoadOrCreateMaterial("Assets/Art/Materials/Cyber_Sky.mat", skySh, m =>
                {
                    m.SetColor("_Top", new Color(0.050f, 0.055f, 0.065f, 1f));
                    m.SetColor("_Horizon", new Color(0.024f, 0.028f, 0.036f, 1f));
                    m.SetColor("_Bottom", new Color(0.012f, 0.014f, 0.020f, 1f));
                    m.SetColor("_HorizonGlow", new Color(0.30f, 0.58f, 0.68f, 1f));
                    m.SetFloat("_GlowStrength", 0.35f);
                });
            else Debug.LogWarning("[SWORD 战役资产] 未找到 Sword/CyberSky shader——先让引擎导入 CyberSky.shader");
            Debug.Log("[SWORD 战役资产] CyberDigital 材质就绪 → Assets/Art/Materials/Cyber_*.mat");
        }

        private static Material LoadOrCreateMaterial(string path, Shader sh, Action<Material> init)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m; // 幂等：用户调过参不覆盖
            m = new Material(sh) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(m, path);
            init?.Invoke(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ================================ 数据资产 ================================

        private static LevelConfig EnsureArenaLevelConfig()
        {
            return LoadOrCreate<LevelConfig>(ArenaLevelConfigPath, c =>
            {
                c.displayName = "L 型竞技场 · 第一关";
                c.description = "俯视竞技场：三波清场，清完终波即通关。";
                c.scenePath = CampaignScene;
                c.sceneName = "Campaign_L01";
                c.spawnPoint = new Vector3(-21.5f, 1f, 0f); // 西端出生朝东（与箱庭 spawnPoint 一致）
                c.spawnYaw = 90f;
                c.cameraProfile = AssetDatabase.LoadAssetAtPath<CameraProfile>("Assets/Data/Levels/CameraProfile_TopDown.asset");
                c.gravityProfile = AssetDatabase.LoadAssetAtPath<GravityProfile>("Assets/Data/Levels/GravityProfile_Off.asset");
            });
        }

        /// <summary>测试关独立关卡配置（同一归位纪律；测试场不借用正式关身份）。</summary>
        private static LevelConfig EnsureTestLevelConfig()
        {
            return LoadOrCreate<LevelConfig>(TestLevelConfigPath, c =>
            {
                c.displayName = "测试关卡";
                c.description = "两波各二的小房间：回放/受击框快速迭代专用。";
                c.scenePath = TestScene;
                c.sceneName = "Campaign_Test";
                c.spawnPoint = new Vector3(-5.5f, 1f, 0f);
                c.spawnYaw = 90f;
                c.cameraProfile = AssetDatabase.LoadAssetAtPath<CameraProfile>("Assets/Data/Levels/CameraProfile_TopDown.asset");
                c.gravityProfile = AssetDatabase.LoadAssetAtPath<GravityProfile>("Assets/Data/Levels/GravityProfile_Off.asset");
            });
        }

        private static void EnsureWeapon(CampaignAssetDirectory dir, string id, string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<WeaponConfig>(path);
            if (asset == null) { Debug.LogWarning("[SWORD 战役资产] 找不到 " + path); return; }
            if (dir.weapons.Any(e => e != null && (e.id == id || e.asset == asset))) return;
            dir.weapons.Add(new CampaignWeaponEntry { id = id, asset = asset });
            EditorUtility.SetDirty(dir);
        }

        private static void EnsureAccessory(CampaignAssetDirectory dir, string id, string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<AccessoryConfig>(path);
            if (asset == null) { Debug.LogWarning("[SWORD 战役资产] 找不到 " + path); return; }
            if (dir.accessories.Any(e => e != null && (e.id == id || e.asset == asset))) return;
            dir.accessories.Add(new CampaignAccessoryEntry { id = id, asset = asset });
            EditorUtility.SetDirty(dir);
        }

        private static void EnsureCharacter(CampaignAssetDirectory dir, string id, string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<CharacterConfig>(path);
            if (asset == null) { Debug.LogWarning("[SWORD 战役资产] 找不到 " + path); return; }
            if (dir.characters.Any(e => e != null && (e.id == id || e.asset == asset))) return;
            dir.characters.Add(new CampaignCharacterEntry { id = id, asset = asset });
            EditorUtility.SetDirty(dir);
        }

        /// <summary>
        /// L 型竞技场图：单箱庭 + 单一遭遇战（2026-11-29 无后刷定稿）。
        /// 全部敌人开局同时激活，目标只有一个「清空全场」；无出口——清完即战役完成 → 回放结算。
        /// </summary>
        private static CampaignEncounterProfile EnsureEncounterProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<CampaignEncounterProfile>(EncounterProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<CampaignEncounterProfile>();
                AssetDatabase.CreateAsset(profile, EncounterProfilePath);
            }
            if (profile.enemies.Count > 0) return profile;

            void Add(string prefabPath, string name, float x, float z, float hp = 100f)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) { Debug.LogWarning("[SWORD 战役资产] 遭遇战档案缺预制体：" + prefabPath); return; }
                profile.enemies.Add(new CampaignEncounterProfile.EnemySpawn
                {
                    prefab = prefab, name = name, xz = new Vector2(x, z), hp = hp,
                });
            }

            // 西翼主战场 15
            Add(ChaserPrefabPath, "W_A_Chaser_0", -18f, -3f);
            Add(ChaserPrefabPath, "W_A_Chaser_1", -14f, 4.5f);
            Add(SentryPrefabPath, "W_A_Sentry_0", -9f, -4.5f);
            Add(ChaserPrefabPath, "W_A_Chaser_3", -4f, 5f);
            Add(ChaserPrefabPath, "W_A_Chaser_4", 1.5f, -3.5f);
            Add(BomberPrefabPath, "W_A_Bomber_0", 7f, 4.5f);
            Add(ChaserPrefabPath, "W_A_Chaser_6", 12f, -4f);
            Add(ChaserPrefabPath, "W_A_Chaser_7", 17f, 4f);
            Add(ChaserPrefabPath, "W_A_Chaser_8", -21f, 6.5f);
            Add(SentryPrefabPath, "W_A_Sentry_1", -16.8f, 7f);
            Add(TurretPrefabPath, "W_A_Turret_0", -13f, -1f);
            Add(TurretPrefabPath, "W_A_Turret_1", -5f, -6.2f);
            Add(TurretPrefabPath, "W_A_Turret_2", 6.5f, 6.2f);
            Add(TurretPrefabPath, "W_A_Turret_3", 10.5f, -6.6f);
            Add(TurretPrefabPath, "W_A_Turret_4", 18f, 0f);
            // 北翼第二战场 11
            Add(ChaserPrefabPath, "N_B_Chaser_0", -21.5f, 10.5f);
            Add(ChaserPrefabPath, "N_B_Chaser_1", -13.5f, 11.2f);
            Add(ChaserPrefabPath, "N_B_Chaser_2", -18f, 15.5f);
            Add(HulkPrefabPath, "N_B_Hulk_0", -11f, 16.5f, 200f);
            Add(ChaserPrefabPath, "N_B_Chaser_4", -22.5f, 18.5f);
            Add(ChaserPrefabPath, "N_B_Chaser_5", -14f, 21f);
            Add(BomberPrefabPath, "N_B_Bomber_0", -10.5f, 19f);
            Add(TurretPrefabPath, "N_B_Turret_0", -17f, 14.5f);
            Add(TurretPrefabPath, "N_B_Turret_1", -12f, 19.5f);
            Add(TurretPrefabPath, "N_B_Turret_2", -20f, 22.8f);
            Add(SiegeTurretPrefabPath, "N_B_Siege_0", -9.8f, 22.4f, 200f);

            EditorUtility.SetDirty(profile);
            return profile;
        }

        // ================================ 敌人 AI EditMap 登记（2026-12-02 阶段0） ================================

        /// <summary>把 NpcAgent / 自定义 Inspector / AI 预设与行为图登记进「敌人 · Enemy」模块（幂等）。</summary>
    }
}
