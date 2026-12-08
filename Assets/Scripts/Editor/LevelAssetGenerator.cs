using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;
using Sword.Presentation;

namespace Sword.Editor
{
    /// <summary>
    /// 关卡资产一键生成（M4，幂等）：
    /// - 数据资产（Assets/Data/Levels/）：俯视相机档案、无重力档案、Demo_Level01 关卡配置、关卡目录 LevelCatalog。
    ///   俯视档案首次生成时从 Demo_Level01 主相机烘焙 offset/FOV——保证应用档案后画面零变化。
    /// - 2026-11-21 用户定稿：删除横板/平视关卡与侧视档案，全项目只保留俯视角规则。
    /// - 接线：Demo_Level01 的 LevelDirector.config/catalog + 主相机 CameraProfileApplier。
    /// - EditMap 登记「关卡系统」模块。
    /// </summary>
    public static class LevelAssetGenerator
    {
        private const string LevelDir = "Assets/Data/Levels";
        private const string SceneDir = "Assets/Scenes/Levels";
        private const string Scene01Path = SceneDir + "/Demo_Level01.unity";
        private const string Scene02Path = SceneDir + "/Demo_Level02.unity";

        // ================================ 资产生成 ================================

        /// <summary>关卡档案生成（RunAll/控制台调用；菜单入口已收敛至 Tools/SWORD/控制台）。</summary>
        public static void GenerateLevelAssets()
        {
            EnsureLevelFolder();

            // ---- 相机档案 ----
            CameraProfile camTop = LoadOrCreate<CameraProfile>($"{LevelDir}/CameraProfile_TopDown.asset", p =>
            {
                p.viewMode = CameraViewMode.TopDown;
                BakeTopDownFromScene01(p); // 首次生成从主相机烘焙：应用档案后俯视关画面零变化
            });

            // ---- 重力档案（只保留无重力：俯视关统一贴地） ----
            GravityProfile gOff = LoadOrCreate<GravityProfile>($"{LevelDir}/GravityProfile_Off.asset", g =>
            {
                g.enabled = false;
                g.gravity = new Vector3(0f, -9.81f, 0f);
            });

            // ---- 关卡配置 ----
            LevelConfig level01 = LoadOrCreate<LevelConfig>($"{LevelDir}/Level_Demo01.asset", c =>
            {
                c.displayName = "DEMO 01 · 霓虹废墟";
                c.description = "俯视清版：斩碎一切，全灭通关。";
                c.scenePath = Scene01Path;
                c.sceneName = "Demo_Level01";
                c.cameraProfile = camTop;
                c.gravityProfile = gOff;
                c.spawnPoint = new Vector3(0f, 1f, -6f);
                c.spawnYaw = 0f;
            });

            // ---- 关卡目录（推进顺序 = 列表顺序；幂等：已存在不覆盖用户排序） ----
            LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>($"{LevelDir}/LevelCatalog.asset");
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<LevelCatalog>();
                AssetDatabase.CreateAsset(catalog, $"{LevelDir}/LevelCatalog.asset");
            }
            if (!catalog.levels.Contains(level01)) catalog.levels.Add(level01);
            // 历史遗留：移除已删除的横板关（幂等）
            catalog.levels.RemoveAll(l => l == null || l.name == "Level_Demo02");
            EditorUtility.SetDirty(catalog);

            RegisterLevelEditMap(level01, catalog, camTop, gOff);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SWORD 关卡资产] 就绪：俯视档案 + 无重力档案 + 关卡×1、目录（{catalog.levels.Count} 关）→ {LevelDir}");
        }

        /// <summary>首次生成俯视档案时，从 Demo_Level01 主相机烘焙当前参数（offset/FOV/正交）。</summary>
        private static void BakeTopDownFromScene01(CameraProfile profile)
        {
            Scene scene = OpenSceneAdditive(Scene01Path, out bool openedHere);
            try
            {
                Camera cam = FindMainCamera(scene);
                if (cam == null) return;
                profile.offset = ReadOffset(cam.GetComponent<CameraRig>());
                profile.orthographic = cam.orthographic;
                if (cam.orthographic) profile.orthographicSize = cam.orthographicSize;
                else profile.fieldOfView = cam.fieldOfView;
                Debug.Log($"[SWORD 关卡资产] 俯视档案已从 Demo_Level01 主相机烘焙：offset={profile.offset} fov={profile.fieldOfView}");
            }
            finally { if (openedHere) CloseSceneQuietly(scene); }
        }

        private static Vector3 ReadOffset(CameraRig rig)
        {
            if (rig == null) return new Vector3(0f, 16f, -9f);
            SerializedObject so = new SerializedObject(rig);
            SerializedProperty prop = so.FindProperty("offset");
            return prop != null ? prop.vector3Value : new Vector3(0f, 16f, -9f);
        }

        // ================================ Demo_Level02 场景构建 ================================

        // 2026-11-21：横板/平视关卡已按用户定稿删除——构建入口下线，代码保留仅供追溯，不再暴露菜单。
        // 若将来要恢复平视关，先和产品确认「只保留俯视角」的定稿是否变更。
        private static void BuildDemoLevel02()
        {
            if (!System.IO.File.Exists(Scene01Path))
            {
                Debug.LogWarning($"[SWORD 关卡资产] 找不到母版场景 {Scene01Path}");
                return;
            }
            if (System.IO.File.Exists(Scene02Path))
            {
                Debug.Log("[SWORD 关卡资产] Demo_Level02 已存在——跳过重建（布局直接编辑场景；删除该文件后重跑本菜单可从母版重新生成）");
                return;
            }

            // 文件复制法（母版永不被打开/修改，母版正在编辑器中打开也照常工作）：
            // 复制母版文件 → Refresh 生成 .meta → additive 打开副本 → 改造成平视布局 → 原地保存 → 关闭
            System.IO.File.Copy(Scene01Path, Scene02Path, overwrite: false);
            AssetDatabase.Refresh();

            Scene scene = EditorSceneManager.OpenScene(Scene02Path, OpenSceneMode.Additive);
            Scene prevActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene); // ⚠ new GameObject 落进活动场景——构建期间必须切到副本，否则污染母版
            try
            {
                BuildSideViewArena(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[SWORD 关卡资产] Demo_Level02 已从母版复制生成 → {Scene02Path}");
            }
            finally
            {
                if (prevActive.IsValid() && prevActive.isLoaded) SceneManager.SetActiveScene(prevActive);
                CloseSceneQuietly(scene);
            }
        }

        /// <summary>把内存中的 Level01 副本改造成平视平台跳跃布局（母版文件不受影响）。</summary>
        private static void BuildSideViewArena(Scene scene)
        {
            GameObject FindRoot(string name)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name) return root;
                return null;
            }

            // ---- 先取材质/层/布局参照物（删除前读走） ----
            GameObject groundOld = FindRoot("Ground");
            GameObject wallOld = FindRoot("Wall_W");
            Material groundMat = GetSharedMaterial(groundOld);
            Material wallMat = GetSharedMaterial(wallOld) ?? groundMat;
            int groundLayer = groundOld != null ? groundOld.layer : 0;
            int wallLayer = wallOld != null ? wallOld.layer : 0;
            if (groundMat == null)
            {
                groundMat = NewLitMaterial(new Color(0.16f, 0.17f, 0.19f), "_BaseColor");
                Debug.LogWarning("[SWORD 关卡资产] 母版 Ground 无材质——新建深灰 URP Lit 兜底");
            }

            // ---- 删除俯视布局：地形/墙体/霓虹条/多余箱敌（保留 Systems/相机/玩家/灯光） ----
            string[] removeNames =
            {
                "Ground", "Wall_W", "Wall_E", "Wall_N", "Wall_S", "Wall_L_V", "Wall_L_H",
                "Neon_W", "Neon_E", "Neon_N", "Neon_S",
                "NeonPillar_2", "NeonPillar_3",
                "Crate_Fragile_2", "Crate_Fragile_3", "Crate_Fragile_4", "Crate_Fragile_5",
                "Crate_Hard_1", "Crate_Hard_2",
                "Enemy_Chaser_2", "Enemy_Chaser_3", "Enemy_Chaser_4",
                "Enemy_Turret_1", "Enemy_Turret_2",
            };
            foreach (string name in removeNames)
            {
                GameObject go = FindRoot(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                else Debug.LogWarning($"[SWORD 关卡资产] 母版中未找到 {name}（跳过）");
            }

            // ---- 搭建平视布局（XY 平面战斗，Z 深度 4） ----
            GameObject arena = new GameObject("Arena");
            arena.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            // 地面长条（顶面 y=0，与母版地面同高——保留的敌人 Y 坐标直接兼容）
            MakeBox("Ground_Strip", arena, new Vector3(0f, -0.5f, 0f), new Vector3(52f, 1f, 4f), groundMat, groundLayer);
            // 平台阶梯（顶面 2.45 / 4.45 / 6.45 / 4.45；水平缘距 0.5~2u——轻点出刀即可逐级跳上）
            MakeBox("Platform_0", arena, new Vector3(-15f, 2.2f, 0f), new Vector3(8f, 0.5f, 4f), groundMat, groundLayer);
            MakeBox("Platform_1", arena, new Vector3(-7f, 4.2f, 0f), new Vector3(7f, 0.5f, 4f), groundMat, groundLayer);
            MakeBox("Platform_2", arena, new Vector3(1.5f, 6.2f, 0f), new Vector3(6f, 0.5f, 4f), groundMat, groundLayer);
            MakeBox("Platform_3", arena, new Vector3(10.5f, 4.2f, 0f), new Vector3(7f, 0.5f, 4f), groundMat, groundLayer);
            // 两端边界墙
            MakeBox("Wall_XW", arena, new Vector3(-26.5f, 6.5f, 0f), new Vector3(1f, 14f, 4f), wallMat, wallLayer);
            MakeBox("Wall_XE", arena, new Vector3(26.5f, 6.5f, 0f), new Vector3(1f, 14f, 4f), wallMat, wallLayer);

            // ---- 保留对象重新布点 ----
            // 箱子：易碎×2 上平台、硬箱留地面；敌人：追击×2 地面、无人机×1 悬浮在最高平台上方
            PlaceOnSurface(FindRoot("Crate_Fragile_0"), new Vector3(-16.5f, 0f, 0f), 2.45f);
            PlaceOnSurface(FindRoot("Crate_Fragile_1"), new Vector3(9f, 0f, 0f), 4.45f);
            PlaceOnSurface(FindRoot("Crate_Hard_0"), new Vector3(18f, 0f, 0f), 0f);
            PlaceOnSurface(FindRoot("Enemy_Chaser_0"), new Vector3(5f, 0f, 0f), 0f, keepY: true);
            PlaceOnSurface(FindRoot("Enemy_Chaser_1"), new Vector3(-3f, 0f, 0f), 0f, keepY: true);
            PlaceOnSurface(FindRoot("Enemy_Turret_0"), new Vector3(1.5f, 0f, 0f), 8.6f);
            PlaceOnSurface(FindRoot("NeonPillar_0"), new Vector3(-7f, 0f, 0f), 4.45f);
            PlaceOnSurface(FindRoot("NeonPillar_1"), new Vector3(-19f, 0f, 0f), 0f);

            // 玩家出生位姿（运行时 LevelDirector 按 Level_Demo02.spawnPoint 再定位）
            GameObject player = FindRoot("Player");
            if (player != null)
            {
                player.transform.SetPositionAndRotation(new Vector3(-20f, 1.05f, 0f), Quaternion.Euler(0f, 90f, 0f));
            }

            // 相机跟随目标保持指向本场景的玩家（副本内引用随 SaveScene 自动重映射）
        }

        /// <summary>把对象放到 (x, 表面顶高 + 自身半高, z)；keepY 时保持原 Y（地面站立的敌人胶囊）。</summary>
        private static void PlaceOnSurface(GameObject go, Vector3 xz, float surfaceTopY, bool keepY = false)
        {
            if (go == null) return;
            Vector3 p = go.transform.position;
            float y = p.y;
            if (!keepY)
            {
                Collider col = go.GetComponent<Collider>();
                float half = col != null ? col.bounds.extents.y : 0.5f;
                y = surfaceTopY + half + 0.01f;
            }
            go.transform.position = new Vector3(xz.x, y, xz.z);
        }

        private static GameObject MakeBox(string name, GameObject parent, Vector3 center, Vector3 size,
            Material mat, int layer)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = size;
            go.layer = layer;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static Material GetSharedMaterial(GameObject go)
        {
            if (go == null) return null;
            Renderer r = go.GetComponent<Renderer>();
            return r != null ? r.sharedMaterial : null;
        }

        private static Material NewLitMaterial(Color color, string colorProp)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = shader != null ? new Material(shader) : new Material(Shader.Find("Standard"));
            if (mat.HasProperty(colorProp)) mat.SetColor(colorProp, color);
            else if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            return mat;
        }

        // ================================ 场景接线 ================================

        /// <summary>场景 LevelDirector 接 config/catalog + 主相机挂 CameraProfileApplier（幂等）。</summary>
        /// <summary>场景档案接线（RunAll/控制台调用；菜单入口已收敛至 Tools/SWORD/控制台）。</summary>
        private static void WireLevelConfigs()
        {
            LevelConfig level01 = AssetDatabase.LoadAssetAtPath<LevelConfig>($"{LevelDir}/Level_Demo01.asset");
            LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>($"{LevelDir}/LevelCatalog.asset");
            if (level01 == null || catalog == null)
            {
                Debug.LogWarning("[SWORD 关卡资产] 先执行「生成关卡资产」");
                return;
            }
            WireScene(Scene01Path, level01, catalog);

            // 场景进 Build Settings（打包后 SceneManager.LoadScene(path) 依赖；幂等）
            var buildPaths = new List<string> { Scene01Path };
            List<EditorBuildSettingsScene> buildList = EditorBuildSettings.scenes.ToList();
            bool buildChanged = false;
            foreach (string p in buildPaths)
                if (!buildList.Any(s => s.path == p))
                { buildList.Add(new EditorBuildSettingsScene(p, true)); buildChanged = true; }
            if (buildChanged) EditorBuildSettings.scenes = buildList.ToArray();
        }

        private static void WireScene(string scenePath, LevelConfig config, LevelCatalog catalog)
        {
            // 母版/目标场景可能正被用户打开：干净状态直接在其上接线并保存（保存的只有接线改动）；
            // 有未保存的用户改动时跳过——绝不把用户的半成品一起提交
            Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            if (alreadyOpen && scene.isDirty)
            {
                Debug.LogWarning($"[SWORD 关卡资产] {scenePath} 有未保存的改动——跳过接线（保存或丢弃改动后重跑本菜单）");
                return;
            }

            bool dirty = false;

            // LevelDirector 接档案
            LevelDirector director = FindInScene<LevelDirector>(scene);
            if (director != null)
            {
                SerializedObject so = new SerializedObject(director);
                SerializedProperty cfg = so.FindProperty("config");
                SerializedProperty cat = so.FindProperty("catalog");
                if (cfg != null && cfg.objectReferenceValue != config)
                { cfg.objectReferenceValue = config; so.ApplyModifiedProperties(); dirty = true; }
                if (cat != null && cat.objectReferenceValue != catalog)
                { cat.objectReferenceValue = catalog; so.ApplyModifiedProperties(); dirty = true; }
            }
            else Debug.LogWarning($"[SWORD 关卡资产] {scenePath} 中未找到 LevelDirector（跳过档案接线）");

            // 主相机挂档案应用器
            Camera cam = FindMainCamera(scene);
            if (cam != null)
            {
                if (cam.GetComponent<CameraProfileApplier>() == null)
                { Undo.AddComponent<CameraProfileApplier>(cam.gameObject); dirty = true; }
            }
            else Debug.LogWarning($"[SWORD 关卡资产] {scenePath} 中未找到主相机（跳过应用器）");

            if (dirty) EditorSceneManager.SaveScene(scene);
            if (!alreadyOpen) CloseSceneQuietly(scene);
            Debug.Log($"[SWORD 关卡资产] {scenePath} 档案接线完成"
                      + (dirty ? "（已保存）" : "（无变化）"));
        }

        // ================================ EditMap 登记 ================================

        private static void RegisterLevelEditMap(LevelConfig level01, LevelCatalog catalog,
            CameraProfile camTop, GravityProfile gOff)
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) { Debug.LogWarning("[SWORD 关卡资产] 未找到 EditMapCatalog——跳过登记"); return; }

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "关卡系统");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "关卡系统", color = new Color(0.55f, 0.85f, 1f, 1f) };
                map.modules.Add(module);
            }

            void Add(string title, string description, string hint, EditMapEntryKind kind,
                UnityEngine.Object asset, string scenePath = "", string objectPath = "")
            {
                if (module.entries.Any(e => e.title == title)) return; // 幂等：按 title 合并
                module.entries.Add(new EditMapEntry
                {
                    title = title, description = description, editHint = hint, kind = kind,
                    assetRef = asset, scenePath = scenePath, objectPath = objectPath,
                });
            }

            Add("关卡配置 · Demo 01（俯视清版）", "第一关：显示名/场景/相机档案/重力档案/出生点",
                "改显示名、出生点、档案引用；场景路径由生成器维护勿手改", EditMapEntryKind.Asset, level01);
            Add("关卡目录（推进顺序）", "关卡目录：列表顺序 = 通关推进顺序，「下一关」从这里取",
                "增删关卡或调整顺序直接改 levels 列表", EditMapEntryKind.Asset, catalog);
            Add("相机档案 · 俯视", "俯视角相机参数（跟随平面 XZ）",
                "offset=相机偏移（决定姿态距离）、FOV/正交；Demo01 画面以本档案为准", EditMapEntryKind.Asset, camTop);
            Add("重力档案 · 关（俯视关）", "无重力：玩家贴地钳制，物理走引擎默认",
                "enabled=false 即玩家锁定地面高度", EditMapEntryKind.Asset, gOff);
            Add("关卡导演 · Demo 01", "LevelDirector：状态机 + 档案应用 + 下一关导航",
                "Inspector 可换 config/catalog；N=下一关 R=重试（运行期）", EditMapEntryKind.SceneObject,
                null, Scene01Path, "Systems");
            Add("关卡推进进度", "LevelFlow 静态类：PlayerPrefs SWORD.Level.Progress 解锁进度；运行时改关卡推进语义时编辑此脚本",
                "源码 Assets/Scripts/Core/Level/LevelFlow.cs", EditMapEntryKind.Asset,
                AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Core/Level/LevelFlow.cs"));
            Add("关卡系统源码", "LevelConfig/CameraProfile/GravityProfile/LevelCatalog 数据类与 LevelDirector 流程",
                "Assets/Scripts/Core/Level/ 目录", EditMapEntryKind.Asset,
                AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Core/Level/LevelDirector.cs"));

            EditorUtility.SetDirty(map);
        }

        // ================================ 公共小工具 ================================

        /// <summary>一键全流程（批处理验证入口也调用它）。</summary>
        public static void RunAll()
        {
            GenerateLevelAssets();
            WireLevelConfigs();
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

        private static void EnsureLevelFolder()
        {
            if (!AssetDatabase.IsValidFolder(LevelDir))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Data"))
                    AssetDatabase.CreateFolder("Assets", "Data");
                AssetDatabase.CreateFolder("Assets/Data", "Levels");
            }
        }

        /// <summary>additive 打开场景；已在编辑器打开则返回该实例且 openedHere=false。</summary>
        private static Scene OpenSceneAdditive(string path, out bool openedHere)
        {
            Scene scene = EditorSceneManager.GetSceneByPath(path);
            if (scene.IsValid() && scene.isLoaded) { openedHere = false; return scene; }
            openedHere = true;
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        /// <summary>关闭 additive 打开的场景（未保存改动随内存副本一起丢弃——用于母版保护）。</summary>
        private static void CloseSceneQuietly(Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded)
                EditorSceneManager.CloseScene(scene, true);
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

        private static Camera FindMainCamera(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                Camera cam = root.GetComponentInChildren<Camera>(true);
                if (cam != null) return cam;
            }
            return null;
        }
    }
}
