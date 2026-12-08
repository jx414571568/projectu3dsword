using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 角色目录（开局可选角色索引）：由编辑器生成器扫描 Assets/Data/Characters 自动填充；
    /// 场景中的 LoadoutScreen 持有引用 → 开局配装界面的角色栏从这里取选项。
    /// </summary>
    [CreateAssetMenu(fileName = "CharacterCatalog", menuName = "SWORD/角色目录 CharacterCatalog", order = 21)]
    public sealed class CharacterCatalog : ScriptableObject
    {
        public List<CharacterConfig> characters = new List<CharacterConfig>();

        /// <summary>按资产名查找角色（持久化恢复用；找不到返回 null）。</summary>
        public CharacterConfig Find(string name)
        {
            for (int i = 0; i < characters.Count; i++)
                if (characters[i] != null && characters[i].name == name) return characters[i];
            return null;
        }
    }
}
