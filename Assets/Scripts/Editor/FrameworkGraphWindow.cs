using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Sword.Editor
{
    /// <summary>Shared IMGUI graph canvas. Runtime assets have no UnityEditor dependency.</summary>
    public abstract class FrameworkGraphWindow : EditorWindow
    {
        protected sealed class NodeView
        {
            public string id, title, subtitle;
            public Vector2 position;
        }
        protected sealed class EdgeView
        {
            public string from, to, label;
            public int index;
        }
        protected abstract UnityEngine.Object GraphObject { get; }
        protected abstract List<NodeView> Nodes();
        protected abstract List<EdgeView> Edges();
        protected abstract void Toolbar();
        protected abstract void InspectorGUI();
        protected abstract void MoveNode(string id, Vector2 position);
        protected abstract void Connect(string from, string to);
        protected abstract void DeleteNode(string id);
        protected abstract void DeleteEdge(int index);
        protected abstract void AddNode(Vector2 position);
        protected string selectedId;
        protected int selectedEdge = -1;
        protected Vector2 pan = new Vector2(30, 30);
        private Vector2 inspectorScroll;
        private string dragging, connecting;
        private bool panning;
        private float zoom = 1;
        private Rect canvas;
        private const float Width = 184, Height = 76;

        [MenuItem("Tools/SWORD/框架图/导航")]
        public static void OpenHub() => GetWindow<FrameworkGraphHub>("SWORD 图导航");
        protected virtual void OnEnable() { Undo.undoRedoPerformed += OnUndoRedo; minSize = new Vector2(900, 500); }
        protected virtual void OnDisable() { Undo.undoRedoPerformed -= OnUndoRedo; }
        private void OnUndoRedo()
        {
            selectedEdge = -1;
            dragging = connecting = null;
            panning = false;
            Repaint();
        }
        protected void Changed() { if (GraphObject != null) EditorUtility.SetDirty(GraphObject); Repaint(); }
        protected void Record(string label) { if (GraphObject != null) Undo.RecordObject(GraphObject, label); }
        protected void Save() { AssetDatabase.SaveAssets(); }
        protected void FocusNode(string id)
        {
            selectedId = id; selectedEdge = -1;
            var node = Nodes().Find(n => n.id == id);
            if (node != null) pan = canvas.size * 0.5f - node.position * zoom - new Vector2(Width, Height) * zoom * 0.5f;
            Repaint();
        }
        protected void ResetView() { pan = new Vector2(30, 30); zoom = 1; Repaint(); }
        protected virtual void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)) Toolbar();
            canvas = new Rect(0, 23, Mathf.Max(100, position.width - 340), Mathf.Max(100, position.height - 23));
            GUI.Box(canvas, GUIContent.none);
            if (GraphObject != null) DrawCanvas();
            GUILayout.BeginArea(new Rect(canvas.xMax + 5, 26, 330, position.height - 30));
            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);
            InspectorGUI();
            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        private Rect NodeRect(NodeView n) => new Rect(canvas.position + pan + n.position * zoom, new Vector2(Width, Height) * zoom);
        private Vector2 Input(NodeView n) => new Vector2(NodeRect(n).xMin, NodeRect(n).center.y);
        private Vector2 Output(NodeView n) => new Vector2(NodeRect(n).xMax, NodeRect(n).center.y);
        private Vector2 ToGraph(Vector2 screen) => (screen - canvas.position - pan) / zoom;
        private void DrawCanvas()
        {
            var nodes = Nodes(); var edges = Edges(); var e = Event.current;
            if (selectedEdge >= 0 && !edges.Exists(edge => edge.index == selectedEdge)) selectedEdge = -1;
            Handles.BeginGUI();
            foreach (var edge in edges)
            {
                var from = nodes.Find(n => n.id == edge.from); var to = nodes.Find(n => n.id == edge.to);
                if (from == null || to == null) continue;
                Vector2 a = Output(from), b = Input(to);
                Handles.DrawBezier(a, b, a + Vector2.right * 55, b + Vector2.left * 55,
                    selectedEdge == edge.index ? Color.yellow : Color.cyan, null, 3);
                GUI.Label(new Rect((a + b) * 0.5f, new Vector2(170, 22)), "→ " + edge.label, EditorStyles.miniLabel);
            }
            if (connecting != null)
            {
                var from = nodes.Find(n => n.id == connecting);
                if (from != null) Handles.DrawLine(Output(from), e.mousePosition);
                if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag) Repaint();
            }
            Handles.EndGUI();
            foreach (var n in nodes)
            {
                var r = NodeRect(n);
                if (!canvas.Overlaps(r)) continue;
                GUI.Box(r, GUIContent.none, selectedId == n.id ? "SelectionRect" : "HelpBox");
                GUI.Label(new Rect(r.x + 9, r.y + 9, r.width - 16, 23), n.title, EditorStyles.boldLabel);
                GUI.Label(new Rect(r.x + 9, r.y + 33, r.width - 16, 30), n.subtitle, EditorStyles.wordWrappedMiniLabel);
                EditorGUI.DrawRect(new Rect(Input(n) - Vector2.one * 5, Vector2.one * 10), Color.green);
                EditorGUI.DrawRect(new Rect(Output(n) - Vector2.one * 5, Vector2.one * 10), Color.cyan);
            }
            HandleEvents(e, nodes, edges);
        }
        private void HandleEvents(Event e, List<NodeView> nodes, List<EdgeView> edges)
        {
            if (e.type == EventType.MouseUp)
            {
                if (connecting != null)
                {
                    var destination = nodes.Find(n => Vector2.Distance(Input(n), e.mousePosition) < 18);
                    if (destination != null) { Record("Connect Graph"); Connect(connecting, destination.id); Changed(); }
                }
                if (dragging != null || panning || connecting != null) { e.Use(); Changed(); }
                dragging = connecting = null; panning = false;
                return;
            }
            if (e.type == EventType.MouseDrag && (dragging != null || panning))
            {
                if (panning) pan += e.delta;
                else
                {
                    var n = nodes.Find(x => x.id == dragging);
                    if (n != null) MoveNode(n.id, n.position + e.delta / zoom);
                }
                Changed(); e.Use(); return;
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete && canvas.Contains(e.mousePosition))
            {
                if (selectedEdge < 0 && selectedId == null) return;
                Record("Delete Graph Item");
                if (selectedEdge >= 0) DeleteEdge(selectedEdge); else DeleteNode(selectedId);
                selectedEdge = -1; selectedId = null; Changed(); e.Use(); return;
            }
            if (!canvas.Contains(e.mousePosition)) return;
            if (e.type == EventType.ScrollWheel)
            {
                var point = ToGraph(e.mousePosition);
                zoom = Mathf.Clamp(zoom * (1 - e.delta.y * 0.06f), 0.45f, 1.5f);
                pan = e.mousePosition - canvas.position - point * zoom;
                e.Use(); Repaint(); return;
            }
            if (e.type != EventType.MouseDown) return;
            if (e.button == 2 || (e.button == 0 && e.alt)) { panning = true; e.Use(); return; }
            if (e.button == 1)
            {
                var point = ToGraph(e.mousePosition); var menu = new GenericMenu();
                menu.AddItem(new GUIContent("新增节点"), false, () => { Record("Add Graph Node"); AddNode(point); Changed(); });
                if (selectedId != null) menu.AddItem(new GUIContent("删除选中节点"), false, () => { Record("Delete Graph Node"); DeleteNode(selectedId); selectedId = null; Changed(); });
                var owner = GraphObject;
                var selected = edges.Find(edge => edge.index == selectedEdge);
                if (selected != null) menu.AddItem(new GUIContent("删除选中连线"), false, () =>
                {
                    if (!owner || owner != GraphObject || selectedEdge != selected.index) return;
                    var current = Edges().Find(edge => edge.index == selected.index);
                    if (current == null || current.from != selected.from || current.to != selected.to || current.label != selected.label) return;
                    Record("Delete Graph Edge"); DeleteEdge(current.index); selectedEdge = -1; Changed();
                });
                menu.ShowAsContext(); e.Use(); return;
            }
            if (e.button != 0) return;
            foreach (var n in nodes)
                if (Vector2.Distance(Output(n), e.mousePosition) < 14)
                { connecting = n.id; selectedId = n.id; selectedEdge = -1; e.Use(); Repaint(); return; }
            for (int i = nodes.Count - 1; i >= 0; i--)
                if (NodeRect(nodes[i]).Contains(e.mousePosition))
                {
                    selectedId = nodes[i].id; selectedEdge = -1; dragging = selectedId;
                    Record("Move Graph Node"); GUI.FocusControl(null); e.Use(); Repaint(); return;
                }
            selectedId = null; selectedEdge = -1;
            foreach (var edge in edges)
            {
                var a = nodes.Find(n => n.id == edge.from); var b = nodes.Find(n => n.id == edge.to);
                if (a == null || b == null) continue;
                var start = Output(a); var end = Input(b);
                if (HandleUtility.DistancePointBezier(e.mousePosition, start, end,
                    start + Vector2.right * 55, end + Vector2.left * 55) < 12) { selectedEdge = edge.index; break; }
            }
            GUI.FocusControl(null); e.Use(); Repaint();
        }
    }

    public sealed class FrameworkGraphHub : EditorWindow
    {
        private void OnGUI()
        {
            EditorGUILayout.HelpBox("共用画布：敌人状态图、关卡阶段图。角色和技能入口保留原编辑器。", MessageType.Info);
            if (GUILayout.Button("敌人图")) EnemyGraphWindow.Open();
            if (GUILayout.Button("关卡 / 箱庭 / 目标图")) CampaignGraphWindow.Open();
            if (GUILayout.Button("角色 / 时间配置")) CharacterEditorWindow.Open();
            if (GUILayout.Button("技能蓝图（原编辑器）")) GetWindow<SkillBlueprintWindow>("SWORD 技能蓝图");
        }
    }
}
