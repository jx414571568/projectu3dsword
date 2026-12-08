using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;
using Sword.Core;

namespace Sword.Editor
{
    /// <summary>Uses actual CampaignGraph hierarchy. Edges are stage prerequisites, not invented level links.</summary>
    public sealed class CampaignGraphWindow : FrameworkGraphWindow
    {
        [SerializeField] private CampaignGraph graph;
        [SerializeField] private int levelIndex, sandboxIndex;
        private List<string> issues = new List<string>();
        protected override UnityEngine.Object GraphObject => graph;
        private CampaignLevel Level => graph != null && levelIndex >= 0 && levelIndex < graph.levels.Count ? graph.levels[levelIndex] : null;
        private CampaignSandbox Sandbox => Level != null && sandboxIndex >= 0 && sandboxIndex < Level.sandboxes.Count ? Level.sandboxes[sandboxIndex] : null;
        [MenuItem("Tools/SWORD/框架图/关卡图（独立）")]
        public static void Open() => GetWindow<CampaignGraphWindow>("SWORD 关卡图");
        [OnOpenAsset]
        private static bool OpenAsset(int id, int line)
        {
            var asset = EditorUtility.InstanceIDToObject(id) as CampaignGraph;
            if (asset == null) return false;
            var w = GetWindow<CampaignGraphWindow>("SWORD 关卡图"); w.graph = asset;
            w.levelIndex = w.sandboxIndex = 0; w.ResetView(); return true;
        }
        protected override void Toolbar()
        {
            var next = (CampaignGraph)EditorGUILayout.ObjectField(graph, typeof(CampaignGraph), false, GUILayout.Width(220));
            if (next != graph) { graph = next; levelIndex = sandboxIndex = 0; selectedId = null; selectedEdge = -1; issues.Clear(); ResetView(); }
            if (GUILayout.Button("新建", EditorStyles.toolbarButton))
            {
                var path = EditorUtility.SaveFilePanelInProject("关卡图", "CampaignGraph", "asset", "保存关卡图");
                if (!string.IsNullOrEmpty(path))
                {
                    graph = CreateInstance<CampaignGraph>(); AssetDatabase.CreateAsset(graph, path);
                    levelIndex = sandboxIndex = 0; AddLevel(); Save();
                }
            }
            using (new EditorGUI.DisabledScope(graph == null))
            {
                if (GUILayout.Button("+ 关卡", EditorStyles.toolbarButton)) { Record("Add Campaign Level"); AddLevel(); Changed(); }
                if (GUILayout.Button("+ 箱庭", EditorStyles.toolbarButton) && Level != null) { Record("Add Sandbox"); AddSandbox(); Changed(); }
                if (GUILayout.Button("+ 阶段", EditorStyles.toolbarButton) && Sandbox != null) { Record("Add Stage"); AddNode(new Vector2(40, 40)); Changed(); }
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) Save();
                if (GUILayout.Button("验证", EditorStyles.toolbarButton)) issues = graph.Validate();
            }
            if (GUILayout.Button("复位", EditorStyles.toolbarButton)) ResetView();
        }
        private static string NewId(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N");
        private void AddLevel()
        {
            var level = new CampaignLevel { id = NewId("level"), displayName = "新关卡" };
            graph.levels.Add(level); levelIndex = graph.levels.Count - 1;
            if (graph.levels.Count == 1) graph.entryLevelId = level.id;
            AddSandbox();
        }
        private void AddSandbox()
        {
            var box = new CampaignSandbox { id = NewId("sandbox"), displayName = "新箱庭" };
            Level.sandboxes.Add(box); sandboxIndex = Level.sandboxes.Count - 1;
            if (Level.sandboxes.Count == 1) Level.entrySandboxId = box.id;
            selectedId = null; selectedEdge = -1; ResetView();
        }
        protected override List<NodeView> Nodes()
        {
            var result = new List<NodeView>();
            if (Sandbox != null) foreach (var n in Sandbox.stages)
                if (n != null) result.Add(new NodeView { id = n.id, title = n.displayName,
                    subtitle = (n.optional ? "可选 " : "必需 ") + n.objectiveJoin + " | 目标 " + n.objectives.Count, position = n.editorPosition });
            return result;
        }
        protected override List<EdgeView> Edges()
        {
            var result = new List<EdgeView>(); int i = 0;
            if (Sandbox != null) foreach (var stage in Sandbox.stages)
                if (stage != null) foreach (var prior in stage.prerequisites)
                    result.Add(new EdgeView { from = prior, to = stage.id, label = stage.prerequisiteJoin.ToString(), index = i++ });
            return result;
        }
        protected override void MoveNode(string id, Vector2 position) { var stage = Sandbox?.FindStage(id); if (stage != null) stage.editorPosition = position; }
        protected override void AddNode(Vector2 position)
        {
            if (Sandbox == null) return;
            var stage = new CampaignStage { id = NewId("stage"), displayName = "新阶段", editorPosition = position };
            stage.objectives.Add(new CampaignObjective { id = NewId("objective"), displayName = "清理敌人", kind = CampaignObjectiveKind.ClearEnemies });
            Sandbox.stages.Add(stage); selectedId = stage.id; selectedEdge = -1;
        }
        protected override void Connect(string from, string to)
        {
            if (Sandbox == null || from == to) return;
            var stage = Sandbox.FindStage(to);
            if (stage != null && !stage.prerequisites.Contains(from)) stage.prerequisites.Add(from);
        }
        protected override void DeleteNode(string id)
        {
            if (Sandbox == null) return;
            Sandbox.stages.RemoveAll(s => s != null && s.id == id);
            foreach (var s in Sandbox.stages) if (s != null) s.prerequisites.RemoveAll(p => p == id);
        }
        protected override void DeleteEdge(int index)
        {
            var edge = Edges().Find(e => e.index == index);
            if (edge != null) Sandbox.FindStage(edge.to)?.prerequisites.Remove(edge.from);
        }
        protected override void InspectorGUI()
        {
            EditorGUILayout.HelpBox("独立关卡入口：关卡 → 多箱庭 → 多阶段 / 多目标。连线表示目标阶段的前置阶段；出口条件与跨关卡链接在箱庭设置中编辑。", MessageType.Info);
            if (graph == null) return;
            var levelNames = graph.levels.ConvertAll(x => x != null ? x.displayName + " [" + x.id + "]" : "空").ToArray();
            int nextLevel = EditorGUILayout.Popup("关卡", levelIndex, levelNames);
            if (nextLevel != levelIndex) { levelIndex = nextLevel; sandboxIndex = 0; selectedId = null; selectedEdge = -1; ResetView(); }
            if (Level == null) return;
            int nextBox = EditorGUILayout.Popup("箱庭", sandboxIndex, Level.sandboxes.ConvertAll(x => x != null ? x.displayName + " [" + x.id + "]" : "空").ToArray());
            if (nextBox != sandboxIndex) { sandboxIndex = nextBox; selectedId = null; selectedEdge = -1; ResetView(); }
            var so = new SerializedObject(graph); so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("campaignId"));
            EditorGUILayout.PropertyField(so.FindProperty("entryLevelId"));
            EditorGUILayout.PropertyField(so.FindProperty("assets"), true);
            var lp = so.FindProperty("levels").GetArrayElementAtIndex(levelIndex);
            EditorGUILayout.LabelField("关卡配置", EditorStyles.boldLabel);
            foreach (var field in new[] { "id", "displayName", "config", "entrySandboxId" }) Draw(lp, field);
            if (Sandbox != null)
            {
                var bp = lp.FindPropertyRelative("sandboxes").GetArrayElementAtIndex(sandboxIndex);
                EditorGUILayout.LabelField("箱庭 / 出口配置", EditorStyles.boldLabel);
                foreach (var field in new[] { "id", "displayName", "scenePath", "spawnPoint", "spawnYaw", "exits" }) Draw(bp, field);
                var stageId = selectedId;
                if (selectedEdge >= 0) { var e = Edges().Find(x => x.index == selectedEdge); if (e != null) stageId = e.to; }
                int index = Sandbox.stages.FindIndex(s => s != null && s.id == stageId);
                if (index >= 0)
                {
                    EditorGUILayout.LabelField("阶段 / 多目标 / 脚本", EditorStyles.boldLabel);
                    var sp = bp.FindPropertyRelative("stages").GetArrayElementAtIndex(index);
                    foreach (var field in new[] { "id", "displayName", "optional", "prerequisites", "prerequisiteJoin", "conditions", "objectiveJoin", "objectives" }) Draw(sp, field);
                }
            }
            if (so.ApplyModifiedProperties()) Changed();
            EditorGUILayout.HelpBox("ID 被存档引用：上线后不要随意更名。脚本目标通过 CampaignScriptNode 资产扩展。验证错误按钮定位到相关箱庭 / 阶段。", MessageType.Warning);
            foreach (var issue in issues) if (GUILayout.Button("定位: " + issue, EditorStyles.miniButton)) Locate(issue);
        }
        private static void Draw(SerializedProperty root, string field) => EditorGUILayout.PropertyField(root.FindPropertyRelative(field), true);
        private void Locate(string issue)
        {
            for (int li = 0; li < graph.levels.Count; li++)
            {
                var level = graph.levels[li]; if (level == null) continue;
                for (int bi = 0; bi < level.sandboxes.Count; bi++)
                {
                    var box = level.sandboxes[bi]; if (box == null) continue;
                    foreach (var stage in box.stages)
                    {
                        if (stage == null) continue;
                        bool match = !string.IsNullOrEmpty(stage.id) && issue.Contains(stage.id);
                        foreach (var objective in stage.objectives)
                            if (objective != null && !string.IsNullOrEmpty(objective.id) && issue.Contains(objective.id)) match = true;
                        if (match) { levelIndex = li; sandboxIndex = bi; FocusNode(stage.id); return; }
                    }
                    if (!string.IsNullOrEmpty(box.id) && issue.Contains(box.id))
                    { levelIndex = li; sandboxIndex = bi; selectedId = null; ResetView(); return; }
                }
                if (!string.IsNullOrEmpty(level.id) && issue.Contains(level.id))
                { levelIndex = li; sandboxIndex = 0; selectedId = null; ResetView(); return; }
            }
            Selection.activeObject = graph; EditorGUIUtility.PingObject(graph);
        }
    }
}
