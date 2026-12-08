using System;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>武器/饰品携带的一条模块绑定：把一个模块资产挂到某个槽位（Replacer 或 Addon）。</summary>
    [Serializable]
    public sealed class ModuleBinding
    {
        [Tooltip("挂载槽位（斩击生命周期钩子）")]
        public SlashHook hook = SlashHook.OnBulletHit;

        [Tooltip("Replacer=替换该槽位的默认保底行为；Addon=在保底行为之后追加")]
        public ModuleRole role = ModuleRole.Addon;

        [Tooltip("模块资产（类型须与槽位匹配，运行时自动过滤不匹配项）")]
        public SlashModule module;

        [Tooltip("稳定槽位 ID（如 bullet-hit）。非空时优先于 hook 枚举；旧资产留空即按 hook 枚举兼容")]
        public string hookId = "";

        /// <summary>槽位基类映射（用于类型过滤与编辑器校验）；唯一映射在 SlashHookRegistry.BaseTypeOf。</summary>
        public static System.Type SlotBaseType(SlashHook hook) => SlashHookRegistry.BaseTypeOf(hook);
    }
}
