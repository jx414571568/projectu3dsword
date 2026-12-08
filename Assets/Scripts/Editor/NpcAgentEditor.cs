using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Editor
{
    /// <summary>
    /// NpcAgent 自定义 Inspector（2026-12-01，本项目第一个 CustomEditor）。
    /// 目的：把「勾什么会什么」直接摆在组件上，不用进独立窗口：
    /// - 顶部只读摘要：一眼看清模式 / 能力 / 感知；
    /// - 预设条：选一张 NpcArchetype → 套用到本实例（Undo 可撤销）；
    /// - 能力分组：useVision / useHearing / useCall / doPatrol / doChase / doMelee / doShoot / doExplode
    ///   各自勾选，勾上才展开自己的参数；未勾选时子参数隐藏；
    /// - Graph 模式且挂了图：整套感知/行为勾选区只读（由图接管）；选了图模式却没挂图：错误提示回退。
    /// 实现说明：全部走 serializedObject + SerializedProperty（无反射），
    /// 包括 EnemyBase 的 maxHp / 碎块参数 —— 因此不再调用 DrawDefaultInspector，避免字段重复或漏画。
    /// 数据源唯一：仍是组件自身；预设只在按钮按下时写一次。
    /// </summary>
    [CustomEditor(typeof(NpcAgent))]
    public sealed class NpcAgentEditor : UnityEditor.Editor
    {
        private const string UndoLabel = "套用 NPC 预设";

        private static readonly string[] ModeLabels = { "勾选式", "行为图" };

        /// <summary>预设槽（编辑器态，不写进场景对象）。</summary>
        [SerializeField] private NpcArchetype archetype;

        /// <summary>一个「开关 + 从属于该开关的参数」分组。</summary>
        private sealed class CapabilityGroup
        {
            public readonly string Title;
            public readonly SerializedProperty Toggle;
            public readonly SerializedProperty[] Fields;

            public CapabilityGroup(string title, SerializedProperty toggle, params SerializedProperty[] fields)
            {
                Title = title;
                Toggle = toggle;
                Fields = fields;
            }

            public bool Enabled => Toggle != null && Toggle.boolValue;
        }

        private SerializedProperty modeProp;
        private SerializedProperty graphProp;
        private SerializedProperty bodyRadiusProp;
        private SerializedProperty maxHpProp;
        private SerializedProperty piecesPerAxisProp;
        private SerializedProperty explosionForceProp;
        private SerializedProperty debrisLifetimeProp;
        private SerializedProperty debrisMaterialProp;

        private readonly List<CapabilityGroup> groups = new List<CapabilityGroup>();

        /// <summary>已被上面各分区手工绘制的字段名；其余字段兜底画在「其它字段」里。</summary>
        private readonly HashSet<string> covered = new HashSet<string>();

        /// <summary>本轮 GUI 改动影响了「摘要 / 只读态」，需要下一帧重画。</summary>
        private bool repaintRequested;

        /// <summary>字段名 → 中文标签。找不到时回退到 Nicify 后的字段名。</summary>
        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            // 模式
            { "mode", "模式" },
            { "graph", "行为图" },

            // 感知 · 视觉
            { "useVision", "视野（视觉）" },
            { "visionRange", "视野距离" },
            { "visionAngle", "视野角度（°）" },
            { "detectTime", "锁定耗时（秒）" },
            { "loseSightGrace", "丢失视线宽限（秒）" },
            { "nearSenseRadius", "近身感知半径（0 = 关闭）" },
            { "eyeHeight", "视点高度" },

            // 感知 · 听觉
            { "useHearing", "听觉" },
            { "hearingRadius", "听觉半径" },
            { "hearingSensitivity", "听觉灵敏度" },

            // 感知 · 呼叫
            { "useCall", "呼叫同伴" },
            { "callRadius", "呼叫半径" },
            { "callCooldown", "呼叫冷却（秒）" },
            { "callChainDepth", "呼叫传播深度" },

            // 行为 · 巡逻
            { "doPatrol", "巡逻" },
            { "patrolSpeed", "巡逻速度" },
            { "patrolRadius", "巡逻半径" },

            // 行为 · 追击
            { "doChase", "追击" },
            { "chaseSpeed", "追击速度" },
            { "chaseGiveUpFactor", "放弃追击系数" },

            // 行为 · 近战
            { "doMelee", "近战" },
            { "meleeDamage", "近战伤害" },
            { "meleeRange", "近战距离" },
            { "meleeWindup", "近战前摇（秒）" },
            { "meleeInterval", "近战间隔（秒）" },

            // 行为 · 射击
            { "doShoot", "射击" },
            { "shootDamage", "射击伤害" },
            { "shootRange", "射击距离" },
            { "shootInterval", "射击间隔（秒）" },
            { "bulletSpeed", "子弹速度" },
            { "bulletLifetime", "子弹存活（秒）" },
            { "shootRequireLineOfSight", "射击需要视线" },

            // 行为 · 自爆
            { "doExplode", "自爆（死亡触发）" },
            { "coreDamage", "核心区伤害" },
            { "edgeDamage", "边缘区伤害" },
            { "coreRadius", "核心半径" },
            { "edgeRadius", "边缘半径" },
            { "scatterBullets", "死亡散射子弹数" },

            // 移动 / 基类
            { "bodyRadius", "移动碰撞半径" },
            { "maxHp", "最大生命" },
            { "piecesPerAxis", "每轴碎块数" },
            { "explosionForce", "爆炸力" },
            { "debrisLifetime", "碎块存留（秒）" },
            { "debrisMaterial", "碎块材质" },
        };

        private void OnEnable()
        {
            modeProp = Find("mode");
            graphProp = Find("graph");
            bodyRadiusProp = Find("bodyRadius");
            maxHpProp = Find("maxHp");
            piecesPerAxisProp = Find("piecesPerAxis");
            explosionForceProp = Find("explosionForce");
            debrisLifetimeProp = Find("debrisLifetime");
            debrisMaterialProp = Find("debrisMaterial");

            groups.Clear();
            groups.Add(new CapabilityGroup("视野（视觉）", Find("useVision"),
                Find("visionRange"), Find("visionAngle"), Find("detectTime"),
                Find("loseSightGrace"), Find("nearSenseRadius"), Find("eyeHeight")));

            groups.Add(new CapabilityGroup("听觉", Find("useHearing"),
                Find("hearingRadius"), Find("hearingSensitivity")));

            groups.Add(new CapabilityGroup("呼叫同伴", Find("useCall"),
                Find("callRadius"), Find("callCooldown"), Find("callChainDepth")));

            groups.Add(new CapabilityGroup("巡逻", Find("doPatrol"),
                Find("patrolSpeed"), Find("patrolRadius")));

            groups.Add(new CapabilityGroup("追击", Find("doChase"),
                Find("chaseSpeed"), Find("chaseGiveUpFactor")));

            groups.Add(new CapabilityGroup("近战", Find("doMelee"),
                Find("meleeDamage"), Find("meleeRange"), Find("meleeWindup"), Find("meleeInterval")));

            groups.Add(new CapabilityGroup("射击", Find("doShoot"),
                Find("shootDamage"), Find("shootRange"), Find("shootInterval"),
                Find("bulletSpeed"), Find("bulletLifetime"), Find("shootRequireLineOfSight")));

            groups.Add(new CapabilityGroup("自爆（死亡触发）", Find("doExplode"),
                Find("coreDamage"), Find("edgeDamage"), Find("coreRadius"),
                Find("edgeRadius"), Find("scatterBullets")));

            // 记录已手工绘制的字段，避免以后新增字段被本编辑器悄悄吃掉
            covered.Clear();
            AddCovered(modeProp, graphProp, bodyRadiusProp, maxHpProp,
                piecesPerAxisProp, explosionForceProp, debrisLifetimeProp, debrisMaterialProp);
            for (int i = 0; i < groups.Count; i++)
            {
                AddCovered(groups[i].Toggle);
                AddCovered(groups[i].Fields);
            }
        }

        private void AddCovered(params SerializedProperty[] props)
        {
            for (int i = 0; i < props.Length; i++)
                if (props[i] != null) covered.Add(props[i].name);
        }

        public override void OnInspectorGUI()
        {
            if (targets == null || targets.Length == 0 || target == null) return;

            serializedObject.Update();

            bool isGraphMode = modeProp != null && modeProp.intValue == (int)NpcAgent.BrainMode.Graph;
            bool hasGraph = graphProp != null && graphProp.objectReferenceValue != null;
            bool graphOwns = isGraphMode && hasGraph;

            DrawSummary(isGraphMode, hasGraph);
            EditorGUILayout.Space(4);

            DrawArchetypeBar();
            EditorGUILayout.Space(4);

            DrawModeSection(isGraphMode, hasGraph, graphOwns);

            EditorGUILayout.Space(2);
            DrawCapabilityGroups(graphOwns);

            EditorGUILayout.Space(6);
            DrawBaseFields();

            DrawUncoveredFields();

            serializedObject.ApplyModifiedProperties();

            if (repaintRequested)
            {
                repaintRequested = false;
                Repaint();
            }
        }

        // ---- 顶部只读摘要 ----

        private void DrawSummary(bool isGraphMode, bool hasGraph)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("当前配置", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(BuildSummaryLine(isGraphMode, hasGraph), EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndVertical();
        }

        private string BuildSummaryLine(bool isGraphMode, bool hasGraph)
        {
            string modeText;
            if (!isGraphMode) modeText = "勾选式";
            else if (hasGraph)
            {
                Object asset = graphProp.objectReferenceValue;
                modeText = "行为图（" + (asset != null ? asset.name : "?") + "）";
            }
            else modeText = "勾选式（图未挂，回退）";

            var capabilities = new List<string>();
            if (B("doPatrol")) capabilities.Add("巡逻");
            if (B("doChase")) capabilities.Add("追击");
            if (B("doMelee")) capabilities.Add("近战");
            if (B("doShoot")) capabilities.Add("射击");
            if (B("doExplode")) capabilities.Add("自爆");

            var senses = new List<string>();
            if (B("useVision")) senses.Add("视野");
            if (B("useHearing")) senses.Add("听觉");
            if (B("useCall")) senses.Add("呼叫");

            string capText = capabilities.Count > 0 ? string.Join("/", capabilities) : "无";
            string senseText = senses.Count > 0 ? string.Join("/", senses) : "无";
            string takenOver = isGraphMode && hasGraph ? " · 由图接管" : "";

            return "模式：" + modeText + " · 能力：" + capText + " · 感知：" + senseText + takenOver;
        }

        // ---- 预设条 ----

        private void DrawArchetypeBar()
        {
            EditorGUILayout.LabelField("预设", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            {
                archetype = (NpcArchetype)EditorGUILayout.ObjectField(
                    new GUIContent("NPC 预设", "选中一张 NpcArchetype 后点右侧按钮；预设只在套用时写入本实例，运行时零读取"),
                    archetype, typeof(NpcArchetype), false);

                using (new EditorGUI.DisabledScope(archetype == null))
                {
                    if (GUILayout.Button("套用到本实例", GUILayout.Width(120f)))
                        ApplyArchetypeToTargets();
                }
            }
            EditorGUILayout.EndHorizontal();

            if (archetype == null)
                EditorGUILayout.LabelField("选一张预设 → 套用到本实例（可撤销）", EditorStyles.miniLabel);
        }

        private void ApplyArchetypeToTargets()
        {
            if (archetype == null) return;

            foreach (Object item in targets)
            {
                if (!(item is NpcAgent npc)) continue;
                Undo.RecordObject(npc, UndoLabel);
                npc.ApplyArchetype(archetype);
                EditorUtility.SetDirty(npc);
            }

            serializedObject.Update();
            repaintRequested = true;
        }

        // ---- 模式 / Graph 接管提示 ----

        private void DrawModeSection(bool isGraphMode, bool hasGraph, bool graphOwns)
        {
            EditorGUILayout.LabelField("模式", EditorStyles.boldLabel);

            if (modeProp != null)
            {
                int current = isGraphMode ? 1 : 0;
                int next = EditorGUILayout.Popup(
                    new GUIContent("模式", "勾选式：勾什么会什么；行为图：挂一张 EnemyGraph，勾选区交给图"),
                    current, ModeLabels);

                if (next != current)
                {
                    modeProp.intValue = next == 1 ? (int)NpcAgent.BrainMode.Graph : (int)NpcAgent.BrainMode.Simple;
                    repaintRequested = true;
                }
            }

            DrawProp(graphProp);

            if (isGraphMode && !hasGraph)
            {
                EditorGUILayout.HelpBox(
                    "选了「行为图」模式，但 graph 槽位是空的：运行时会回退到勾选式。\n" +
                    "请挂一张 EnemyGraph，或把模式改回「勾选式」。",
                    MessageType.Error);
            }
            else if (graphOwns)
            {
                EditorGUILayout.HelpBox("由图接管，此处参数不生效。", MessageType.Info);
            }
        }

        // ---- 能力勾选组 ----

        private void DrawCapabilityGroups(bool readOnly)
        {
            EditorGUILayout.LabelField(readOnly ? "感知与行为（由图接管，只读）" : "感知与行为（勾选即生效）",
                EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(readOnly))
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    CapabilityGroup group = groups[i];
                    if (group.Toggle == null) continue;

                    EditorGUILayout.PropertyField(group.Toggle, new GUIContent(group.Title, group.Toggle.tooltip));
                    if (!group.Enabled) continue;

                    EditorGUI.indentLevel++;
                    for (int j = 0; j < group.Fields.Length; j++)
                        DrawProp(group.Fields[j]);
                    EditorGUI.indentLevel--;
                    EditorGUILayout.Space(2);
                }
            }
        }

        // ---- 基类字段（保持正常显示） ----

        private void DrawBaseFields()
        {
            EditorGUILayout.LabelField("生命与死亡碎裂", EditorStyles.boldLabel);
            DrawProp(maxHpProp);
            DrawProp(piecesPerAxisProp);
            DrawProp(explosionForceProp);
            DrawProp(debrisLifetimeProp);
            DrawProp(debrisMaterialProp);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("移动", EditorStyles.boldLabel);
            DrawProp(bodyRadiusProp);
        }

        // ---- 工具 ----

        /// <summary>兜底：任何没被本编辑器分区的序列化字段照常显示（以后加字段不会凭空消失）。</summary>
        private void DrawUncoveredFields()
        {
            bool headerDrawn = false;
            SerializedProperty it = serializedObject.GetIterator();
            bool enterChildren = true;
            while (it.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (it.name == "m_Script" || covered.Contains(it.name)) continue;

                if (!headerDrawn)
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("其它字段", EditorStyles.boldLabel);
                    headerDrawn = true;
                }
                EditorGUILayout.PropertyField(it, new GUIContent(LabelOf(it), it.tooltip), true);
            }
        }

        private SerializedProperty Find(string name) => serializedObject.FindProperty(name);

        private bool B(string name)
        {
            SerializedProperty p = Find(name);
            return p != null && p.boolValue;
        }

        private static void DrawProp(SerializedProperty p)
        {
            if (p == null) return;
            EditorGUILayout.PropertyField(p, new GUIContent(LabelOf(p), p.tooltip), false);
        }

        private static string LabelOf(SerializedProperty p)
        {
            if (p == null) return "?";
            return Labels.TryGetValue(p.name, out string zh) ? zh : ObjectNames.NicifyVariableName(p.name);
        }
    }
}
