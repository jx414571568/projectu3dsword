using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;
using Sword.Core.Skills.Modules;

namespace Sword.Editor
{
    /// <summary>
    /// SWORD 武器蓝图编辑器（技能图版）：
    /// [触发器：左键轻击/蓄力完成/层数门/右键…] ──连线→ [斩击行为：伤害/距离/耗层] ──连线→ [效果：弹反/化投射物/环形斩…]
    /// - 参数内嵌节点（选中自动展开字段，直接编辑）——解决"看不到参数"
    /// - 端口连线：触发.out→斩击.in；斩击[bullet/enemy/destructible/solid/end]→效果.in
    /// - 模块库（库存）：右列列出全部可用效果模块（中文名），一键入画布
    /// - 数据 = SkillGraph 资产（节点+边），JSON 可导入导出（外部配置表口子）
    /// ⚠ 交互铁律（延续）：无 GUI.matrix；屏幕 = 画布×zoom+pan 显式换算；画布与右侧面板严格分区。
    /// </summary>
    public sealed class SkillBlueprintWindow : EditorWindow
    {
        private const string WeaponDir = "Assets/Data/Weapons";
        private const string GraphDir = "Assets/Data/SkillGraphs";
        private const string ModuleDir = "Assets/Data/Skills/Modules";
        private const float InspectorW = 330f;

        private const string AccessoryDir = "Assets/Data/Accessories";
        private static readonly Color GridColor = new Color(0.5f, 0.5f, 0.5f, 0.12f);

        // ---- 画布状态（屏幕 = 画布×zoom + pan） ----
        private Vector2 pan = new Vector2(40f, 30f);
        private float zoom = 1f;
        private Rect canvasRect = Rect.zero;
        private Rect inspectorRect = Rect.zero;
        private Texture2D gridTex;

        private Vector2 ToScreen(Vector2 c) => c * zoom + pan;
        private Vector2 ToCanvas(Vector2 s) => (s - pan) / zoom;
        private Rect ToScreenRect(Rect r) => new Rect(ToScreen(r.position), r.size * zoom);

        // ---- 编辑目标 ----
        private WeaponConfig targetWeapon;
        private List<WeaponConfig> allWeapons = new List<WeaponConfig>();
        private readonly List<AccessoryConfig> loadoutChecked = new List<AccessoryConfig>();

        // ---- 节点/连线 ----
        private SkillGraph graph;
        private string selectedGuid;
        private string connectFromGuid, connectFromPort; // 待连接的输出端口
        private ModuleNode dragNode; private Vector2 dragOffset;
        private bool panning; private Vector2 panStart, mouseStart;
        private Vector2 inspectorScroll;

        private sealed class ModuleNode { public SkillGraphNode Data; public bool Dragging; public Vector2 DragOffset; }

        private GUIStyle _title, _small, _mini;
        private GUIStyle TitleStyle()
        {
            if (_title == null) _title = new GUIStyle(EditorStyles.boldLabel);
            _title.fontSize = Mathf.Max(10, Mathf.RoundToInt(13 * zoom));
            return _title;
        }
        private GUIStyle SmallStyle()
        {
            if (_small == null) _small = new GUIStyle(EditorStyles.miniLabel);
            _small.fontSize = Mathf.Max(8, Mathf.RoundToInt(11 * zoom));
            return _small;
        }
        private GUIStyle MiniStyle()
        {
            if (_mini == null) _mini = new GUIStyle(EditorStyles.miniLabel);
            _mini.fontSize = Mathf.Max(8, Mathf.RoundToInt(10 * zoom));
            return _mini;
        }

        [MenuItem("Tools/SWORD/武器蓝图编辑器")]
        public static void Open()
        {
            var win = GetWindow<SkillBlueprintWindow>("SWORD 武器蓝图");
            win.minSize = new Vector2(1100, 640);
            win.RefreshTargets();
        }

        private void OnEnable() => RefreshTargets();

        private void RefreshTargets()
        {
            allWeapons.Clear();
            if (AssetDatabase.IsValidFolder(WeaponDir))
                allWeapons = AssetDatabase.FindAssets("t:WeaponConfig", new[] { WeaponDir })
                    .Select(g => AssetDatabase.LoadAssetAtPath<WeaponConfig>(AssetDatabase.GUIDToAssetPath(g))).ToList();
            if (targetWeapon == null && allWeapons.Count > 0)
                targetWeapon = allWeapons[0];
            graph = targetWeapon != null ? targetWeapon.graph : null;
            selectedGuid = null;
            Repaint();
        }

        private void SelectWeapon(WeaponConfig w)
        {
            targetWeapon = w;
            graph = w != null ? w.graph : null;
            selectedGuid = null;
            Repaint();
        }

        private void SaveGraph()
        {
            if (graph != null) { EditorUtility.SetDirty(graph); AssetDatabase.SaveAssets(); }
        }

        // ---- 顶栏 ----

        private void OnGUI()
        {
            DrawToolbar();

            Rect full = GUILayoutUtility.GetRect(0, 0, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            canvasRect = new Rect(full.x, full.y, Mathf.Max(240f, full.width - InspectorW), full.height);
            inspectorRect = new Rect(full.xMax - InspectorW, full.y, InspectorW, full.height);

            if (Event.current.type == EventType.Repaint)
                DrawGrid(canvasRect);

            // 实装状态条（画布顶部）
            GUI.color = new Color(0f, 0.05f, 0.08f, 0.85f);
            GUI.DrawTexture(new Rect(canvasRect.x + 6, canvasRect.y + 4, canvasRect.width - 330 * zoom - 12, 20), Texture2D.whiteTexture);
            GUI.color = new Color(0.7f, 1f, 1f, 0.9f);
            GUI.Label(new Rect(canvasRect.x + 12, canvasRect.y + 5, canvasRect.width - 340, 18),
                "实装：改动即存资产 ✓ → 「应用配装」写入 Player/开局预选 → Play 出击即生效（R 重载保留配装）", MiniStyle());
            GUI.color = Color.white;

            DrawEdges();
            DrawNodes();
            HandleEvents();
            DrawInspector();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            EditorGUILayout.LabelField("武器", GUILayout.Width(34));
            var options = allWeapons.Select(w => new GUIContent(w.displayName)).ToArray();
            int cur = allWeapons.IndexOf(targetWeapon);
            int next = EditorGUILayout.Popup(Mathf.Max(0, cur), options, EditorStyles.toolbarPopup, GUILayout.Width(170));
            if (next != cur && allWeapons.Count > 0) SelectWeapon(allWeapons[Mathf.Clamp(next, 0, allWeapons.Count - 1)]);

            if (GUILayout.Button("＋触发器", EditorStyles.toolbarButton, GUILayout.Width(70)))
                AddNode(SkillNodeType.Trigger, null);
            if (GUILayout.Button("＋斩击", EditorStyles.toolbarButton, GUILayout.Width(60)))
                AddNode(SkillNodeType.Action, null);
            if (GUILayout.Button("＋效果", EditorStyles.toolbarButton, GUILayout.Width(60)))
                ShowEffectModuleMenu();

            GUILayout.FlexibleSpace();

            EditorGUILayout.LabelField("配装：", GUILayout.Width(38));
            foreach (var a in LoadoutAccessoryList())
            {
                bool on = loadoutChecked.Contains(a);
                bool now = GUILayout.Toggle(on, a.displayName, EditorStyles.toolbarButton, GUILayout.Width(Mathf.Max(64, a.displayName.Length * 14 + 24)));
                if (now && !on) loadoutChecked.Add(a);
                else if (!now && on) loadoutChecked.Remove(a);
            }

            if (GUILayout.Button("导出JSON", EditorStyles.toolbarButton, GUILayout.Width(70))) ExportJson();
            if (GUILayout.Button("导入JSON", EditorStyles.toolbarButton, GUILayout.Width(70))) ImportJson();
            if (GUILayout.Button("应用配装", EditorStyles.toolbarButton, GUILayout.Width(70))) ApplyLoadoutToScene();

            EditorGUILayout.EndHorizontal();
        }

        private IEnumerable<AccessoryConfig> LoadoutAccessoryList()
        {
            if (AssetDatabase.IsValidFolder(AccessoryDir))
                foreach (var g in AssetDatabase.FindAssets("t:AccessoryConfig", new[] { AccessoryDir }))
                {
                    var a = AssetDatabase.LoadAssetAtPath<AccessoryConfig>(AssetDatabase.GUIDToAssetPath(g));
                    if (a != null) yield return a;
                }
        }

        // ---- 网格 ----

        private void DrawGrid(Rect canvas)
        {
            if (gridTex == null)
            {
                gridTex = new Texture2D(1, 1);
                gridTex.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f));
                gridTex.Apply();
            }
            GUI.DrawTexture(canvas, gridTex);

            float step = zoom > 0.7f ? 60f : 120f;
            Handles.color = GridColor;
            float first = Mathf.Floor(ToCanvas(canvas.min).x / step) * step;
            for (float cx = first; ; cx += step)
            {
                float sx = ToScreen(new Vector2(cx, 0)).x;
                if (sx > canvas.xMax) break;
                if (sx >= canvas.xMin) Handles.DrawLine(new Vector3(sx, canvas.yMin), new Vector3(sx, canvas.yMax));
            }
            first = Mathf.Floor(ToCanvas(canvas.min).y / step) * step;
            for (float cy = first; ; cy += step)
            {
                float sy = ToScreen(new Vector2(0, cy)).y;
                if (sy > canvas.yMax) break;
                if (sy >= canvas.yMin) Handles.DrawLine(new Vector3(canvas.xMin, sy), new Vector3(canvas.xMax, sy));
            }
        }

        // ---- 节点几何 ----

        private static Vector2 NodeSize(SkillGraphNode n) => n == null ? new Vector2(220, 80) : n.type switch
        {
            SkillNodeType.Trigger => new Vector2(230, 96),
            SkillNodeType.Action => new Vector2(260, 118),
            SkillNodeType.Effect => new Vector2(240, n.expanded ? 150f : 64f),
            _ => new Vector2(220, 80),
        };

        private Rect NodeScreenRect(SkillGraphNode n)
        {
            var size = NodeSize(n) * zoom;
            return new Rect(ToScreen(new Vector2(n.x, n.y)), size);
        }

        private static Vector2 PortScreenPos(SkillGraphNode n, string port, float zoom, Vector2 pan)
        {
            var size = NodeSize(n) * zoom;
            Vector2 origin = new Vector2(n.x, n.y) * zoom + pan;
            switch (port)
            {
                case "out": return origin + new Vector2(size.x, size.y * 0.35f);                       // 触发/斩击：右上出
                case "in": return origin;                                                              // 入：左上
                default:                                                                               // 斩击五槽出：右侧纵排
                    int idx = System.Array.IndexOf(SlashHookRegistry.Ports, port);
                    return origin + new Vector2(size.x, 40 * zoom + idx * 22 * zoom);
            }
        }

        private static Color PortColor(string port)
        {
            if (port == "out") return new Color(0.4f, 1f, 0.6f);
            if (port == "in") return new Color(1f, 0.8f, 0.4f);

            SlashHookInfo info = SlashHookRegistry.ByPort(port);
            if (info == null) return Color.white;
            switch (info.hook)
            {
                case SlashHook.OnBulletHit: return new Color(1f, 0.4f, 0.9f);
                case SlashHook.OnEnemyHit: return new Color(1f, 0.25f, 0.3f);
                case SlashHook.OnDestructibleHit: return new Color(0.9f, 0.55f, 0.2f);
                case SlashHook.OnSolidHit: return new Color(0.6f, 0.6f, 1f);
                case SlashHook.OnSlashEnd: return new Color(0.4f, 1f, 1f);
                default: return Color.white;
            }
        }

        private static string PortName(string port)
        {
            if (port == "out") return "触发";
            if (port == "in") return "斩击";
            SlashHookInfo info = SlashHookRegistry.ByPort(port);
            return info != null ? info.displayName : port;
        }

        // ---- 连线 ----

        private void DrawEdges()
        {
            if (graph == null) return;
            foreach (var e in graph.edges)
            {
                var from = graph.FindNode(e.fromGuid);
                var to = graph.FindNode(e.toGuid);
                if (from == null || to == null) continue;
                Vector3 a = PortScreenPos(from, e.fromPort, zoom, pan);
                Vector3 b = PortScreenPos(to, "in", zoom, pan);
                Vector3 tan = new Vector3(Mathf.Max(40f, Mathf.Abs(b.x - a.x) * 0.5f), 0, 0);
                bool active = selectedGuid == e.fromGuid || selectedGuid == e.toGuid;
                Handles.color = active ? new Color(1f, 1f, 0.4f) : PortColor(e.fromPort);
                Handles.DrawBezier(a, b, a + tan, b - tan, Handles.color, null, active ? 3f : 2f);
                // 端口名（中点小标签）
                Vector3 mid = Bezier(a, a + tan, b - tan, b, 0.5f);
                GUI.Label(new Rect(mid.x + 4, mid.y - 10, 120, 16), PortName(e.fromPort), MiniStyle());
            }

            // 待连接预览
            if (connectFromGuid != null)
            {
                var from = graph.FindNode(connectFromGuid);
                Vector3 a = PortScreenPos(from, connectFromPort, zoom, pan);
                Vector3 b = Event.current.mousePosition;
                Vector3 tan = new Vector3(Mathf.Max(40f, Mathf.Abs(b.x - a.x) * 0.5f), 0, 0);
                Handles.color = new Color(1f, 1f, 0.4f, 0.9f);
                Handles.DrawBezier(a, b, a + tan, b - tan, Handles.color, null, 2f);
            }
        }

        private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }

        // ---- 节点绘制 ----

        private void DrawNodes()
        {
            if (graph == null) return;
            string deleteGuid = null;
            foreach (var n in graph.nodes)
            {
                Rect r = NodeScreenRect(n);
                bool sel = selectedGuid == n.guid;
                GUI.Box(r, GUIContent.none, sel ? "flow node 1 on" : "flow node 1");

                float y = r.y + 4;
                switch (n.type)
                {
                    case SkillNodeType.Trigger: DrawTriggerNode(n, r, ref y); break;
                    case SkillNodeType.Action: DrawActionNode(n, r, ref y); break;
                    case SkillNodeType.Effect: DrawEffectNode(n, r, ref y); break;
                }

                // 端口圆点
                foreach (var p in NodePorts(n))
                {
                    Vector2 ps = PortScreenPos(n, p.Port, zoom, pan);
                    Handles.color = PortColor(p.Port);
                    Handles.DrawSolidDisc(ps, Vector3.forward, 6 * zoom);
                }

                // 删除按钮（标题栏右上）
                if (GUI.Button(new Rect(r.x + r.width - 24 * zoom, r.y + 2, 20 * zoom, 18 * zoom), "×"))
                    deleteGuid = n.guid;
            }
            // 不在枚举 graph.nodes 期间修改集合。
            if (deleteGuid != null) DeleteNode(deleteGuid);
        }

        private struct NodePort { public string Port; public Vector2 ScreenPos; }

        private IEnumerable<NodePort> NodePorts(SkillGraphNode n)
        {
            yield return new NodePort { Port = PortOf(n), ScreenPos = PortScreenPos(n, PortOf(n), zoom, pan) };
            if (n.type == SkillNodeType.Action)
                foreach (string p in SlashHookRegistry.Ports)
                    yield return new NodePort { Port = p, ScreenPos = PortScreenPos(n, p, zoom, pan) };
        }

        private static string PortOf(SkillGraphNode n) => n.type switch
        {
            SkillNodeType.Trigger => "out",
            SkillNodeType.Action => "in",
            SkillNodeType.Effect => "in",
            _ => "in",
        };

        private void DrawTriggerNode(SkillGraphNode n, Rect r, ref float y)
        {
            GUI.color = new Color(0.4f, 1f, 0.6f);
            GUI.Label(new Rect(r.x + 8, y, r.width - 16, 20 * zoom), "⚡ " + SkillTriggerNames.Label(n.triggerType), TitleStyle());
            GUI.color = Color.white;
            y += 24 * zoom;

            EditorGUI.BeginChangeCheck();
            var all = Sword.Core.Skills.StatKeyNames.All; // 占位避免未使用告警的写法无需——触发器下拉用 SkillTriggerNames
            var triggerLabels = System.Enum.GetValues(typeof(SkillTriggerType))
                .Cast<Sword.Core.Skills.SkillTriggerType>().Select(SkillTriggerNames.Label).ToArray();
            var triggerValues = System.Enum.GetValues(typeof(SkillTriggerType))
                .Cast<Sword.Core.Skills.SkillTriggerType>().ToArray();
            int ti = System.Array.IndexOf(triggerValues, n.triggerType);
            int ni = EditorGUI.Popup(new Rect(r.x + 10, y, r.width - 60 * zoom, 18 * zoom), ti,
                triggerLabels, MiniStyle());
            if (ni != ti) n.triggerType = triggerValues[ni];
            y += 20 * zoom;

            if (n.triggerType == SkillTriggerType.LeftTap || n.triggerType == SkillTriggerType.RightTap)
            {
                GUI.Label(new Rect(r.x + 10, y, 90 * zoom, 16 * zoom), "轻击阈值", MiniStyle());
                n.tapThreshold = EditorGUI.Slider(new Rect(r.x + 100 * zoom, y, r.width - 110 * zoom, 16 * zoom),
                    n.tapThreshold, 0f, 1f);
                y += 18 * zoom;
            }
            if (n.triggerType == SkillTriggerType.LeftLayerGate)
            {
                GUI.Label(new Rect(r.x + 10, y, 90 * zoom, 16 * zoom), "层数门", MiniStyle());
                n.layerGate = EditorGUI.IntField(new Rect(r.x + 100 * zoom, y, 40 * zoom, 16 * zoom), n.layerGate);
                y += 18 * zoom;
            }
            if (EditorGUI.EndChangeCheck()) SaveGraph();
        }

        private void DrawActionNode(SkillGraphNode n, Rect r, ref float y)
        {
            GUI.color = new Color(0.35f, 0.85f, 1f);
            GUI.Label(new Rect(r.x + 8, y, r.width - 16, 20 * zoom), "⚔ 斩击行为", TitleStyle());
            GUI.color = Color.white;
            y += 24 * zoom;

            var a = n.action;
            EditorGUI.BeginChangeCheck();
            GUI.Label(new Rect(r.x + 10, y, 40 * zoom, 16 * zoom), "伤害", MiniStyle());
            a.damage = EditorGUI.FloatField(new Rect(r.x + 55 * zoom, y, r.width - 65 * zoom, 16 * zoom), a.damage);
            y += 18 * zoom;
            GUI.Label(new Rect(r.x + 10, y, 40 * zoom, 16 * zoom), "轻距", MiniStyle());
            a.minDistance = EditorGUI.FloatField(new Rect(r.x + 55 * zoom, y, r.width - 65 * zoom, 16 * zoom), a.minDistance);
            y += 18 * zoom;
            GUI.Label(new Rect(r.x + 10, y, 40 * zoom, 16 * zoom), "满距", MiniStyle());
            a.maxDistance = EditorGUI.FloatField(new Rect(r.x + 55 * zoom, y, r.width - 65 * zoom, 16 * zoom), a.maxDistance);
            y += 18 * zoom;
            GUI.Label(new Rect(r.x + 10, y, 40 * zoom, 16 * zoom), "耗层", MiniStyle());
            a.layerCost = EditorGUI.IntField(new Rect(r.x + 55 * zoom, y, r.width - 65 * zoom, 16 * zoom), a.layerCost);
            y += 18 * zoom;
            if (EditorGUI.EndChangeCheck()) SaveGraph();
        }

        private void DrawEffectNode(SkillGraphNode n, Rect r, ref float y)
        {
            GUI.color = new Color(1f, 0.65f, 0.3f);
            GUI.Label(new Rect(r.x + 8, y, r.width - 16, 20 * zoom),
                "✦ " + (n.module != null ? n.module.Title : "效果"), TitleStyle());
            GUI.color = Color.white;
            y += 24 * zoom;

            // 模块选择：库存中文下拉（扫 Modules 目录全部模块资产）
            var lib = ModuleLibrary();
            var titles = lib.Select(m => m.Title).ToList();
            titles.Insert(0, "（未绑定模块）");
            int cur = -1;
            if (n.module != null)
                for (int i = 1; i < titles.Count; i++)
                    if (lib[i - 1] == n.module) { cur = i; break; }

            int sel = EditorGUI.Popup(new Rect(r.x + 10, y, r.width - 20 * zoom, 16 * zoom),
                cur < 0 ? 0 : cur, titles.ToArray(), MiniStyle());
            if (sel != cur)
            {
                n.module = sel == 0 ? null : lib[sel - 1];
                SaveGraph();
            }
            y += 20 * zoom;

            if (n.module == null)
            {
                GUI.Label(new Rect(r.x + 10, y, r.width - 20, 16 * zoom), "（选择一个效果模块）", MiniStyle());
                return;
            }

            // 中文描述行
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            GUI.Label(new Rect(r.x + 10, y, r.width - 20 * zoom, 30 * zoom), n.module.description, MiniStyle());
            GUI.color = Color.white;
            y += 28 * zoom;

            int ri = (int)n.role;
            int rn = GUI.Toolbar(new Rect(r.x + 10, y, r.width - 20, 18 * zoom), ri,
                new[] { "替换保底", "追加" }, MiniStyle());
            if (rn != ri) { n.role = (ModuleRole)rn; SaveGraph(); }
            y += 20 * zoom;

            if (!n.expanded) return;

            // 模块参数内嵌（SerializedObject 直绘，跳过中文名/描述——已在节点显示）
            var so = new SerializedObject(n.module);
            EditorGUI.BeginChangeCheck();
            var it = so.GetIterator();
            if (it.NextVisible(true))
                do
                {
                    if (it.name == "m_Script" || it.name == "displayName" || it.name == "description") continue;
                    EditorGUILayout.PropertyField(it, true);
                }
                    while (it.NextVisible(false));
            if (EditorGUI.EndChangeCheck())
            {
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(n.module);
                AssetDatabase.SaveAssets();
            }
        }

        // ---- 交互 ----

        private void HandleEvents()
        {
            if (graph == null) return;
            Event e = Event.current;
            Vector2 m = e.mousePosition;
            Vector2 mc = ToCanvas(m);

            // 连线中：松手落点判定
            if (connectFromGuid != null && e.type == EventType.MouseUp && e.button == 0)
            {
                TryCompleteConnect(m);
                connectFromGuid = null;
                e.Use();
                Repaint();
                return;
            }

            // 节点拖拽进行中
            if (dragNode != null && dragNode.Dragging && e.type == EventType.MouseDrag)
            {
                var n = dragNode.Data;
                Vector2 pos = mc - dragNode.DragOffset;
                Vector2 cMin = ToCanvas(canvasRect.min);
                Vector2 cMax = ToCanvas(canvasRect.max);
                var size = NodeSize(n);
                pos.x = Mathf.Clamp(pos.x, cMin.x, Mathf.Max(cMin.x, cMax.x - size.x));
                pos.y = Mathf.Clamp(pos.y, cMin.y, Mathf.Max(cMin.y, cMax.y - size.y));
                n.x = pos.x; n.y = pos.y;
                e.Use();
                Repaint();
                return;
            }
            if (dragNode != null && dragNode.Dragging && e.type == EventType.MouseUp)
            {
                dragNode.Dragging = false;
                dragNode = null;
                SaveGraph();
                e.Use();
                Repaint();
                return;
            }

            // 参数面板点击：取消节点选择（事件放行给面板控件）
            if (e.type == EventType.MouseDown && inspectorRect.Contains(m))
            {
                selectedGuid = null;
                Repaint();
                return;
            }

            // 画布外事件不进画布逻辑
            if (!canvasRect.Contains(m)) return;

            // 右键：近连线删除 → 否则平移
            if (e.type == EventType.MouseDown && e.button == 1)
            {
                SkillGraphEdge edge = NearestEdge(m, 14f);
                if (edge != null) { DeleteEdge(edge); e.Use(); return; }
                panning = true; panStart = pan; mouseStart = m;
                e.Use();
                return;
            }
            if (panning && e.type == EventType.MouseDrag && e.button == 1)
            {
                pan = panStart + (m - mouseStart);
                e.Use();
                Repaint();
                return;
            }
            if (e.type == EventType.MouseUp && e.button == 1) { panning = false; e.Use(); return; }

            // Ctrl+左键平移
            if (e.type == EventType.MouseDown && e.button == 0 && e.control)
            { panning = true; panStart = pan; mouseStart = m; e.Use(); return; }
            if (panning && e.type == EventType.MouseDrag && e.button == 0 && e.control)
            { pan = panStart + (m - mouseStart); e.Use(); Repaint(); return; }
            if (e.type == EventType.MouseUp && e.button == 0 && panning) { panning = false; e.Use(); return; }

            // 滚轮缩放（画布内）
            if (e.type == EventType.ScrollWheel)
            {
                float old = zoom;
                zoom = Mathf.Clamp(zoom * (1f - e.delta.y * 0.08f), 0.4f, 1.8f);
                pan = m - (m - pan) * (zoom / old);
                e.Use();
                Repaint();
                return;
            }

            // 节点命中：开始拖拽（拖动节点整体，非字段区域）
            var hit = HitNode(m);
            if (e.type == EventType.MouseDown && e.button == 0 && !e.control && hit != null && !InFieldZone(hit, m))
            {
                selectedGuid = hit.guid;
                dragNode = new ModuleNode { Data = hit, Dragging = true, DragOffset = mc - new Vector2(hit.x, hit.y) };
                e.Use();
                Repaint();
                return;
            }

            // 双击节点：展开/收起参数
            if (e.type == EventType.MouseDown && e.button == 0 && e.clickCount == 2 && hit != null)
            { hit.expanded = !hit.expanded; SaveGraph(); e.Use(); Repaint(); return; }

            // 空白左键：取消选择
            if (e.type == EventType.MouseDown && e.button == 0 && !e.control && hit == null)
            { selectedGuid = null; Repaint(); }

            // 端口点击：开始连线（输出端口）
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                foreach (var n in graph.nodes)
                    foreach (var p in NodePorts(n).ToList())
                    {
                        bool isOut = p.Port == "out" || SlashHookRegistry.Ports.Contains(p.Port);
                        if (!isOut) continue;
                        if (Vector2.Distance(p.ScreenPos, m) <= 10 * zoom)
                        {
                            connectFromGuid = n.guid; connectFromPort = p.Port;
                            e.Use(); Repaint();
                            return;
                        }
                    }
            }

            // Ctrl+V 无关；Shift+删除节点（键盘 Delete）
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete && selectedGuid != null)
            { DeleteNode(selectedGuid); e.Use(); }
        }

        private bool InFieldZone(SkillGraphNode n, Vector2 screen)
        {
            // 字段区（节点中下部）不允许拖拽启动——字段控件自己吃事件，这里仅防御性排除
            Rect r = NodeScreenRect(n);
            return screen.y > r.y + 24 * zoom && n.expanded;
        }

        private SkillGraphNode HitNode(Vector2 screen)
        {
            foreach (var n in graph.nodes.OrderByDescending(x => x.y))
                if (NodeScreenRect(n).Contains(screen)) return n;
            return null;
        }

        private SkillGraphEdge NearestEdge(Vector2 screen, float maxDist)
        {
            SkillGraphEdge best = null; float bestD = maxDist;
            foreach (var e in graph.edges)
            {
                var from = graph.FindNode(e.fromGuid);
                var to = graph.FindNode(e.toGuid);
                if (from == null || to == null) continue;
                Vector3 a = PortScreenPos(from, e.fromPort, zoom, pan);
                Vector3 b = PortScreenPos(to, "in", zoom, pan);
                for (int i = 0; i <= 10; i++)
                {
                    Vector3 p = Bezier(a, a + new Vector3((b.x - a.x) * 0.5f, 0), b - new Vector3((b.x - a.x) * 0.5f, 0), b, i / 10f);
                    float d = Vector2.Distance(p, screen);
                    if (d < bestD) { bestD = d; best = e; }
                }
            }
            return best;
        }

        private void DeleteEdge(SkillGraphEdge edge)
        {
            if (graph == null || edge == null || !graph.edges.Contains(edge)) return;
            Undo.RecordObject(graph, "Delete Skill Edge");
            graph.edges.Remove(edge);
            SaveGraph();
            Repaint();
        }

        private void TryCompleteConnect(Vector2 mouse)
        {
            var from = graph.FindNode(connectFromGuid);
            if (from == null) return;

            // 找落点：任意节点的 in 端口
            foreach (var n in graph.nodes)
            {
                Vector2 inPos = PortScreenPos(n, "in", zoom, pan);
                if (Vector2.Distance(inPos, mouse) > 16 * zoom) continue;
                if (n.guid == connectFromGuid) return;

                bool valid =
                    (from.type == SkillNodeType.Trigger && n.type == SkillNodeType.Action && connectFromPort == "out") ||
                    (from.type == SkillNodeType.Action && n.type == SkillNodeType.Effect && SlashHookRegistry.Ports.Contains(connectFromPort));
                if (!valid)
                {
                    ShowNotification(new GUIContent("只能：触发→斩击 / 斩击端口→效果"));
                    return;
                }
                if (graph.edges.Any(x => x.fromGuid == connectFromGuid && x.fromPort == connectFromPort && x.toGuid == n.guid))
                    return; // 已存在
                Undo.RecordObject(graph, "Add Skill Edge");
                graph.edges.Add(new SkillGraphEdge { fromGuid = connectFromGuid, fromPort = connectFromPort, toGuid = n.guid });
                SaveGraph();
                Repaint();
                return;
            }
        }

        // ---- 节点增删 ----

        private void AddNode(SkillNodeType type, SlashModule module)
        {
            if (graph == null) return;
            var n = new SkillGraphNode
            {
                type = type,
                x = ToCanvas(new Vector2(canvasRect.center.x, canvasRect.center.y)).x - 100 + UnityEngine.Random.Range(-20, 20),
                y = ToCanvas(new Vector2(canvasRect.center.x, canvasRect.center.y)).y - 40 + UnityEngine.Random.Range(-20, 20),
            };
            if (type == SkillNodeType.Effect) n.module = module;
            Undo.RecordObject(graph, "Add Skill Node");
            graph.nodes.Add(n);
            selectedGuid = n.guid;
            SaveGraph();
            Repaint();
        }

        private void ShowEffectModuleMenu()
        {
            var menu = new GenericMenu();
            foreach (SlashHookInfo hookInfo in SlashHookRegistry.All)
                foreach (var type in TypeCache.GetTypesDerivedFrom(SlashHookRegistry.BaseTypeOf(hookInfo.hook))
                             .Where(x => !x.IsAbstract).OrderBy(x => x.Name))
                {
                    var captured = type;
                    string label = ModuleCnNames.TryGetValue(captured, out string cn) ? cn : captured.Name.Replace("Module", "");
                    menu.AddItem(new GUIContent($"{hookInfo.hook}/{label}"), false, () =>
                    {
                        var created = CreateModuleAsset(captured);
                        if (created != null) AddNode(SkillNodeType.Effect, created);
                    });
                }
            menu.ShowAsContext();
        }

        // ---- 模块库存 ----

        private List<SlashModule> moduleLibrary = new List<SlashModule>();
        private float moduleLibraryRefreshTime = -999f;

        private List<SlashModule> ModuleLibrary()
        {
            // 每 3s 刷新一次（扫描目录较重；新建模块后自动刷新）
            if (moduleLibrary.Count == 0 || Time.realtimeSinceStartup - moduleLibraryRefreshTime > 3f)
                RefreshModuleLibrary();
            return moduleLibrary;
        }

        private void RefreshModuleLibrary()
        {
            moduleLibraryRefreshTime = Time.realtimeSinceStartup;
            moduleLibrary.Clear();
            if (AssetDatabase.IsValidFolder(ModuleDir))
                foreach (var g in AssetDatabase.FindAssets("t:SlashModule", new[] { ModuleDir }))
                {
                    var m = AssetDatabase.LoadAssetAtPath<SlashModule>(AssetDatabase.GUIDToAssetPath(g));
                    if (m != null) moduleLibrary.Add(m);
                }
            moduleLibrary.Sort((a, b) => string.CompareOrdinal(a.Title, b.Title));
        }

        // ---- 模块类型中文名（新建模块默认命名） ----

        private static readonly Dictionary<System.Type, string> ModuleCnNames = new()
        {
            { typeof(BounceOnBulletShatterModule), "斩碎子弹·反弹" },
            { typeof(BounceOnBreakModule), "破墙·反弹" },
            { typeof(DeflectToProjectileModule), "斩碎子弹·化樱花弹" },
            { typeof(RingSlashModule), "终点环形斩切" },
            { typeof(BulletDeflectModule), "弹反子弹" },
        };

        private static SlashHook HookOf(System.Type t) => SlashHookRegistry.HookOfType(t);

        private static SlashModule CreateModuleAsset(System.Type type)
        {
            if (!AssetDatabase.IsValidFolder(ModuleDir))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Data/Skills"))
                    AssetDatabase.CreateFolder("Assets/Data", "Skills");
                AssetDatabase.CreateFolder("Assets/Data/Skills", "Modules");
            }
            string path = AssetDatabase.GenerateUniqueAssetPath($"{ModuleDir}/Mod_{type.Name}.asset");
            var asset = (SlashModule)ScriptableObject.CreateInstance(type);
            asset.displayName = ModuleCnNames.TryGetValue(type, out string cn) ? cn : type.Name.Replace("Module", "");
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            RefreshAllBlueprintWindows();
            EditorGUIUtility.PingObject(asset);
            return asset;
        }

        internal static void RefreshAllBlueprintWindows()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<SkillBlueprintWindow>())
                w.RefreshModuleLibrary();
        }

        private void DeleteNode(string guid)
        {
            if (graph == null || graph.FindNode(guid) == null) return;
            Undo.RecordObject(graph, "Delete Skill Node");
            graph.nodes.RemoveAll(x => x.guid == guid);
            graph.edges.RemoveAll(x => x.fromGuid == guid || x.toGuid == guid);
            if (selectedGuid == guid) selectedGuid = null;
            if (connectFromGuid == guid) { connectFromGuid = null; connectFromPort = null; }
            if (dragNode != null && dragNode.Data.guid == guid) dragNode = null;
            SaveGraph();
            Repaint();
        }

        // ---- 右侧面板 ----

        private void DrawInspector()
        {
            GUILayout.BeginArea(inspectorRect, GUI.skin.box);
            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);

            EditorGUILayout.LabelField("技能图", EditorStyles.boldLabel);
            EditorGUILayout.ObjectField("资产", graph, typeof(SkillGraph), false);
            EditorGUILayout.LabelField($"节点 {graph?.nodes.Count ?? 0} ｜ 连线 {graph?.edges.Count ?? 0}", EditorStyles.miniLabel);
            EditorGUILayout.Space(4);

            var node = graph?.FindNode(selectedGuid);
            if (node != null)
            {
                EditorGUILayout.LabelField("选中节点", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(SkillTriggerNames.LabelSafe(node), EditorStyles.miniLabel);
                EditorGUILayout.HelpBox("参数已内嵌在节点上直接编辑。Delete 删除选中节点；右键点连线删除连线。", MessageType.None);
            }
            else if (targetWeapon != null)
            {
                EditorGUILayout.LabelField($"武器：{targetWeapon.displayName}", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "组合流程：①添加触发器（左键轻击/蓄力完成/层数门…）→ ②添加斩击行为并从触发器连线 → ③从斩击右侧端口（斩碎子弹/命中敌人/击破障碍/斩击终点）连出效果节点。\n" +
                    "不同层数 = 多个层数门触发器连不同斩击。", MessageType.Info);
            }

            EditorGUILayout.Space(8);
            DrawModuleLibrary();

            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // ---- 模块库（库存）：全部可用效果模块，一键入画布 ----

        private void DrawModuleLibrary()
        {
            EditorGUILayout.LabelField("模块库（库存）", EditorStyles.boldLabel);
            RefreshModuleLibraryIfNeeded();
            if (moduleLibrary.Count == 0)
            {
                EditorGUILayout.HelpBox("库为空——点「＋效果」创建，或菜单 Tools → SWORD → 技能资产 → 生成示例资产。", MessageType.None);
                return;
            }

            foreach (var m in moduleLibrary)
            {
                bool inGraph = graph != null && graph.nodes.Any(x =>
                    x.type == SkillNodeType.Effect && x.module == m);
                EditorGUILayout.BeginHorizontal(GUI.skin.box);

                EditorGUILayout.BeginVertical();
                GUI.color = inGraph ? new Color(0.4f, 1f, 1f) : Color.white;
                EditorGUILayout.LabelField(m.Title, EditorStyles.boldLabel);
                GUI.color = new Color(1f, 1f, 1f, 0.6f);
                EditorGUILayout.LabelField(m.description, EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"槽位：{m.SlotLabel()}", EditorStyles.miniLabel);
                GUI.color = Color.white;
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(52));
                if (GUILayout.Button(inGraph ? "在图中" : "＋画布", GUILayout.Height(34)))
                {
                    if (!inGraph) AddNode(SkillNodeType.Effect, m);
                    SelectEffectNode(m);
                }
                EditorGUILayout.EndVertical();

                EditorGUILayout.EndHorizontal();
            }
        }

        private void SelectEffectNode(SlashModule m)
        {
            var node = graph.nodes.FirstOrDefault(x => x.type == SkillNodeType.Effect && x.module == m);
            if (node != null) { selectedGuid = node.guid; Repaint(); }
        }

        private void RefreshModuleLibraryIfNeeded()
        {
            if (Time.realtimeSinceStartup - moduleLibraryRefreshTime > 3f)
                RefreshModuleLibrary();
        }

        // ---- JSON / 应用 ----

        private void ExportJson()
        {
            if (graph == null) return;
            if (!AssetDatabase.IsValidFolder(GraphDir)) AssetDatabase.CreateFolder("Assets/Data", "SkillGraphs");
            string path = $"{GraphDir}/{graph.name}.json";
            System.IO.File.WriteAllText(path, JsonUtility.ToJson(graph, true));
            AssetDatabase.ImportAsset(path);
            Debug.Log($"[SWORD 蓝图] 已导出 {path}");
        }

        private void ImportJson()
        {
            if (graph == null) return;
            string path = $"{GraphDir}/{graph.name}.json";
            if (!System.IO.File.Exists(path)) { Debug.LogWarning($"[SWORD 蓝图] 无 {path}"); return; }
            JsonUtility.FromJsonOverwrite(System.IO.File.ReadAllText(path), graph);
            SaveGraph();
            Debug.Log($"[SWORD 蓝图] 已导入 {path}");
        }

        private void ApplyLoadoutToScene()
        {
            var player = (PlayerController)Object.FindObjectOfType(typeof(PlayerController));
            if (player == null)
            {
                EditorUtility.DisplayDialog("SWORD 武器蓝图", "当前场景没有 PlayerController（先打开关卡场景）。", "好");
                return;
            }
            var loadout = player.GetComponent<PlayerLoadout>();
            if (loadout == null) loadout = player.gameObject.AddComponent<PlayerLoadout>();
            Undo.RecordObject(loadout, "Apply Blueprint Loadout");

            var so = new SerializedObject(loadout);
            var weapon = targetWeapon;
            so.FindProperty("weapon").objectReferenceValue = weapon;
            var accList = so.FindProperty("accessories");
            accList.arraySize = loadoutChecked.Count;
            for (int i = 0; i < loadoutChecked.Count; i++)
                accList.GetArrayElementAtIndex(i).objectReferenceValue = loadoutChecked[i];
            so.ApplyModifiedProperties();
            if (Application.isPlaying) loadout.Rebuild();
            EditorUtility.SetDirty(loadout);

            if (weapon != null) PlayerPrefs.SetString("SWORD.Loadout.Weapon", weapon.name);
            var names = loadoutChecked.Where(a => a != null).Select(a => a.name).ToList();
            PlayerPrefs.SetString("SWORD.Loadout.Accessories", string.Join(";", names));
            PlayerPrefs.Save();

            Debug.Log($"[SWORD 武器蓝图] 已应用：{weapon?.displayName} + {loadoutChecked.Count} 饰品（含持久化）");
        }
    }
}
