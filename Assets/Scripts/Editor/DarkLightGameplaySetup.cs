using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;

namespace Sword.Editor
{
    /// <summary>
    /// darklight 实机落地（2026-12-04）：
    /// 把指定关卡的照明换成 darklight 口径并保存——
    /// ① 禁用顶光方向光与顶部补光，环境光压到近黑（不再有全局光）；
    /// ② 在玩家/敌人附近手工放非均匀点光（颜色/高度/强度各异），角色只被这些点光塑形；
    /// ③ 玩家换珍珠白两色材质，敌人换红两色材质，发光面罩/眼睛保留。
    /// 另外提供「敌人模板」入口：直接改 Assets/Prefabs/Enemy*.prefab 的实体材质，
    /// 之后新生成/其他场景的敌人自动带这套材质。
    /// 幂等：点光按名字查找并更新，材质重复赋值无副作用。
    /// </summary>
    public static class DarkLightGameplaySetup
    {
        private const string TestScenePath = "Assets/Scenes/Levels/Campaign_Test.unity";
        private const string L01ScenePath = "Assets/Scenes/Levels/Campaign_L01.unity";
        private const string PlayerMatPath = "Assets/Art/Materials/DarkLight_Game_Player.mat";
        private const string EnemyMatPath = "Assets/Art/Materials/DarkLight_Game_Enemy.mat";

        [MenuItem("Tools/SWORD/渲染实验室/应用到 Campaign_Test（darklight 实机）")]
        public static void ApplyTestScene() => ApplyTo(TestScenePath);

        [MenuItem("Tools/SWORD/渲染实验室/应用到 Campaign_L01（darklight 正式关）")]
        public static void ApplyLevel01() => ApplyTo(L01ScenePath);

        [MenuItem("Tools/SWORD/渲染实验室/场景材质改为只吃阴影（测试关 + 正式关）")]
        public static void ApplySceneShadowOnlyToBoth()
        {
            ApplySceneShadowOnly(TestScenePath);
            ApplySceneShadowOnly(L01ScenePath);
        }

        /// <summary>
        /// 用户 2026-12-04 定向：场景主体材质不再受光，只接收阴影。
        /// 做法：把场景里 URP Lit 材质逐个换成 SceneShadowOnly 材质（保留颜色/贴图），
        /// 并保留一盏近零强度的方向光专门当“阴影投射器”（强度 0.02，只出阴影不照明）。
        /// </summary>
        public static void ApplySceneShadowOnly(string scenePath)
        {
            var shader = Shader.Find("Sword/DarkLight/SceneShadowOnly");
            if (shader == null) { Debug.LogError("[DarkLightGameplay] 找不到 SceneShadowOnly shader"); return; }

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            // 阴影投射器：保留一盏方向光，强度压到近 0，只让阴影贴图存在
            var dir = Object.FindObjectsOfType<Light>(true).FirstOrDefault(l => l.type == LightType.Directional);
            if (dir != null)
            {
                dir.enabled = true;
                dir.intensity = 0.02f;
                dir.shadows = LightShadows.Hard;
                dir.shadowStrength = 1f;
                dir.name = "DL_ShadowCaster_Only";
            }
            else Debug.LogWarning("[DarkLightGameplay] 场景里没有方向光，场景阴影将不可用");

            var cache = new Dictionary<Material, Material>();
            int renderers = 0, slots = 0;
            foreach (var r in Object.FindObjectsOfType<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || m.shader == shader) continue;
                    if (!m.shader.name.Contains("Universal Render Pipeline/Lit")) continue; // 发光/自定义 shader 保留
                    if (!cache.TryGetValue(m, out var conv))
                    {
                        conv = EnsureSceneMaterial(m, shader);
                        cache[m] = conv;
                    }
                    mats[i] = conv;
                    changed = true;
                    slots++;
                }
                if (changed) { r.sharedMaterials = mats; renderers++; }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log($"[DarkLightGameplay] {System.IO.Path.GetFileName(scenePath)}：场景材质换 {slots} 个槽位 / {renderers} 个对象，转换 {cache.Count} 个材质（已保存）");
        }

        private static Material EnsureSceneMaterial(Material src, Shader shader)
        {
            const string dir = "Assets/Art/Materials/DarkLight_Scene";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/Art/Materials", "DarkLight_Scene");

            string path = $"{dir}/{src.name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = src.name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;

            if (src.HasProperty("_BaseMap"))
            {
                var tex = src.GetTexture("_BaseMap");
                if (tex != null) mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", src.GetTextureScale("_BaseMap"));
                mat.SetTextureOffset("_BaseMap", src.GetTextureOffset("_BaseMap"));
            }
            if (src.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", src.GetColor("_BaseColor"));
            mat.SetFloat("_ShadowStrength", 1f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        [MenuItem("Tools/SWORD/渲染实验室/敌人模板改用 darklight 材质")]
        public static void ApplyEnemyTemplates()
        {
            var enemyMat = AssetDatabase.LoadAssetAtPath<Material>(EnemyMatPath);
            if (enemyMat == null) { Debug.LogError("[DarkLightGameplay] 缺少 DarkLight_Game_Enemy.mat"); return; }

            var paths = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => System.IO.Path.GetFileName(p).StartsWith("Enemy"))
                .OrderBy(p => p)
                .ToArray();

            int touched = 0, totalRenderers = 0;
            foreach (var path in paths)
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                int changed = 0;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name.Contains("Eye")) continue;   // 发光眼保留
                    if (r.sharedMaterials.Length > 0 && r.sharedMaterials.All(m => m == enemyMat)) continue;
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = enemyMat;
                    r.sharedMaterials = mats;
                    changed++;
                }
                if (changed > 0)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    touched++;
                    totalRenderers += changed;
                    Debug.Log($"[DarkLightGameplay] 模板 {System.IO.Path.GetFileName(path)}：换 {changed} 处");
                }
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[DarkLightGameplay] 敌人模板完成：{touched}/{paths.Length} 个预制体、共 {totalRenderers} 处 Renderer");
        }

        public static void ApplyTo(string scenePath)
        {
            var playerMat = AssetDatabase.LoadAssetAtPath<Material>(PlayerMatPath);
            var enemyMat = AssetDatabase.LoadAssetAtPath<Material>(EnemyMatPath);
            if (playerMat == null || enemyMat == null)
            {
                Debug.LogError("[DarkLightGameplay] 缺少 DarkLight_Game_Player/Enemy 材质");
                return;
            }

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            // ① 全局光/顶光关掉，环境压到近黑
            int disabled = 0;
            foreach (var l in Object.FindObjectsOfType<Light>(true))
            {
                if (l.type == LightType.Directional || l.name == "Light_Fill")
                {
                    if (l.enabled) { l.enabled = false; disabled++; }
                }
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.015f, 0.017f, 0.025f);

            var player = Object.FindObjectOfType<PlayerController>();
            var enemies = Object.FindObjectsOfType<EnemyBase>(true);
            if (player == null) { Debug.LogError($"[DarkLightGameplay] {scenePath} 里没有 PlayerController"); return; }

            // ② 非均匀点光：玩家两盏（强暖带阴影 + 弱冷），敌人各一盏（橙红系、高度/强度交错、不投阴影控开销）
            var p = player.transform.position;
            EnsurePointLight("DL_PlayerKey", new Vector3(p.x + 1.6f, p.y + 2.0f, p.z - 1.4f),
                new Color(1.0f, 0.94f, 0.82f), 7.5f, 6.5f, LightShadows.Soft);
            EnsurePointLight("DL_PlayerRim", new Vector3(p.x - 2.2f, p.y + 1.4f, p.z + 2.0f),
                new Color(0.35f, 0.55f, 1.0f), 1.6f, 5.0f, LightShadows.None);

            for (int i = 0; i < enemies.Length; i++)
            {
                var e = enemies[i].transform.position;
                EnsurePointLight("DL_Enemy" + i,
                    new Vector3(e.x + (i % 2 == 0 ? 1.2f : -1.4f), e.y + 1.6f + 0.5f * (i % 3), e.z - 1.2f),
                    new Color(0.95f, 0.55f + 0.1f * (i % 3), 0.35f), 2.4f - 0.3f * (i % 4), 4.5f, LightShadows.None);
            }

            // ③ 换材质：玩家只换实体（保留青色面罩），敌人只换实体（保留发光眼）
            int pc = 0, ec = 0;
            foreach (var r in player.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.Contains("Visor")) continue;
                var mats = new Material[r.sharedMaterials.Length];
                for (int k = 0; k < mats.Length; k++) mats[k] = playerMat;
                r.sharedMaterials = mats;
                pc++;
            }
            foreach (var e in enemies)
            {
                foreach (var r in e.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name.Contains("Eye")) continue;
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int k = 0; k < mats.Length; k++) mats[k] = enemyMat;
                    r.sharedMaterials = mats;
                    ec++;
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            RegisterEditMap(scenePath, enemies.Length);
            Debug.Log($"[DarkLightGameplay] 已写入 {scenePath}：禁用灯 {disabled} 盏、点光 {2 + enemies.Length} 盏、玩家材质 {pc} 处、敌人材质 {ec} 处（已保存）");
        }

        private static void EnsurePointLight(string name, Vector3 pos, Color color, float intensity, float range, LightShadows shadows)
        {
            var go = GameObject.Find(name);
            if (go == null) go = new GameObject(name);
            go.transform.position = pos;

            var l = go.GetComponent<Light>();
            if (l == null) l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = shadows;
            l.enabled = true;
            EditorUtility.SetDirty(go);
        }

        private static void RegisterEditMap(string scenePath, int enemyCount)
        {
            var map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) return;
            var module = map.modules.FirstOrDefault(m => m.moduleName == "渲染风格");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "渲染风格", color = new Color(0.55f, 0.45f, 1f, 1f) };
                map.modules.Add(module);
            }
            string title = "darklight 实机布光（" + System.IO.Path.GetFileNameWithoutExtension(scenePath) + "）";
            if (module.entries.Any(e => e.title == title)) return;
            module.entries.Add(new EditMapEntry
            {
                title = title,
                description = $"darklight 实机版：无全局光/顶光，玩家 + {enemyCount} 个敌人由 DL_* 点光塑形；玩家珍珠白、敌人红两级",
                editHint = "打开场景，选中 DL_PlayerKey / DL_PlayerRim / DL_Enemy* 调位置强度；材质在 Assets/Art/Materials/DarkLight_Game_*.mat",
                kind = EditMapEntryKind.SceneObject,
                scenePath = scenePath,
                objectPath = "DL_PlayerKey",
            });
            EditorUtility.SetDirty(map);
        }
    }
}
