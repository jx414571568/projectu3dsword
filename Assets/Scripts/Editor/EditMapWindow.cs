using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sword.Editor
{
    /// <summary>
    /// SWORD 编辑地图：按模块分类可视化导航全部已登记内容的编辑位置/编辑接口。
    /// 强制规则见 CODELY.md 核心架构原则 6「编辑可达性」；登记表 = Assets/Data/EditMapCatalog.asset。
    /// </summary>
    public class EditMapWindow : EditorWindow
    {
        [MenuItem("Tools/SWORD 编辑地图")]
        static void Open()
        {
            var w = GetWindow<EditMapWindow>();
            w.titleContent = new GUIContent("SWORD 编辑地图");
            w.minSize = new Vector2(420f, 380f);
        }

        EditMapCatalog catalog;
        string search = "";
        Vector2 scroll;
        int totalCount;
        readonly Dictionary<string, bool> foldoutState = new Dictionary<string, bool>();

        static readonly Dictionary<EditMapEntryKind, Color> KindColor = new Dictionary<EditMapEntryKind, Color>
        {
            { EditMapEntryKind.Asset,       new Color(0.35f, 0.85f, 1.00f) },  // 蓝青
            { EditMapEntryKind.SceneObject, new Color(1.00f, 0.70f, 0.25f) },  // 橙
            { EditMapEntryKind.Document,   new Color(0.60f, 1.00f, 0.50f) },  // 绿
        };

        static readonly Dictionary<EditMapEntryKind, string> KindLabel = new Dictionary<EditMapEntryKind, string>
        {
            { EditMapEntryKind.Asset, "资产" },
            { EditMapEntryKind.SceneObject, "场景" },
            { EditMapEntryKind.Document, "文档" },
        };

        void OnEnable()
        {
            catalog = LoadCatalog();
        }

        static EditMapCatalog LoadCatalog()
        {
            var cat = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (cat == null)
            {
                cat = CreateInstance<EditMapCatalog>();
                if (!Directory.Exists("Assets/Data")) Directory.CreateDirectory("Assets/Data");
                AssetDatabase.CreateAsset(cat, EditMapCatalog.AssetPath);
                AssetDatabase.SaveAssets();
                UnityEngine.Debug.Log("[EditMap] 登记表不存在，已自动创建：" + EditMapCatalog.AssetPath);
            }
            return cat;
        }

        void OnGUI()
        {
            DrawToolbar();

            if (catalog == null)
            {
                EditorGUILayout.HelpBox("登记表加载失败：点「重载」重建登记表资产。", MessageType.Error);
                return;
            }
            if (catalog.modules == null || catalog.modules.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "登记表为空。点「编辑登记表」在 Inspector 中按模块添加内容；\n" +
                    "或让 AI 在新内容落地时自动登记（CODELY.md 核心架构原则 6）。",
                    MessageType.Info);
                DrawFooter(0);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            totalCount = 0;
            foreach (var module in catalog.modules)
            {
                var shown = FilterEntries(module);
                if (shown == null) continue; // 搜索时本模块无命中则整体隐藏
                totalCount += shown.Count;
                DrawModule(module, shown);
            }
            EditorGUILayout.EndScrollView();

            DrawFooter(totalCount);
        }

        // ———————————————————————— 绘制 ————————————————————————

        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(140f));
            if (GUILayout.Button("重载", EditorStyles.toolbarButton, GUILayout.Width(44f)))
            {
                catalog = LoadCatalog();
                Repaint();
            }
            if (GUILayout.Button("编辑登记表", EditorStyles.toolbarButton, GUILayout.Width(80f)))
            {
                catalog = LoadCatalog();
                Selection.activeObject = catalog;
                EditorGUIUtility.PingObject(catalog);
            }
            EditorGUILayout.EndHorizontal();
        }

        void DrawModule(EditMapModule module, List<EditMapEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;

            // 模块色条头：可点击折叠
            if (!foldoutState.TryGetValue(module.moduleName, out var open)) open = true;
            var rect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(24f));
            var bg = module.color;
            if (bg.a < 0.05f) bg = new Color(0.25f, 0.25f, 0.30f, 1f);
            EditorGUI.DrawRect(rect, bg);
            var header = new GUIContent((open ? "▼  " : "►  ") + module.moduleName + "  （" + entries.Count + "）");
            var textColor = bg.r * 0.299f + bg.g * 0.587f + bg.b * 0.114f > 0.6f ? Color.black : Color.white;
            var headerStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                normal = { textColor = textColor },
                alignment = TextAnchor.MiddleLeft,
                fontSize = 13,
                padding = new RectOffset(10, 0, 0, 0),
            };
            GUI.Label(rect, header, headerStyle);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
                foldoutState[module.moduleName] = !open;

            if (!open) return;

            GUILayout.Space(2f);
            foreach (var e in entries) DrawEntry(e);
            GUILayout.Space(4f);
        }

        void DrawEntry(EditMapEntry e)
        {
            EditorGUILayout.BeginVertical(GUI.skin.box);
            EditorGUILayout.BeginHorizontal();

            GUILayout.Label(e.title, EditorStyles.boldLabel, GUILayout.ExpandWidth(true));

            // 类型徽章
            if (KindColor.TryGetValue(e.kind, out var kc) && KindLabel.TryGetValue(e.kind, out var kl))
            {
                var badge = new GUIContent(kl);
                var badgeRect = GUILayoutUtility.GetRect(badge, EditorStyles.miniLabel, GUILayout.Width(40f));
                EditorGUI.DrawRect(badgeRect, new Color(kc.r, kc.g, kc.b, 0.28f));
                var badgeStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = kc * 1.15f },
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                };
                GUI.Label(badgeRect, badge, badgeStyle);
            }

            if (GUILayout.Button("定位", GUILayout.Width(52f))) Locate(e);
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(e.description))
            {
                var descStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { normal = { textColor = new Color(0.78f, 0.80f, 0.85f) } };
                GUILayout.Label(e.description, descStyle);
            }
            if (!string.IsNullOrEmpty(e.editHint))
            {
                var hintStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { normal = { textColor = new Color(1.00f, 0.78f, 0.40f) } };
                GUILayout.Label("✎ " + e.editHint, hintStyle);
            }

            EditorGUILayout.EndVertical();
            GUILayout.Space(2f);
        }

        void DrawFooter(int count)
        {
            var footerStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.65f, 0.68f, 0.72f) },
                alignment = TextAnchor.MiddleCenter,
            };
            EditorGUILayout.Space(2f);
            GUILayout.Label(
                "共 " + count + " 条登记 · 新内容落地必须登记（CODELY.md 核心架构原则 6「编辑可达性」）",
                footerStyle);
        }

        /// <summary>搜索过滤：模块名命中 → 全显；否则按条目标题/说明/接口提示过滤。</summary>
        List<EditMapEntry> FilterEntries(EditMapModule module)
        {
            if (string.IsNullOrWhiteSpace(search)) return module.entries;
            var s = search.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(module.moduleName) && module.moduleName.ToLowerInvariant().Contains(s))
                return module.entries;
            var hits = module.entries?
                .Where(e =>
                    (e.title ?? "").ToLowerInvariant().Contains(s) ||
                    (e.description ?? "").ToLowerInvariant().Contains(s) ||
                    (e.editHint ?? "").ToLowerInvariant().Contains(s))
                .ToList();
            return hits != null && hits.Count > 0 ? hits : null;
        }

        // ———————————————————————— 定位 ————————————————————————

        void Locate(EditMapEntry e)
        {
            switch (e.kind)
            {
                case EditMapEntryKind.Asset:
                    if (e.assetRef == null) { Warn("资产引用为空：" + e.title); return; }
                    EditorGUIUtility.PingObject(e.assetRef);
                    Selection.activeObject = e.assetRef;
                    break;

                case EditMapEntryKind.SceneObject:
                    LocateSceneObject(e);
                    break;

                case EditMapEntryKind.Document:
                    LocateDocument(e);
                    break;
            }
        }

        void LocateSceneObject(EditMapEntry e)
        {
            if (string.IsNullOrEmpty(e.scenePath) || string.IsNullOrEmpty(e.objectPath))
            {
                Warn("场景路径或对象路径为空：" + e.title);
                return;
            }

            var targetScene = SceneManager.GetSceneByPath(e.scenePath);
            if (targetScene.IsValid() && targetScene.isLoaded)
            {
                if (!SceneManager.SetActiveScene(targetScene))
                {
                    Warn("无法激活目标场景：" + e.scenePath);
                    return;
                }
            }
            else
            {
                // Single 会关闭全部已加载场景，不能只检查活动场景的脏标记。
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(e.scenePath, OpenSceneMode.Single);
            }

            var go = FindSceneObjectByPath(e.objectPath);
            if (go == null)
            {
                Warn("场景中找不到对象：" + e.objectPath + "（" + e.scenePath + "）");
                return;
            }
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
        }

        void LocateDocument(EditMapEntry e)
        {
            if (string.IsNullOrEmpty(e.documentPath)) { Warn("文档路径为空：" + e.title); return; }
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var full = Path.GetFullPath(Path.Combine(projectRoot, e.documentPath));
            if (!File.Exists(full))
            {
                Warn("文档不存在：" + e.documentPath);
                return;
            }
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
        }

        /// <summary>按层级路径查找场景对象（含未激活对象），路径自场景根开始用 / 分隔。</summary>
        static GameObject FindSceneObjectByPath(string objectPath)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || string.IsNullOrEmpty(objectPath)) return null;

            GameObject current = null;
            foreach (var part in objectPath.Split('/'))
            {
                if (current == null)
                {
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root.name != part) continue;
                        current = root;
                        break;
                    }
                    if (current == null) return null;
                }
                else
                {
                    Transform next = null;
                    foreach (Transform child in current.transform)
                    {
                        if (child.name != part) continue;
                        next = child;
                        break;
                    }
                    if (next == null) return null;
                    current = next.gameObject;
                }
            }
            return current;
        }

        void Warn(string msg)
        {
            ShowNotification(new GUIContent(msg));
            UnityEngine.Debug.LogWarning("[EditMap] " + msg);
        }
    }
}
