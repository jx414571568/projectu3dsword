using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 配装目录（运行时可选内容索引）：全部可选武器 + 全部可选饰品。
    /// 由编辑器生成器扫描 Assets/Data/Weapons、Assets/Data/Accessories 自动填充；
    /// 场景中的 LoadoutScreen 持有引用 → 开局配装界面从这里取选项。
    /// 关卡内掉落的饰品（未进目录）不受影响——目录只管"开局可选"。
    /// </summary>
    [CreateAssetMenu(fileName = "LoadoutCatalog", menuName = "SWORD/配装目录 LoadoutCatalog", order = 5)]
    public sealed class LoadoutCatalog : ScriptableObject
    {
        public List<WeaponConfig> weapons = new List<WeaponConfig>();
        public List<AccessoryConfig> accessories = new List<AccessoryConfig>();

        /// <summary>按资产名查找武器（持久化恢复用；找不到返回 null）。</summary>
        public WeaponConfig FindWeapon(string name)
        {
            for (int i = 0; i < weapons.Count; i++)
                if (weapons[i] != null && weapons[i].name == name) return weapons[i];
            return null;
        }

        /// <summary>按资产名查找饰品。</summary>
        public AccessoryConfig FindAccessory(string name)
        {
            for (int i = 0; i < accessories.Count; i++)
                if (accessories[i] != null && accessories[i].name == name) return accessories[i];
            return null;
        }
    }
}
