using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 关卡目录（关卡推进顺序索引）：按列表顺序即通关推进顺序。
    /// 由编辑器生成器扫描 Assets/Data/Levels 下的 LevelConfig 自动填充；
    /// 各关场景的 LevelDirector 持有引用 → 结算「下一关」从这里取。
    /// </summary>
    [CreateAssetMenu(fileName = "LevelCatalog", menuName = "SWORD/关卡目录 LevelCatalog", order = 13)]
    public sealed class LevelCatalog : ScriptableObject
    {
        public List<LevelConfig> levels = new List<LevelConfig>();

        /// <summary>按 config 引用取推进序号；不在目录中返回 -1。</summary>
        public int IndexOf(LevelConfig config)
        {
            for (int i = 0; i < levels.Count; i++)
                if (levels[i] == config) return i;
            return -1;
        }

        /// <summary>取某关的下一关；已是最后一关（或不在目录）返回 null。</summary>
        public LevelConfig GetNext(LevelConfig config)
        {
            int idx = IndexOf(config);
            if (idx < 0 || idx + 1 >= levels.Count) return null;
            return levels[idx + 1];
        }
    }
}
