using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 饰品数据资产：追加效果 / 改变数值 / 改变武器使用方式。
    /// - statMods：数值修改器列表（按装备顺序叠加结算）
    /// - modules：斩切模块绑定（可替换武器默认保底行为，或在其后追加）
    /// 闯关拾取的饰品通过 PlayerLoadout.Equip 装备，装备即生效（LoadoutChanged 事件）。
    /// </summary>
    [CreateAssetMenu(fileName = "Accessory_New", menuName = "SWORD/饰品 AccessoryConfig", order = 1)]
    public sealed class AccessoryConfig : ScriptableObject
    {
        [Header("基础")]
        public string displayName = "新饰品";
        [TextArea(2, 4)] public string description = "";
        [Tooltip("图标（HUD/拾取 UI 展示用，可空）")]
        public Sprite icon;

        [Header("数值修改")]
        [Tooltip("修改武器/玩家数值；按饰品装备顺序结算")]
        public List<StatModifier> statMods = new List<StatModifier>();

        [Header("斩切模块（改变武器的使用方式）")]
        [Tooltip("绑定到斩击槽位：Replacer=替换默认保底；Addon=在保底后追加")]
        public List<ModuleBinding> modules = new List<ModuleBinding>();
    }
}
