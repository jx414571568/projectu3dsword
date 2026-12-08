using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;
using Sword.Core.Skills;
using Sword.Presentation;
using Sword.UI;

namespace Sword.Editor
{
    /// <summary>
    /// 角色资产一键生成（M5，幂等）：
    /// - 资产（Assets/Data/Characters/）：示例角色×2——凛 RIN（标准型=代码默认手感）、影 KAGE（激进型流速表：
    ///   静止 0.05x 发呆有代价 / 蓄力 0.25x / 移动 1.50x 世界飞快 + 移速 10）+ CharacterCatalog 目录。
    /// - 接线：两关卡场景 LoadoutScreen.characterCatalog（角色栏数据源）。
    /// - EditMap 登记「角色系统」模块。
    /// </summary>
    public static class CharacterAssetGenerator
    {
        private const string CharDir = "Assets/Data/Characters";
        private const string Scene01Path = "Assets/Scenes/Levels/Demo_Level01.unity";
        private const string Scene02Path = "Assets/Scenes/Levels/Demo_Level02.unity";

        // ================================ 资产生成 ================================

        [MenuItem("Tools/SWORD/角色资产/生成角色资产（幂等）")]
        public static void GenerateCharacterAssets()
        {
            EnsureFolder();

            CharacterConfig rin = LoadOrCreate<CharacterConfig>($"{CharDir}/Char_RIN.asset", c =>
            {
                c.displayName = "凛 RIN";
                c.description = "标准型。静止即完全凝固——你不动，世界不动。";
                // 流速表/角色域 = 代码默认值（静 0.00 / 蓄 0.10 / 移 1.00，移速 8，转向 720）
            });
            CharacterConfig kage = LoadOrCreate<CharacterConfig>($"{CharDir}/Char_KAGE.asset", c =>
            {
                c.displayName = "影 KAGE";
                c.description = "激进型。静止也有微流——发呆有代价；移动时世界飞快，高风险高节奏。";
                c.idleFlowRate = 0.05f;
                c.chargingFlowRate = 0.25f;
                c.movingFlowRate = 1.50f;
                c.moveSpeed = 10f;
                c.turnSpeed = 900f;
            });

            CharacterCatalog catalog = LoadOrCreate<CharacterCatalog>($"{CharDir}/CharacterCatalog.asset", _ => { });
            if (!catalog.characters.Contains(rin)) catalog.characters.Add(rin);
            if (!catalog.characters.Contains(kage)) catalog.characters.Add(kage);
            EditorUtility.SetDirty(catalog);

            RegisterCharacterEditMap(rin, kage, catalog);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SWORD 角色资产] 就绪：角色 ×2（{rin.displayName} / {kage.displayName}）、目录 → {CharDir}");
        }

        // ================================ 场景接线 ================================

        /// <summary>两关卡场景的 LoadoutScreen 接上 CharacterCatalog（幂等；干净状态才保存）。</summary>
        [MenuItem("Tools/SWORD/角色资产/装配配装界面角色栏（两场景）")]
        public static void WireCharacterUI()
        {
            CharacterCatalog catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalog>($"{CharDir}/CharacterCatalog.asset");
            if (catalog == null) { Debug.LogWarning("[SWORD 角色资产] 先执行「生成角色资产」"); return; }

            WireSceneCatalog(Scene01Path, catalog);
            if (System.IO.File.Exists(Scene02Path)) WireSceneCatalog(Scene02Path, catalog);
            else Debug.LogWarning($"[SWORD 角色资产] {Scene02Path} 不存在——先构建 Demo_Level02");
        }

        private static void WireSceneCatalog(string scenePath, CharacterCatalog catalog)
        {
            Scene scene = EditorSceneManager.GetSceneByPath(scenePath);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            if (alreadyOpen && scene.isDirty)
            {
                Debug.LogWarning($"[SWORD 角色资产] {scenePath} 有未保存的改动——跳过角色栏接线（保存或丢弃改动后重跑）");
                return;
            }

            bool dirty = false;
            LoadoutScreen screen = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                screen = root.GetComponentInChildren<LoadoutScreen>(true);
                if (screen != null) break;
            }
            if (screen == null)
            {
                Debug.LogWarning($"[SWORD 角色资产] {scenePath} 中未找到 LoadoutScreen（跳过）");
            }
            else
            {
                var so = new SerializedObject(screen);
                var prop = so.FindProperty("characterCatalog");
                if (prop != null && prop.objectReferenceValue != catalog)
                {
                    prop.objectReferenceValue = catalog;
                    so.ApplyModifiedProperties();
                    dirty = true;
                }
            }

            if (dirty) EditorSceneManager.SaveScene(scene);
            if (!alreadyOpen && scene.IsValid() && scene.isLoaded)
                EditorSceneManager.CloseScene(scene, true);
            Debug.Log($"[SWORD 角色资产] {scenePath} 角色栏接线" + (dirty ? "完成（已保存）" : "无变化（已就绪）"));
        }

        /// <summary>一键全流程（批处理验证链也调用它）。</summary>
        public static void RunAll()
        {
            GenerateCharacterAssets();
            WireCharacterUI();
        }

        // ================================ EditMap 登记 ================================

        private static void RegisterCharacterEditMap(CharacterConfig rin, CharacterConfig kage, CharacterCatalog catalog)
        {
            EditMapCatalog map = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (map == null) { Debug.LogWarning("[SWORD 角色资产] 未找到 EditMapCatalog——跳过登记"); return; }

            EditMapModule module = map.modules.FirstOrDefault(m => m.moduleName == "角色系统");
            if (module == null)
            {
                module = new EditMapModule { moduleName = "角色系统", color = new Color(1f, 0.65f, 0.35f, 1f) };
                map.modules.Add(module);
            }

            void Add(string title, string description, string hint, UnityEngine.Object asset)
            {
                if (module.entries.Any(e => e.title == title)) return; // 幂等：按 title 合并
                module.entries.Add(new EditMapEntry
                {
                    title = title, description = description, editHint = hint,
                    kind = EditMapEntryKind.Asset, assetRef = asset,
                });
            }

            Add("角色 · 凛 RIN（标准型）", "标准流速表：静 0.00x（静止即凝固）/ 蓄 0.10x / 移 1.00x，移速 8",
                "改流速表与角色域数值；或用 Tools→SWORD 角色编辑器可视化编辑", rin);
            Add("角色 · 影 KAGE（激进型）", "差异流速表：静 0.05x（发呆有代价）/ 蓄 0.25x / 移 1.50x，移速 10",
                "同上；激进型是流速表差异化的示范", kage);
            Add("角色目录", "开局可选角色索引（配装界面角色栏数据源）",
                "增删角色直接改 characters 列表；生成器会扫描目录补齐", catalog);
            Add("角色编辑器窗口", "Tools→SWORD 角色编辑器：角色列表 + 流速表/角色域参数可视化编辑",
                "窗口源码 Assets/Scripts/Editor/CharacterEditorWindow.cs", AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Editor/CharacterEditorWindow.cs"));
            Add("角色系统源码", "CharacterConfig/CharacterCatalog 数据类 + PlayerLoadout 角色域基础值解析",
                "Assets/Scripts/Core/Characters/ 目录", AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/Core/Characters/CharacterConfig.cs"));

            EditorUtility.SetDirty(map);
        }

        // ================================ 公共小工具 ================================

        private static T LoadOrCreate<T>(string path, Action<T> init) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset; // 幂等：存在即跳过（用户参数不覆盖）
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            init?.Invoke(asset);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void EnsureFolder()
        {
            if (AssetDatabase.IsValidFolder(CharDir)) return;
            if (!AssetDatabase.IsValidFolder("Assets/Data"))
                AssetDatabase.CreateFolder("Assets", "Data");
            AssetDatabase.CreateFolder("Assets/Data", "Characters");
        }
    }
}
