using UnityEngine;
using Sword.Core;

namespace Sword.UI
{
    /// <summary>
    /// 结算界面（OnGUI 原型级）：
    /// 通关 → 「STAGE CLEAR」+ 回放中提示 → 回放结束展示战绩（用时/击杀/受击/评价 S·A·B）；
    /// 阵亡 → 失败面板。按 R 重新挑战（重载由 LevelDirector 处理）。
    /// </summary>
    public class ResultScreen : MonoBehaviour
    {
        public static ResultScreen Instance { get; private set; }

        private LevelComplete? result;
        private bool showStats;
        private bool defeat;
        private int hitCount;

        private GUIStyle huge;
        private GUIStyle mid;
        private GUIStyle small;

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        private void OnEnable()
        {
            EventBus.Subscribe<LevelComplete>(OnLevelComplete);
            EventBus.Subscribe<PlayerDied>(OnPlayerDied);
            EventBus.Subscribe<PlayerDamaged>(OnPlayerDamaged);
            EventBus.Subscribe<ReplayFinished>(OnReplayFinished);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<LevelComplete>(OnLevelComplete);
            EventBus.Unsubscribe<PlayerDied>(OnPlayerDied);
            EventBus.Unsubscribe<PlayerDamaged>(OnPlayerDamaged);
            EventBus.Unsubscribe<ReplayFinished>(OnReplayFinished);
        }

        private void OnLevelComplete(LevelComplete evt) { result = evt; showStats = false; defeat = false; }
        private void OnPlayerDied(PlayerDied evt) { defeat = true; }
        private void OnPlayerDamaged(PlayerDamaged evt) { hitCount++; }
        private void OnReplayFinished(ReplayFinished evt) { ShowStatsPanel(); }

        /// <summary>回放结束：展示战绩（ReplayDirector 调用）。</summary>
        public void ShowStatsPanel() { showStats = true; }

        private void OnGUI()
        {
            if (huge == null)
            {
                huge = new GUIStyle(GUI.skin.label) { fontSize = 54, alignment = TextAnchor.MiddleCenter };
                mid = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter };
                small = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            }

            if (defeat)
            {
                GUI.color = new Color(1f, 0.25f, 0.3f);
                GUI.Label(CenterRect(0f, -0.08f, 600, 90), "阵 亡", huge);
                GUI.color = Color.white;
                GUI.Label(CenterRect(0f, 0.06f, 600, 40), "时间抹去了你 —— 按 R 重新挑战", mid);
                return;
            }

            if (!result.HasValue) return;

            if (!showStats)
            {
                // 回放播放中
                GUI.color = new Color(0.35f, 1f, 1f);
                GUI.Label(CenterRect(0f, -0.34f, 600, 70), "STAGE CLEAR", huge);
                GUI.color = Color.white;
                GUI.Label(CenterRect(0f, 0.30f, 600, 30), "— 战斗回放 · 按 R 跳过 —", small);
                return;
            }

            // 战绩结算
            LevelComplete r = result.Value;
            string rank = RankOf(r);
            GameplaySnapshotService.TryGet(out GameplaySnapshot snapshot);
            bool hasNext = snapshot.Valid && snapshot.HasNextLevel;

            GUI.color = new Color(0.35f, 1f, 1f);
            GUI.Label(CenterRect(0f, -0.28f, 600, 80), "STAGE CLEAR", huge);
            GUI.color = rank == "S" ? new Color(1f, 0.85f, 0.3f) : Color.white;
            GUI.Label(CenterRect(0f, -0.12f, 600, 70), $"评价  {rank}", huge);
            GUI.color = Color.white;
            GUI.Label(CenterRect(0f, 0.04f, 720, 30),
                $"真实用时 {r.RealTimeSeconds:0.0}s    游戏时间 {r.GameTimeSeconds:0.0}s    击杀 {r.Kills}", mid);
            GUI.Label(CenterRect(0f, 0.12f, 720, 30), $"受击 {hitCount} 次", small);
            GUI.color = new Color(1f, 1f, 1f, 0.7f);
            GUI.Label(CenterRect(0f, hasNext ? 0.20f : 0.26f, 720, 30),
                hasNext ? "R 重新挑战    N / 按钮 进入下一关" : "按 R 重新挑战", small);

            // M4：下一关按钮（还有后续关卡时显示；N 键由 LevelDirector 统一处理）
            if (hasNext)
            {
                GUI.color = new Color(0.35f, 1f, 1f);
                if (GUI.Button(CenterRect(0f, 0.34f, 320, 58), "下一关 ▶"))
                    EventBus.Publish(new NextLevelRequested());
                GUI.color = Color.white;
            }
        }

        private string RankOf(LevelComplete r)
        {
            if (r.RealTimeSeconds <= 40f && hitCount <= 2) return "S";
            if (r.RealTimeSeconds <= 75f && hitCount <= 6) return "A";
            return "B";
        }

        private static Rect CenterRect(float xAnchor, float yAnchor, float w, float h)
        {
            return new Rect(Screen.width * 0.5f + Screen.width * xAnchor - w * 0.5f,
                Screen.height * 0.5f + Screen.height * yAnchor - h * 0.5f, w, h);
        }
    }
}
