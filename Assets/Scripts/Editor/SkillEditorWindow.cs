using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;

namespace Sword.Editor
{
    /// <summary>
    /// SWORD 技能编辑器：武器 / 饰品 / 斩切模块 / 配装预览。
    /// - 武器：左右键底子、斩切手感（突进速度/顿帧/反弹规则）、自带模块槽
    /// - 饰品：数值修改器 + 模块绑定（Replacer=替换默认保底 / Addon=追加）
    /// - 配装预览：武器+勾选饰品 → LoadoutResolver 合并真值（与运行时同一份逻辑）
    /// 资产改动即保存即生效；运行中的 Play 场景读最新值（Rebuild 在换装时触发）。
    /// </summary>
    public sealed class SkillEditorWindow : EditorWindow
    {
        private enum Tab { Weapons, Accessories, Preview }

        private const string WeaponDir = "Assets/Data/Weapons";
        private const string AccessoryDir = "Assets/Data/Accessories";
        private const string ModuleDir = "Assets/Data/Skills/Modules";

        private Tab tab = Tab.Weapons;
        private Vector2 listScroll;
        private Vector2 editScroll;
        private WeaponConfig selectedWeapon;
        private AccessoryConfig selectedAccessory;

        // 配装预览状态
        private WeaponConfig previewWeapon;
        private readonly List<AccessoryConfig> previewChecked = new List<AccessoryConfig>();

        [MenuItem("Tools/SWORD/技能编辑器")]
        public static void Open()
        {
            GetWindow<SkillEditorWindow>("SWORD 技能编辑器");
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(4);
            tab = (Tab)GUILayout.Toolbar((int)tab, new[] { "武器", "饰品", "配装预览" });
            EditorGUILayout.Space(4);

            switch (tab)
            {
                case Tab.Weapons: DrawAssetsTab<WeaponConfig>(WeaponDir, "武器", ref selectedWeapon,
                    w => w != null ? w.displayName : "?", DrawWeaponEditor, CreateWeapon); break;
                case Tab.Accessories: DrawAssetsTab<AccessoryConfig>(AccessoryDir, "饰品", ref selectedAccessory,
                    a => a != null ? a.displayName : "?", DrawAccessoryEditor, CreateAccessory); break;
                case Tab.Preview: DrawPreviewTab(); break;
            }
        }

        // ---- 通用：左列表 + 右编辑 ----

        private delegate string NameOf<in T>(T asset) where T : Object;

        private void DrawAssetsTab<T>(string folder, string label, ref T selected, NameOf<T> nameOf,
            System.Action<T> drawEditor, System.Func<T> create) where T : Object
        {
            EditorGUILayout.BeginHorizontal();
            {
                // 左列：资产列表
                EditorGUILayout.BeginVertical(GUILayout.Width(220));
                {
                    listScroll = EditorGUILayout.BeginScrollView(listScroll);

                    EditorGUILayout.LabelField($"{label}（{folder}）", EditorStyles.boldLabel);
                    List<T> assets = FindAssets<T>(folder);
                    foreach (T asset in assets)
                    {
                        Rect r = EditorGUILayout.GetControlRect(GUILayout.Height(22));
                        bool on = GUI.Toggle(r, asset == selected, GUIContent.none, "Button");
                        if (on && asset != selected) { selected = asset; GUI.FocusControl(null); }
                        GUI.Label(new Rect(r.x + 6, r.y, r.width - 12, r.height), nameOf(asset),
                            asset == selected ? EditorStyles.boldLabel : EditorStyles.label);
                    }
                    if (assets.Count == 0)
                        EditorGUILayout.HelpBox($"目录无 {label} 资产。", MessageType.Info);

                    EditorGUILayout.EndScrollView();

                    EditorGUILayout.Space(4);
                    if (GUILayout.Button($"+ 新建{label}", GUILayout.Height(24)))
                    {
                        T created = create();
                        if (created != null) selected = created;
                    }
                    if (GUILayout.Button("↻ 重生成示例（缺失补齐）", GUILayout.Height(20)))
                        SkillAssetGenerator.GenerateAll();
                }
                EditorGUILayout.EndVertical();

                // 右侧：编辑区
                EditorGUILayout.BeginVertical();
                {
                    if (selected == null)
                    {
                        EditorGUILayout.HelpBox($"从左侧选择一个{label}。", MessageType.Info);
                    }
                    else
                    {
                        editScroll = EditorGUILayout.BeginScrollView(editScroll);
                        drawEditor(selected);
                        EditorGUILayout.EndScrollView();
                    }
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndHorizontal();
        }

        private static List<T> FindAssets<T>(string folder) where T : Object
        {
            string[] guids = AssetDatabase.FindAssets($"t:{typeof(T).Name}", new[] { folder });
            return guids.Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        }

        private static T CreateAssetIn<T>(string folder, string baseName, System.Action<T> init = null)
            where T : ScriptableObject
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                string parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
                string name = System.IO.Path.GetFileName(folder);
                if (parent == null || !AssetDatabase.IsValidFolder(parent)) return null;
                AssetDatabase.CreateFolder(parent, name);
            }
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{baseName}.asset");
            T asset = ScriptableObject.CreateInstance<T>();
            init?.Invoke(asset);
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(asset);
            return asset;
        }

        private static WeaponConfig CreateWeapon() =>
            CreateAssetIn<WeaponConfig>(WeaponDir, "Weapon_New",
                w => { w.displayName = "新武器"; });

        private static AccessoryConfig CreateAccessory() =>
            CreateAssetIn<AccessoryConfig>(AccessoryDir, "Accessory_New",
                a => { a.displayName = "新饰品"; });

        // ---- 武器编辑 ----

        private void DrawWeaponEditor(WeaponConfig weapon)
        {
            // 属性区走 SerializedObject（Inspector 标准管线）
            SerializedObject so = new SerializedObject(weapon);
            so.Update();
            EditorGUILayout.LabelField($"武器：{weapon.displayName}", EditorStyles.boldLabel);
            DrawPropertiesExcept(so, "modules", "m_Script");
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            // 模块槽区直接变更 C# 对象 + SetDirty（避免与 SerializedObject 缓存互相覆盖）
            DrawModulesSection(weapon, weapon.modules, "武器自带模块槽（与饰品模块同规则合并）");
        }

        // ---- 饰品编辑 ----

        private void DrawAccessoryEditor(AccessoryConfig accessory)
        {
            SerializedObject so = new SerializedObject(accessory);
            so.Update();
            EditorGUILayout.LabelField($"饰品：{accessory.displayName}", EditorStyles.boldLabel);
            DrawPropertiesExcept(so, "modules", "m_Script");
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            DrawModulesSection(accessory, accessory.modules, "斩切模块（改变武器使用方式）");
        }

        /// <summary>绘制除排除项外的全部序列化属性。</summary>
        private static void DrawPropertiesExcept(SerializedObject so, params string[] exclude)
        {
            SerializedProperty it = so.GetIterator();
            if (!it.NextVisible(true)) return;
            do
            {
                if (exclude.Contains(it.name)) continue;
                EditorGUILayout.PropertyField(it, true);
            } while (it.NextVisible(false));
        }

        // ---- 模块槽编辑（武器/饰品共用；直接变更 + SetDirty） ----

        private void DrawModulesSection(Object owner, List<ModuleBinding> bindings, string header)
        {
            EditorGUILayout.LabelField(header, EditorStyles.boldLabel);

            if (bindings.Count == 0)
                EditorGUILayout.HelpBox("无模块绑定 → 斩击使用内置默认保底行为（斩子弹穿透/45°反弹/流斩…）。", MessageType.None);

            bool dirty = false;
            for (int i = 0; i < bindings.Count; i++)
            {
                ModuleBinding b = bindings[i];
                EditorGUILayout.BeginHorizontal();

                SlashHook newHook = (SlashHook)EditorGUILayout.EnumPopup(b.hook, GUILayout.Width(130));
                if (newHook != b.hook)
                {
                    Undo.RecordObject(owner, "Change Module Hook");
                    b.hook = newHook;
                    b.hookId = SlashHookRegistry.IdOf(newHook); // 保持稳定 ID 与枚举同步
                    dirty = true;
                }

                ModuleRole newRole = (ModuleRole)EditorGUILayout.EnumPopup(b.role, GUILayout.Width(90));
                if (newRole != b.role) { Undo.RecordObject(owner, "Change Module Role"); b.role = newRole; dirty = true; }

                System.Type slotType = SlashHookRegistry.BaseTypeOf(b.hook);
                SlashModule newModule = (SlashModule)EditorGUILayout.ObjectField(
                    b.module, slotType, false, GUILayout.Width(200));
                if (newModule != b.module) { Undo.RecordObject(owner, "Change Module Binding"); b.module = newModule; dirty = true; }

                if (GUILayout.Button("×", GUILayout.Width(24)))
                {
                    Undo.RecordObject(owner, "Remove Module Binding");
                    bindings.RemoveAt(i);
                    i--;
                    dirty = true;
                    EditorGUILayout.EndHorizontal();
                    continue;
                }
                EditorGUILayout.EndHorizontal();

                // 类型不匹配警告（换槽位后旧模块残留时）
                if (b.module != null && !slotType.IsAssignableFrom(b.module.GetType()))
                    EditorGUILayout.HelpBox(
                        $"模块类型 {b.module.GetType().Name} 与槽位 {b.hook} 不匹配——运行时将被忽略。",
                        MessageType.Warning);
            }

            EditorGUILayout.Space(2);
            Rect addRect = GUILayoutUtility.GetRect(new GUIContent("+ 添加模块（创建资产并绑定）"), "Button");
            if (GUI.Button(addRect, "+ 添加模块（创建资产并绑定）"))
            {
                GenericMenu menu = BuildModuleTypeMenu(selectedType =>
                {
                    if (owner == null) return;
                    SlashModule created = CreateModuleAsset(selectedType);
                    if (created == null) return;
                    Undo.RecordObject(owner, "Add Module Binding");
                    SlashHook newHook = SlashHookRegistry.HookOfType(selectedType);
                    bindings.Add(new ModuleBinding
                    {
                        hook = newHook,
                        hookId = SlashHookRegistry.IdOf(newHook),
                        module = created,
                    });
                    // GenericMenu 回调晚于本次 OnGUI：必须在回调内完成持久化。
                    EditorUtility.SetDirty(owner);
                    AssetDatabase.SaveAssetIfDirty(owner);
                    Repaint();
                });
                menu.DropDown(addRect);
            }

            if (dirty)
            {
                EditorUtility.SetDirty(owner);
                AssetDatabase.SaveAssetIfDirty(owner);
            }
        }

        /// <summary>按具体类型创建模块资产（Assets/Data/Skills/Modules）。</summary>
        private static SlashModule CreateModuleAsset(System.Type type)
        {
            if (!AssetDatabase.IsValidFolder(ModuleDir))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Data/Skills"))
                    AssetDatabase.CreateFolder("Assets/Data", "Skills");
                AssetDatabase.CreateFolder("Assets/Data/Skills", "Modules");
            }
            string path = AssetDatabase.GenerateUniqueAssetPath($"{ModuleDir}/Mod_{type.Name}.asset");
            SlashModule asset = (SlashModule)ScriptableObject.CreateInstance(type);
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(asset);
            return asset;
        }

        private static GenericMenu BuildModuleTypeMenu(System.Action<System.Type> onPick)
        {
            GenericMenu menu = new GenericMenu();
            foreach (SlashHookInfo hookInfo in SlashHookRegistry.All)
            {
                System.Type slotBase = SlashHookRegistry.BaseTypeOf(hookInfo.hook);
                IEnumerable<System.Type> concrete = TypeCache.GetTypesDerivedFrom(slotBase)
                    .Where(t => !t.IsAbstract).OrderBy(t => t.Name);
                foreach (System.Type type in concrete)
                    menu.AddItem(new GUIContent($"{hookInfo.hook}/{type.Name}"), false,
                        () => onPick(type));
            }
            if (menu.GetItemCount() == 0)
                menu.AddDisabledItem(new GUIContent("（无具体模块类型——继承 SlashModule 槽位基类创建）"));
            return menu;
        }

        /// <summary>槽位显示标题："枚举名（中文名）"，中文名与顺序由 SlashHookRegistry 提供。</summary>
        private static string HookTitle(SlashHook hook) =>
            $"{hook}（{SlashHookRegistry.LabelOf(hook)}）";

        // ---- 配装预览 ----

        private void DrawPreviewTab()
        {
            editScroll = EditorGUILayout.BeginScrollView(editScroll);

            EditorGUILayout.LabelField("配装预览（武器 + 勾选饰品 → 合并真值）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "数值合并与运行时走同一份 LoadoutResolver。角色域（移速/流速表）基础值取 PlayerController 序列化默认值的常用基准，实际以场景为准。",
                MessageType.None);

            // 武器选择
            List<WeaponConfig> weapons = FindAssets<WeaponConfig>(WeaponDir);
            if (weapons.Count == 0)
            {
                EditorGUILayout.HelpBox("无武器资产——先点「重生成示例」。", MessageType.Warning);
                EditorGUILayout.EndScrollView();
                return;
            }
            if (previewWeapon == null || !weapons.Contains(previewWeapon))
                previewWeapon = weapons[0];
            previewWeapon = (WeaponConfig)EditorGUILayout.ObjectField(
                "武器", previewWeapon, typeof(WeaponConfig), false);

            // 饰品勾选
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("饰品（勾选=装备，顺序即结算顺序）", EditorStyles.boldLabel);
            List<AccessoryConfig> allAcc = FindAssets<AccessoryConfig>(AccessoryDir);
            foreach (AccessoryConfig acc in allAcc)
            {
                bool was = previewChecked.Contains(acc);
                bool on = EditorGUILayout.ToggleLeft($"{acc.displayName} — {acc.description}", was);
                if (on && !was) previewChecked.Add(acc);
                else if (!on && was) previewChecked.Remove(acc);
            }
            previewChecked.RemoveAll(a => a == null);

            EditorGUILayout.Space(6);
            if (GUILayout.Button("应用到当前场景的 Player（PlayerLoadout）", GUILayout.Height(26)))
                ApplyToScenePlayer();

            // 解析展示
            EditorGUILayout.Space(8);
            if (previewWeapon == null) { EditorGUILayout.EndScrollView(); return; }

            ResolvedLoadout withAcc = LoadoutResolver.Resolve(previewWeapon, previewChecked, PreviewDefaults());
            ResolvedLoadout bare = LoadoutResolver.Resolve(previewWeapon, null, PreviewDefaults());

            EditorGUILayout.LabelField($"最终数值（{withAcc.WeaponName} + {previewChecked.Count} 饰品）",
                EditorStyles.boldLabel);

            foreach (StatKey key in System.Enum.GetValues(typeof(StatKey)))
            {
                float final = withAcc.Get(key);
                float baseValue = bare.Get(key);
                bool changed = !Mathf.Approximately(final, baseValue);
                string arrow = changed
                    ? (final > baseValue ? "  ↑" : "  ↓") : "";
                GUIStyle style = changed ? EditorStyles.boldLabel : EditorStyles.label;
                if (changed) GUI.color = new Color(1f, 0.75f, 0.35f);
                EditorGUILayout.LabelField($"  {key}: {final:0.###}{arrow}", style);
                GUI.color = Color.white;
            }

            // 左右键底子
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("左键底子", EditorStyles.boldLabel);
            DrawAction(withAcc.Left);
            EditorGUILayout.LabelField("右键底子", EditorStyles.boldLabel);
            DrawAction(withAcc.Right);

            // 模块链
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("斩切槽位模块链", EditorStyles.boldLabel);
            DrawChain(HookTitle(SlashHook.OnBulletHit), withAcc.BulletHit, BulletHitModule.FallbackHint);
            DrawChain(HookTitle(SlashHook.OnEnemyHit), withAcc.EnemyHit, EnemyHitModule.FallbackHint);
            DrawChain(HookTitle(SlashHook.OnDestructibleHit), withAcc.DestructibleHit, DestructibleHitModule.FallbackHint);
            DrawChain(HookTitle(SlashHook.OnSolidHit), withAcc.SolidHit, SolidHitModule.FallbackHint);
            DrawChain(HookTitle(SlashHook.OnSlashEnd), withAcc.SlashEnd, SlashEndModule.FallbackHint);

            EditorGUILayout.EndScrollView();
        }

        private static void DrawAction(ResolvedAction action)
        {
            if (!action.IsUsable)
            {
                EditorGUILayout.LabelField("  （无功能 None）", EditorStyles.miniLabel);
                return;
            }
            EditorGUILayout.LabelField(
                $"  {action.Type}：伤害 {action.Damage:0.##} ｜ 距离 {action.MinDistance:0}~{action.MaxDistance:0}" +
                $" ｜ 蓄力 {action.ChargeFullTime:0.###}s ｜ 耗层 {action.LayerCost}",
                EditorStyles.miniLabel);
        }

        private static void DrawChain<T>(string title, ModuleChain<T> chain, string fallbackHint)
            where T : SlashModule
        {
            EditorGUILayout.LabelField($"· {title}", EditorStyles.boldLabel);
            if (!chain.HasReplacer)
                EditorGUILayout.LabelField($"    默认保底：{fallbackHint}", EditorStyles.miniLabel);
            else
                for (int i = 0; i < chain.Replacers.Count; i++)
                    EditorGUILayout.LabelField($"    [Replacer] {chain.Replacers[i].name}", EditorStyles.miniLabel);
            for (int i = 0; i < chain.Addons.Count; i++)
                EditorGUILayout.LabelField($"    [Addon] {chain.Addons[i].name}", EditorStyles.miniLabel);
        }

        private static Dictionary<StatKey, float> PreviewDefaults()
        {
            return new Dictionary<StatKey, float>
            {
                { StatKey.MoveSpeed, 8f },
                { StatKey.TurnSpeed, 720f },
                { StatKey.IdleFlowRate, 0f },
                { StatKey.ChargingFlowRate, 0.1f },
                { StatKey.MovingFlowRate, 1f },
            };
        }

        private void ApplyToScenePlayer()
        {
            PlayerController player = (PlayerController)Object.FindObjectOfType(typeof(PlayerController));
            if (player == null)
            {
                EditorUtility.DisplayDialog("SWORD 技能编辑器",
                    "当前打开的场景中没有 PlayerController（先打开 Demo_Level01 或关卡场景）。", "好");
                return;
            }
            PlayerLoadout loadout = player.GetComponent<PlayerLoadout>();
            if (loadout == null) loadout = player.gameObject.AddComponent<PlayerLoadout>();
            Undo.RecordObject(loadout, "Apply Loadout");

            // weapon / accessories 是私有序列化字段：经 SerializedObject 写入
            SerializedObject so = new SerializedObject(loadout);
            so.FindProperty("weapon").objectReferenceValue = previewWeapon;
            SerializedProperty accList = so.FindProperty("accessories");
            accList.arraySize = previewChecked.Count;
            for (int i = 0; i < previewChecked.Count; i++)
                accList.GetArrayElementAtIndex(i).objectReferenceValue = previewChecked[i];
            so.ApplyModifiedProperties();

            if (Application.isPlaying) loadout.Rebuild(); // Play 中立即生效
            EditorUtility.SetDirty(loadout);
            Debug.Log($"[SWORD 技能编辑器] 已应用配装：{previewWeapon.displayName} ×{previewChecked.Count} 饰品");
        }
    }
}
