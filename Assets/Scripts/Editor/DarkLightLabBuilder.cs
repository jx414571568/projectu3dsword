using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Sword.Editor
{
    /// <summary>
    /// darklight 角色渲染实验室（RENDER-001 试验档）：
    /// 在独立场景里并排摆三具同模载体——变体 A（二分）/ 变体 B（色阶分离）/ URP Lit 对照，
    /// 用固定主光 + 弱补光 + 暗色地台复现「硬光影 + 二分 + 色阶分离」的验收条件，
    /// 并可从相机直接渲染对比图到 screenshots/darklight/。
    /// 只写 Assets/Scenes/Debug/DarkLightLab.unity 与 DarkLight_* 材质，不触碰正式关卡。
    /// </summary>
    public static class DarkLightLabBuilder
    {
        private const string ScenePath = "Assets/Scenes/Debug/DarkLightLab.unity";
        private const string MaterialDir = "Assets/Art/Materials";
        private const string CaptureDir = "screenshots/darklight";
        private const string KylePrefabPath = "Assets/UnityTechnologies/SpaceRobotKyle/Prefabs/RobotKyle.prefab";
        private const string KyleTexturePath = "Assets/UnityTechnologies/SpaceRobotKyle/Textures/KyleRobot_BaseMap.png";

        private const string ShaderA = "Sword/DarkLight/CharacterA";
        private const string ShaderB = "Sword/DarkLight/CharacterB";
        private const string ShaderC = "Sword/DarkLight/CharacterC";

        private static readonly int[] CaptureWidths = { 1280, 1920 };

        [MenuItem("Tools/SWORD/渲染实验室/生成 DarkLight 实验室（幂等）")]
        public static void BuildMenu()
        {
            Build();
            Capture();
        }

        /// <summary>batchmode 入口：生成场景 + 出图；任一步失败退出码 1。</summary>
        public static void BatchBuildAndCapture()
        {
            bool ok = Build();
            if (!ok)
            {
                Debug.LogError("[DarkLightLab] 场景生成失败——退出码 1");
                EditorApplication.Exit(1);
                return;
            }
            ok = Capture();
            EditorApplication.Exit(ok ? 0 : 1);
        }

        // ============================== 场景 ==============================

        public static bool Build()
        {
            Shader shaderA = Shader.Find(ShaderA);
            Shader shaderB = Shader.Find(ShaderB);
            Shader shaderC = Shader.Find(ShaderC);
            if (shaderA == null)
            {
                Debug.LogError($"[DarkLightLab] 找不到 Shader {ShaderA}（编译失败或未导入）");
                return false;
            }
            if (shaderB == null)
            {
                Debug.LogError($"[DarkLightLab] 找不到 Shader {ShaderB}（编译失败或未导入）");
                return false;
            }
            if (shaderC == null)
            {
                Debug.LogError($"[DarkLightLab] 找不到 Shader {ShaderC}（编译失败或未导入）");
                return false;
            }

            GameObject kylePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KylePrefabPath);
            if (kylePrefab == null)
            {
                Debug.LogError($"[DarkLightLab] 载体模型缺失：{KylePrefabPath}");
                return false;
            }

            EnsureFolder("Assets/Scenes/Debug");
            EnsureFolder(MaterialDir);

            Material matA = EnsureCharacterMaterial("DarkLight_CharacterA", shaderA, isStepped: false);
            Material matB = EnsureCharacterMaterial("DarkLight_CharacterB", shaderB, isStepped: true);
            Material matC = EnsureFlatMaterial(shaderC);
            Material matLit = EnsureLitReferenceMaterial();
            Material matFloor = EnsureFloorMaterial();
            Material matBackdrop = EnsureBackdropMaterial();

            // 场景：空场景起步，避免与用户正在编辑的场景互相污染
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.020f, 0.022f, 0.032f);
            RenderSettings.fog = false;

            // 地台：深灰，负责承载角色的硬投影
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Floor";
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.transform.localScale = new Vector3(26f, 0.1f, 16f);
            floor.GetComponent<Renderer>().sharedMaterial = matFloor;

            // 背景挡板：竖向渐变（世界 Y），给剪影一个明确但不抢戏的明度底
            var backdrop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backdrop.name = "Backdrop";
            backdrop.transform.position = new Vector3(0f, 4f, 7.5f);
            backdrop.transform.localScale = new Vector3(30f, 9f, 0.2f);
            backdrop.GetComponent<Renderer>().sharedMaterial = matBackdrop;

            // 四具载体：统一模型、统一朝向，只有着色模型不同
            // 顺序 = 二分 A / 色阶 B / 融合两色平涂 C / 连续光照对照
            float spacing = 2.2f;
            var a = SpawnCarrier(kylePrefab, "Carrier_A_Threshold", new Vector3(-spacing * 1.5f, 0f, 0f), matA);
            var b = SpawnCarrier(kylePrefab, "Carrier_B_Stepped", new Vector3(-spacing * 0.5f, 0f, 0f), matB);
            var c = SpawnCarrier(kylePrefab, "Carrier_C_Flat", new Vector3(spacing * 0.5f, 0f, 0f), matC);
            var d = SpawnCarrier(kylePrefab, "Carrier_D_Ref", new Vector3(spacing * 1.5f, 0f, 0f), matLit);

            // 主光：侧上，唯一决定二分的灯，硬阴影
            var keyGo = new GameObject("KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1f, 0.96f, 0.90f);
            key.intensity = 1.35f;
            key.shadows = LightShadows.Hard;      // 硬光影：不接受软阴影过滤
            key.shadowStrength = 1f;
            keyGo.transform.rotation = Quaternion.Euler(36f, -30f, 0f);

            // 补光：刻意打开，用来验证「额外光不参与二分、界线位置不变」
            var fillGo = new GameObject("FillLight_ShouldNotWarpBands");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.color = new Color(0.45f, 0.58f, 1f);
            fill.intensity = 0.35f;
            fill.range = 7f;
            fill.shadows = LightShadows.None;
            fillGo.transform.position = new Vector3(1.6f, 2.4f, -2.2f);

            // 相机：平视略低，四具并排与地面投影同时入画
            var camGo = new GameObject("LabCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.025f, 0.04f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            cam.allowHDR = true;
            camGo.transform.position = new Vector3(0f, 1.60f, -9.0f);
            camGo.transform.LookAt(new Vector3(0f, 1.02f, 0f));

            var light = new GameObject("AmbientNote");
            light.transform.SetParent(camGo.transform, false);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterEditMap(matA, matB, matC);
            Debug.Log($"[DarkLightLab] 场景已生成：{ScenePath}（A={a.name} / B={b.name} / C={c.name} / 对照={d.name}）");
            return true;
        }

        /// <summary>编辑地图登记（CODELY.md 原则 6）：Shader / 材质 / 实验室场景 / 规格文档。</summary>
        private static void RegisterEditMap(Material matA, Material matB, Material matC)
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) { Debug.LogWarning("[DarkLightLab] 未找到 EditMapCatalog——跳过登记"); return; }

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "渲染风格");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "渲染风格", color = new Color(0.55f, 0.45f, 1f, 1f) };
                map.modules.Add(module);
            }

            void AddAsset(string title, string description, string hint, UnityEngine.Object asset)
            {
                if (asset == null) return;
                if (module.entries.Any(e => e.title == title)) return; // 幂等：按 title 合并
                module.entries.Add(new EditMapEntry
                {
                    title = title, description = description, editHint = hint,
                    kind = EditMapEntryKind.Asset, assetRef = asset,
                });
            }

            void AddDoc(string title, string description, string hint, string documentPath)
            {
                if (module.entries.Any(e => e.title == title)) return;
                module.entries.Add(new EditMapEntry
                {
                    title = title, description = description, editHint = hint,
                    kind = EditMapEntryKind.Document, documentPath = documentPath,
                });
            }

            AddDoc("darklight 渲染规格（RENDER-001）", "硬光影 + 二分上色 + 色阶分离的参数表、角色/场景隔离边界与验收口径",
                "docs/art-specs/RENDER-001.md", "docs/art-specs/RENDER-001.md");
            AddAsset("darklight Shader A（二分）", "主光阈值二分 + 独立暗部色 + 硬阴影；角色向场景投射阴影",
                "改 _ShadeThreshold / _ShadeSoftness / _ShadeColor；Shader 源码 Assets/Art/Shaders/DarkLight_CharacterA.shader",
                AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/DarkLight_CharacterA.shader"));
            AddAsset("darklight Shader B（色阶分离）", "N·L 量化成 2~4 阶 + 三阶独立色；阴影强制落最低阶",
                "改 _StepCount / _StepEdge / _Level0~2Color；Shader 源码 Assets/Art/Shaders/DarkLight_CharacterB.shader",
                AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/DarkLight_CharacterB.shader"));
            AddAsset("darklight 二分材质", "变体 A 的试验材质（挂 Kyle 载体）",
                "材质参数即主要编辑接口；场景 DarkLightLab 的 Carrier_A_Threshold",
                matA);
            AddAsset("darklight 色阶材质", "变体 B 的试验材质（挂 Kyle 载体）",
                "材质参数即主要编辑接口；场景 DarkLightLab 的 Carrier_B_Stepped",
                matB);
            AddAsset("darklight 融合 Shader C（两色平涂）", "融合 A/B：明部与暗部各一块纯色，块内零亮度差；贴图/高光/边缘光/环境全部不参与",
                "改 _LitColor / _ShadeColor / _ShadeThreshold；_TextureInfluence 保持 0 才是纯平涂",
                AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/DarkLight_CharacterC.shader"));
            AddAsset("darklight 融合材质 C", "变体 C 的试验材质（两色平涂，挂 Kyle 载体）",
                "材质参数即主要编辑接口；场景 DarkLightLab 的 Carrier_C_Flat",
                matC);
            AddAsset("darklight 渲染实验室场景", "四载体并排：二分 / 色阶分离 / 两色平涂 / 连续光照对照，固定主光 + 弱补光 + 暗地台",
                "打开 Assets/Scenes/Debug/DarkLightLab.unity；菜单 Tools→SWORD 渲染实验室 可重建并出图",
                AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath));

            EditorUtility.SetDirty(map);
        }

        private static GameObject SpawnCarrier(GameObject prefab, string name, Vector3 position, Material material)
        {
            var go = (GameObject)Object.Instantiate(prefab);
            go.name = name;
            go.transform.position = position;
            go.transform.rotation = Quaternion.identity;

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = material;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;   // 角色投影是两套规格唯一接口
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            foreach (var anim in go.GetComponentsInChildren<Animator>(true))
                anim.enabled = false;   // 取静态姿态，便于同帧对比

            AlignFeetToGround(go, 0f);
            return go;
        }

        private static void AlignFeetToGround(GameObject go, float groundY)
        {
            bool first = true;
            Bounds bounds = default;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (first) { bounds = r.bounds; first = false; }
                else bounds.Encapsulate(r.bounds);
            }
            if (first) return;
            go.transform.position += Vector3.up * (groundY - bounds.min.y);
        }

        private static Material EnsureCharacterMaterial(string assetName, Shader shader, bool isStepped)
        {
            string path = $"{MaterialDir}/{assetName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = assetName };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(KyleTexturePath);
            TrySetTexture(mat, "_BaseMap", tex);

            TrySetColor(mat, "_BaseColor", Color.white);
            TrySetFloat(mat, "_ShadeThreshold", 0.35f);
            TrySetFloat(mat, "_ShadeSoftness", 0.008f);
            TrySetColor(mat, "_ShadeColor", new Color(0.40f, 0.34f, 0.62f, 1f));
            TrySetFloat(mat, "_ShadowStrength", 1f);
            TrySetColor(mat, "_AmbientColor", new Color(0.16f, 0.18f, 0.28f, 1f));
            TrySetFloat(mat, "_AmbientIntensity", 0.18f);
            TrySetColor(mat, "_SpecColor", new Color(1f, 0.97f, 0.92f, 1f));
            TrySetFloat(mat, "_SpecThreshold", 0.985f);
            TrySetFloat(mat, "_SpecSoftness", 0.02f);
            TrySetFloat(mat, "_SpecIntensity", 0.55f);

            // 边缘光 + 描边：darklight 的轮廓信号，暗部也能读出体积与剪影
            TrySetColor(mat, "_RimColor", new Color(0.42f, 0.62f, 0.98f, 1f));
            TrySetFloat(mat, "_RimThreshold", 0.74f);
            TrySetFloat(mat, "_RimPower", 2.2f);
            TrySetFloat(mat, "_RimIntensity", 0.40f);
            TrySetColor(mat, "_OutlineColor", new Color(0.012f, 0.012f, 0.024f, 1f));
            TrySetFloat(mat, "_OutlineWidth", 0.0022f);

            // 色阶分离变体：三段独立色，明度差拉开，保证一眼能数出阶
            TrySetFloat(mat, "_StepCount", 3f);
            TrySetFloat(mat, "_StepEdge", 0f);
            TrySetColor(mat, "_Level0Color", new Color(0.22f, 0.18f, 0.38f, 1f));
            TrySetColor(mat, "_Level1Color", new Color(0.74f, 0.46f, 0.62f, 1f));
            TrySetColor(mat, "_Level2Color", new Color(0.99f, 0.93f, 0.86f, 1f));
            TrySetFloat(mat, "_ShadowStepOverride", 1f);

            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>
        /// 融合变体 C 的材质：只要两个纯色（明部/暗部），
        /// _TextureInfluence 固定 0 —— 明部内任何贴图明暗都不允许出现（用户 2026-12-04 明确要求）。
        /// </summary>
        private static Material EnsureFlatMaterial(Shader shader)
        {
            const string path = MaterialDir + "/DarkLight_CharacterC.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = "DarkLight_CharacterC" };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;

            TrySetColor(mat, "_LitColor", new Color(0.92f, 0.90f, 0.87f, 1f));
            TrySetColor(mat, "_ShadeColor", new Color(0.11f, 0.11f, 0.18f, 1f));
            TrySetFloat(mat, "_ShadeThreshold", 0.35f);
            TrySetFloat(mat, "_ShadeSoftness", 0.006f);
            TrySetFloat(mat, "_ShadowStrength", 1f);
            TrySetFloat(mat, "_TextureInfluence", 0f);   // 0 = 明暗两块各自完全同色
            TrySetColor(mat, "_OutlineColor", new Color(0.012f, 0.012f, 0.024f, 1f));
            TrySetFloat(mat, "_OutlineWidth", 0.0022f);

            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>
        /// 对照组材质：走自建 ReferenceSmooth（连续光照 + 连续阴影），
        /// 不用 URP 内置 Lit——空实验室场景里内置 Lit 会渲染成纯白，对照失去意义。
        /// </summary>
        private static Material EnsureLitReferenceMaterial()
        {
            string path = $"{MaterialDir}/DarkLight_LitReference.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Sword/DarkLight/ReferenceSmooth");
            if (shader == null)
            {
                Debug.LogError("[DarkLightLab] 找不到 Shader Sword/DarkLight/ReferenceSmooth");
                return null;
            }
            if (mat == null)
            {
                mat = new Material(shader) { name = "DarkLight_LitReference" };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(KyleTexturePath);
            TrySetTexture(mat, "_BaseMap", tex);
            TrySetColor(mat, "_BaseColor", Color.white);
            TrySetColor(mat, "_AmbientColor", new Color(0.06f, 0.07f, 0.10f, 1f));
            TrySetFloat(mat, "_AmbientIntensity", 0.25f);
            TrySetFloat(mat, "_SpecPower", 28f);
            TrySetFloat(mat, "_SpecIntensity", 0.35f);
            TrySetFloat(mat, "_ShadowStrength", 1f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>地台材质：自建 LabFloor（暗色 + 硬边接收角色投影），不用内置 Lit。</summary>
        private static Material EnsureFloorMaterial()
        {
            string path = $"{MaterialDir}/DarkLight_Floor.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Sword/DarkLight/LabFloor");
            if (shader == null)
            {
                Debug.LogError("[DarkLightLab] 找不到 Shader Sword/DarkLight/LabFloor");
                return null;
            }
            if (mat == null)
            {
                mat = new Material(shader) { name = "DarkLight_Floor" };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;

            // 工程是 Gamma 色彩空间：这里的颜色基本等于最终显示的 sRGB 值，别按线性空间的心算去给
            TrySetColor(mat, "_Color", new Color(0.22f, 0.22f, 0.24f, 1f));
            TrySetFloat(mat, "_ShadowMultiplier", 0.10f);
            TrySetFloat(mat, "_ShadowCut", 0.5f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>背景材质：世界 Y 方向竖向渐变，给角色剪影一个明确的明度底。</summary>
        private static Material EnsureBackdropMaterial()
        {
            string path = $"{MaterialDir}/DarkLight_Backdrop.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Sword/DarkLight/LabBackdrop");
            if (shader == null)
            {
                Debug.LogError("[DarkLightLab] 找不到 Shader Sword/DarkLight/LabBackdrop");
                return null;
            }
            if (mat == null)
            {
                mat = new Material(shader) { name = "DarkLight_Backdrop" };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;

            TrySetColor(mat, "_BottomColor", new Color(0.040f, 0.043f, 0.058f, 1f));
            TrySetColor(mat, "_TopColor", new Color(0.115f, 0.122f, 0.160f, 1f));
            TrySetFloat(mat, "_BottomY", -1.0f);
            TrySetFloat(mat, "_TopY", 5.0f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        // ============================== 出图 ==============================

        private static readonly string[] CarrierNames = { "Carrier_A_Threshold", "Carrier_B_Stepped", "Carrier_C_Flat", "Carrier_D_Ref" };

        /// <summary>特写分镜只保留被拍的那具载体，避免相邻角色入画穿帮。
        /// 必须传入预先缓存的引用——GameObject.Find 找不到已隐藏对象，用名字重找会把后续分镜全部弄空。</summary>
        private static void ApplyShotVisibility(string shotName, GameObject[] carriers)
        {
            int only = -1;
            if (shotName.StartsWith("01_")) only = 0;
            else if (shotName.StartsWith("02_")) only = 1;
            else if (shotName.StartsWith("03_") || shotName.StartsWith("05_")) only = 2;
            else if (shotName.StartsWith("04_")) only = 3;

            for (int i = 0; i < carriers.Length; i++)
                if (carriers[i] != null) carriers[i].SetActive(only < 0 || only == i);
        }

        /// <summary>从实验室相机渲染对比图：一张合照 + 每个载体的特写。</summary>
        public static bool Capture()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                Debug.LogError($"[DarkLightLab] 场景不存在，无法出图：{ScenePath}");
                return false;
            }

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Camera cam = Object.FindObjectOfType<Camera>();
            if (cam == null)
            {
                Debug.LogError("[DarkLightLab] 场景里找不到相机");
                return false;
            }

            string outDir = Path.Combine(Directory.GetCurrentDirectory(), CaptureDir);
            Directory.CreateDirectory(outDir);

            // 先缓存载体引用：一旦被隐藏，GameObject.Find 就找不回来了
            var carriers = new GameObject[CarrierNames.Length];
            for (int i = 0; i < CarrierNames.Length; i++) carriers[i] = GameObject.Find(CarrierNames[i]);

            var shots = new (string name, Vector3 pos, Vector3 look)[]
            {
                ("00_overview", new Vector3(0f, 1.60f, -9.0f), new Vector3(0f, 1.02f, 0f)),
                ("01_variantA_threshold", new Vector3(-2.62f, 1.06f, -4.05f), new Vector3(-3.30f, 0.86f, 0f)),
                ("02_variantB_stepped", new Vector3(-0.42f, 1.06f, -4.05f), new Vector3(-1.10f, 0.86f, 0f)),
                ("03_variantC_flat", new Vector3(1.78f, 1.06f, -4.05f), new Vector3(1.10f, 0.86f, 0f)),
                ("04_reference_smooth", new Vector3(3.98f, 1.06f, -4.05f), new Vector3(3.30f, 0.86f, 0f)),
                ("05_variantC_closeup", new Vector3(0.72f, 1.12f, -1.70f), new Vector3(1.10f, 1.12f, 0f)),
            };

            int width = CaptureWidths[1];
            int height = Mathf.RoundToInt(width * 9f / 16f);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            rt.Create();

            // linear=true：ReadPixels 后由 EncodeToPNG 做 linear→sRGB 编码，
            // 否则线性值会被直接当 8-bit 写出，截图整体比 GameView 暗一档
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false, true);
            try
            {
                cam.targetTexture = rt;
                foreach (var shot in shots)
                {
                    ApplyShotVisibility(shot.name, carriers);
                    cam.transform.position = shot.pos;
                    cam.transform.LookAt(shot.look);
                    cam.Render();   // batchmode 下主动渲染一帧

                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    ApplyGammaFix(tex);

                    string file = Path.Combine(outDir, $"{shot.name}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Debug.Log($"[DarkLightLab] 已出图 {file}");
                }
            }
            finally
            {
                ApplyShotVisibility("00_overview", carriers);   // 拍完恢复三具载体，场景打开时是完整状态
                cam.targetTexture = null;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }

            AssetDatabase.Refresh();
            Debug.Log($"[DarkLightLab] 出图完成：{outDir}");
            return true;
        }

        // ============================== 黑玩家配色（白环境） ==============================

        private const string PaletteScenePath = "Assets/Scenes/Debug/DarkLightPalette.unity";
        private const string PaletteCaptureDir = "screenshots/darklight/palette";

        [MenuItem("Tools/SWORD/渲染实验室/生成 darklight 黑玩家配色（白环境）")]
        public static void BuildPaletteMenu()
        {
            if (BuildPalette()) CapturePalette();
        }

        /// <summary>
        /// Superhot 读法的一组：白环境 + 黑玩家。取项目 Mat_SH_Black 的实际颜色
        /// (0.055,0.055,0.060) 作为明部，暗部压到近黑冷调，验证 darklight 在项目色板下是否成立。
        /// </summary>
        public static bool BuildPalette()
        {
            Shader shaderA = Shader.Find(ShaderA);
            Shader shaderC = Shader.Find(ShaderC);
            Shader shaderRef = Shader.Find("Sword/DarkLight/ReferenceSmooth");
            Shader shaderFloor = Shader.Find("Sword/DarkLight/LabFloor");
            Shader shaderBack = Shader.Find("Sword/DarkLight/LabBackdrop");
            if (shaderA == null || shaderC == null || shaderRef == null || shaderFloor == null || shaderBack == null)
            {
                Debug.LogError("[DarkLightPalette] 缺少 darklight Shader（编译失败或未导入）");
                return false;
            }

            GameObject kyle = AssetDatabase.LoadAssetAtPath<GameObject>(KylePrefabPath);
            if (kyle == null)
            {
                Debug.LogError($"[DarkLightPalette] 载体模型缺失：{KylePrefabPath}");
                return false;
            }

            EnsureFolder("Assets/Scenes/Debug");
            EnsureFolder(MaterialDir);

            Color playerBlack = new Color(0.055f, 0.055f, 0.060f, 1f);   // = Mat_SH_Black
            Color playerShade = new Color(0.012f, 0.013f, 0.022f, 1f);   // 近黑冷调

            Material flatBlack = EnsurePaletteMaterial("DarkLight_Pal_Flat", shaderC, m =>
            {
                TrySetColor(m, "_LitColor", playerBlack);
                TrySetColor(m, "_ShadeColor", playerShade);
                TrySetFloat(m, "_ShadeThreshold", 0.35f);
                TrySetFloat(m, "_ShadeSoftness", 0.006f);
                TrySetFloat(m, "_ShadowStrength", 1f);
                TrySetFloat(m, "_TextureInfluence", 0f);
                TrySetColor(m, "_OutlineColor", new Color(0.86f, 0.86f, 0.88f, 1f)); // 白环境里描边要亮
                TrySetFloat(m, "_OutlineWidth", 0.0028f);
            });

            Material thresholdBlack = EnsurePaletteMaterial("DarkLight_Pal_Threshold", shaderA, m =>
            {
                TrySetColor(m, "_BaseColor", playerBlack);
                TrySetFloat(m, "_ShadeThreshold", 0.35f);
                TrySetFloat(m, "_ShadeSoftness", 0.008f);
                TrySetColor(m, "_ShadeColor", new Color(0.20f, 0.20f, 0.38f, 1f));
                TrySetFloat(m, "_ShadowStrength", 1f);
                TrySetFloat(m, "_AmbientIntensity", 0.35f);
                TrySetFloat(m, "_SpecIntensity", 0f);
                TrySetFloat(m, "_RimIntensity", 0f);
                TrySetColor(m, "_OutlineColor", new Color(0.86f, 0.86f, 0.88f, 1f));
                TrySetFloat(m, "_OutlineWidth", 0.0028f);
            });

            Material refBlack = EnsurePaletteMaterial("DarkLight_Pal_Ref", shaderRef, m =>
            {
                TrySetColor(m, "_BaseColor", playerBlack);
                TrySetColor(m, "_AmbientColor", new Color(0.30f, 0.31f, 0.34f, 1f));
                TrySetFloat(m, "_AmbientIntensity", 1.0f);
                TrySetFloat(m, "_SpecIntensity", 0.15f);
                TrySetFloat(m, "_SpecPower", 24f);
                TrySetFloat(m, "_ShadowStrength", 1f);
            });

            Material floor = EnsurePaletteMaterial("DarkLight_Pal_Floor", shaderFloor, m =>
            {
                TrySetColor(m, "_Color", new Color(0.88f, 0.88f, 0.89f, 1f));
                TrySetFloat(m, "_ShadowMultiplier", 0.38f);
                TrySetFloat(m, "_ShadowCut", 0.5f);
            });

            Material back = EnsurePaletteMaterial("DarkLight_Pal_Backdrop", shaderBack, m =>
            {
                TrySetColor(m, "_BottomColor", new Color(0.72f, 0.72f, 0.74f, 1f));
                TrySetColor(m, "_TopColor", new Color(0.95f, 0.95f, 0.96f, 1f));
                TrySetFloat(m, "_BottomY", -1.0f);
                TrySetFloat(m, "_TopY", 5.0f);
            });

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.37f);   // 白环境的漫反射
            RenderSettings.fog = false;

            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Floor";
            ground.transform.position = new Vector3(0f, -0.05f, 0f);
            ground.transform.localScale = new Vector3(26f, 0.1f, 16f);
            ground.GetComponent<Renderer>().sharedMaterial = floor;

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Backdrop";
            wall.transform.position = new Vector3(0f, 4f, 7.5f);
            wall.transform.localScale = new Vector3(30f, 9f, 0.2f);
            wall.GetComponent<Renderer>().sharedMaterial = back;

            float spacing = 2.2f;
            SpawnCarrier(kyle, "Carrier_Pal_Flat", new Vector3(-spacing, 0f, 0f), flatBlack);
            SpawnCarrier(kyle, "Carrier_Pal_Threshold", new Vector3(0f, 0f, 0f), thresholdBlack);
            SpawnCarrier(kyle, "Carrier_Pal_Ref", new Vector3(spacing, 0f, 0f), refBlack);

            var keyGo = new GameObject("KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1f, 0.98f, 0.94f);
            key.intensity = 1.15f;
            key.shadows = LightShadows.Hard;
            key.shadowStrength = 1f;
            keyGo.transform.rotation = Quaternion.Euler(34f, -28f, 0f);

            var camGo = new GameObject("PaletteCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.85f, 0.85f, 0.87f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            cam.allowHDR = true;
            camGo.transform.position = new Vector3(0f, 1.55f, -7.6f);
            camGo.transform.LookAt(new Vector3(0f, 1.02f, 0f));

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, PaletteScenePath);
            RegisterPaletteEditMap(flatBlack);
            Debug.Log($"[DarkLightPalette] 场景已生成：{PaletteScenePath}");
            return true;
        }

        /// <summary>白环境黑玩家的出图：合照 + 平涂全身 + 平涂近景（近景只留平涂载体）。</summary>
        public static bool CapturePalette()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(PaletteScenePath) == null)
            {
                Debug.LogError($"[DarkLightPalette] 场景不存在：{PaletteScenePath}");
                return false;
            }

            EditorSceneManager.OpenScene(PaletteScenePath, OpenSceneMode.Single);
            Camera cam = Object.FindObjectOfType<Camera>();
            if (cam == null) { Debug.LogError("[DarkLightPalette] 场景里找不到相机"); return false; }

            string outDir = Path.Combine(Directory.GetCurrentDirectory(), PaletteCaptureDir);
            Directory.CreateDirectory(outDir);

            var names = new[] { "Carrier_Pal_Flat", "Carrier_Pal_Threshold", "Carrier_Pal_Ref" };
            var carriers = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++) carriers[i] = GameObject.Find(names[i]);

            var shots = new (string name, int only, Vector3 pos, Vector3 look)[]
            {
                ("00_overview_white_env", -1, new Vector3(0f, 1.55f, -7.6f), new Vector3(0f, 1.02f, 0f)),
                ("01_flat_black_full", 0, new Vector3(-2.62f, 1.06f, -4.05f), new Vector3(-2.20f, 0.86f, 0f)),
                ("02_flat_black_closeup", 0, new Vector3(-2.25f, 1.12f, -1.70f), new Vector3(-2.20f, 1.12f, 0f)),
                ("03_threshold_black_full", 1, new Vector3(-0.42f, 1.06f, -4.05f), new Vector3(0f, 0.86f, 0f)),
            };

            int width = CaptureWidths[1];
            int height = Mathf.RoundToInt(width * 9f / 16f);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false, true);
            try
            {
                cam.targetTexture = rt;
                foreach (var shot in shots)
                {
                    for (int i = 0; i < carriers.Length; i++)
                        if (carriers[i] != null) carriers[i].SetActive(shot.only < 0 || shot.only == i);

                    cam.transform.position = shot.pos;
                    cam.transform.LookAt(shot.look);
                    cam.Render();

                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    ApplyGammaFix(tex);

                    string file = Path.Combine(outDir, $"{shot.name}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Debug.Log($"[DarkLightPalette] 已出图 {file}");
                }
            }
            finally
            {
                for (int i = 0; i < carriers.Length; i++)
                    if (carriers[i] != null) carriers[i].SetActive(true);
                cam.targetTexture = null;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }

            AssetDatabase.Refresh();
            Debug.Log($"[DarkLightPalette] 出图完成：{outDir}");
            return true;
        }

        private static Material EnsurePaletteMaterial(string assetName, Shader shader, System.Action<Material> setup)
        {
            string path = $"{MaterialDir}/{assetName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = assetName };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;
            setup(mat);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        private static void RegisterPaletteEditMap(Material flatBlack)
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) return;
            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "渲染风格");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "渲染风格", color = new Color(0.55f, 0.45f, 1f, 1f) };
                map.modules.Add(module);
            }
            const string title = "darklight 黑玩家配色（白环境）";
            if (module.entries.Any(e => e.title == title)) return;
            module.entries.Add(new EditMapEntry
            {
                title = title,
                description = "Superhot 读法：白环境 + 黑玩家(0.055,0.055,0.060)；平涂/二分/连续对照三具",
                editHint = "打开 Assets/Scenes/Debug/DarkLightPalette.unity；菜单 Tools→SWORD 渲染实验室→黑玩家配色",
                kind = EditMapEntryKind.Asset,
                assetRef = AssetDatabase.LoadAssetAtPath<SceneAsset>(PaletteScenePath),
            });
            EditorUtility.SetDirty(map);
        }

        // ============================== 工具 ==============================

        /// <summary>
        /// 工程是 Linear 色彩空间，但 Camera.Render + ReadPixels 拿到的仍是线性值，
        /// EncodeToPNG 不会再编码 → 截图比 GameView 暗一档（黑玩家的明暗两级会糊成一片）。
        /// 这里手动补 linear→sRGB，让截图与编辑器观感一致。
        /// </summary>
        private static void ApplyGammaFix(Texture2D tex)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return;
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                px[i].r = ToSrgbByte(px[i].r);
                px[i].g = ToSrgbByte(px[i].g);
                px[i].b = ToSrgbByte(px[i].b);
            }
            tex.SetPixels32(px);
            tex.Apply();
        }

        private static byte ToSrgbByte(byte v)
        {
            float linear = v / 255f;
            float srgb = linear <= 0.0031308f ? linear * 12.92f : 1.055f * Mathf.Pow(linear, 1f / 2.4f) - 0.055f;
            return (byte)Mathf.Clamp(Mathf.RoundToInt(srgb * 255f), 0, 255);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void TrySetFloat(Material m, string prop, float value)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, value);
        }

        private static void TrySetColor(Material m, string prop, Color value)
        {
            if (m.HasProperty(prop)) m.SetColor(prop, value);
        }

        private static void TrySetTexture(Material m, string prop, Texture value)
        {
            if (value != null && m.HasProperty(prop)) m.SetTexture(prop, value);
        }
    }
}
