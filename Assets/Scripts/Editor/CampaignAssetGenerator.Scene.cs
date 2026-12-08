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
        private static void BuildArenaGraph(CampaignGraph graph)
        {
            var config = EnsureArenaLevelConfig();
            var arena = new CampaignSandbox
            {
                id = ArenaSandboxId, displayName = "L 型竞技场", scenePath = CampaignScene,
                spawnPoint = new Vector3(-21.5f, 1f, 0f), spawnYaw = 90f, // 西端出生朝东
            };
            arena.stages.Add(new CampaignStage
            {
                id = EncounterStageId, displayName = "清场",
                objectives = { new CampaignObjective
                {
                    id = "obj-arena-clear", displayName = "清除全部敌人", kind = CampaignObjectiveKind.ClearEnemies, count = 1,
                } },
            });
            // 无出口：runner 完成 → campaignComplete → 回放结算

            var level = new CampaignLevel
            {
                id = ArenaLevelId, displayName = "L 型竞技场（第一关）", config = config, entrySandboxId = ArenaSandboxId,
            };
            level.sandboxes.Add(arena);

            graph.campaignId = CampaignId;
            graph.entryLevelId = ArenaLevelId;
            graph.levels.Add(level);
        }

        // ================================ 场景构建（文件复制法，母版永不被打开修改） ================================

        private static void BuildArenaContent(Scene scene)
        {
            GameObject FindRoot(string name)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name) return root;
                return null;
            }

            // ---- 1) 删除母版旧场景内容（模板已独立为预制体资产——全部战斗对象可删） ----
            string[] removeNames =
            {
                "Ground", "Wall_W", "Wall_E", "Wall_N", "Wall_S", "Wall_L_V", "Wall_L_H",
                "LWall_Cap_Wall_L_H", "LWall_Cap_Wall_L_V",
                "InnerWall_A", "InnerWall_B", "InnerWall_C",
                "Neon_W", "Neon_E", "Neon_N", "Neon_S",
                "NeonPillar_0", "NeonPillar_1", "NeonPillar_2", "NeonPillar_3",
                "RoomShell", "RoomProps", "FloorZone_Walkway", "FloorZone_WalkwayPad",
                "Crate_Fragile_0", "Crate_Fragile_1", "Crate_Fragile_2", "Crate_Fragile_3", "Crate_Fragile_4", "Crate_Fragile_5",
                "Crate_Hard_1", "Crate_Hard_2",
                "Enemy_Chaser_0", "Enemy_Chaser_1", "Enemy_Chaser_2", "Enemy_Chaser_3", "Enemy_Chaser_4",
                "Enemy_Turret_0", "Enemy_Turret_1", "Enemy_Turret_2",
                // 2026-11-29 防御：旧构建的容器根。删文件后重建若命中「编辑器仍持有同名内存场景」，
                // OpenScene 会复用旧场景——只清母版对象名会留下旧沙盒/波次/绑定，造成双份内容。
                "Sandbox_Arena", "Wave1", "Wave2", "Wave3", "Encounter",
                "StageBinding_Wave1", "StageBinding_Wave2", "StageBinding_Wave3", "StageBinding_Encounter",
                "Binding_Arena",
            };
            foreach (string name in removeNames)
            {
                GameObject go = FindRoot(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            // 灯具可能是根级也可能是 RoomProps 子级（随父已删）——残余的灯根一并清掉
            foreach (var root in scene.GetRootGameObjects().ToList())
                if (root.name.StartsWith("Lamp") || root.name.StartsWith("LampLight"))
                    UnityEngine.Object.DestroyImmediate(root);

            // ---- 2) 模板 = 独立预制体资产（2026-11-24 架构定稿）----
            GameObject chaserTpl = AssetDatabase.LoadAssetAtPath<GameObject>(ChaserPrefabPath);
            GameObject turretTpl = AssetDatabase.LoadAssetAtPath<GameObject>(TurretPrefabPath);
            GameObject panelTpl = AssetDatabase.LoadAssetAtPath<GameObject>(PanelPrefabPath);
            // 类型变体（2026-12-01）：缺失时对应波次会留空位——先跑 EnsureContentPrefabs 再重建内容
            GameObject sentryTpl = AssetDatabase.LoadAssetAtPath<GameObject>(SentryPrefabPath);
            GameObject bomberTpl = AssetDatabase.LoadAssetAtPath<GameObject>(BomberPrefabPath);
            GameObject hulkTpl = AssetDatabase.LoadAssetAtPath<GameObject>(HulkPrefabPath);
            GameObject siegeTpl = AssetDatabase.LoadAssetAtPath<GameObject>(SiegeTurretPrefabPath);
            GameObject barrelTpl = AssetDatabase.LoadAssetAtPath<GameObject>(ExplosiveCratePrefabPath);
            GameObject grateTpl = AssetDatabase.LoadAssetAtPath<GameObject>(GratePrefabPath);
            if (sentryTpl == null || bomberTpl == null || hulkTpl == null || siegeTpl == null
                || barrelTpl == null || grateTpl == null)
                Debug.LogWarning("[SWORD 战役资产] 有类型变体缺失——敌人/障碍会有空位（先跑一次生成再重建内容）");
            if (chaserTpl == null) Debug.LogWarning("[SWORD 战役资产] 追击者预制体缺失——波次敌人会有空位");
            if (turretTpl == null) Debug.LogWarning("[SWORD 战役资产] 炮台预制体缺失——波次会有空位");
            if (panelTpl == null) Debug.LogWarning("[SWORD 战役资产] 可斩面板预制体缺失——可斩物会有空位");

            Material floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Floor.mat");
            Material wallMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Wall.mat");
            Material cuttableMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Cuttable.mat");
            Material beaconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Beacon.mat");
            // 类型可读性（2026-12-01）：新障碍各自一条颜色读法，三色板内
            // 亮白轮廓 = 低矮结构（矮掩体，不可斩）、红顶 = 会炸（炸药箱）、白热边框 = 光栅（栏栅）
            Material whiteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_SH_White.mat");
            Material lowCoverMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_LowCover.mat");
            int layer = 0;

            // 相机与天空盒（2026-11-23 用户要求）：渐变暗灰天空盒 + 相机 Skybox 清理；找不到则回退纯色
            GameObject camRoot = FindRoot("Main Camera");
            Camera cam = camRoot != null ? camRoot.GetComponent<Camera>() : null;
            if (cam != null)
            {
                Material sky = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Sky.mat");
                if (sky != null)
                {
                    RenderSettings.skybox = sky; // 场景级天空盒（随场景保存）
                    cam.clearFlags = CameraClearFlags.Skybox;
                }
                else
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.045f, 0.048f, 0.055f, 1f);
                }
            }

            // 布局资产优先（2026-12-02 阶段2-3）：几何/障碍固化在 Prefab 里，生成器只实例化 + 刷敌。
            GameObject layoutPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArenaLaytoutPrefabPath);
            bool fromLayout = layoutPrefab != null;
            GameObject arenaRoot;
            if (fromLayout)
            {
                arenaRoot = UnityEngine.Object.Instantiate(layoutPrefab);
                arenaRoot.name = "Sandbox_Arena";
                arenaRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                arenaRoot = new GameObject("Sandbox_Arena");
                arenaRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            }

            // ---- 3) L 型地面（西横翼 + 北竖翼） ----
            if (!fromLayout)
            {
            MakeBox("Arena_Floor_West", arenaRoot, new Vector3(-2f, -0.5f, 0f), new Vector3(44f, 1f, 16f), floorMat, layer);
            MakeBox("Arena_Floor_North", arenaRoot, new Vector3(-16f, -0.5f, 16f), new Vector3(16f, 1f, 16f), floorMat, layer);

            // ---- 4) 外圈六面墙（唯一不可斩结构） ----
            void Wall(string name, Vector3 center, Vector3 along, float length)
            {
                Vector3 size = along == Vector3.right ? new Vector3(length, WallHeight, WallThick) : new Vector3(WallThick, WallHeight, length);
                MakeBox(name, arenaRoot, center, size, wallMat, layer);
            }
            // 西横翼：南墙 / 东墙 / 北墙（东段——西段是北竖翼的开口）
            Wall("Wall_S", new Vector3(-2f, WallHeight * 0.5f, -8.5f), Vector3.right, 45.5f);
            Wall("Wall_E", new Vector3(20.5f, WallHeight * 0.5f, 0f), Vector3.forward, 17.5f);
            Wall("Wall_N_WestWing", new Vector3(6.25f, WallHeight * 0.5f, 8.5f), Vector3.right, 28.75f); // x∈[-8,20.5]
            // 北竖翼：北墙 / 东墙；西墙贯通两翼
            Wall("Wall_N_NorthWing", new Vector3(-16f, WallHeight * 0.5f, 24.5f), Vector3.right, 17.5f);
            Wall("Wall_E_NorthWing", new Vector3(-8.5f, WallHeight * 0.5f, 16f), Vector3.forward, 17.5f);
            Wall("Wall_W", new Vector3(-24.5f, WallHeight * 0.5f, 8f), Vector3.forward, 33.5f); // z∈[-8.5,24.5]

            // ---- 5) 可斩物矩阵（全部克隆母版箱：Destructible + 网格一分为二免费继承） ----
            GameObject MakeCuttable(string name, Transform parent, Vector3 center, Vector3 size,
                GameObject template = null, Material overrideMat = null)
            {
                GameObject tpl = template != null ? template : panelTpl;
                if (tpl == null) return null;
                GameObject go = UnityEngine.Object.Instantiate(tpl);
                go.name = name;
                go.transform.SetParent(parent, true);
                go.transform.SetPositionAndRotation(center, Quaternion.identity);
                go.transform.localScale = size;
                go.SetActive(true);
                var r = go.GetComponent<Renderer>();
                Material mat = overrideMat != null ? overrideMat : cuttableMat;
                if (r != null && mat != null) r.sharedMaterial = mat;
                return go;
            }

            // 动线 C：南缘窄道（2026-11-29 二轮）——两端不再封盖（消除单出口死角），
            // 北侧一排短板全部 2.3u 拼段（长条一刀只能断一段，拼接后才能「一刀砍穿一排」）。
            float[] laneCx = { -20.5f, -14.5f, -8.5f, 3f, 9f, 15f };
            for (int i = 0; i < laneCx.Length; i++)
                for (int half = 0; half < 2; half++)
                    MakeCuttable($"Cut_LaneC_Panel_{i}_{half}", arenaRoot.transform,
                        new Vector3(laneCx[i] + (half == 0 ? -1.15f : 1.15f), 1.4f, -5.2f),
                        new Vector3(2.15f, 2.8f, 0.35f));

            // 动线 B：北竖翼（2026-11-29 二轮）——两道 2.6~2.8u 拼段墙，各留 3~8u 缺口。
            // 缺口保证「不破墙也能进」；拼段墙让破墙成为一条可一路砍穿的捷径。
            for (int i = 0; i < 4; i++)
                MakeCuttable($"Cut_NorthWall_0_{i}", arenaRoot.transform,
                    new Vector3(-22.1f + i * 3.0f, 1.4f, 13f), new Vector3(2.8f, 2.8f, 0.4f));
            for (int i = 0; i < 3; i++)
                MakeCuttable($"Cut_NorthWall_1_{i}", arenaRoot.transform,
                    new Vector3(-22.7f + i * 2.6f, 1.4f, 19.5f), new Vector3(2.5f, 2.8f, 0.4f));

            // 北翼入口双箱（破门 / 掩体二选一）
            MakeCuttable("Crate_Gate_0", arenaRoot.transform, new Vector3(-19.4f, 1.1f, 9.2f), new Vector3(1.7f, 2.2f, 1.7f));
            MakeCuttable("Crate_Gate_1", arenaRoot.transform, new Vector3(-12.6f, 1.1f, 9.2f), new Vector3(1.7f, 2.2f, 1.7f));

            // 动线 A：西翼主廊的柱阵（冲斩链的目标物与弹道遮挡）
            float[] pillarX = { -16f, -10f, -4f, 2f, 8f, 14f };
            for (int i = 0; i < pillarX.Length; i++)
                MakeCuttable($"Cut_Pillar_{i}", arenaRoot.transform,
                    new Vector3(pillarX[i], 1.5f, i % 2 == 0 ? -2.2f : 2.2f), new Vector3(1.1f, 3.0f, 1.1f));

            // ---- 5b) 掩体障碍（2026-11-26 用户：主关需要放障碍物） ----
            // 北侧硬掩体线（不可斩，纯遮挡/走位）：z=6 一条断续带，留出 7u 以上的通道缺口
            float[] coverX = { -18f, -8f, 3f, 13f };
            for (int i = 0; i < coverX.Length; i++)
                MakeBox($"Cover_N_{i}", arenaRoot, new Vector3(coverX[i], 1f, 6f),
                    new Vector3(3.4f, 2f, 0.9f), wallMat, layer);
            // 东端两段掩体（收束东侧推进面，别堵住 x>16 的回旋空间）
            MakeBox("Cover_E_0", arenaRoot, new Vector3(18.6f, 1f, -1.5f), new Vector3(0.9f, 2f, 3f), wallMat, layer);
            MakeBox("Cover_E_1", arenaRoot, new Vector3(18.6f, 1f, 3f), new Vector3(0.9f, 2f, 3f), wallMat, layer);
            // 中路可斩箱（掩体 + 冲斩踏板）：避开出生点/波次生成点，与柱阵错开
            MakeCuttable("Crate_Mid_0", arenaRoot.transform, new Vector3(-13f, 1.1f, -3.9f), new Vector3(1.8f, 2.2f, 1.5f));
            MakeCuttable("Crate_Mid_1", arenaRoot.transform, new Vector3(0f, 1.1f, 4f), new Vector3(1.8f, 2.2f, 1.5f));
            MakeCuttable("Crate_Mid_2", arenaRoot.transform, new Vector3(8f, 1.1f, -3.9f), new Vector3(1.8f, 2.2f, 1.5f));

            // ---- 5c) 障碍类型层（2026-12-01 用户要求「各种类型的阻挡物」）----
            // 三类新障碍各占用一条独立通道，读法互不重叠（对照 docs/04-AI-Obstacle-Params 的六开关）：
            //   矮掩体 = 挡人 + 挡视线，但刀线走得过去  → 隔掩体斩
            //   炸药箱 = 可斩 + 击破即爆               → 用环境换击杀
            //   可穿射栏栅 = 挡人 + 可斩，视线与子弹都穿 → 它在栅后开枪，你砍得到它
            GameObject MakeLowCover(string name, Vector3 center, Vector3 size)
            {
                // 暗底 + 亮白轮廓：与 2u 高的深色硬掩体区分开（矮、亮边 = 可以隔它斩）
                Material mat = lowCoverMat != null ? lowCoverMat : (whiteMat != null ? whiteMat : wallMat);
                GameObject go = MakeBox(name, arenaRoot, center, size, mat, layer);
                var obstacle = go.AddComponent<UnityEngine.AI.NavMeshObstacle>();
                obstacle.shape = UnityEngine.AI.NavMeshObstacleShape.Box;
                obstacle.size = Vector3.one; // 单位盒：世界尺寸由 localScale 决定（与预制体同款约定）
                obstacle.carving = true;
                obstacle.carvingMoveThreshold = 0.1f;
                return go;
            }
            // 1.0u 高：敌人视点在 0.9 被挡住；斩击刀线在 1.5 从上方掠过
            MakeLowCover("LowCover_W0", new Vector3(-15f, 0.5f, 1.3f), new Vector3(2.2f, 1f, 0.9f));
            MakeLowCover("LowCover_W1", new Vector3(11f, 0.5f, -1.2f), new Vector3(2.2f, 1f, 0.9f));
            // 北翼这块必须让开「切断墙东端 → 东墙」那条 3.2u 的窄走廊（2026-12-01 实测：
            // 原来放在 x≈-10.4 把那 3.2u 压到只剩 0.8u，NavMesh 直接断成南北两岛），
            // 所以挪到入口内袋西侧的开阔处——那里空间足够，仍然是一块「能隔它斩」的掩体。
            MakeLowCover("LowCover_N0", new Vector3(-18.6f, 0.5f, 11.4f), new Vector3(2.2f, 1f, 0.9f));

            // 炸药箱：核心 2u/200（对 100 HP 一击必杀、对 200 HP 精英同样必杀），边缘 3.5u/80。
            // 摆在敌人堆边上，却要求玩家主动花一刀去斩它——玩家免疫爆炸，代价是节奏。
            void MakeBarrel(string name, Vector3 center)
                => MakeCuttable(name, arenaRoot.transform, center, new Vector3(1.2f, 1.4f, 1.2f), barrelTpl);
            MakeBarrel("Barrel_W0", new Vector3(-12.2f, 0.7f, -1.9f)); // 炸掉 W_A_Turret_0（-13,-1）
            MakeBarrel("Barrel_W1", new Vector3(7.9f, 0.7f, 5.6f));    // 炸掉 W_A_Bomber_0 + W_A_Turret_2
            MakeBarrel("Barrel_N0", new Vector3(-12f, 0.7f, 20.2f));   // 炸掉 N_B_Bomber_0 + N_B_Turret_1

            // 可穿射栏栅：层 ShootThrough（TimeSystem 摘掉两条弹道碰撞、NpcAgent 视线掩码排除它）。
            // 竖向那道挡住东端推进线，炮台 W_A_Turret_4 在栅后开火——你必须先斩开它。
            MakeCuttable("Grate_E", arenaRoot.transform, new Vector3(13.4f, 1.3f, -0.4f),
                new Vector3(0.24f, 2.6f, 3.2f), grateTpl, beaconMat);   // 白热边框 = 光栅，与品红可斩箱区分
            MakeCuttable("Grate_N", arenaRoot.transform, new Vector3(-20f, 1.3f, 21.2f),
                new Vector3(3.2f, 2.6f, 0.24f), grateTpl, beaconMat);

            // 终波信标（北竖翼尽头，非可斩聚合点）
            MakeBox("Beacon", arenaRoot, new Vector3(-16f, 1.8f, 22.5f), new Vector3(1.6f, 3.6f, 1.6f), beaconMat, layer);

            } // end !fromLayout（几何/障碍）

            // ---- 6) 单一遭遇战（2026-11-29 无后刷定稿；2026-12-01 扩为 6 型怪物）：全部敌人开局全刷 ----
            // 西翼主战场 15（8 追击 + 2 哨兵 + 1 爆裂 + 4 炮台），北翼第二战场 11（5 追击 + 1 重装 + 1 爆裂 +
            // 3 炮台 + 1 重炮），共 26。类型分工：
            //   追击者 = 基础压强；哨兵 = 听觉+呼叫的预警网；爆裂体 = 贴脸即死但留下弹幕；
            //   重装 = 两刀、慢速压迫；炮台 = 固定火力点；重炮 = 22u 远程压制。
            // 敌人按出生点分区巡逻（aggroRange 内才追击）——全刷 ≠ 26 个同时扑脸。
            GameObject encounter = new GameObject("Encounter");
            encounter.transform.SetParent(arenaRoot.transform, false);

            // xz 是 (世界 x, 世界 z)：第二分量曾误当 y 丢弃，导致全场敌人排在 z=0 一条线上
            // hp：标准 100（一刀）/ 精英 200（两刀）——2026-12-01 数值基线「1 刀 = 100」。
            GameObject SpawnClone(GameObject tpl, GameObject waveRoot, string name, Vector2 xz, float hp = 100f)
            {
                if (tpl == null) return null;
                GameObject go = UnityEngine.Object.Instantiate(tpl);
                go.name = name;
                go.transform.SetParent(waveRoot.transform, true);
                // 校准高度显式常量（2026-11-25）：炮台胶囊按 y=1.9 校准（射线 1.5 穿中部）；
                // 预制体资产根位置的运行时语义不可靠——禁止依赖 tpl.transform.position。
                // 2026-12-01 类型变体沿用同一校准位（重炮含 "Turret"、其余按地面高度）。
                float y = tpl.name.Contains("Turret") ? TurretSpawnY : ChaserSpawnY;
                go.transform.SetPositionAndRotation(new Vector3(xz.x, y, xz.y), Quaternion.identity);
                go.SetActive(true);
                var so = new SerializedObject(go.GetComponent<EnemyBase>());
                SetFloat(so, "maxHp", hp);
                return go;
            }
            void StageBinding(string name, string stageId, GameObject contentRoot)
            {
                GameObject holder = new GameObject(name);
                var binding = holder.AddComponent<CampaignStageBinding>();
                binding.sandboxId = ArenaSandboxId;
                binding.stageId = stageId;
                binding.contentRoot = contentRoot;
            }

            // 敌人内容来自遭遇战档案（资产可编辑）；这里只负责按条目实例化。
            var encounterProfile = EnsureEncounterProfile();
            foreach (var entry in encounterProfile.enemies)
            {
                if (entry == null || entry.prefab == null) continue;
                SpawnClone(entry.prefab, encounter, entry.name, entry.xz, entry.hp);
            }
            StageBinding("StageBinding_Encounter", EncounterStageId, encounter);

            // ---- 6b) 战斗区美术导引（纯视觉零碰撞）：出生门框 + 两翼地面导引带 + 北翼入口门柱 ----
            if (!fromLayout)
            {
            // 克制原则（2026-11-24 教训）：信号放边缘/路径，不放在正对视野的表面。
            MakeDecor("Guide_SpawnPost_N", arenaRoot, new Vector3(-22.9f, 1.6f, 2.4f), new Vector3(0.16f, 3.2f, 0.16f), beaconMat);
            MakeDecor("Guide_SpawnPost_S", arenaRoot, new Vector3(-22.9f, 1.6f, -2.4f), new Vector3(0.16f, 3.2f, 0.16f), beaconMat);
            MakeDecor("Guide_SpawnLintel", arenaRoot, new Vector3(-22.9f, 3.26f, 0f), new Vector3(0.16f, 0.16f, 5f), beaconMat);
            for (int i = 0; i < 5; i++)
            {
                float x = -18f + i * 7.5f;
                MakeDecor($"Guide_WestDash_{i}", arenaRoot, new Vector3(x, 0.03f, 0f), new Vector3(2.6f, 0.02f, 0.14f), beaconMat);
            }
            for (int i = 0; i < 4; i++)
            {
                float z = 10.5f + i * 3.4f;
                MakeDecor($"Guide_NorthDash_{i}", arenaRoot, new Vector3(-16f, 0.03f, z), new Vector3(0.14f, 0.02f, 2.2f), beaconMat);
            }
            MakeDecor("Guide_NorthGate_W", arenaRoot, new Vector3(-22.6f, 1.5f, 8.7f), new Vector3(0.16f, 3f, 0.16f), beaconMat);
            MakeDecor("Guide_NorthGate_E", arenaRoot, new Vector3(-9.4f, 1.5f, 8.7f), new Vector3(0.16f, 3f, 0.16f), beaconMat);

            } // end !fromLayout（装饰）

            // ---- 7) 出生点 + 沙盒绑定 ----
            Transform spawn = MakeSpawnMarker(arenaRoot, "Spawn_Arena", new Vector3(-21.5f, 1f, 0f));
            MakeBinding("Binding_Arena", ArenaSandboxId, arenaRoot, spawn);

            // 玩家出生朝向（编辑态落位；运行时 MountSandbox 以 spawnOverride 为准）
            GameObject player = FindRoot("Player");
            if (player != null)
                player.transform.SetPositionAndRotation(new Vector3(-21.5f, 1f, 0f), Quaternion.Euler(0f, 90f, 0f));

            if (!fromLayout) SaveArenaLaytoutPrefab(arenaRoot);
        }

        /// <summary>把当前几何/障碍/装饰固化为布局 Prefab（去掉敌人与绑定对象）；只用于首次播种。</summary>
        private static void SaveArenaLaytoutPrefab(GameObject arenaRoot)
        {
            if (arenaRoot == null) return;
            if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Levels"))
                AssetDatabase.CreateFolder("Assets/Prefabs", "Levels");

            GameObject clone = UnityEngine.Object.Instantiate(arenaRoot);
            clone.name = "Campaign_Arena_Layout";
            for (int i = clone.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = clone.transform.GetChild(i);
                if (child.name == "Encounter" || child.name == "Spawn_Arena" || child.name == "Binding_Arena")
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
            PrefabUtility.SaveAsPrefabAsset(clone, ArenaLaytoutPrefabPath);
            UnityEngine.Object.DestroyImmediate(clone);
            AssetDatabase.SaveAssets();
            Debug.Log("[SWORD 战役资产] 布局 Prefab 已固化 → " + ArenaLaytoutPrefabPath);
        }

        // ================================ 场景接线（幂等；脏状态跳过） ================================

        private static void WireCampaignScene()
        {
            CampaignGraph graph = AssetDatabase.LoadAssetAtPath<CampaignGraph>(GraphPath);
            if (graph == null) { Debug.LogWarning("[SWORD 战役资产] 图缺失——先执行生成"); return; }

            Scene scene = EditorSceneManager.GetSceneByPath(CampaignScene);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(CampaignScene, OpenSceneMode.Additive);
            if (alreadyOpen && scene.isDirty)
            { Debug.LogWarning($"[SWORD 战役资产] {CampaignScene} 有未保存的改动——跳过接线"); return; }

            bool dirty = false;
            LevelDirector director = FindInScene<LevelDirector>(scene);
            if (director != null)
            {
                SerializedObject so = new SerializedObject(director);
                SerializedProperty campaign = so.FindProperty("campaign");
                SerializedProperty slot = so.FindProperty("saveSlot");
                if (campaign != null && campaign.objectReferenceValue != graph)
                { campaign.objectReferenceValue = graph; so.ApplyModifiedProperties(); dirty = true; }
                if (slot != null && slot.stringValue != SlotId)
                { slot.stringValue = SlotId; so.ApplyModifiedProperties(); dirty = true; }
            }
            else Debug.LogWarning($"[SWORD 战役资产] {CampaignScene} 中未找到 LevelDirector");

            List<EditorBuildSettingsScene> buildList = EditorBuildSettings.scenes.ToList();
            if (!buildList.Any(s => s.path == CampaignScene))
            { buildList.Add(new EditorBuildSettingsScene(CampaignScene, true)); EditorBuildSettings.scenes = buildList.ToArray(); }

            if (dirty) EditorSceneManager.SaveScene(scene);
            if (!alreadyOpen) CloseSceneQuietly(scene);
            Debug.Log($"[SWORD 战役资产] {CampaignScene} 战役接线完成" + (dirty ? "（已保存）" : "（无变化）"));
        }

        // ================================ 战役规则接线（敌我都脆；幂等） ================================

        /// <summary>Campaign_L01 规则：PlayerHealth → CampaignPips（2 格 + 爆发 5u）；SfxPlayer → 濒死爆发音槽。</summary>
        private static void WireCampaignRules()
        {
            Scene scene = EditorSceneManager.GetSceneByPath(CampaignScene);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(CampaignScene, OpenSceneMode.Additive);
            if (alreadyOpen && scene.isDirty)
            { Debug.LogWarning($"[SWORD 战役资产] {CampaignScene} 有未保存的改动——跳过规则接线"); return; }

            bool dirty = false;
            GameObject FindRoot(string name)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name) return root;
                return null;
            }

            GameObject player = FindRoot("Player");
            PlayerHealth health = player != null ? player.GetComponent<PlayerHealth>() : null;
            if (health != null)
            {
                SerializedObject so = new SerializedObject(health);
                dirty |= SetEnum(so, "rule", (int)PlayerHealth.HealthRule.CampaignPips);
                dirty |= SetInt(so, "campaignPips", 3);
                dirty |= SetFloat(so, "burstRadius", 5f);
            }
            else Debug.LogWarning("[SWORD 战役资产] 场景缺 Player/PlayerHealth——跳过");

            SfxPlayer sfx = FindInScene<SfxPlayer>(scene);
            if (sfx != null)
            {
                SerializedObject so = new SerializedObject(sfx);
                SerializedProperty sounds = so.FindProperty("sounds");
                int burstKind = (int)SfxPlayer.SfxEventKind.NearHitBurst;
                bool exists = false;
                for (int i = 0; i < sounds.arraySize; i++)
                {
                    SerializedProperty kind = sounds.GetArrayElementAtIndex(i).FindPropertyRelative("kind");
                    if (kind != null && kind.enumValueIndex == burstKind) { exists = true; break; }
                }
                if (!exists)
                {
                    var clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/SFX/Explosion 1.wav");
                    sounds.arraySize++;
                    SerializedProperty entry = sounds.GetArrayElementAtIndex(sounds.arraySize - 1);
                    entry.FindPropertyRelative("kind").enumValueIndex = burstKind;
                    entry.FindPropertyRelative("clip").objectReferenceValue = clip;
                    entry.FindPropertyRelative("volume").floatValue = 0.9f;
                    entry.FindPropertyRelative("pitchJitter").floatValue = 0.08f;
                    so.ApplyModifiedProperties();
                    dirty = true;
                }
            }
            else Debug.LogWarning("[SWORD 战役资产] 场景缺 SfxPlayer——跳过");

            // 2026-11-29：弹刀飘字（CombatFloatTextFx）自愈挂载到 Systems
            GameObject systems = FindRoot("Systems");
            if (systems != null && systems.GetComponent<CombatFloatTextFx>() == null)
            {
                systems.AddComponent<CombatFloatTextFx>();
                dirty = true;
            }

            if (dirty) EditorSceneManager.SaveScene(scene);
            if (!alreadyOpen) CloseSceneQuietly(scene);
            Debug.Log($"[SWORD 战役资产] 战役规则接线完成（敌我都脆：3 格 + 爆发 5u）"
                      + (dirty ? "（已保存）" : "（无变化）"));
        }

        private static CampaignGraph EnsureTestGraph()
        {
            CampaignAssetDirectory directory = AssetDatabase.LoadAssetAtPath<CampaignAssetDirectory>(DirectoryPath);
            LevelConfig testConfig = EnsureTestLevelConfig();
            CampaignGraph graph = LoadOrCreate<CampaignGraph>(TestGraphPath, g =>
            {
                var config = testConfig;
                var sandbox = new CampaignSandbox
                {
                    id = TestSandboxId, displayName = "测试小房间", scenePath = TestScene,
                    spawnPoint = new Vector3(-5.5f, 1f, 0f), spawnYaw = 90f,
                };
                sandbox.stages.Add(new CampaignStage
                {
                    id = "tw1", displayName = "测试波 1",
                    objectives = { new CampaignObjective
                    {
                        id = "obj-tw1", displayName = "清除测试波 1", kind = CampaignObjectiveKind.ClearEnemies, count = 1,
                    } },
                });
                sandbox.stages.Add(new CampaignStage
                {
                    id = "tw2", displayName = "测试波 2", prerequisites = { "tw1" },
                    objectives = { new CampaignObjective
                    {
                        id = "obj-tw2", displayName = "清除测试波 2", kind = CampaignObjectiveKind.ClearEnemies, count = 1,
                    } },
                });
                var level = new CampaignLevel
                {
                    id = TestLevelId, displayName = "测试关卡", config = config, entrySandboxId = TestSandboxId,
                };
                level.sandboxes.Add(sandbox);
                g.campaignId = TestCampaignId;
                g.entryLevelId = TestLevelId;
                g.levels.Add(level);
            });
            if (graph.assets == null && directory != null) { graph.assets = directory; EditorUtility.SetDirty(graph); }
            CampaignLevel testLevel = graph.FindLevel(TestLevelId);
            if (testLevel != null && testLevel.config != testConfig)
            { testLevel.config = testConfig; EditorUtility.SetDirty(graph); }
            return graph;
        }

        private static void BuildTestContent(Scene scene, CampaignGraph graph)
        {
            GameObject FindRoot(string name)
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == name) return root;
                return null;
            }

            // ---- 删母版战斗内容（模板已独立为预制体资产——全部可删；保留 Systems/Player/Camera/灯） ----
            string[] removeNames =
            {
                "Ground", "Wall_W", "Wall_E", "Wall_N", "Wall_S", "Wall_L_V", "Wall_L_H",
                "LWall_Cap_Wall_L_H", "LWall_Cap_Wall_L_V",
                "InnerWall_A", "InnerWall_B", "InnerWall_C",
                "Neon_W", "Neon_E", "Neon_N", "Neon_S",
                "NeonPillar_0", "NeonPillar_1", "NeonPillar_2", "NeonPillar_3",
                "RoomShell", "RoomProps", "FloorZone_Walkway", "FloorZone_WalkwayPad",
                "Crate_Fragile_0", "Crate_Fragile_1", "Crate_Fragile_2", "Crate_Fragile_3", "Crate_Fragile_4", "Crate_Fragile_5",
                "Crate_Hard_1", "Crate_Hard_2",
                "Enemy_Chaser_0", "Enemy_Chaser_1", "Enemy_Chaser_2", "Enemy_Chaser_3", "Enemy_Chaser_4",
                "Enemy_Turret_0", "Enemy_Turret_1", "Enemy_Turret_2",
            };
            foreach (string name in removeNames)
            {
                GameObject go = FindRoot(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            foreach (var root in scene.GetRootGameObjects().ToList())
                if (root.name.StartsWith("Lamp") || root.name.StartsWith("LampLight"))
                    UnityEngine.Object.DestroyImmediate(root);

            // 模板 = 独立预制体资产
            GameObject chaserTpl = AssetDatabase.LoadAssetAtPath<GameObject>(ChaserPrefabPath);
            GameObject turretTpl = AssetDatabase.LoadAssetAtPath<GameObject>(TurretPrefabPath);

            Material floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Floor.mat");
            Material wallMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Wall.mat");
            int layer = 0;

            // 相机/天空盒（与主关一致）
            GameObject camRoot = FindRoot("Main Camera");
            Camera cam = camRoot != null ? camRoot.GetComponent<Camera>() : null;
            if (cam != null)
            {
                Material sky = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Sky.mat");
                if (sky != null) { RenderSettings.skybox = sky; cam.clearFlags = CameraClearFlags.Skybox; }
                else { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.045f, 0.048f, 0.055f, 1f); }
            }

            // ---- 小房间 16×12（2026-12-02 起优先读布局 Prefab） ----
            GameObject testLayoutPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TestLaytoutPrefabPath);
            bool fromTestLayout = testLayoutPrefab != null;
            GameObject testRoot;
            if (fromTestLayout)
            {
                testRoot = UnityEngine.Object.Instantiate(testLayoutPrefab);
                testRoot.name = "Sandbox_Test";
                testRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                testRoot = new GameObject("Sandbox_Test");
                MakeBox("Test_Floor", testRoot, new Vector3(0f, -0.5f, 0f), new Vector3(16f, 1f, 12f), floorMat, layer);
                MakeBox("Test_Wall_W", testRoot, new Vector3(-8.5f, 1.7f, 0f), new Vector3(1f, 3.4f, 13f), wallMat, layer);
                MakeBox("Test_Wall_E", testRoot, new Vector3(8.5f, 1.7f, 0f), new Vector3(1f, 3.4f, 13f), wallMat, layer);
                MakeBox("Test_Wall_N", testRoot, new Vector3(0f, 1.7f, 6.5f), new Vector3(17f, 3.4f, 1f), wallMat, layer);
                MakeBox("Test_Wall_S", testRoot, new Vector3(0f, 1.7f, -6.5f), new Vector3(17f, 3.4f, 1f), wallMat, layer);
            }

            // ---- 两波各二：追击者 + 悬浮炮台（两波同构，炮台统一 1.9 校准位） ----
            GameObject wave1 = new GameObject("TestWave1"); wave1.transform.SetParent(testRoot.transform, false);
            GameObject wave2 = new GameObject("TestWave2"); wave2.transform.SetParent(testRoot.transform, false);

            GameObject SpawnClone(GameObject tpl, GameObject waveRoot, string name, Vector3 pos)
            {
                if (tpl == null) return null;
                GameObject go = UnityEngine.Object.Instantiate(tpl);
                go.name = name;
                go.transform.SetParent(waveRoot.transform, true);
                go.transform.SetPositionAndRotation(pos, Quaternion.identity);
                go.SetActive(true);
                var so = new SerializedObject(go.GetComponent<EnemyBase>());
                SetFloat(so, "maxHp", 100f);
                return go;
            }
            void StageBinding(string name, string stageId, GameObject contentRoot)
            {
                GameObject holder = new GameObject(name);
                var binding = holder.AddComponent<CampaignStageBinding>();
                binding.sandboxId = TestSandboxId;
                binding.stageId = stageId;
                binding.contentRoot = contentRoot;
            }

            // 波1：追击者 + 悬浮炮台（1.9 校准位——贴地对照已于 2026-11-26 删除：
            // y=0.55 的胶囊顶 0.93 低于刀线 1.20，物理上永不可斩，只会误导受击框测试）
            SpawnClone(chaserTpl, wave1, "T1_Chaser", new Vector3(3f, CampaignAssetGenerator.ChaserSpawnY, 2.5f));
            SpawnClone(turretTpl, wave1, "T1_Turret_Hover", new Vector3(3f, CampaignAssetGenerator.TurretSpawnY, -2.5f));
            StageBinding("StageBinding_T1", "tw1", wave1);

            // 波2：追击者 + 悬浮炮台（校准高度 1.9——胶囊范围 [0.08,2.28] 覆盖斩击射线 1.2）
            SpawnClone(chaserTpl, wave2, "T2_Chaser", new Vector3(4f, CampaignAssetGenerator.ChaserSpawnY, -2f));
            SpawnClone(turretTpl, wave2, "T2_Turret_Hover", new Vector3(4f, CampaignAssetGenerator.TurretSpawnY, 2.5f));
            StageBinding("StageBinding_T2", "tw2", wave2);

            // ---- 出生 + 沙盒绑定 + 导演接线 ----
            Transform spawn = MakeSpawnMarker(testRoot, "Spawn_Test", new Vector3(-5.5f, 1f, 0f));
            MakeBinding("Binding_Test", TestSandboxId, testRoot, spawn);

            GameObject player = FindRoot("Player");
            if (player != null)
                player.transform.SetPositionAndRotation(new Vector3(-5.5f, 1f, 0f), Quaternion.Euler(0f, 90f, 0f));

            LevelDirector director = FindInScene<LevelDirector>(scene);
            if (director != null)
            {
                var so = new SerializedObject(director);
                so.FindProperty("campaign").objectReferenceValue = graph;
                so.FindProperty("saveSlot").stringValue = TestSlotId;
                so.ApplyModifiedProperties();
            }

            // 玩家规则与主关一致（2 格 + 爆发）
            PlayerHealth health = player != null ? player.GetComponent<PlayerHealth>() : null;
            if (health != null)
            {
                var hso = new SerializedObject(health);
                SetEnum(hso, "rule", (int)PlayerHealth.HealthRule.CampaignPips);
                SetInt(hso, "campaignPips", 2);
                SetFloat(hso, "burstRadius", 5f);
            }

            if (!fromTestLayout) SaveTestLaytoutPrefab(testRoot);
        }

        /// <summary>把测试关几何固化为布局 Prefab（去掉两波敌人与绑定对象）。</summary>
        private static void SaveTestLaytoutPrefab(GameObject testRoot)
        {
            if (testRoot == null) return;
            if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Levels"))
                AssetDatabase.CreateFolder("Assets/Prefabs", "Levels");

            GameObject clone = UnityEngine.Object.Instantiate(testRoot);
            clone.name = "Campaign_Test_Layout";
            for (int i = clone.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = clone.transform.GetChild(i);
                if (child.name == "TestWave1" || child.name == "TestWave2"
                    || child.name == "Spawn_Test" || child.name == "Binding_Test")
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
            PrefabUtility.SaveAsPrefabAsset(clone, TestLaytoutPrefabPath);
            UnityEngine.Object.DestroyImmediate(clone);
            AssetDatabase.SaveAssets();
            Debug.Log("[SWORD 战役资产] 测试关布局 Prefab 已固化 → " + TestLaytoutPrefabPath);
        }

        // ================================ EditMap 登记 ================================

        private static void RegisterCampaignEditMap()
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) { Debug.LogWarning("[SWORD 战役资产] 未找到 EditMapCatalog——跳过登记"); return; }
            var graph = AssetDatabase.LoadAssetAtPath<CampaignGraph>(GraphPath);
            var directory = AssetDatabase.LoadAssetAtPath<CampaignAssetDirectory>(DirectoryPath);

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "战役系统");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "战役系统", color = new Color(0.75f, 0.6f, 1f, 1f) };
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

            Add("战役图 · L 型竞技场", "CampaignGraph：单箱庭单遭遇战（arena-encounter 全刷，无出口=清空完成）",
                "2026-11-29 无后刷定稿：全部敌人开局全刷；目标=清空全场；改 ID 使旧存档失效",
                EditMapEntryKind.Asset, graph);
            Add("战役装备目录", "武器/饰品/角色 → 稳定 ID；战役装备快照（TryCapture/TryRestore）依赖",
                "新武器/角色进战役前必须登记稳定 ID；空 ID 走保底装备", EditMapEntryKind.Asset, directory);
            Add("战役场景 · L 型竞技场", "Campaign_L01：L 型双翼 + 三动线（A 长廊/B 北翼切割/C 南缘斩开捷径）+ 26 敌（6 型）开局全刷",
                "存档落 persistentDataPath/Campaign/campaign1.json（删档=删此文件）；Tools/SWORD/关卡/重建第一关内容 可只重建内容层",
                EditMapEntryKind.SceneObject, null, CampaignScene, "Systems");
            Add("赛博数字化材质组", "Cyber_Floor/Wall/Cuttable/Beacon（Sword/CyberDigital shader，零纹理）",
                "调色/网格/扫描/脉冲全在材质 Inspector；可斩=品红脉冲语汇；时停界膜不受影响",
                EditMapEntryKind.Asset,
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Cyber_Floor.mat"));
            Add("战役生成器源码", "CampaignAssetGenerator：材质/目录/图/场景/规则/EditMap 一键幂等",
                "Assets/Scripts/Editor/CampaignAssetGenerator.cs", EditMapEntryKind.Asset,
                AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Editor/CampaignAssetGenerator.cs"));
            Add("关卡配置 · L 型竞技场（战役第一关）", "独立 LevelConfig：显示名/场景路径/相机档案/重力档案/出生点",
                "改关卡名/描述/场景路径/出生点只动这里（2026-11-26 归位：不再借用 Demo 01 配置）",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<LevelConfig>(ArenaLevelConfigPath));
            Add("关卡配置 · 测试关卡", "测试场独立 LevelConfig（不借用正式关身份）",
                "测试关相机/重力/出生点；两波各二快速迭代专用",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<LevelConfig>(TestLevelConfigPath));
            Add("遭遇战内容档案 · 第一关", "26 敌的类型/名字/XZ/血量；改这里后重跑「重建第一关内容」即可生效",
                "Assets/Data/Levels/Campaign_Arena_Encounter.asset；场景几何仍由生成器构建",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<CampaignEncounterProfile>(EncounterProfilePath));
            Add("第一关布局 · 几何/障碍", "地面/墙/可斩物/掩体/炸药箱/栏栅/装饰的完整布局 Prefab",
                "直接编辑 Prefab；生成器优先实例化它（删 Prefab 后重跑会从代码重新固化）",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<GameObject>(ArenaLaytoutPrefabPath));
            Add("测试关布局 · 几何", "测试小房间的地面/四面墙布局 Prefab",
                "直接编辑 Prefab；两波敌人仍由生成器刷出",
                EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<GameObject>(TestLaytoutPrefabPath));

            // ---- 关卡内容类型（2026-12-01）：怪物 6 型 + 障碍 6 类 ----
            // 宪法第 6 条：每类内容必须有唯一编辑位置；这里登记的就是各自的预制体/生成代码。
            void AddPrefab(string title, string desc, string hint, string path)
                => Add(title, desc, hint, EditMapEntryKind.Asset, AssetDatabase.LoadAssetAtPath<GameObject>(path));

            AddPrefab("怪物模板 · 追击者", "基础敌人：扇形视野 + 巡逻 + 追击 + 近战前摇（标准 100 HP）",
                "NpcAgent Inspector 里勾选感知/行为；EnemyChaser.prefab 是其余追击类怪物的基础模板", ChaserPrefabPath);
            AddPrefab("怪物模板 · 炮台", "固定火力点：无视野、靠射程+视线开火（100 HP，y=1.9 悬浮校准）",
                "NavMeshAgent 必须保持停用——启用会被吸到导航面，胶囊沉到地下、腰高刀线打不中", TurretPrefabPath);
            AddPrefab("怪物模板 · 哨兵", "听觉 + 呼叫的预警网：砍它/砍同伴/挥空都会把它招来，锁定后喊人（100 HP）",
                "EnemyChaser 的变体：感知/呼叫参数只改这里", SentryPrefabPath);
            AddPrefab("怪物模板 · 爆裂体", "贴脸最快、不挥刀；死亡即爆（核心 2.2u/300）+ 5 发散射弹（100 HP）",
                "爆炸本体不伤玩家，威胁来自弹幕：要拉开距离杀", BomberPrefabPath);
            AddPrefab("怪物模板 · 重装", "两刀才死（200 HP）：慢速压迫、短冷却横扫",
                "HP 由生成器按实例写 200（Elite 基线）；体型/碰撞盒已放大", HulkPrefabPath);
            AddPrefab("怪物模板 · 重炮", "两刀、22u 超远射程、慢重弹（200 HP）",
                "同样保持 NavMeshAgent 停用；射程/间隔/弹速在本预制体", SiegeTurretPrefabPath);
            AddPrefab("障碍模板 · 可斩面板", "可斩/可炸的拼段墙与箱体母版（Destructible + NavMeshObstacle carving）",
                "长度 ≤3.4u；长墙一律拼段（一刀只断一段）", PanelPrefabPath);
            AddPrefab("障碍模板 · 炸药箱", "可斩、击破即爆（核心 2u/200、边缘 3.5u/80）——玩家免疫爆炸，用环境换击杀",
                "CutPanel 变体：explodeOnBreak 与两档半径/伤害都在 Destructible 上", ExplosiveCratePrefabPath);
            AddPrefab("障碍模板 · 可穿射栏栅", "铁丝网语义：挡人 + 可斩，视线与子弹都穿（层 ShootThrough）",
                "弹道穿透＝TimeSystem 摘掉两条层碰撞；视线穿透＝NpcAgent 掩码排除该层；移动阻挡＝NavMeshObstacle",
                GratePrefabPath);
            Add("障碍 · 矮掩体（场景几何）", "1.0u 高、不可斩：挡身体也挡视线（敌视点 0.9），但刀线 1.5 从上方掠过 → 隔掩体斩",
                "由生成器 MakeLowCover 写在 Campaign_L01 的 Sandbox_Arena 下（LowCover_*），改布局动生成器",
                EditMapEntryKind.SceneObject, null, CampaignScene, "Sandbox_Arena");
            Add("可穿射障碍层 ShootThrough", "TagManager 层 12 + TimeSystem 启动时摘掉 Projectile/PlayerProjectile 对该层的碰撞",
                "新增「可穿射」障碍必须放在这一层，否则子弹会被挡住", EditMapEntryKind.Asset,
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("ProjectSettings/TagManager.asset"));
            // 2026-11-29：标准关构成文档（布局/参数/实测时长/重建验收）
            if (!module.entries.Any(e => e.title == "标准关构成文档"))
            {
                module.entries.Add(new EditMapEntry
                {
                    title = "标准关构成文档",
                    description = "无后刷全刷标准关：布局/参数/实测时长/重建与验收方法",
                    editHint = "改关前先读；数值编辑位置见文档第 3 节",
                    kind = EditMapEntryKind.Document,
                    documentPath = "docs/Standard-Level-Arena.zh-CN.md",
                });
            }

            EditorUtility.SetDirty(map);
        }

        // ================================ 遭遇战内容档案（2026-12-02 阶段2-3） ================================

        /// <summary>幂等：资产不存在时用当前 26 敌布局播种；已存在则保留用户编辑。</summary>
        private static void RegisterAiEditMap()
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) { Debug.LogWarning("[SWORD 战役资产] 未找到 EditMapCatalog——跳过 AI 登记"); return; }

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "敌人 · Enemy");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "敌人 · Enemy", color = new Color(0.91f, 0.3f, 1f, 1f) };
                map.modules.Add(module);
            }

            void Add(string title, string description, string hint, UnityEngine.Object asset)
            {
                if (module.entries.Any(e => e.title == title)) return; // 幂等：按 title 合并
                module.entries.Add(new EditMapEntry
                {
                    title = title,
                    description = description,
                    editHint = hint,
                    kind = EditMapEntryKind.Asset,
                    assetRef = asset,
                });
            }

            Add("NpcAgent · 敌人单组件",
                "唯一运行时敌人组件：普通模式用能力勾选，精英模式挂 EnemyGraph（同一时刻只跑一种）",
                "感知/行为勾选与灰显联动见 NpcAgentEditor；参数随实例序列化，NpcArchetype 只是编辑器预设",
                AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Core/Combat/NpcAgent.cs"));
            Add("NpcAgent 自定义 Inspector",
                "8 组勾选联动、Graph 模式整区只读、预设套用带 Undo",
                "Assets/Scripts/Editor/NpcAgentEditor.cs；改字段显示/联动改这里",
                AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Editor/NpcAgentEditor.cs"));
            Add("敌人预设 · Boss_TestArchetype",
                "NpcArchetype 预设资产：感知/行为参数模板，运行时零读取（套用后写入实例）",
                "在 NpcAgent Inspector 的「套用预设」里选择；改模板不影响已套用实例",
                AssetDatabase.LoadAssetAtPath<NpcArchetype>("Assets/Data/AI/Boss_TestArchetype.asset"));
            Add("敌人行为图 · Boss_TestGraph",
                "EnemyGraph 资产：Wait/Chase/Melee/Shoot/Script 节点与条件边",
                "Tools → SWORD → 框架图 → 敌人图 编辑；NpcAgent 勾「使用行为图」后挂此资产",
                AssetDatabase.LoadAssetAtPath<EnemyGraph>("Assets/Data/AI/Boss_TestGraph.asset"));

            EditorUtility.SetDirty(map);
        }

        // ================================ 公共小工具 ================================

        private static Transform MakeSpawnMarker(GameObject parent, string name, Vector3 position)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent.transform, true);
            go.transform.position = position;
            return go.transform;
        }

        private static void MakeBinding(string name, string sandboxId, GameObject contentRoot, Transform spawn)
        {
            GameObject go = new GameObject(name);
            var binding = go.AddComponent<CampaignSandboxBinding>();
            binding.sandboxId = sandboxId;
            binding.contentRoot = contentRoot;
            binding.spawnOverride = spawn;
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

        /// <summary>纯视觉装饰盒：无碰撞、不投影。导引带/门框/分区条专用——
        /// 装饰绝不能变成玩家或 AI 的隐形墙。</summary>
        private static GameObject MakeDecor(string name, GameObject parent, Vector3 center, Vector3 size,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = size;
            var renderer = go.GetComponent<Renderer>();
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }
    }
}
