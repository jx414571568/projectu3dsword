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
    /// 角色系统静态自检（M5）：角色资产存在性与数值 / 目录顺序 / 合并管线语义（角色域 vs 武器域隔离）/ 场景接线。
    /// 与 LevelSystemSelfTest 同规范：RunBatch 返回 false → 批处理退出码 1；场景检查只读不保存。
    /// </summary>
    public static class CharacterSystemSelfTest
    {
        public static bool RunBatch()
        {
            int pass = 0, fail = 0;
            void Check(bool ok, string what)
            {
                if (ok) pass++;
                else { fail++; Debug.LogError($"[SWORD 角色自检 ✗] {what}"); }
            }

            const string dir = "Assets/Data/Characters";
            CharacterConfig rin = AssetDatabase.LoadAssetAtPath<CharacterConfig>($"{dir}/Char_RIN.asset");
            CharacterConfig kage = AssetDatabase.LoadAssetAtPath<CharacterConfig>($"{dir}/Char_KAGE.asset");
            CharacterCatalog catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalog>($"{dir}/CharacterCatalog.asset");

            Check(rin != null && Mathf.Approximately(rin.idleFlowRate, 0.00f)
                && Mathf.Approximately(rin.chargingFlowRate, 0.10f)
                && Mathf.Approximately(rin.movingFlowRate, 1.00f)
                && Mathf.Approximately(rin.moveSpeed, 11f), "凛 RIN 标准流速表（0.00/0.10/1.00，移速 11）");
            Check(kage != null && Mathf.Approximately(kage.idleFlowRate, 0.05f)
                && Mathf.Approximately(kage.chargingFlowRate, 0.25f)
                && Mathf.Approximately(kage.movingFlowRate, 1.50f)
                && Mathf.Approximately(kage.moveSpeed, 12.5f), "影 KAGE 激进流速表（0.05/0.25/1.50，移速 12.5）");
            Check(catalog != null && catalog.characters.Count >= 2
                && catalog.characters[0] == rin && catalog.characters[1] == kage,
                "角色目录顺序 = [凛, 影]");
            Check(catalog != null && catalog.Find("Char_KAGE") == kage, "目录 Find(按资产名) 可用（持久化恢复路径）");

            // ---- 合并管线语义（纯 C#，与运行时同一份真值）----
            WeaponConfig katana = AssetDatabase.LoadAssetAtPath<WeaponConfig>("Assets/Data/Weapons/DefaultKatana.asset");
            if (katana != null && kage != null)
            {
                ResolvedLoadout r = LoadoutResolver.Resolve(katana, null, kage.BuildDefaults(), null);
                Check(Mathf.Approximately(r.Get(StatKey.IdleFlowRate), 0.05f)
                    && Mathf.Approximately(r.Get(StatKey.MovingFlowRate), 1.50f)
                    && Mathf.Approximately(r.Get(StatKey.MoveSpeed), 12.5f),
                    "影 KAGE 角色域基础值进入合并结果（流速表/移速生效）");
                Check(Mathf.Approximately(r.Get(StatKey.MaxLayers), katana.maxLayers)
                    && Mathf.Approximately(r.Get(StatKey.SlashFlowRate), katana.slashFlowRate),
                    "武器域不被角色污染（层数/斩击流速仍由武器决定）");
            }
            else Check(false, "DefaultKatana / Char_KAGE 加载失败（先跑技能资产与角色资产生成）");

            // ---- 场景接线：两关卡 LoadoutScreen.characterCatalog ----
            Check(SceneCatalogWired("Assets/Scenes/Levels/Demo_Level01.unity", catalog), "Demo_Level01 配装界面角色栏已接目录");
            if (System.IO.File.Exists("Assets/Scenes/Levels/Demo_Level02.unity"))
                Check(SceneCatalogWired("Assets/Scenes/Levels/Demo_Level02.unity", catalog), "Demo_Level02 配装界面角色栏已接目录");

            Debug.Log($"[SWORD 角色自检] 通过 {pass} / 失败 {fail}");
            return fail == 0;
        }

        /// <summary>additive 只读检查 LoadoutScreen.characterCatalog 接线；不修改不保存。</summary>
        private static bool SceneCatalogWired(string path, CharacterCatalog catalog)
        {
            Scene scene = EditorSceneManager.GetSceneByPath(path);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                LoadoutScreen screen = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    screen = root.GetComponentInChildren<LoadoutScreen>(true);
                    if (screen != null) break;
                }
                if (screen == null) return false;
                var so = new SerializedObject(screen);
                var prop = so.FindProperty("characterCatalog");
                return prop != null && prop.objectReferenceValue == catalog;
            }
            finally
            {
                if (!alreadyOpen && scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
