using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;
using Sword.Presentation;

namespace Sword.Editor
{
    /// <summary>
    /// 全量配置校验（阶段 3-3）：只报告问题，**绝不修资产**。
    /// 覆盖：配装/角色目录引用、武器与饰品的模块绑定（稳定 hookId + 槽位类型）、关卡目录与场景路径、
    /// 全部 CampaignGraph 的结构校验（graph.Validate）、以及关键资产存在性。
    /// 每条问题都带「资产路径 + 字段名」，便于直接定位。
    /// 菜单：Tools → SWORD → 配置校验（打印 PASS/FAIL 与前 50 条）。
    /// </summary>
    public static class ConfigValidator
    {
        // ---- 固定资产路径（与生成器保持一致） ----
        public const string LoadoutCatalogPath = "Assets/Data/LoadoutCatalog.asset";
        public const string CharacterCatalogPath = "Assets/Data/Characters/CharacterCatalog.asset";
        public const string LevelCatalogPath = "Assets/Data/Levels/LevelCatalog.asset";
        public const string VfxConfigPath = "Assets/Data/VFX/VFXConfig.asset";
        public const string HookRegistryPath = "Assets/Data/Skills/SlashHookRegistry.asset";
        public const string EncounterProfilePath = "Assets/Data/Levels/Campaign_Arena_Encounter.asset";
        public const string ArenaLaytoutPrefabPath = "Assets/Prefabs/Levels/Campaign_Arena_Layout.prefab";
        public const string TestLaytoutPrefabPath = "Assets/Prefabs/Levels/Campaign_Test_Layout.prefab";

        /// <summary>最近一次 <see cref="ValidateAll"/> 的结果：true = 无问题。</summary>
        public static bool Ok { get; private set; } = true;

        // ================================ 入口 ================================

        [MenuItem("Tools/SWORD/配置校验")]
        public static void ValidateMenu()
        {
            List<string> issues = ValidateAll();
            if (issues.Count == 0)
            {
                Debug.Log("[SWORD 配置校验] PASS —— 全量配置校验通过。");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[SWORD 配置校验] FAIL —— 共 {issues.Count} 个问题：");
            int shown = Mathf.Min(50, issues.Count);
            for (int i = 0; i < shown; i++)
                sb.AppendLine($"  {i + 1}. {issues[i]}");
            if (issues.Count > shown)
                sb.AppendLine($"  … 其余 {issues.Count - shown} 条未显示（共 {issues.Count} 条）。");
            Debug.LogError(sb.ToString());
        }

        /// <summary>全量校验并返回问题列表（空列表 = 通过）。同时更新 <see cref="Ok"/>。</summary>
        public static List<string> ValidateAll()
        {
            var issues = new List<string>();

            ValidateLoadoutAndCharacterCatalogs(issues);
            ValidateAllModuleBindings(issues);
            ValidateLevelCatalog(issues);
            ValidateCampaignGraphs(issues);
            ValidateKeyAssets(issues);

            Ok = issues.Count == 0;
            return issues;
        }

        // ================================ 1. 配装 / 角色目录 ================================

        private static void ValidateLoadoutAndCharacterCatalogs(List<string> issues)
        {
            // 武器 + 饰品在 LoadoutCatalog；角色在 CharacterCatalog（两个目录各管一类）。
            LoadoutCatalog loadout = AssetDatabase.LoadAssetAtPath<LoadoutCatalog>(LoadoutCatalogPath);
            if (loadout == null)
            {
                issues.Add(F(LoadoutCatalogPath, "(asset)", "缺失：LoadoutCatalog 不存在或类型不符"));
            }
            else
            {
                CheckCatalogList(issues, LoadoutCatalogPath, "weapons", loadout.weapons);
                CheckCatalogList(issues, LoadoutCatalogPath, "accessories", loadout.accessories);
            }

            CharacterCatalog characters = AssetDatabase.LoadAssetAtPath<CharacterCatalog>(CharacterCatalogPath);
            if (characters == null)
            {
                issues.Add(F(CharacterCatalogPath, "(asset)", "缺失：CharacterCatalog 不存在或类型不符"));
            }
            else
            {
                CheckCatalogList(issues, CharacterCatalogPath, "characters", characters.characters);
            }
        }

        private static void CheckCatalogList<T>(List<string> issues, string catalogPath, string field, List<T> list)
            where T : UnityEngine.Object
        {
            if (list == null)
            {
                issues.Add(F(catalogPath, field, "列表为 null"));
                return;
            }

            var seen = new HashSet<T>();
            for (int i = 0; i < list.Count; i++)
            {
                T item = list[i];
                if (item == null)
                {
                    issues.Add(F(catalogPath, $"{field}[{i}]", "空引用"));
                    continue;
                }
                if (!seen.Add(item))
                    issues.Add(F(catalogPath, $"{field}[{i}]", $"重复引用：{item.name}"));
                if (!EditorUtility.IsPersistent(item) || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(item)))
                    issues.Add(F(catalogPath, $"{field}[{i}]", $"不是已落盘资产（引用悬空）：{item.name}"));
            }
        }

        // ================================ 2. 武器 / 饰品模块绑定 ================================

        private static void ValidateAllModuleBindings(List<string> issues)
        {
            foreach (string path in FindAssetPaths<WeaponConfig>())
            {
                WeaponConfig weapon = AssetDatabase.LoadAssetAtPath<WeaponConfig>(path);
                if (weapon == null) { issues.Add(F(path, "(asset)", "无法加载 WeaponConfig")); continue; }
                ValidateModules(issues, path, weapon.modules);
            }

            foreach (string path in FindAssetPaths<AccessoryConfig>())
            {
                AccessoryConfig accessory = AssetDatabase.LoadAssetAtPath<AccessoryConfig>(path);
                if (accessory == null) { issues.Add(F(path, "(asset)", "无法加载 AccessoryConfig")); continue; }
                ValidateModules(issues, path, accessory.modules);
            }
        }

        private static void ValidateModules(List<string> issues, string assetPath, List<ModuleBinding> modules)
        {
            if (modules == null)
            {
                issues.Add(F(assetPath, "modules", "列表为 null"));
                return;
            }

            for (int i = 0; i < modules.Count; i++)
            {
                ModuleBinding binding = modules[i];
                string field = $"modules[{i}]";
                if (binding == null)
                {
                    issues.Add(F(assetPath, field, "绑定项为空"));
                    continue;
                }

                if (binding.module == null)
                    issues.Add(F(assetPath, field + ".module", "模块资产为空"));

                SlashHook hook;
                if (!string.IsNullOrEmpty(binding.hookId))
                {
                    SlashHookInfo info = SlashHookRegistry.ById(binding.hookId);
                    if (info == null)
                    {
                        // 稳定 ID 无法解析：不再猜槽位类型，只报这一条。
                        issues.Add(F(assetPath, field + ".hookId",
                            $"hookId 无法被 SlashHookRegistry 解析：\"{binding.hookId}\""));
                        continue;
                    }
                    hook = info.hook;
                }
                else
                {
                    // legacy 资产：hookId 为空时按 hook 枚举兼容（与 SlashHookRegistry.ResolveHook 一致）。
                    hook = binding.hook;
                }

                if (binding.module != null)
                {
                    Type baseType = SlashHookRegistry.BaseTypeOf(hook);
                    if (!baseType.IsInstanceOfType(binding.module))
                    {
                        issues.Add(F(assetPath, field + ".module",
                            $"类型不匹配：有效槽位 {SlashHookRegistry.IdOf(hook)} 需要 {baseType.Name}，" +
                            $"实际 {binding.module.GetType().Name}"));
                    }
                }
            }
        }

        // ================================ 3. 关卡目录 ================================

        private static void ValidateLevelCatalog(List<string> issues)
        {
            LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>(LevelCatalogPath);
            if (catalog == null)
            {
                issues.Add(F(LevelCatalogPath, "(asset)", "缺失：LevelCatalog 不存在或类型不符"));
                return;
            }

            if (catalog.levels == null)
            {
                issues.Add(F(LevelCatalogPath, "levels", "列表为 null"));
                return;
            }
            if (catalog.levels.Count == 0)
            {
                issues.Add(F(LevelCatalogPath, "levels", "列表为空（至少需要一关）"));
                return;
            }

            var seen = new HashSet<LevelConfig>();
            for (int i = 0; i < catalog.levels.Count; i++)
            {
                LevelConfig level = catalog.levels[i];
                string field = $"levels[{i}]";
                if (level == null)
                {
                    issues.Add(F(LevelCatalogPath, field, "空引用"));
                    continue;
                }

                string levelPath = AssetDatabase.GetAssetPath(level);
                string label = string.IsNullOrEmpty(levelPath) ? level.name : levelPath;
                if (!seen.Add(level))
                    issues.Add(F(LevelCatalogPath, field, $"重复引用：{label}"));

                if (string.IsNullOrWhiteSpace(level.scenePath))
                {
                    issues.Add(F(LevelCatalogPath, field + ".scenePath", $"（{label}）场景路径为空"));
                }
                else if (AssetDatabase.LoadAssetAtPath<SceneAsset>(level.scenePath) == null
                         && !File.Exists(level.scenePath))
                {
                    issues.Add(F(LevelCatalogPath, field + ".scenePath",
                        $"（{label}）场景不可加载：{level.scenePath}"));
                }

                if (level.cameraProfile == null)
                    issues.Add(F(LevelCatalogPath, field + ".cameraProfile", $"（{label}）相机档案为空"));
                if (level.gravityProfile == null)
                    issues.Add(F(LevelCatalogPath, field + ".gravityProfile", $"（{label}）重力档案为空"));
            }
        }

        // ================================ 4. 全部 CampaignGraph ================================

        private static void ValidateCampaignGraphs(List<string> issues)
        {
            List<string> paths = FindAssetPaths<CampaignGraph>();
            if (paths.Count == 0)
            {
                issues.Add(F("Assets/Data/Campaign", "CampaignGraph", "未找到任何 CampaignGraph 资产"));
                return;
            }

            foreach (string path in paths)
            {
                CampaignGraph graph = AssetDatabase.LoadAssetAtPath<CampaignGraph>(path);
                if (graph == null)
                {
                    issues.Add(F(path, "(asset)", "无法加载 CampaignGraph"));
                    continue;
                }

                if (graph.assets == null)
                    issues.Add(F(path, "assets", "CampaignAssetDirectory 引用为空"));

                List<string> errors = graph.Validate();
                if (errors != null)
                {
                    for (int i = 0; i < errors.Count; i++)
                        issues.Add(F(path, $"Validate()[{i}]", errors[i]));
                }
            }
        }

        // ================================ 5. 关键资产存在性 ================================

        private static void ValidateKeyAssets(List<string> issues)
        {
            RequireAsset<VFXConfig>(issues, VfxConfigPath, "VFXConfig");
            RequireAsset<CampaignEncounterProfile>(issues, EncounterProfilePath, "CampaignEncounterProfile");
            RequireAsset<GameObject>(issues, ArenaLaytoutPrefabPath, "布局 Prefab");
            RequireAsset<GameObject>(issues, TestLaytoutPrefabPath, "布局 Prefab");

            // 槽位注册表资产必须是 5 条内置定义（运行时真值在 SlashHookRegistry 静态表，
            // 但是资产是可读镜像，缺条目会让外部工具/策划看到过期契约）。
            SlashHookTable table = AssetDatabase.LoadAssetAtPath<SlashHookTable>(HookRegistryPath);
            if (table == null)
            {
                issues.Add(F(HookRegistryPath, "(asset)", "缺失：SlashHookTable 不存在或类型不符"));
            }
            else if (table.hooks == null || table.hooks.Count != 5)
            {
                int count = table.hooks == null ? 0 : table.hooks.Count;
                issues.Add(F(HookRegistryPath, "hooks", $"槽位定义条数应为 5，实际 {count}"));
            }
            else
            {
                for (int i = 0; i < table.hooks.Count; i++)
                {
                    if (table.hooks[i] == null)
                    {
                        issues.Add(F(HookRegistryPath, $"hooks[{i}]", "空引用"));
                        continue;
                    }
                    if (string.IsNullOrEmpty(table.hooks[i].id))
                        issues.Add(F(HookRegistryPath, $"hooks[{i}].id", "稳定 ID 为空"));
                }

                foreach (SlashHookInfo builtin in SlashHookRegistry.All)
                {
                    bool found = false;
                    for (int i = 0; i < table.hooks.Count; i++)
                    {
                        if (table.hooks[i] != null && table.hooks[i].id == builtin.id)
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                        issues.Add(F(HookRegistryPath, "hooks", $"缺少内置槽位定义：{builtin.id}"));
                }
            }
        }

        private static void RequireAsset<T>(List<string> issues, string path, string label)
            where T : UnityEngine.Object
        {
            if (AssetDatabase.LoadAssetAtPath<T>(path) == null)
                issues.Add(F(path, "(asset)", $"缺失：{label}（{typeof(T).Name}）不存在或类型不符"));
        }

        // ================================ 工具 ================================

        /// <summary>统一问题格式：资产路径 :: 字段 — 说明。</summary>
        private static string F(string assetPath, string field, string message)
            => $"{assetPath} :: {field} — {message}";

        private static List<string> FindAssetPaths<T>() where T : UnityEngine.Object
        {
            var result = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(T).Name))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path)) result.Add(path);
            }
            return result;
        }
    }
}
