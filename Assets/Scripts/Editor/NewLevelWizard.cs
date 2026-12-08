using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Sword.Core;

namespace Sword.Editor
{
    /// <summary>
    /// 新建关卡向导（阶段 3-4）：一次点击创建「关卡配置 + 遭遇战内容档案 + 布局 Prefab」并登记目录/编辑地图。
    /// 纪律：
    /// - **不创建/复制 .unity 场景**——场景由用户随后自己保存到 LevelConfig.scenePath；
    /// - 全部步骤幂等：重复点击不产生重复资产、重复目录项、重复 EditMap 条目；
    /// - 只创建/补齐新路径，不覆盖已存在资产的内容。
    /// 菜单：Tools → SWORD → 关卡 → 新建关卡向导。
    /// </summary>
    public sealed class NewLevelWizard : EditorWindow
    {
        private const string LevelsDir = "Assets/Data/Levels";
        private const string PrefabDir = "Assets/Prefabs/Levels";
        private const string LevelCatalogPath = LevelsDir + "/LevelCatalog.asset";
        private const string CameraProfilePath = LevelsDir + "/CameraProfile_TopDown.asset";
        private const string GravityProfilePath = LevelsDir + "/GravityProfile_Off.asset";
        private const string DefaultLayoutPrefabPath = PrefabDir + "/Campaign_Arena_Layout.prefab";
        private const string EditMapModuleName = "关卡系统";
        private static readonly Color EditMapModuleColor = new Color(0.55f, 0.85f, 1f, 1f);

        [SerializeField] private string levelId = "new-level";
        [SerializeField] private string displayName = "新关卡";
        [SerializeField] private string sceneName = "NewLevel01";
        [SerializeField] private string scenePath = "";
        [SerializeField] private GameObject sourceLayoutPrefab;

        [MenuItem("Tools/SWORD/关卡/新建关卡向导")]
        public static void Open()
        {
            NewLevelWizard window = GetWindow<NewLevelWizard>("新建关卡向导");
            window.minSize = new Vector2(480f, 340f);
            window.Show();
        }

        private void OnEnable()
        {
            if (sourceLayoutPrefab == null)
                sourceLayoutPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultLayoutPrefabPath);
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("关卡标识", EditorStyles.boldLabel);
            levelId = EditorGUILayout.TextField("关卡 ID（levelId）", levelId);
            displayName = EditorGUILayout.TextField("显示名（displayName）", displayName);
            sceneName = EditorGUILayout.TextField("场景名（sceneName）", sceneName);
            scenePath = EditorGUILayout.TextField("场景路径（可选）", scenePath);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("布局来源", EditorStyles.boldLabel);
            sourceLayoutPrefab = (GameObject)EditorGUILayout.ObjectField(
                "源布局 Prefab", sourceLayoutPrefab, typeof(GameObject), false);

            EditorGUILayout.Space();
            string id = SanitizeId(levelId);
            if (!string.IsNullOrEmpty(id))
            {
                EditorGUILayout.HelpBox(
                    "将创建（已存在则跳过）：\n" +
                    $"· {LevelsDir}/Level_{id}.asset\n" +
                    $"· {LevelsDir}/{id}_Encounter.asset\n" +
                    $"· {PrefabDir}/{id}_Layout.prefab\n\n" +
                    "不创建/复制 .unity 场景；场景请随后自行保存到 LevelConfig.scenePath。",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox("levelId 不能为空（仅允许文件名字符）。", MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(id)))
            {
                if (GUILayout.Button("创建", GUILayout.Height(32f))) Create();
            }
        }

        private void Create()
        {
            string id = SanitizeId(levelId);
            if (string.IsNullOrEmpty(id))
            {
                EditorUtility.DisplayDialog("新建关卡向导", "levelId 不能为空。", "好");
                return;
            }

            var report = new List<string>();

            // ---- 0. 目录 ----
            EnsureFolder(LevelsDir);
            EnsureFolder(PrefabDir);

            // ---- 档案引用（路径存在才赋，缺失不阻塞创建） ----
            CameraProfile cameraProfile = AssetDatabase.LoadAssetAtPath<CameraProfile>(CameraProfilePath);
            GravityProfile gravityProfile = AssetDatabase.LoadAssetAtPath<GravityProfile>(GravityProfilePath);
            if (cameraProfile == null)
                report.Add($"警告：缺少 {CameraProfilePath}，LevelConfig.cameraProfile 留空");
            if (gravityProfile == null)
                report.Add($"警告：缺少 {GravityProfilePath}，LevelConfig.gravityProfile 留空");

            // ---- 1. LevelConfig ----
            string levelAssetPath = $"{LevelsDir}/Level_{id}.asset";
            LevelConfig level = AssetDatabase.LoadAssetAtPath<LevelConfig>(levelAssetPath);
            if (level == null)
            {
                string resolvedSceneName = string.IsNullOrWhiteSpace(sceneName) ? id : sceneName.Trim();
                string resolvedScenePath = string.IsNullOrWhiteSpace(scenePath)
                    ? "Assets/Scenes/Levels/" + resolvedSceneName + ".unity"
                    : scenePath.Trim();

                level = ScriptableObject.CreateInstance<LevelConfig>();
                level.displayName = string.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim();
                level.sceneName = resolvedSceneName;
                level.scenePath = resolvedScenePath;
                level.cameraProfile = cameraProfile;
                level.gravityProfile = gravityProfile;
                AssetDatabase.CreateAsset(level, levelAssetPath);
                EditorUtility.SetDirty(level);
                report.Add($"创建 {levelAssetPath}（scenePath={resolvedScenePath}；场景文件尚未创建）");
            }
            else
            {
                report.Add($"跳过（已存在）{levelAssetPath}");
            }

            // ---- 2. 遭遇战内容档案（空列表；已存在不覆盖） ----
            string encounterAssetPath = $"{LevelsDir}/{id}_Encounter.asset";
            CampaignEncounterProfile encounter =
                AssetDatabase.LoadAssetAtPath<CampaignEncounterProfile>(encounterAssetPath);
            if (encounter == null)
            {
                encounter = ScriptableObject.CreateInstance<CampaignEncounterProfile>();
                AssetDatabase.CreateAsset(encounter, encounterAssetPath);
                EditorUtility.SetDirty(encounter);
                report.Add($"创建 {encounterAssetPath}（空敌人列表）");
            }
            else
            {
                report.Add($"跳过（已存在）{encounterAssetPath}");
            }

            // ---- 3. 布局 Prefab（复制源布局；不碰场景） ----
            string layoutTargetPath = $"{PrefabDir}/{id}_Layout.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(layoutTargetPath) != null)
            {
                report.Add($"跳过（已存在）{layoutTargetPath}");
            }
            else if (sourceLayoutPrefab == null)
            {
                report.Add($"跳过布局复制：未指定源布局 Prefab（默认 {DefaultLayoutPrefabPath} 也不存在？）");
            }
            else
            {
                string sourcePath = AssetDatabase.GetAssetPath(sourceLayoutPrefab);
                if (string.IsNullOrEmpty(sourcePath))
                {
                    report.Add($"跳过布局复制：源 {sourceLayoutPrefab.name} 不是项目内资产");
                }
                else if (sourcePath == layoutTargetPath)
                {
                    report.Add($"跳过布局复制：源与目标相同（{layoutTargetPath}）");
                }
                else if (AssetDatabase.CopyAsset(sourcePath, layoutTargetPath))
                {
                    report.Add($"复制布局 {sourcePath} → {layoutTargetPath}");
                }
                else
                {
                    report.Add($"失败：布局复制 {sourcePath} → {layoutTargetPath}（目标可能被占用）");
                }
            }

            // ---- 4. LevelCatalog 登记（按引用去重） ----
            LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>(LevelCatalogPath);
            if (catalog == null)
            {
                report.Add($"警告：{LevelCatalogPath} 不存在，跳过目录登记");
            }
            else
            {
                if (catalog.levels == null) catalog.levels = new List<LevelConfig>();
                if (!catalog.levels.Contains(level))
                {
                    catalog.levels.Add(level);
                    EditorUtility.SetDirty(catalog);
                    report.Add($"LevelCatalog 加入关卡（当前 {catalog.levels.Count} 关）");
                }
                else
                {
                    report.Add("跳过 LevelCatalog 登记（已包含该关卡）");
                }
            }

            // ---- 5. EditMap「关卡系统」登记（按 title 幂等） ----
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null)
            {
                report.Add($"警告：{EditMapCatalog.AssetPath} 不存在，跳过 EditMap 登记");
            }
            else
            {
                if (map.modules == null) map.modules = new List<EditMapModule>();
                EditMapModule module = map.modules.FirstOrDefault(m => m != null && m.moduleName == EditMapModuleName);
                if (module == null)
                {
                    module = new EditMapModule
                    {
                        moduleName = EditMapModuleName,
                        color = EditMapModuleColor,
                        entries = new List<EditMapEntry>(),
                    };
                    map.modules.Add(module);
                }
                if (module.entries == null) module.entries = new List<EditMapEntry>();

                void AddEntry(string title, string description, string hint, UnityEngine.Object asset)
                {
                    if (module.entries.Any(e => e != null && e.title == title))
                    {
                        report.Add($"跳过 EditMap（已存在）：{title}");
                        return;
                    }
                    module.entries.Add(new EditMapEntry
                    {
                        title = title,
                        description = description,
                        editHint = hint,
                        kind = EditMapEntryKind.Asset,
                        assetRef = asset,
                    });
                    report.Add($"登记 EditMap：{title}");
                }

                AddEntry($"关卡配置 · {id}",
                    $"LevelConfig（{id}）：显示名/场景路径/场景名/相机档案/重力档案/出生点。",
                    "改关卡名、场景路径、出生点只动这里；场景本身由你保存后回填 scenePath。",
                    level);
                AddEntry($"遭遇战内容档案 · {id}",
                    $"CampaignEncounterProfile（{id}）：敌人类型/名字/XZ/血量，空列表=不刷怪。",
                    "往 enemies 列表添加预制体+坐标+HP；场景几何来自布局 Prefab。",
                    encounter);
                AddEntry($"关卡布局 Prefab · {id}",
                    $"布局 Prefab（{id}）：地面/墙/可斩物等静态几何，复制自源布局。",
                    "直接编辑该 Prefab；后续关卡构建可实例化它，勿手改路径。",
                    AssetDatabase.LoadAssetAtPath<GameObject>(layoutTargetPath));
            }

            // ---- 6. 落盘 + 清单 ----
            AssetDatabase.SaveAssets();

            var sb = new StringBuilder();
            sb.AppendLine($"[SWORD 新建关卡向导] levelId={id} 完成：");
            for (int i = 0; i < report.Count; i++)
                sb.AppendLine($"  {i + 1}. {report[i]}");
            sb.AppendLine("提示：未创建 .unity 场景——请新建场景并保存到 LevelConfig.scenePath 后，再接线 LevelDirector。");
            Debug.Log(sb.ToString());
        }

        // ================================ 工具 ================================

        /// <summary>levelId → 安全文件名（替换非法字符；保留 '-' '_' 字母数字与中文）。</summary>
        private static string SanitizeId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(raw.Trim().Length);
            foreach (char c in raw.Trim())
            {
                switch (c)
                {
                    case '/':
                    case '\\':
                    case ':':
                    case '*':
                    case '?':
                    case '"':
                    case '<':
                    case '>':
                    case '|':
                        sb.Append('_');
                        break;
                    default:
                        sb.Append(System.Array.IndexOf(invalid, c) >= 0 ? '_' : c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name)) return;
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
