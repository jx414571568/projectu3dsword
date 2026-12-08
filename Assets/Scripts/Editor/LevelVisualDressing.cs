using System.Collections.Generic;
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
    /// 第一关环境视觉装饰层（2026-11-26 定向：8-bit 多层级后景 + 电路细线地板 + 精工工业装饰）。
    /// 只服务 Campaign_L01：
    /// - 中景塔群：贴墙外侧的高塔/机柜（露出墙顶一截 —— 相机俯视 60°，墙高 3.4，只有高出墙的体块可见）；
    /// - 远景楼群：再外扩一圈的矮像素楼（第二层天际线）；
    /// - 墙内装饰：终端屏、角部数据柱、墙脚与墙顶数据总线、地面主走线；
    /// - 地板替换为 Cyber_CircuitFloor（稀疏电路走线，不动共享 Cyber_Floor）。
    /// 幂等：重建时先销毁 Env_Dressing 根与同名网格资产，结果由固定种子决定，可反复执行。
    /// 不创建任何 Collider，不参与战斗/射线的阻挡。
    /// </summary>
    public static class LevelVisualDressing
    {
        private const string ScenePath = "Assets/Scenes/Levels/Campaign_L01.unity";
        private const string RootName = "Env_Dressing";
        private const string MeshDir = "Assets/Art/Meshes/Environment";
        private const string MatDir = "Assets/Art/Materials";

        private const int Seed = 20261126;

        // ---- 竞技场内表面（与 CampaignAssetGenerator 的墙体一一对应；贴装饰用） ----
        private const float InX_West = -23.97f;   // Wall_W 内表面 x=-24
        private const float InX_East = 19.97f;    // Wall_E 内表面 x=20
        private const float InZ_South = -7.97f;   // Wall_S 内表面 z=-8
        private const float InZ_NorthWestWing = 7.97f;  // Wall_N_WestWing 内表面 z=8
        private const float InZ_NorthNorthWing = 23.97f; // Wall_N_NorthWing 内表面 z=24
        private const float InX_NorthWingEast = -7.97f;  // Wall_E_NorthWing 内表面 x=-8

        // ---- 竞技场外墙表面（塔群起点；墙厚 1） ----
        private const float OutZ_South = -9.0f;
        private const float OutZ_NorthWestWing = 9.0f;
        private const float OutZ_NorthNorthWing = 25.0f;
        private const float OutX_East = 21.0f;
        private const float OutX_West = -25.0f;
        private const float OutX_NorthWingEast = -8.0f;  // 北竖翼东墙外表面 x=-8（墙外是 +X 方向！）

        private const float WallHeight = 3.4f;
        private const float WallCenterY = WallHeight * 0.5f;

        [MenuItem("Tools/SWORD/关卡视觉/重建第一关装饰层（Campaign_L01）")]
        public static void Rebuild()
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogError($"[SWORD 关卡视觉] 找不到场景 {ScenePath}");
                return;
            }

            Scene scene = EditorSceneManager.GetSceneByPath(ScenePath);
            bool wasOpen = scene.IsValid() && scene.isLoaded;
            if (!wasOpen) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);

            try
            {
                Material circuitFloor = EnsureCircuitFloorMaterial();
                Material midTower = EnsurePixelBlockMaterial("Env_MidTower", new Color(0.018f, 0.023f, 0.030f, 1f),
                    new Color(0.24f, 0.41f, 0.45f, 1f), 0.60f, new Color(0.32f, 0.54f, 0.58f, 1f), 6f, 0.09f, 0.34f,
                    34f, 96f, 0f);
                Material farBlock = EnsurePixelBlockMaterial("Env_FarBlock", new Color(0.016f, 0.021f, 0.027f, 1f),
                    new Color(0.22f, 0.39f, 0.43f, 1f), 0.58f, new Color(0.30f, 0.50f, 0.54f, 1f), 4f, 0.06f, 0.32f,
                    40f, 104f, 0f);
                Material wallPanel = EnsurePixelBlockMaterial("Env_WallPanel", new Color(0.014f, 0.018f, 0.024f, 1f),
                    new Color(0.40f, 0.68f, 0.72f, 1f), 1.10f, new Color(0.62f, 0.92f, 0.96f, 1f), 10f, 0.30f, 1.05f,
                    120f, 200f, 0.10f);
                Material traceMat = EnsureFlatGlowMaterial("Env_GroundTrace", new Color(0.20f, 0.46f, 0.50f, 1f), 0.9f);
                Material wallMat = EnsureCyberDigitalMaterial("Cyber_WallL01",
                    new Color(0.013f, 0.017f, 0.022f, 1f), new Color(0.22f, 0.40f, 0.46f, 1f), 0.42f, 0f);
                Material cuttablePanel = EnsureCuttablePanelMaterial("Cyber_CuttableL01");
                Material wallTrim = EnsurePixelBlockMaterial("Env_WallTrim", new Color(0.012f, 0.016f, 0.021f, 1f),
                    new Color(0.30f, 0.50f, 0.54f, 1f), 0.55f, new Color(0.30f, 0.50f, 0.54f, 1f), 4f, 0f, 0f,
                    30f, 95f, 0f);

                // ---- 清理旧装饰根 ----
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.name == RootName) Object.DestroyImmediate(root);
                }

                GameObject envRoot = new GameObject(RootName);
                envRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                System.Random rng = new System.Random(Seed);
                var mid = new MeshBuilder();
                var far = new MeshBuilder();
                var panels = new MeshBuilder();
                var traces = new MeshBuilder();
                var trims = new MeshBuilder();

                BuildMidTowers(mid, rng);
                BuildFarBlocks(far, rng);
                BuildWallPanels(panels, rng);
                BuildGroundAndWallTraces(traces);
                BuildWallTrims(trims, rng);

                BuildMeshObject(envRoot.transform, "Env_MidTowers", mid, midTower);
                BuildMeshObject(envRoot.transform, "Env_FarBlocks", far, farBlock);
                BuildMeshObject(envRoot.transform, "Env_WallDeco", panels, wallPanel);
                BuildMeshObject(envRoot.transform, "Env_Traces", traces, traceMat);
                BuildMeshObject(envRoot.transform, "Env_WallTrims", trims, wallTrim);

                // ---- 地板/墙体换成本关专用材质（只改 Campaign_L01，不动共享 Cyber_Floor/Cyber_Wall） ----
                int floorReplaced = 0;
                int wallReplaced = 0;
                int cuttableReplaced = 0;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.name != "Sandbox_Arena") continue;
                    foreach (Transform child in root.transform)
                    {
                        var mr = child.GetComponent<MeshRenderer>();
                        if (mr == null) continue;
                        if (child.name.StartsWith("Arena_Floor"))
                        {
                            mr.sharedMaterial = circuitFloor;
                            floorReplaced++;
                        }
                        else if (child.name.StartsWith("Wall_") || child.name.StartsWith("Cover_"))
                        {
                            mr.sharedMaterial = wallMat;
                            wallReplaced++;
                        }
                        else if (mr.sharedMaterial != null
                                 && (mr.sharedMaterial.name == "Cyber_Cuttable" || mr.sharedMaterial.name == "Cyber_CuttableL01"))
                        {
                            // 可斩物换成「黑体 + 品红细切边」新材质（碎片/切片继承 renderer 材质，自动跟随）
                            mr.sharedMaterial = cuttablePanel;
                            cuttableReplaced++;
                        }
                    }
                }

                SceneManager.MoveGameObjectToScene(envRoot, scene);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();
                RegisterEditMap();
                Debug.Log($"[SWORD 关卡视觉] Campaign_L01 装饰层已重建：中景塔 {mid.BoxCount} 块 / 远景 {far.BoxCount} 块 / " +
                          $"墙饰 {panels.BoxCount} 块 / 墙体线条 {trims.BoxCount} 块 / 走线 {traces.BoxCount} 段 / " +
                          $"地板替换 {floorReplaced} 块 / 墙体替换 {wallReplaced} 块 / 可斩物替换 {cuttableReplaced} 块");
            }
            finally
            {
                if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
            }
        }

        // ================================ 中景：贴墙高塔群 ================================

        private static void BuildMidTowers(MeshBuilder mb, System.Random rng)
        {
            // 离墙 4~8m、体量瘦高（宽 1.2~2.0）：俯视下顶面小、立面大，读作"塔"而不是"平台"；
            // 高度压到露出墙顶 1~3m —— 只做墙顶之上的天际线，不与场内地板抢视觉。
            // 北侧主景（相机画面上方）：西翼北墙外 + 北竖翼北墙外
            RunAlongX(mb, rng, -30f, 21.5f, OutZ_NorthWestWing, +1f,
                1.2f, 2.0f, 1.3f, 2.2f, 4.2f, 6.6f, 2.4f, 4.6f, 0.04f, 4.0f, 8.0f);
            RunAlongX(mb, rng, -29f, -5.5f, OutZ_NorthNorthWing, +1f,
                1.2f, 2.0f, 1.3f, 2.2f, 4.4f, 6.8f, 2.4f, 4.6f, 0.02f, 4.0f, 8.0f);
            // 东侧（玩家在东端时出现在画面右缘；高度再压一档）
            RunAlongZ(mb, rng, -9.5f, 12f, OutX_East, +1f,
                1.2f, 1.9f, 1.3f, 2.1f, 4.2f, 5.8f, 2.4f, 4.6f, -0.04f, 4.0f, 7.0f);
            // 西侧（出生点就在西端：外推更远、压低，避免开场压迫感）
            RunAlongZ(mb, rng, -9.5f, 23f, OutX_West, -1f,
                1.2f, 2.0f, 1.3f, 2.2f, 4.2f, 5.8f, 2.6f, 4.8f, 0f, 5.0f, 9.0f);
        }

        /// <summary>
        /// L 型场地守卫：塔群/远景不得落进可游玩区域——西翼 x∈[-24,20] z∈[-8,8]，
        /// 北竖翼 x∈[-24,-8] z∈[8,24]。RunAlongX 沿 x 排布时某段会穿过北竖翼内部，必须跳过。
        /// </summary>
        private static bool InsideArena(float cx, float cz, float sizeX, float sizeZ, float margin = 0.6f)
        {
            float x0 = cx - sizeX * 0.5f - margin;
            float x1 = cx + sizeX * 0.5f + margin;
            float z0 = cz - sizeZ * 0.5f - margin;
            float z1 = cz + sizeZ * 0.5f + margin;
            bool westWing = x1 > -24f && x0 < 20f && z1 > -8f && z0 < 8f;
            bool northWing = x1 > -24f && x0 < -8f && z1 > 8f && z0 < 24f;
            return westWing || northWing;
        }

        // ================================ 远景：外围矮像素楼群 ================================

        private static void BuildFarBlocks(MeshBuilder mb, System.Random rng)
        {
            // 更外一圈：体量更矮、体块更碎，形成第二层剪影（8-bit 城市的天际线纵深）
            RunAlongX(mb, rng, -44f, 26f, 17.5f, +1f,
                2.0f, 4.6f, 1.6f, 3.4f, 2.6f, 5.4f, 1.8f, 4.2f, -0.10f, 3.0f, 9.0f);
            RunAlongX(mb, rng, -42f, -2f, 33f, +1f,
                2.2f, 5.0f, 1.8f, 3.6f, 2.8f, 5.6f, 2.0f, 4.6f, -0.12f, 2.5f, 8.0f);
            RunAlongZ(mb, rng, -18f, 22f, 33f, +1f,
                2.2f, 4.8f, 1.8f, 3.4f, 2.6f, 5.2f, 2.0f, 4.4f, -0.12f, 2.5f, 8.0f);
            RunAlongZ(mb, rng, -18f, 30f, -37f, -1f,
                2.2f, 4.8f, 1.8f, 3.4f, 2.6f, 5.2f, 2.0f, 4.4f, -0.12f, 2.5f, 8.0f);
        }

        // ================================ 墙内：终端屏 / 角柱 ================================

        private static void BuildWallPanels(MeshBuilder mb, System.Random rng)
        {
            // 俯视 60° 下竖直墙面板只能看到一条薄边，所以墙饰主体改为「地面终端台」：
            // 矮箱 + 顶面亮窗点阵，沿墙脚内侧排布 —— 俯视下完整可读，构成黑客终端语汇。
            const float tw = 1.7f;    // 沿墙长度
            const float th = 0.36f;   // 台高
            const float td = 0.95f;   // 进深
            const float gap = 6.4f;   // 间隔（稀疏，不铺满）
            const float inset = 0.62f; // 距墙内表面

            RunTerminalsX(mb, rng, -21f, 17.5f, InZ_South + inset, tw, th, td, gap);
            RunTerminalsX(mb, rng, -5.5f, 18.5f, InZ_NorthWestWing - inset, tw, th, td, gap);
            RunTerminalsX(mb, rng, -22.5f, -9.5f, InZ_NorthNorthWing - inset, tw, th, td, gap);
            RunTerminalsZ(mb, rng, -6.5f, 22.5f, InX_West + inset, tw, th, td, gap);
            RunTerminalsZ(mb, rng, -6.5f, 6.5f, InX_East - inset, tw, th, td, gap);
            RunTerminalsZ(mb, rng, 9.5f, 22.5f, InX_NorthWingEast + inset, tw, th, td, gap);

            // 角部数据柱（高到墙顶，作为界面的竖向锚点）
            float[] cornersX = { InX_West, InX_East, InX_West, InX_NorthWingEast, InX_NorthWingEast, InX_West };
            float[] cornersZ = { InZ_South, InZ_South, InZ_NorthNorthWing, InZ_NorthNorthWing, InZ_NorthWestWing, InZ_NorthWestWing };
            for (int i = 0; i < cornersX.Length; i++)
            {
                float insetX = cornersX[i] > 0f ? -0.34f : 0.34f;
                float insetZ = cornersZ[i] > 0f ? -0.34f : 0.34f;
                mb.AddBox(new Vector3(cornersX[i] + insetX, WallHeight * 0.5f, cornersZ[i] + insetZ),
                    new Vector3(0.52f, WallHeight, 0.52f), 0.85f, 0.35f + 0.2f * i);
            }

            // 前景层：贴墙脚的管线桥架（断续短梁 + 支柱，高 0.55）——
            // 俯视画面靠近墙脚的一条工业带，给近景提供细节层次；无碰撞、不挡视线。
            RunPipeRackX(mb, -22.5f, 18.5f, InZ_South + 0.30f);
            RunPipeRackX(mb, -6.5f, 18.5f, InZ_NorthWestWing - 0.30f);
            RunPipeRackZ(mb, -7.5f, 6.5f, InX_East - 0.30f);
            RunPipeRackZ(mb, -7.5f, 23f, InX_West + 0.30f);
        }

        private static void RunPipeRackX(MeshBuilder mb, float xStart, float xEnd, float z)
        {
            const float seg = 4.0f;
            const float gap = 2.2f;
            for (float x = xStart; x + seg <= xEnd; x += seg + gap)
            {
                float cx = x + seg * 0.5f;
                // 桥架主梁（悬空 0.55）
                mb.AddBox(new Vector3(cx, 0.55f, z), new Vector3(seg, 0.16f, 0.18f), 0.9f, 0.41f);
                // 两端支柱
                mb.AddBox(new Vector3(x + 0.14f, 0.275f, z), new Vector3(0.14f, 0.55f, 0.14f), 0.8f, 0.52f);
                mb.AddBox(new Vector3(x + seg - 0.14f, 0.275f, z), new Vector3(0.14f, 0.55f, 0.14f), 0.8f, 0.63f);
            }
        }

        private static void RunPipeRackZ(MeshBuilder mb, float zStart, float zEnd, float x)
        {
            const float seg = 4.0f;
            const float gap = 2.2f;
            for (float z = zStart; z + seg <= zEnd; z += seg + gap)
            {
                float cz = z + seg * 0.5f;
                mb.AddBox(new Vector3(x, 0.55f, cz), new Vector3(0.18f, 0.16f, seg), 0.9f, 0.41f);
                mb.AddBox(new Vector3(x, 0.275f, z + 0.14f), new Vector3(0.14f, 0.55f, 0.14f), 0.8f, 0.52f);
                mb.AddBox(new Vector3(x, 0.275f, z + seg - 0.14f), new Vector3(0.14f, 0.55f, 0.14f), 0.8f, 0.63f);
            }
        }

        private static void RunTerminalsX(MeshBuilder mb, System.Random rng, float xStart, float xEnd, float z, float w, float h, float d, float gap)
        {
            float x = xStart;
            while (x + w <= xEnd)
            {
                float seed = (float)rng.NextDouble();
                mb.AddBox(new Vector3(x + w * 0.5f, h * 0.5f, z), new Vector3(w, h, d), 0.95f, seed);
                // 台面小凸起（终端顶部指示灯块）
                mb.AddBox(new Vector3(x + w * 0.5f, h + 0.06f, z), new Vector3(0.28f, 0.12f, 0.28f), 1.25f, seed + 0.29f);
                x += w + gap;
            }
        }

        private static void RunTerminalsZ(MeshBuilder mb, System.Random rng, float zStart, float zEnd, float x, float w, float h, float d, float gap)
        {
            float z = zStart;
            while (z + w <= zEnd)
            {
                float seed = (float)rng.NextDouble();
                mb.AddBox(new Vector3(x, h * 0.5f, z + w * 0.5f), new Vector3(d, h, w), 0.95f, seed);
                mb.AddBox(new Vector3(x, h + 0.06f, z + w * 0.5f), new Vector3(0.28f, 0.12f, 0.28f), 1.25f, seed + 0.29f);
                z += w + gap;
            }
        }

        // ================================ 地面 / 墙顶数据总线 ================================

        private static void BuildGroundAndWallTraces(MeshBuilder mb)
        {
            // 地面主走线：沿动线断续（宽 0.055、厚 0.006，压在 y=0 地面之上）
            DashedLineX(mb, -22f, 17f, -6.3f, 0.055f);
            DashedLineX(mb, -22f, 17f, 5.0f, 0.055f);
            DashedLineZ(mb, 9f, 22f, -21.2f, 0.055f);
            DashedLineZ(mb, 9f, 22f, -10.4f, 0.055f);
            DashedLineX(mb, -21.2f, -10.4f, 20.6f, 0.05f);

            // 墙脚总线（贴墙内脚；朝内偏移 0.18）
            DashedWallLineX(mb, -23.6f, 19.6f, InZ_South + 0.12f);
            DashedWallLineX(mb, -5.6f, 19.6f, InZ_NorthWestWing - 0.12f);
            DashedWallLineX(mb, -23.6f, -8.4f, InZ_NorthNorthWing - 0.12f);
            DashedWallLineZ(mb, -6.6f, 22.6f, InX_West + 0.12f);
            DashedWallLineZ(mb, -6.6f, 6.6f, InX_East - 0.12f);
            DashedWallLineZ(mb, 9.4f, 22.6f, InX_NorthWingEast + 0.12f);

            // 墙顶断续细线（定义墙体轮廓，不抢视觉）
            DashedTopLineX(mb, -23.5f, 19.5f, -8.5f);
            DashedTopLineX(mb, -7.5f, 19.5f, 8.5f);
            DashedTopLineX(mb, -23.5f, -8.5f, 24.5f);
            DashedTopLineZ(mb, -7.5f, 24.5f, -24.5f);
            DashedTopLineZ(mb, -7.5f, 8.5f, 20.5f);
            DashedTopLineZ(mb, 8.5f, 24.5f, -8.5f);
        }

        private static void DashedLineX(MeshBuilder mb, float xStart, float xEnd, float z, float width)
        {
            const float seg = 2.4f;
            const float gap = 1.1f;
            for (float x = xStart; x + seg <= xEnd; x += seg + gap)
                mb.AddBox(new Vector3(x + seg * 0.5f, 0.006f, z), new Vector3(seg, 0.006f, width), 1f, 0.5f);
        }

        private static void DashedLineZ(MeshBuilder mb, float zStart, float zEnd, float x, float width)
        {
            const float seg = 2.4f;
            const float gap = 1.1f;
            for (float z = zStart; z + seg <= zEnd; z += seg + gap)
                mb.AddBox(new Vector3(x, 0.006f, z + seg * 0.5f), new Vector3(width, 0.006f, seg), 1f, 0.5f);
        }

        private static void DashedWallLineX(MeshBuilder mb, float xStart, float xEnd, float z)
        {
            const float seg = 1.9f;
            const float gap = 0.85f;
            for (float x = xStart; x + seg <= xEnd; x += seg + gap)
                mb.AddBox(new Vector3(x + seg * 0.5f, 0.010f, z), new Vector3(seg, 0.008f, 0.09f), 1f, 0.6f);
        }

        private static void DashedWallLineZ(MeshBuilder mb, float zStart, float zEnd, float x)
        {
            const float seg = 1.9f;
            const float gap = 0.85f;
            for (float z = zStart; z + seg <= zEnd; z += seg + gap)
                mb.AddBox(new Vector3(x, 0.010f, z + seg * 0.5f), new Vector3(0.09f, 0.008f, seg), 1f, 0.6f);
        }

        private static void DashedTopLineX(MeshBuilder mb, float xStart, float xEnd, float z)
        {
            const float seg = 2.2f;
            const float gap = 1.4f;
            for (float x = xStart; x + seg <= xEnd; x += seg + gap)
                mb.AddBox(new Vector3(x + seg * 0.5f, WallHeight + 0.012f, z), new Vector3(seg, 0.01f, 0.07f), 1f, 0.5f);
        }

        private static void DashedTopLineZ(MeshBuilder mb, float zStart, float zEnd, float x)
        {
            const float seg = 2.2f;
            const float gap = 1.4f;
            for (float z = zStart; z + seg <= zEnd; z += seg + gap)
                mb.AddBox(new Vector3(x, WallHeight + 0.012f, z + seg * 0.5f), new Vector3(0.07f, 0.01f, seg), 1f, 0.5f);
        }

        // ================================ 墙体板材节奏（压顶 / 竖缝 / 壁柱 / 踢脚） ================================

        private static void BuildWallTrims(MeshBuilder mb, System.Random rng)
        {
            // 六面墙各加一套板材装饰：把「一整块大墙」拆成有节奏的板材（无碰撞，不改墙体几何）
            TrimRunAlongX(mb, rng, -24.75f, 20.75f, -8.5f, +1f);   // Wall_S
            TrimRunAlongZ(mb, rng, -8.75f, 8.75f, 20.5f, -1f);     // Wall_E
            TrimRunAlongX(mb, rng, -8.125f, 20.625f, 8.5f, -1f);   // Wall_N_WestWing
            TrimRunAlongX(mb, rng, -24.75f, -7.25f, 24.5f, -1f);   // Wall_N_NorthWing
            TrimRunAlongZ(mb, rng, 7.25f, 24.75f, -8.5f, -1f);     // Wall_E_NorthWing（场地在 -X 一侧）
            TrimRunAlongZ(mb, rng, -8.75f, 24.75f, -24.5f, +1f);   // Wall_W
        }

        private static void TrimRunAlongX(MeshBuilder mb, System.Random rng, float x0, float x1, float wallZ, float innerSign)
        {
            float len = x1 - x0;
            if (len <= 0.6f) return;
            float cx = (x0 + x1) * 0.5f;
            float faceZ = wallZ + innerSign * 0.5f;

            // 压顶梁（略宽于墙厚，给墙一条明确的顶边）
            mb.AddBox(new Vector3(cx, WallHeight + 0.09f, wallZ), new Vector3(len, 0.18f, 1.14f), 0.9f, 0.21f);
            // 踢脚
            mb.AddBox(new Vector3(cx, 0.16f, faceZ + innerSign * 0.05f), new Vector3(len, 0.32f, 0.10f), 0.85f, 0.33f);
            // 竖向分缝（每 5.5m 一条，制造板材节奏）
            for (float x = x0 + 2.75f; x < x1 - 0.6f; x += 5.5f)
                mb.AddBox(new Vector3(x, WallHeight * 0.5f, faceZ + innerSign * 0.03f),
                    new Vector3(0.09f, WallHeight, 0.06f), 0.75f, 0.30f + (float)rng.NextDouble() * 0.2f);
            // 壁柱（每 11m）
            for (float x = x0 + 5.5f; x < x1 - 0.7f; x += 11f)
                mb.AddBox(new Vector3(x, WallHeight * 0.5f, faceZ + innerSign * 0.11f),
                    new Vector3(0.55f, WallHeight, 0.22f), 0.95f, 0.20f + (float)rng.NextDouble() * 0.2f);
        }

        private static void TrimRunAlongZ(MeshBuilder mb, System.Random rng, float z0, float z1, float wallX, float innerSign)
        {
            float len = z1 - z0;
            if (len <= 0.6f) return;
            float cz = (z0 + z1) * 0.5f;
            float faceX = wallX + innerSign * 0.5f;

            mb.AddBox(new Vector3(wallX, WallHeight + 0.09f, cz), new Vector3(1.14f, 0.18f, len), 0.9f, 0.21f);
            mb.AddBox(new Vector3(faceX + innerSign * 0.05f, 0.16f, cz), new Vector3(0.10f, 0.32f, len), 0.85f, 0.33f);
            for (float z = z0 + 2.75f; z < z1 - 0.6f; z += 5.5f)
                mb.AddBox(new Vector3(faceX + innerSign * 0.03f, WallHeight * 0.5f, z),
                    new Vector3(0.06f, WallHeight, 0.09f), 0.75f, 0.30f + (float)rng.NextDouble() * 0.2f);
            for (float z = z0 + 5.5f; z < z1 - 0.7f; z += 11f)
                mb.AddBox(new Vector3(faceX + innerSign * 0.11f, WallHeight * 0.5f, z),
                    new Vector3(0.22f, WallHeight, 0.55f), 0.95f, 0.20f + (float)rng.NextDouble() * 0.2f);
        }

        // ================================ 塔群排布 ================================

        private static void RunAlongX(MeshBuilder mb, System.Random rng, float xStart, float xEnd, float wallZ, float outwardSign,
            float minW, float maxW, float minD, float maxD, float minH, float maxH, float gapMin, float gapMax, float shadeBias,
            float offsetMin, float offsetMax)
        {
            float x = xStart;
            while (x < xEnd - minW)
            {
                float w = Quant(Next(rng, minW, maxW), 0.5f);
                float d = Quant(Next(rng, minD, maxD), 0.5f);
                float h = Quant(Next(rng, minH, maxH), 0.5f);
                float cz = wallZ + outwardSign * (d * 0.5f + Next(rng, offsetMin, offsetMax));
                float cx = x + w * 0.5f;
                if (!InsideArena(cx, cz, w, d)) AddTower(mb, rng, new Vector3(cx, 0f, cz), w, d, h, shadeBias);
                x += w + Next(rng, gapMin, gapMax);
            }
        }

        private static void RunAlongZ(MeshBuilder mb, System.Random rng, float zStart, float zEnd, float wallX, float outwardSign,
            float minW, float maxW, float minD, float maxD, float minH, float maxH, float gapMin, float gapMax, float shadeBias,
            float offsetMin, float offsetMax)
        {
            float z = zStart;
            while (z < zEnd - minW)
            {
                float w = Quant(Next(rng, minW, maxW), 0.5f);
                float d = Quant(Next(rng, minD, maxD), 0.5f);
                float h = Quant(Next(rng, minH, maxH), 0.5f);
                float cx = wallX + outwardSign * (d * 0.5f + Next(rng, offsetMin, offsetMax));
                float cz = z + w * 0.5f;
                if (!InsideArena(cx, cz, d, w)) AddTower(mb, rng, new Vector3(cx, 0f, cz), w, d, h, shadeBias);
                z += w + Next(rng, gapMin, gapMax);
            }
        }

        private static void AddTower(MeshBuilder mb, System.Random rng, Vector3 baseCenter, float w, float d, float h, float shadeBias)
        {
            float shade = Mathf.Clamp01(0.52f + (float)rng.NextDouble() * 0.42f + shadeBias);
            float seed = (float)rng.NextDouble();

            // 主体
            mb.AddBox(baseCenter + new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), shade, seed);

            // 顶部机械块（错台 —— 8-bit 堆叠感的来源）
            if (rng.NextDouble() < 0.82)
            {
                float h2 = Quant(Next(rng, 0.5f, 1.6f), 0.5f);
                mb.AddBox(baseCenter + new Vector3(0f, h + h2 * 0.5f, 0f),
                    new Vector3(Mathf.Max(0.4f, w * 0.62f), h2, Mathf.Max(0.4f, d * 0.62f)),
                    Mathf.Clamp01(shade + 0.16f), seed + 0.37f);
            }

            // 细天线（少数）
            if (rng.NextDouble() < 0.45)
            {
                float ah = Quant(Next(rng, 1.0f, 3.0f), 0.5f);
                mb.AddBox(baseCenter + new Vector3(w * 0.26f, h + ah * 0.5f, 0f), new Vector3(0.14f, ah, 0.14f), 1f, seed + 0.71f);
            }

            // 侧面竖管（工业感）
            if (rng.NextDouble() < 0.60)
            {
                float ph = Quant(h * Next(rng, 0.5f, 0.82f), 0.5f);
                mb.AddBox(baseCenter + new Vector3(-w * 0.5f - 0.14f, ph * 0.5f, d * 0.28f),
                    new Vector3(0.2f, ph, 0.2f), shade * 0.92f, seed + 0.53f);
            }
        }

        private static float Next(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        private static float Quant(float value, float step) => Mathf.Round(value / step) * step;

        // ================================ 网格构建 ================================

        private sealed class MeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<Color> colors = new List<Color>();
            private readonly List<int> tris = new List<int>();

            /// <summary>已加入的方块数量（日志用）。</summary>
            public int BoxCount { get; private set; }

            /// <summary>添加一个盒子；shade 写顶点色 r（明暗），seed 写 g（亮窗图案种子）。</summary>
            public void AddBox(Vector3 center, Vector3 size, float shade, float seed)
            {
                Vector3 h = size * 0.5f;
                BoxCount++;

                // 顶面更亮：俯视角下顶面是主要受光面，堆叠层次靠它（但克制，避免大块灰面）
                AddQuad(center + new Vector3(-h.x, h.y, -h.z), new Vector3(size.x, 0, 0), new Vector3(0, 0, size.z),
                    Vector3.up, shade * 1.08f, seed);
                // 底面最暗
                AddQuad(center + new Vector3(-h.x, -h.y, -h.z), new Vector3(size.x, 0, 0), new Vector3(0, 0, size.z),
                    Vector3.down, shade * 0.34f, seed);
                // 四个侧面
                AddQuad(center + new Vector3(-h.x, -h.y, -h.z), new Vector3(0, size.y, 0), new Vector3(size.x, 0, 0),
                    Vector3.back, shade * 0.72f, seed);
                AddQuad(center + new Vector3(-h.x, -h.y, h.z), new Vector3(size.x, 0, 0), new Vector3(0, size.y, 0),
                    Vector3.forward, shade * 0.80f, seed);
                AddQuad(center + new Vector3(-h.x, -h.y, -h.z), new Vector3(0, 0, size.z), new Vector3(0, size.y, 0),
                    Vector3.left, shade * 0.66f, seed);
                AddQuad(center + new Vector3(h.x, -h.y, -h.z), new Vector3(0, size.y, 0), new Vector3(0, 0, size.z),
                    Vector3.right, shade * 0.78f, seed);
            }

            private void AddQuad(Vector3 origin, Vector3 uAxis, Vector3 vAxis, Vector3 normal, float shade, float seed)
            {
                int i0 = verts.Count;
                verts.Add(origin);
                verts.Add(origin + uAxis);
                verts.Add(origin + uAxis + vAxis);
                verts.Add(origin + vAxis);
                for (int i = 0; i < 4; i++) normals.Add(normal);
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(0f, 1f));
                // r=明暗，g=图案种子（shader 用 g 做 hash，避免所有屏幕图案一致）
                Color c = new Color(Mathf.Clamp01(shade), Mathf.Clamp01(seed), 0f, 1f);
                for (int i = 0; i < 4; i++) colors.Add(c);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
            }

            public Mesh Build(string name)
            {
                Mesh mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(colors);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private static void BuildMeshObject(Transform parent, string name, MeshBuilder builder, Material material)
        {
            EnsureFolder(MeshDir);
            string assetPath = MeshDir + "/" + name + ".asset";
            AssetDatabase.DeleteAsset(assetPath);

            Mesh mesh = builder.Build(name);
            AssetDatabase.CreateAsset(mesh, assetPath);

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = mesh;
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        // ================================ 材质 ================================

        private static Material EnsureCircuitFloorMaterial()
        {
            var mat = EnsureMaterial("Cyber_CircuitFloor", "Sword/CircuitFloor");
            SetColor(mat, "_BaseCol", new Color(0.012f, 0.015f, 0.020f, 1f));
            SetColor(mat, "_LineCol", new Color(0.20f, 0.39f, 0.44f, 1f));
            SetFloat(mat, "_LineStrength", 0.70f);
            SetFloat(mat, "_TraceSpacing", 4.0f);
            SetFloat(mat, "_TraceWidth", 0.05f);
            SetFloat(mat, "_TraceCoverage", 0.62f);
            SetFloat(mat, "_SegmentLength", 4.5f);
            SetFloat(mat, "_SegmentDensity", 0.68f);
            SetFloat(mat, "_PadSpacing", 9.0f);
            SetFloat(mat, "_PadSize", 0.30f);
            SetFloat(mat, "_PadStrength", 1.10f);
            SetFloat(mat, "_PadChance", 0.50f);
            SetFloat(mat, "_JitterMain", 1.2f);
            SetFloat(mat, "_JitterBranch", 0.55f);
            SetFloat(mat, "_StaggerLength", 10.0f);
            SetFloat(mat, "_PulseStrength", 0.25f);
            SetFloat(mat, "_PulseSpeed", 0.10f);
            SetFloat(mat, "_PulseLane", 2f);
            SetFloat(mat, "_FadeStart", 26f);
            SetFloat(mat, "_FadeEnd", 95f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>第一关可斩物材质：黑体 + 品红细切边 + 表面接缝（2026-11-26 用户反馈整块品红太丑）。</summary>
        private static Material EnsureCuttablePanelMaterial(string name)
        {
            var mat = EnsureMaterial(name, "Sword/CuttablePanel");
            SetColor(mat, "_BaseCol", new Color(0.014f, 0.009f, 0.016f, 1f));
            SetColor(mat, "_EdgeCol", new Color(1.0f, 0.22f, 0.58f, 1f));
            SetFloat(mat, "_EdgeStrength", 0.78f);
            SetFloat(mat, "_EdgePixels", 1.3f);
            SetColor(mat, "_SeamCol", new Color(0.40f, 0.12f, 0.26f, 1f));
            SetFloat(mat, "_SeamStrength", 0.32f);
            SetFloat(mat, "_SeamCount", 3f);
            SetFloat(mat, "_TopBoost", 1.70f);
            SetFloat(mat, "_PulseAmount", 0.12f);
            SetFloat(mat, "_PulseSpeed", 1.4f);
            SetFloat(mat, "_FadeStart", 30f);
            SetFloat(mat, "_FadeEnd", 95f);
            SetColor(mat, "_FadeCol", new Color(0.012f, 0.015f, 0.020f, 1f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>本关专用墙体（Sword/CyberDigital 的拷贝参数）；共享 Cyber_Wall 保持不改。</summary>
        private static Material EnsureCyberDigitalMaterial(string name, Color baseCol, Color rimCol, float rimStrength, float sweepStrength)
        {
            var mat = EnsureMaterial(name, "Sword/CyberDigital");
            SetColor(mat, "_BaseCol", baseCol);
            SetColor(mat, "_RimCol", rimCol);
            SetFloat(mat, "_RimStrength", rimStrength);
            SetFloat(mat, "_RimPower", 3.6f);
            SetFloat(mat, "_PulseSpeed", 1.2f);
            SetFloat(mat, "_PulseAmount", 0.12f);
            SetFloat(mat, "_SweepStrength", sweepStrength);
            SetFloat(mat, "_SweepSpeed", 0.12f);
            SetFloat(mat, "_SweepScale", 0.02f);
            SetFloat(mat, "_SweepSharp", 6f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsurePixelBlockMaterial(string name, Color baseCol, Color lineCol, float lineStrength,
            Color windowCol, float windowGrid, float windowDensity, float windowStrength,
            float fadeStart, float fadeEnd, float scanStrength)
        {
            var mat = EnsureMaterial(name, "Sword/PixelBlock");
            SetColor(mat, "_BaseCol", baseCol);
            SetColor(mat, "_LineCol", lineCol);
            SetFloat(mat, "_LineStrength", lineStrength);
            SetFloat(mat, "_LinePixels", 1.0f);
            SetColor(mat, "_WindowCol", windowCol);
            SetFloat(mat, "_WindowGrid", windowGrid);
            SetFloat(mat, "_WindowDensity", windowDensity);
            SetFloat(mat, "_WindowStrength", windowStrength);
            SetFloat(mat, "_WindowInset", 0.14f);
            SetFloat(mat, "_ScanStrength", scanStrength);
            SetFloat(mat, "_ScanSpeed", 0.08f);
            SetFloat(mat, "_ScanDensity", 18f);
            SetFloat(mat, "_FadeStart", fadeStart);
            SetFloat(mat, "_FadeEnd", fadeEnd);
            SetColor(mat, "_FadeCol", new Color(0.024f, 0.028f, 0.036f, 1f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureFlatGlowMaterial(string name, Color color, float intensity)
        {
            var mat = EnsureMaterial(name, "Sword/FlatGlow");
            SetColor(mat, "_Color", color);
            SetFloat(mat, "_Intensity", intensity);
            SetFloat(mat, "_PulseAmount", 0f);
            SetFloat(mat, "_PulseSpeed", 0.6f);
            SetFloat(mat, "_FadeStart", 30f);
            SetFloat(mat, "_FadeEnd", 95f);
            SetColor(mat, "_FadeCol", new Color(0.0f, 0.0f, 0.0f, 1f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureMaterial(string name, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[SWORD 关卡视觉] 找不到着色器 {shaderName}（先让编辑器完成着色器导入）");
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            }

            string path = MatDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
        }

        private static void SetColor(Material mat, string property, Color value)
        {
            if (mat.HasProperty(property)) mat.SetColor(property, value);
        }

        private static void SetFloat(Material mat, string property, float value)
        {
            if (mat.HasProperty(property)) mat.SetFloat(property, value);
        }

        private static void EnsureFolder(string folder)
        {
            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        // ================================ EditMap 登记（CODELY.md 原则 6） ================================

        private static void RegisterEditMap()
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null)
            {
                Debug.LogWarning("[SWORD 关卡视觉] 未找到 EditMapCatalog——跳过登记");
                return;
            }

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "关卡视觉");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "关卡视觉", color = new Color(0.35f, 0.9f, 0.85f, 1f) };
                map.modules.Add(module);
            }

            void Add(string title, string description, string hint, EditMapEntryKind kind,
                Object asset, string scenePath = "", string objectPath = "")
            {
                if (module.entries.Any(e => e.title == title)) return; // 幂等：按 title 合并
                module.entries.Add(new EditMapEntry
                {
                    title = title, description = description, editHint = hint, kind = kind,
                    assetRef = asset, scenePath = scenePath, objectPath = objectPath,
                });
            }

            Add("第一关环境装饰层", "Env_Dressing：中景塔群 / 远景像素楼群 / 墙内终端台 / 管线桥架 / 墙脚与墙顶数据总线 / 墙体板材线条（合并网格，无碰撞）",
                $"重跑菜单 Tools/SWORD/关卡视觉/重建第一关装饰层（Campaign_L01）；布局常量在 {nameof(LevelVisualDressing)} 顶部",
                EditMapEntryKind.SceneObject, null, ScenePath, RootName);
            Add("第一关可斩物材质", "Cyber_CuttableL01：黑体 + 品红细切边 + 表面接缝（2026-11-26 替换原整块品红）",
                "切边颜色/强度、接缝条数、顶面提亮都在材质 Inspector；品红面积过大会抢视野",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Cyber_CuttableL01.mat"));
            Add("可斩构件着色器", "Sword/CuttablePanel：面 UV 像素切边 + 接缝 + 顶面提亮 + 呼吸",
                "Assets/Art/Shaders/CuttablePanel.shader",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/CuttablePanel.shader"));
            Add("墙体线条材质", "Env_WallTrim：墙顶压顶 / 竖缝 / 壁柱 / 踢脚（把整面大墙拆成板材节奏）",
                "分缝间距（5.5m）与壁柱间距（11m）在 LevelVisualDressing.BuildWallTrims 里",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Env_WallTrim.mat"));
            Add("电路地板材质", "Cyber_CircuitFloor：稀疏电路走线（4m 主干/支线）+ 过孔方块；只用于第一关两块地板",
                "线距/线宽/激活率/过孔密度/亮度全在材质 Inspector；改亮度过高会抢战斗视野",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Cyber_CircuitFloor.mat"));
            Add("中景塔材质", "Env_MidTower：贴墙塔群的基底/边缘线/亮窗点阵参数",
                "降低 _WindowStrength 或 _LineStrength 可进一步收敛远景存在感",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Env_MidTower.mat"));
            Add("远景楼群材质", "Env_FarBlock：外围第二层矮楼的更暗参数",
                "与中景塔共用 Sword/PixelBlock，仅数值不同",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Env_FarBlock.mat"));
            Add("终端台材质", "Env_WallPanel：墙脚终端台/角柱/管线桥架（亮窗点阵最密的一档）",
                "终端台顶面亮点密度在这里调",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Env_WallPanel.mat"));
            Add("地面总线材质", "Env_GroundTrace：地面主走线/墙脚总线/墙顶断续灯带",
                "亮度决定画面边缘的工业线条强度；过高会抢视野",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Env_GroundTrace.mat"));
            Add("第一关墙体材质", "Cyber_WallL01：第一关墙体/掩体专用拷贝（共享 Cyber_Wall 不动）",
                "底/轮廓色与强度在材质 Inspector；轮廓过亮会抢视野",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/Cyber_WallL01.mat"));
            Add("电路地板着色器", "Sword/CircuitFloor：主干连续 + 支线断段的电路走线 + 过孔 + 极弱数据脉冲",
                "Assets/Art/Shaders/CircuitFloor.shader",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/CircuitFloor.shader"));
            Add("像素方块着色器", "Sword/PixelBlock：面 UV 像素边线 + 量化亮窗点阵 + 距离淡出",
                "Assets/Art/Shaders/PixelBlock.shader",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/PixelBlock.shader"));
            Add("扁平发光着色器", "Sword/FlatGlow：地面/墙顶数据总线的纯色发光条",
                "Assets/Art/Shaders/FlatGlow.shader",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/FlatGlow.shader"));
            Add("装饰层生成器源码", "LevelVisualDressing：Campaign_L01 环境装饰的幂等重建入口",
                "Assets/Scripts/Editor/LevelVisualDressing.cs",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Editor/LevelVisualDressing.cs"));

            EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssets();
        }
    }
}
