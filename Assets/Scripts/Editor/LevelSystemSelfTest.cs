using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;
using Sword.Core.Combat;
using Sword.Presentation;

namespace Sword.Editor
{
    /// <summary>
    /// 关卡系统静态自检（M4）：资产存在性 / 档案语义 / 场景接线断言。
    /// RunBatch 返回检查结果；批处理调用方须显式据此调用 EditorApplication.Exit，bool 本身不设置退出码。
    /// 场景检查 additive 只读打开、不保存；LevelFlow 进度测试会保存并还原 PlayerPrefs 原值。
    /// </summary>
    public static class LevelSystemSelfTest
    {
        public static bool RunBatch()
        {
            int pass = 0, fail = 0;
            void Check(bool ok, string what)
            {
                if (ok) pass++;
                else { fail++; Debug.LogError($"[SWORD 关卡自检 ✗] {what}"); }
            }

            // ---- 数据资产 ----（2026-11-21 定稿：横板关卡删除，仅保留俯视 Demo01）
            CameraProfile camTop = Load<CameraProfile>($"{LevelDir}/CameraProfile_TopDown.asset");
            GravityProfile gOff = Load<GravityProfile>($"{LevelDir}/GravityProfile_Off.asset");
            LevelConfig l01 = Load<LevelConfig>($"{LevelDir}/Level_Demo01.asset");
            LevelCatalog catalog = Load<LevelCatalog>($"{LevelDir}/LevelCatalog.asset");

            Check(camTop != null && camTop.viewMode == CameraViewMode.TopDown, "俯视相机档案存在且 viewMode=TopDown");
            Check(gOff != null && !gOff.enabled, "重力关档存在且 enabled=false");
            Check(l01 != null && camTop != null && gOff != null
                && l01.scenePath.EndsWith("Demo_Level01.unity")
                && l01.cameraProfile == camTop && l01.gravityProfile == gOff,
                "Level_Demo01 档案完整（俯视 + 无重力）");
            Check(catalog != null && catalog.levels.Count >= 1
                && catalog.levels[0] == l01,
                "关卡目录存在且首关 = Demo01");
            Check(catalog != null && l01 != null && catalog.GetNext(l01) == null, "GetNext(Demo01) = null（当前末关）");
            Check(l01 != null && System.IO.File.Exists(l01.scenePath), "Demo_Level01 场景文件存在");

            // ---- 进度持久化语义（保存/还原原值，不污染用户进度） ----
            // 2026-11-22：「进入即解锁」已删除（NotifyLevelEntered 移除），
            // 进度只由通关推进——直接加载任意关卡不再抬高解锁进度。
            const string progressKey = "SWORD.Level.Progress";
            bool hadProgress = PlayerPrefs.HasKey(progressKey);
            int prevProgress = PlayerPrefs.GetInt(progressKey, 0);
            try
            {
                PlayerPrefs.DeleteKey(progressKey);
                PlayerPrefs.Save();
                bool baseState = LevelFlow.Progress == 0 && LevelFlow.IsUnlocked(0) && !LevelFlow.IsUnlocked(1);
                LevelFlow.NotifyLevelCompleted(0);
                bool unlocked = LevelFlow.Progress >= 1 && LevelFlow.IsUnlocked(1);
                LevelFlow.NotifyLevelCompleted(0);
                bool monotonic = LevelFlow.Progress >= 1;
                Check(baseState, "LevelFlow：零进度仅首关可进（进入不再解锁）");
                Check(unlocked, "LevelFlow：通关 Demo01 解锁下一序号");
                Check(monotonic, "LevelFlow：重复通关不倒退（进度只前进）");
            }
            finally
            {
                if (hadProgress) PlayerPrefs.SetInt(progressKey, prevProgress);
                else PlayerPrefs.DeleteKey(progressKey);
                PlayerPrefs.Save();
            }

            // ---- 场景接线 ----
            Check(SceneWired($"{SceneDir}/Demo_Level01.unity", l01, catalog, expectSide: false),
                "Demo_Level01 场景接线（config/catalog/应用器/敌人>0）");

            Debug.Log($"[SWORD 关卡自检] 通过 {pass} / 失败 {fail}");
            return fail == 0;
        }

        private const string LevelDir = "Assets/Data/Levels";
        private const string SceneDir = "Assets/Scenes/Levels";

        private static T Load<T>(string path) where T : UnityEngine.Object
            => AssetDatabase.LoadAssetAtPath<T>(path);

        /// <summary>additive 只读检查场景接线；不修改不保存；已在编辑器打开的场景用现成实例且不关闭。</summary>
        private static bool SceneWired(string path, LevelConfig expectConfig, LevelCatalog catalog, bool expectSide)
        {
            if (!System.IO.File.Exists(path)) return false;
            Scene scene = EditorSceneManager.GetSceneByPath(path);
            bool alreadyOpen = scene.IsValid() && scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                LevelDirector director = null;
                Camera cam = null;
                PlayerController player = null;
                int enemies = 0;
                bool arenaRoot = false;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name == "Arena") arenaRoot = true;
                    if (director == null) director = root.GetComponentInChildren<LevelDirector>(true);
                    if (cam == null) cam = root.GetComponentInChildren<Camera>(true);
                    if (player == null) player = root.GetComponentInChildren<PlayerController>(true);
                    enemies += root.GetComponentsInChildren<EnemyBase>(true).Length;
                }

                bool ok = director != null
                    && director.Config == expectConfig
                    && SerializedRef(director, "catalog") == catalog
                    && cam != null
                    && cam.GetComponent<CameraProfileApplier>() != null
                    && player != null
                    && enemies > 0;

                if (ok && expectSide)
                    ok = arenaRoot && player.transform.position.x < -15f; // 平台关：Arena 根 + 出生在左端

                if (!ok)
                    Debug.LogError($"[SWORD 关卡自检 ✗] {path}：" +
                        $"director={director != null} config={(director != null && director.Config == expectConfig)} " +
                        $"catalogRef={(SerializedRef(director, "catalog") == catalog)} camera={(cam != null)} " +
                        $"applier={(cam != null && cam.GetComponent<CameraProfileApplier>() != null)} " +
                        $"player={(player != null)} enemies={enemies} arena={arenaRoot}");
                return ok;
            }
            finally
            {
                if (!alreadyOpen && scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static UnityEngine.Object SerializedRef(UnityEngine.Object target, string prop)
        {
            if (target == null || string.IsNullOrEmpty(prop)) return null;
            var so = new SerializedObject(target);
            SerializedProperty p = so.FindProperty(prop);
            return p != null ? p.objectReferenceValue : null;
        }
    }
}
