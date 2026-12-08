using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;

namespace Sword.UI
{
    /// <summary>
    /// 主菜单（IMGUI 选单，2026-11-22 入口架构定稿）：进入 → 主菜单 → 按钮跳转不同场景。
    /// 战役场景的存档续局默认关闭（LevelDirector.resumeOnLoad=false）——每次进入都是新局；
    /// 清档按钮提供显式的存档清理（persistentDataPath/Campaign/ 整目录）。
    /// 菜单条目是序列化列表：新关卡=加一行（场景须在 Build Settings）。
    /// </summary>
    public class MainMenuUI : MonoBehaviour
    {
        [System.Serializable]
        public sealed class MenuEntry
        {
            public string title;
            public string scenePath;
        }

        [SerializeField] private List<MenuEntry> entries = new List<MenuEntry>();

        [SerializeField, Range(0f, 1f)] private float titleBrightness = 0.9f;
        private string feedback;
        private float feedbackUntil;

        private void OnGUI()
        {
            // ---- 深底 ----
            Color old = GUI.color;
            GUI.color = new Color(0.02f, 0.028f, 0.045f, 1f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;

            float w = 420f, h = 96f + entries.Count * 52f + 92f;
            Rect box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            GUI.Box(box, "");

            GUILayout.BeginArea(box);
            GUILayout.Space(18f);
            var titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 30, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(titleBrightness, titleBrightness, titleBrightness + 0.05f, 1f) },
            };
            GUILayout.Label("S W O R D", titleStyle);
            GUILayout.Space(20f);

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.scenePath)) continue;
                bool loadable = Application.CanStreamedLevelBeLoaded(entry.scenePath);
                GUI.enabled = loadable;
                if (GUILayout.Button(string.IsNullOrEmpty(entry.title) ? entry.scenePath : entry.title, GUILayout.Height(44f)))
                {
                    feedback = null;
                    SceneManager.LoadScene(entry.scenePath);
                }
                GUI.enabled = true;
                GUILayout.Space(8f);
                if (!loadable)
                {
                    var miniStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, wordWrap = true };
                    GUILayout.Label("（场景未入 Build Settings：" + entry.scenePath + "）", miniStyle);
                }
            }

            GUILayout.Space(12f);
            if (GUILayout.Button("清除战役存档", GUILayout.Height(36f)))
            {
                string dir = System.IO.Path.Combine(Application.persistentDataPath, "Campaign");
                if (System.IO.Directory.Exists(dir))
                {
                    System.IO.Directory.Delete(dir, true);
                    feedback = "战役存档已清除。";
                }
                else feedback = "没有可清除的存档。";
                feedbackUntil = Time.realtimeSinceStartup + 4f;
            }
            if (!string.IsNullOrEmpty(feedback) && Time.realtimeSinceStartup < feedbackUntil)
            {
                var fbStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
                GUILayout.Space(6f);
                GUILayout.Label(feedback, fbStyle);
            }
            GUILayout.EndArea();
        }
    }
}
