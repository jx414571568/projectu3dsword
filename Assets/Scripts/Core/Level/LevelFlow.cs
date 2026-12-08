using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 关卡推进进度（静态，跨场景持久化）：已解锁到的最高关卡序号。
    /// 持久化键 SWORD.Level.Progress（PlayerPrefs）。
    /// 进度语义：Progress = N 表示 0..N-1 关已通关解锁，第 N 关可进入。
    /// 解锁只由通关推进（NotifyLevelCompleted）；2026-11-22 删除「进入即解锁」的
    /// NotifyLevelEntered——直接加载后关不再抬高解锁进度（污染验证数据的根源）。
    /// 单一目录（LevelCatalog）驱动的线性推进；分支/选关后期再扩展。
    /// </summary>
    public static class LevelFlow
    {
        private const string PrefProgress = "SWORD.Level.Progress";

        /// <summary>当前已解锁进度（可进入的最高关卡序号）。</summary>
        public static int Progress
        {
            get => PlayerPrefs.GetInt(PrefProgress, 0);
            private set => PlayerPrefs.SetInt(PrefProgress, value);
        }

        /// <summary>通关某关：解锁下一关（序号 index+1）。</summary>
        public static void NotifyLevelCompleted(int index)
        {
            int unlock = index + 1;
            if (unlock > Progress) { Progress = unlock; PlayerPrefs.Save(); }
        }

        /// <summary>是否已解锁某关（序号 ≤ 进度即已解锁）。</summary>
        public static bool IsUnlocked(int index) => index <= Progress;
    }
}
