using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sword.Editor
{
    /// <summary>
    /// SWORD 控制台（2026-11-24 用户定稿：一键式/单面板管理）。
    /// 一切构建、重建、验证、工具窗口从这里出发；Tools 菜单收敛为唯一入口。
    /// - 一键：构建全部资产/预制体/场景 + 四套自检（等价 BatchVerify 的编辑器内版本，无退出码语义）
    /// - 场景重建：删文件→确定性重建（幂等：其他场景不动）
    /// - 工具窗口：编辑地图/技能/蓝图/角色/战役图 一键直达
    /// </summary>
    public class SwordConsoleWindow : EditorWindow
    {
        [MenuItem("Tools/SWORD/控制台")]
        public static void Open() => GetWindow<SwordConsoleWindow>("SWORD 控制台");

        private Vector2 scroll;
        private string report = "尚未运行——点上面的「一键」开始。";

        private void OnGUI()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("SWORD 控制台", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "一键 = 生成全部资产/模板预制体/场景接线 + 四套全量自检。\n" +
                "单项操作在下方分节；重建类操作会删场景文件后从母版确定性重建。",
                MessageType.Info);
            EditorGUILayout.Space(4f);

            bool busy = EditorApplication.isCompiling || EditorApplication.isPlaying;
            using (new EditorGUI.DisabledScope(busy))
            {
                if (GUILayout.Button("一键：构建全部 + 全量自检", GUILayout.Height(44f)))
                    RunPipeline();
            }
            if (busy) EditorGUILayout.HelpBox("编译中/运行中——操作暂不可用。", MessageType.Warning);

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("场景重建（删文件 → 确定性重建）", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("主菜单")) RebuildScene("主菜单", CampaignAssetGenerator.MainMenuScene);
                if (GUILayout.Button("L 型竞技场")) RebuildScene("L 型竞技场", CampaignAssetGenerator.CampaignScene);
                if (GUILayout.Button("测试关卡")) RebuildScene("测试关卡", CampaignAssetGenerator.TestScene);
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("全量自检（不重建，只验证）", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("四套全跑")) RunTests();
                if (GUILayout.Button("仅战役")) RunTests(false);
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("工具窗口", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("编辑地图")) GetWindow<EditMapWindow>();
                if (GUILayout.Button("技能编辑器")) GetWindow<SkillEditorWindow>();
                if (GUILayout.Button("武器蓝图")) GetWindow<SkillBlueprintWindow>();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("角色编辑器")) GetWindow<CharacterEditorWindow>();
                if (GUILayout.Button("战役图")) GetWindow<CampaignGraphWindow>();
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("状态", EditorStyles.miniBoldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(90f));
            EditorGUILayout.TextArea(report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        // ---- 一键管线（BatchVerify 的编辑器内等价物；自检未全绿时自动删重建战役场景复验） ----

        private void RunPipeline()
        {
            string started = DateTime.Now.ToString("HH:mm:ss");
            string round1 = "（未跑）";
            bool ok;
            try
            {
                EditorUtility.DisplayProgressBar("SWORD 一键构建", "技能/装配资产…", 0.15f);
                SkillAssetGenerator.BuildAssets();

                EditorUtility.DisplayProgressBar("SWORD 一键构建", "关卡档案与角色资产…", 0.35f);
                LevelAssetGenerator.RunAll();
                CharacterAssetGenerator.RunAll();

                EditorUtility.DisplayProgressBar("SWORD 一键构建", "战役：预制体/菜单/场景/规则…", 0.65f);
                CampaignAssetGenerator.RunAll();

                EditorUtility.DisplayProgressBar("SWORD 一键构建", "四套全量自检（第一轮）…", 0.9f);
                ok = RunTests();
                round1 = LastTestSummary;

                // 自愈轮（2026-11-25 用户定稿）：自检未全绿多半是战役场景过时（一键不重建已存在
                // 场景）——关闭打开场景（先问保存）→ 删三个战役场景 → 确定性重建 → 复验。
                if (!ok)
                {
                    if (EditorUtility.DisplayDialog("自检未全绿——自动重建场景复验？",
                        "战役自检存在失败项（多半是场景过时：一键只生成缺失场景，不重建已存在的旧场景）。\n\n" +
                        "将关闭打开中的战役场景（未保存改动先弹保存提示），删除并重建：\n" +
                        "主菜单 / L 型竞技场 / 测试关卡，然后复跑全量自检。",
                        "自动重建复验", "跳过"))
                    {
                        if (CloseCampaignScenesIfOpen())
                        {
                            AssetDatabase.DeleteAsset(CampaignAssetGenerator.MainMenuScene);
                            AssetDatabase.DeleteAsset(CampaignAssetGenerator.CampaignScene);
                            AssetDatabase.DeleteAsset(CampaignAssetGenerator.TestScene);
                            EditorUtility.DisplayProgressBar("SWORD 一键构建", "战役场景确定性重建…", 0.4f);
                            CampaignAssetGenerator.RunAll();
                            EditorUtility.DisplayProgressBar("SWORD 一键构建", "四套全量自检（自愈轮）…", 0.9f);
                            ok = RunTests();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                report = $"构建异常：{ex.Message}\n（详见 Console）";
                Debug.LogException(ex);
                return;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            report = $"一键完成（{started} 起）——" + (ok ? "四套自检全绿" : "仍存在失败项（详见 Console 红字）")
                + "\n第一轮：" + round1
                + "\n末轮　：" + LastTestSummary;
        }

        /// <summary>关闭战役三场景中任意打开者（先问保存）。返回 false = 用户取消保存流程。</summary>
        private static bool CloseCampaignScenesIfOpen()
        {
            foreach (string path in new[] { CampaignAssetGenerator.MainMenuScene,
                                             CampaignAssetGenerator.CampaignScene,
                                             CampaignAssetGenerator.TestScene })
            {
                Scene s = EditorSceneManager.GetSceneByPath(path);
                if (s.IsValid() && s.isLoaded)
                {
                    // 打开中的场景资产不可删除——保存提示后换离到空场景
                    if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
                    EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    break; // 单场景编辑模式：一次换离即可
                }
            }
            return true;
        }

        // ---- 自检 ----

        private string LastTestSummary = "";

        private bool RunTests(bool all = true)
        {
            bool s1 = true, s2 = true, s3 = true, s4 = true;
            if (all) s1 = SkillSystemSelfTest.RunBatch();
            if (all) s2 = LevelSystemSelfTest.RunBatch();
            if (all) s3 = CharacterSystemSelfTest.RunBatch();
            s4 = CampaignMachinerySelfTest.RunBatch();
            LastTestSummary =
                $"技能 {(s1 ? "PASS" : "FAIL")} · 关卡 {(s2 ? "PASS" : "FAIL")} · " +
                $"角色 {(s3 ? "PASS" : "FAIL")} · 战役 {(s4 ? "PASS" : "FAIL")}";
            report = LastTestSummary + "（失败明细见 Console）";
            Repaint();
            return s1 && s2 && s3 && s4;
        }

        // ---- 场景重建 ----

        private void RebuildScene(string title, string path)
        {
            // 打开中的场景资产不可删除——先问保存并换离（此前静默失败的根因）
            Scene open = EditorSceneManager.GetSceneByPath(path);
            if (open.IsValid() && open.isLoaded)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            }

            if (!EditorUtility.DisplayDialog("重建确认",
                $"将删除并从母版确定性重建：\n{path}\n\n该场景的手工改动会丢失（生成器内容幂等重建）。",
                "重建", "取消")) return;

            if (AssetDatabase.DeleteAsset(path))
            {
                CampaignAssetGenerator.RunAll(); // 幂等：只重建缺失的那个场景
                report = $"已重建：{title}（其余场景未动）——建议点「仅战役」复验";
            }
            else report = $"删除失败：{path}（检查 Console）";
        }
    }
}
