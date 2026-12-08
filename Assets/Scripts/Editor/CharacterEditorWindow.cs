using System.Linq;
using UnityEditor;
using UnityEngine;
using Sword.Core;

namespace Sword.Editor
{
    /// <summary>
    /// 角色编辑器窗口（M5，Tools → SWORD 角色编辑器）：
    /// 左侧角色列表（扫描 Assets/Data/Characters）+ 右侧 SerializedObject 参数编辑——
    /// 流速表（角色灵魂）/ 角色域数值 / 皮肤槽（纯表现，付费红线）。
    /// 本质是对 CharacterConfig 数据资产的编辑 UI，保存即资产，运行时直接读取 → 零代码调角色。
    /// </summary>
    public class CharacterEditorWindow : EditorWindow
    {
        private CharacterConfig selected;
        private Vector2 scroll;

        [MenuItem("Tools/SWORD 角色编辑器")]
        public static void Open()
        {
            var window = GetWindow<CharacterEditorWindow>();
            window.titleContent = new GUIContent("SWORD 角色");
            window.minSize = new Vector2(680f, 420f);
        }

        private static bool Valid(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0;

        private void OnGUI()
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("共用图导航")) FrameworkGraphWindow.OpenHub();
                if (GUILayout.Button("敌人状态图")) EnemyGraphWindow.Open();
                if (GUILayout.Button("验证角色 / 时间配置"))
                {
                    if (selected == null) Debug.LogWarning("先选择角色");
                    else if (!Valid(selected.idleFlowRate) || !Valid(selected.chargingFlowRate) || !Valid(selected.movingFlowRate)
                        || !Valid(selected.moveSpeed) || !Valid(selected.turnSpeed)) Debug.LogError("角色存在负值或非有限时间/移动数值", selected);
                    else Debug.Log("角色时间与移动配置数值有效", selected);
                }
            }
            EditorGUILayout.HelpBox("脚本能力：在玩家根节点挂 CharacterAbilityHost，绑定 CharacterAbilityScript 资产。世界能力消费 worldDelta；玩家动作能力消费 actionDelta。皮肤仍然纯表现，不应挂载玩法脚本。", MessageType.None);
            if (Selection.activeGameObject != null && GUILayout.Button("为选中玩家添加 / 定位脚本能力接点"))
            {
                var go = Selection.activeGameObject;
                if (go.GetComponent<Sword.Core.PlayerController>() == null) Debug.LogWarning("请选择含 PlayerController 的玩家根节点", go);
                else
                {
                    var host = go.GetComponent<Sword.Core.AI.CharacterAbilityHost>();
                    if (host == null) host = Undo.AddComponent<Sword.Core.AI.CharacterAbilityHost>(go);
                    EditorGUIUtility.PingObject(host);
                }
            }
            EditorGUILayout.HelpBox(
                "角色 = 流速表 + 角色域数值（数据驱动，保存即资产）。皮肤槽是纯表现替换——绝不携带数值（付费红线）。",
                MessageType.Info);
            EditorGUILayout.Space(2);

            var all = AssetDatabase.FindAssets("t:CharacterConfig", new[] { "Assets/Data/Characters" })
                .Select(g => AssetDatabase.LoadAssetAtPath<CharacterConfig>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(c => c != null)
                .ToList();
            if (all.Count == 0)
            {
                EditorGUILayout.HelpBox("没有角色资产——先执行 Tools → SWORD/角色资产/生成角色资产（幂等）", MessageType.Warning);
                return;
            }
            if (selected == null || !all.Contains(selected)) selected = all[0];

            using (new EditorGUILayout.HorizontalScope())
            {
                // ---- 左：角色列表 ----
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(200)))
                {
                    foreach (CharacterConfig c in all)
                    {
                        bool on = selected == c;
                        GUI.color = on ? new Color(0.35f, 1f, 1f) : Color.white;
                        if (GUILayout.Button(on ? $"● {c.displayName}" : c.displayName, GUILayout.Height(34)))
                            selected = c;
                        GUI.color = Color.white;
                    }
                }

                // ---- 右：参数 Inspector ----
                using (new EditorGUILayout.VerticalScope())
                {
                    scroll = EditorGUILayout.BeginScrollView(scroll);

                    var so = new SerializedObject(selected);
                    EditorGUI.BeginChangeCheck();

                    EditorGUILayout.PropertyField(so.FindProperty("displayName"));
                    EditorGUILayout.PropertyField(so.FindProperty("description"));

                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("流速表（角色灵魂——各行为下世界时间的流速）", EditorStyles.boldLabel);
                    EditorGUILayout.PropertyField(so.FindProperty("idleFlowRate"),
                        new GUIContent("静止 Idle", "0=世界完全凝固（标准型）；>0=静止也有微流（激进型）"));
                    EditorGUILayout.PropertyField(so.FindProperty("chargingFlowRate"), new GUIContent("蓄力 Charging"));
                    EditorGUILayout.PropertyField(so.FindProperty("movingFlowRate"), new GUIContent("移动 Moving", "1=常速；>1=世界飞快"));

                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("角色域数值", EditorStyles.boldLabel);
                    EditorGUILayout.PropertyField(so.FindProperty("moveSpeed"), new GUIContent("移动速度"));
                    EditorGUILayout.PropertyField(so.FindProperty("turnSpeed"), new GUIContent("转身速度"));

                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("皮肤（纯表现替换——付费红线：不携带数值）", EditorStyles.boldLabel);
                    EditorGUILayout.PropertyField(so.FindProperty("visualPrefab"), new GUIContent("模型 Prefab", "空=场景现有占位视觉"));

                    if (EditorGUI.EndChangeCheck())
                    {
                        so.ApplyModifiedProperties();
                        EditorUtility.SetDirty(selected);
                        AssetDatabase.SaveAssets();
                    }

                    EditorGUILayout.Space(8);
                    EditorGUILayout.LabelField(
                        $"预览：静 {selected.idleFlowRate:0.00}x｜蓄 {selected.chargingFlowRate:0.00}x｜移 {selected.movingFlowRate:0.00}x｜移速 {selected.moveSpeed:0.#}",
                        EditorStyles.whiteLargeLabel);

                    EditorGUILayout.EndScrollView();
                }
            }
        }
    }
}
