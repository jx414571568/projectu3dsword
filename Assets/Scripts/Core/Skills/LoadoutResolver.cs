using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 配装合并器：武器基础值 + 饰品（按装备顺序）statMods/modules + 技能图 → ResolvedLoadout。
    /// 纯 C# 合并算法，Core 运行时与编辑器配装预览共用同一份真值。
    /// 规则：
    /// - 数值：武器域键取 WeaponConfig.GetBaseStat；角色域键取 playerDefaults（PlayerController 序列化值）；
    ///   然后按饰品顺序逐条应用 StatModifier（Override/Add/Multiply），最后叠加 extraMods（蓄力中/受击临时效果）。
    /// - Action 键（SlashDamage/MinDistance/MaxDistance/ChargeFullTime/LayerCost）同键同改左右两个底子。
    /// - 模块：武器自带模块 + 饰品模块按顺序入链；类型与槽位不匹配的绑定被静默过滤（容错）。
    /// </summary>
    public static class LoadoutResolver
    {
        /// <summary>合并入口。weapon=null 时用代码默认武器兜底；extraMods=运行时临时修改（蓄力中/受击效果，最后叠加）。</summary>
        public static ResolvedLoadout Resolve(WeaponConfig weapon, IReadOnlyList<AccessoryConfig> accessories,
            IReadOnlyDictionary<StatKey, float> playerDefaults = null, IReadOnlyList<StatModifier> extraMods = null)
        {
            bool fallback = weapon == null;
            if (fallback) weapon = WeaponConfig.CreateRuntimeDefault();

            ResolvedLoadout loadout = new ResolvedLoadout
            {
                Weapon = weapon,
                IsFallback = fallback,
                Left = ResolveAction(weapon.leftAction, weapon.unitScale, accessories, extraMods),
                Right = ResolveAction(weapon.rightAction, weapon.unitScale, accessories, extraMods),
            };
            if (accessories != null)
                for (int i = 0; i < accessories.Count; i++)
                    if (accessories[i] != null) loadout.Accessories.Add(accessories[i]);

            // ---- 武器/角色域数值 ----
            foreach (StatKey key in System.Enum.GetValues(typeof(StatKey)))
            {
                float baseValue = weapon.GetBaseStat(key);
                if (float.IsNaN(baseValue))
                    baseValue = playerDefaults != null && playerDefaults.TryGetValue(key, out float pd)
                        ? pd : 0f;

                for (int i = 0; i < loadout.Accessories.Count; i++)
                {
                    AccessoryConfig acc = loadout.Accessories[i];
                    if (acc.statMods == null) continue;
                    for (int m = 0; m < acc.statMods.Count; m++)
                        if (acc.statMods[m] != null && acc.statMods[m].key == key)
                            baseValue = acc.statMods[m].Apply(baseValue);
                }
                loadout.SetStat(key, baseValue);
            }

            // ---- 模块链 ----
            AppendBindings(loadout, weapon.modules);
            for (int i = 0; i < loadout.Accessories.Count; i++)
                if (loadout.Accessories[i] != null)
                    AppendBindings(loadout, loadout.Accessories[i].modules);

            return loadout;
        }

        /// <summary>
        /// 单个键底子：基础值 + 同键饰品/临时修改（左右同键同改，保持饰品语义直观）。
        /// public 供技能图编译器使用（图 Action 节点 → ResolvedAction，数值合并走同一份真值）。
        /// </summary>
        public static ResolvedAction ResolveAction(SlashActionConfig action, float unitScale,
            IReadOnlyList<AccessoryConfig> accessories, IReadOnlyList<StatModifier> extraMods = null)
        {
            ResolvedAction r = new ResolvedAction
            {
                Type = action.actionType,
                Damage = action.damage,
                MinDistance = action.minDistance,
                MaxDistance = action.maxDistance,
                ChargeFullTime = action.chargeFullTime,
                ChargeCurve = action.chargeCurve,
                LayerCost = action.layerCost,
                UnitScale = unitScale,
            };
            ApplyModsToAction(r, accessories, extraMods);
            return r;
        }

        /// <summary>对已构建的 ResolvedAction 应用饰品/临时数值修改。</summary>
        public static void ApplyModsToAction(ResolvedAction r,
            IReadOnlyList<AccessoryConfig> accessories, IReadOnlyList<StatModifier> extraMods)
        {
            if (accessories != null)
                for (int i = 0; i < accessories.Count; i++)
                    ApplyStatModsToAction(r, accessories[i]?.statMods);
            ApplyStatModsToAction(r, extraMods);
        }

        private static void ApplyStatModsToAction(ResolvedAction r, IEnumerable<StatModifier> mods)
        {
            if (mods == null) return;
            foreach (StatModifier mod in mods)
            {
                if (mod == null) continue;
                if (mod.key == StatKey.SlashDamage) r.Damage = mod.Apply(r.Damage);
                else if (mod.key == StatKey.MinDistance) r.MinDistance = mod.Apply(r.MinDistance);
                else if (mod.key == StatKey.MaxDistance) r.MaxDistance = mod.Apply(r.MaxDistance);
                else if (mod.key == StatKey.ChargeFullTime) r.ChargeFullTime = mod.Apply(r.ChargeFullTime);
            }
        }

        private static void AppendBindings(ResolvedLoadout loadout, List<ModuleBinding> bindings)
        {
            if (bindings == null) return;
            for (int i = 0; i < bindings.Count; i++)
            {
                ModuleBinding b = bindings[i];
                if (b == null || b.module == null) continue;

                // 槽位真值：hookId 稳定 ID 优先，旧资产（hookId 为空）回落到 hook 枚举。
                SlashHook hook = SlashHookRegistry.ResolveHook(b);

                // 槽位类型过滤交给注册表（模块类型必须可赋值给该槽位抽象基类）。
                if (!SlashHookRegistry.BaseTypeOf(hook).IsInstanceOfType(b.module)) continue;

                switch (hook)
                {
                    case SlashHook.OnBulletHit: Append(loadout.BulletHit, b); break;
                    case SlashHook.OnEnemyHit: Append(loadout.EnemyHit, b); break;
                    case SlashHook.OnDestructibleHit: Append(loadout.DestructibleHit, b); break;
                    case SlashHook.OnSolidHit: Append(loadout.SolidHit, b); break;
                    case SlashHook.OnSlashEnd: Append(loadout.SlashEnd, b); break;
                }
            }
        }

        private static void Append<T>(ModuleChain<T> chain, ModuleBinding b) where T : SlashModule
        {
            if (!(b.module is T typed)) return; // 槽位类型不匹配：静默过滤（容错，编辑器预览会红字提示）
            if (b.role == ModuleRole.Replacer) chain.Replacers.Add(typed);
            else chain.Addons.Add(typed);
        }
    }
}
