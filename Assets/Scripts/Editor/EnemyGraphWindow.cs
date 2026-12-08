using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;
using Sword.Core.AI;

namespace Sword.Editor
{
    public sealed class EnemyGraphWindow : FrameworkGraphWindow
    {
        [SerializeField] private EnemyGraph graph;
        private List<EnemyGraphIssue> issues = new List<EnemyGraphIssue>();
        protected override UnityEngine.Object GraphObject => graph;
        [MenuItem("Tools/SWORD/框架图/敌人图")]
        public static void Open() => GetWindow<EnemyGraphWindow>("SWORD 敌人图");
        public static void Open(EnemyGraph asset)
        {
            var window = GetWindow<EnemyGraphWindow>("SWORD 敌人图");
            window.graph = asset; window.selectedId = null; window.selectedEdge = -1; window.ResetView();
        }
        [OnOpenAsset]
        private static bool OpenAsset(int id, int line)
        {
            var asset = EditorUtility.InstanceIDToObject(id) as EnemyGraph;
            if (asset == null) return false;
            Open(asset); return true;
        }
        protected override void Toolbar()
        {
            var next = (EnemyGraph)EditorGUILayout.ObjectField(graph, typeof(EnemyGraph), false, GUILayout.Width(235));
            if (next != graph) { graph = next; selectedId = null; selectedEdge = -1; issues.Clear(); ResetView(); }
            if (GUILayout.Button("新建", EditorStyles.toolbarButton))
            {
                var path = EditorUtility.SaveFilePanelInProject("敌人图", "EnemyGraph", "asset", "保存敌人图");
                if (!string.IsNullOrEmpty(path))
                {
                    graph = CreateInstance<EnemyGraph>(); AssetDatabase.CreateAsset(graph, path);
                    AddNode(Vector2.zero); Save(); ResetView();
                }
            }
            using (new EditorGUI.DisabledScope(graph == null))
            {
                if (GUILayout.Button("+ 状态", EditorStyles.toolbarButton)) { Record("Add Enemy State"); AddNode(new Vector2(40, 40)); Changed(); }
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) Save();
                if (GUILayout.Button("验证", EditorStyles.toolbarButton)) issues = graph.Validate();
            }
            if (GUILayout.Button("复位视图", EditorStyles.toolbarButton)) ResetView();
        }
        protected override List<NodeView> Nodes()
        {
            var result = new List<NodeView>();
            if (graph != null && graph.nodes != null) foreach (var n in graph.nodes)
                if (n != null) result.Add(new NodeView { id = n.id, title = (n.id == graph.entryId ? "▶ " : "") + n.title,
                    subtitle = n.action + " | 能力 " + (n.abilities != null ? n.abilities.Count : 0), position = n.position });
            return result;
        }
        protected override List<EdgeView> Edges()
        {
            var result = new List<EdgeView>();
            if (graph != null && graph.transitions != null) for (int i = 0; i < graph.transitions.Count; i++)
            {
                var e = graph.transitions[i];
                if (e != null) result.Add(new EdgeView { from = e.from, to = e.to, index = i, label = e.condition + " " + e.threshold });
            }
            return result;
        }
        protected override void MoveNode(string id, Vector2 position) { var n = graph.Find(id); if (n != null) n.position = position; }
        protected override void AddNode(Vector2 position)
        {
            var n = new EnemyStateNode { position = position, title = "状态 " + (graph.nodes.Count + 1) };
            graph.nodes.Add(n); if (graph.nodes.Count == 1) graph.entryId = n.id; selectedId = n.id; selectedEdge = -1; Changed();
        }
        protected override void Connect(string from, string to)
        {
            graph.transitions.Add(new EnemyTransition { from = from, to = to });
            selectedEdge = graph.transitions.Count - 1; selectedId = null;
        }
        protected override void DeleteNode(string id)
        {
            graph.nodes.RemoveAll(n => n != null && n.id == id);
            graph.transitions.RemoveAll(e => e != null && (e.from == id || e.to == id));
            if (graph.entryId == id) graph.entryId = graph.nodes.Count > 0 ? graph.nodes[0].id : null;
        }
        protected override void DeleteEdge(int index) { if (index >= 0 && index < graph.transitions.Count) graph.transitions.RemoveAt(index); }
        protected override void InspectorGUI()
        {
            EditorGUILayout.HelpBox("拖动节点；右侧青色端口拖至绿色端口连线。点线编辑条件；Delete / 右键删除；中键或 Alt 拖动平移，滚轮缩放。转换按列表顺序首个命中生效。", MessageType.None);
            if (graph == null) return;
            var so = new SerializedObject(graph); so.Update();
            if (selectedEdge >= 0 && selectedEdge < graph.transitions.Count)
            {
                var property = so.FindProperty("transitions").GetArrayElementAtIndex(selectedEdge);
                EditorGUILayout.LabelField("转换 #" + selectedEdge, EditorStyles.boldLabel);
                DrawProperty(property, "from"); DrawProperty(property, "to");
                DrawProperty(property, "condition"); DrawProperty(property, "threshold"); DrawProperty(property, "script");
                if (GUILayout.Button("删除转换")) { Record("Delete Transition"); DeleteEdge(selectedEdge); selectedEdge = -1; Changed(); return; }
            }
            else
            {
                int index = graph.nodes.FindIndex(n => n != null && n.id == selectedId);
                if (index >= 0)
                {
                    var n = graph.nodes[index];
                    EditorGUILayout.SelectableLabel(n.id, GUILayout.Height(18));
                    if (GUILayout.Button("设为入口")) { Record("Set Enemy Entry"); graph.entryId = n.id; Changed(); }
                    var p = so.FindProperty("nodes").GetArrayElementAtIndex(index);
                    foreach (var field in new[] { "title", "action", "moveSpeed", "range", "damage", "windup", "interval", "projectileSpeed", "projectileLifetime", "requireLineOfSight", "abilities", "requestWorldFlow", "worldFlow", "flowPriority" }) DrawProperty(p, field);
                    if (GUILayout.Button("创建并绑定能力脚本资产…")) ScriptMenu(n);
                    EditorGUILayout.HelpBox("能力继承 EnemyNodeScript：Enter/Tick/Exit；条件继承 EnemyTransitionScript。可变状态放 context.Memory，不能放共享资产字段。阶段强制流速需 EnemyTimeRequestBridge。", MessageType.Info);
                }
            }
            if (so.ApplyModifiedProperties()) Changed();
            if (GUILayout.Button("原始数据 / 转换顺序")) Selection.activeObject = graph;
            if (issues.Count == 0) EditorGUILayout.LabelField("点击验证检查入口、端点、脚本和数值。");
            foreach (var issue in issues)
                if (GUILayout.Button("定位: " + issue.message, EditorStyles.miniButton)) FocusNode(issue.nodeId);
        }
        private static void DrawProperty(SerializedProperty root, string name) => EditorGUILayout.PropertyField(root.FindPropertyRelative(name), true);
        private void ScriptMenu(EnemyStateNode node)
        {
            var menu = new GenericMenu(); bool found = false;
            foreach (var type in TypeCache.GetTypesDerivedFrom<EnemyNodeScript>())
            {
                if (type.IsAbstract || type.IsGenericType) continue;
                found = true; var captured = type;
                menu.AddItem(new GUIContent(type.FullName), false, () =>
                {
                    var path = EditorUtility.SaveFilePanelInProject("能力资产", captured.Name, "asset", "保存能力");
                    if (string.IsNullOrEmpty(path) || graph == null || !graph.nodes.Contains(node)) return;
                    var script = (EnemyNodeScript)CreateInstance(captured); AssetDatabase.CreateAsset(script, path);
                    Undo.RegisterCreatedObjectUndo(script, "Create Enemy Ability"); Record("Bind Enemy Ability");
                    node.abilities.Add(script); Changed(); Save();
                });
            }
            if (!found) menu.AddDisabledItem(new GUIContent("先编写 EnemyNodeScript 子类"));
            menu.ShowAsContext();
        }
    }
}
