using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>单键底子（左/右）解析结果：武器基础值 + 饰品修改后的最终数值。</summary>
    public sealed class ResolvedAction
    {
        public SlashActionType Type;
        public float Damage;
        public float MinDistance;      // 设计单位
        public float MaxDistance;      // 设计单位
        public float ChargeFullTime;   // 真实秒
        public AnimationCurve ChargeCurve;
        public int LayerCost;
        public float UnitScale;        // 设计单位→世界单位

        public bool IsUsable => Type != SlashActionType.None;

        /// <summary>蓄力进度(0~1)→世界单位距离。</summary>
        public float EvaluateDistance(float progress)
        {
            float t = Mathf.Clamp01(progress);
            float curveFactor = ChargeCurve != null && ChargeCurve.length > 0 ? ChargeCurve.Evaluate(t) : t;
            return Mathf.Lerp(MinDistance, MaxDistance, curveFactor) * UnitScale;
        }
    }

    /// <summary>一个槽位的模块链：Replacers 非空时替换默认保底；Addons 永远追加执行。</summary>
    public sealed class ModuleChain<T> where T : SlashModule
    {
        public readonly List<T> Replacers = new List<T>(2);
        public readonly List<T> Addons = new List<T>(2);
        public bool HasReplacer => Replacers.Count > 0;
        public int Count => Replacers.Count + Addons.Count;
    }

    /// <summary>
    /// 最终配装（武器 + 饰品列表 → 合并结果）：运行时战斗各系统只读它。
    /// 由 LoadoutResolver.Resolve 生成；PlayerLoadout 缓存并对外提供。
    /// </summary>
    public sealed class ResolvedLoadout
    {
        public WeaponConfig Weapon;                       // 永不为 null（缺省=代码默认武器）
        public readonly List<AccessoryConfig> Accessories = new List<AccessoryConfig>();
        public bool IsFallback;                           // true=无资产配置的纯代码兜底

        public ResolvedAction Left;
        public ResolvedAction Right;

        // 武器/角色域数值（键→最终值）
        private readonly Dictionary<StatKey, float> stats = new Dictionary<StatKey, float>();

        // 五个斩切槽位链
        public readonly ModuleChain<BulletHitModule> BulletHit = new ModuleChain<BulletHitModule>();
        public readonly ModuleChain<EnemyHitModule> EnemyHit = new ModuleChain<EnemyHitModule>();
        public readonly ModuleChain<DestructibleHitModule> DestructibleHit = new ModuleChain<DestructibleHitModule>();
        public readonly ModuleChain<SolidHitModule> SolidHit = new ModuleChain<SolidHitModule>();
        public readonly ModuleChain<SlashEndModule> SlashEnd = new ModuleChain<SlashEndModule>();

        public string WeaponName => Weapon != null ? Weapon.displayName : "?";
        public Color TrailColor => Weapon != null ? Weapon.trailColor : Color.cyan;

        internal void SetStat(StatKey key, float value) => stats[key] = value;

        public float Get(StatKey key) => stats.TryGetValue(key, out float v) ? v : 0f;
        public int GetInt(StatKey key) => Mathf.RoundToInt(Get(key));

        /// <summary>
        /// 克隆并替换五槽模块链（技能图 per-action 效果链：同一武器的不同触发可挂不同效果）。
        /// 数值与左右底子共享引用（同武器合并结果），链 = 基础链(武器/饰品全局) + 传入的图效果链。
        /// </summary>
        public ResolvedLoadout CloneWithChains(
            ModuleChain<BulletHitModule> bullet,
            ModuleChain<EnemyHitModule> enemy,
            ModuleChain<DestructibleHitModule> destructible,
            ModuleChain<SolidHitModule> solid,
            ModuleChain<SlashEndModule> end)
        {
            var clone = new ResolvedLoadout
            {
                Weapon = Weapon,
                IsFallback = IsFallback,
                Left = Left,
                Right = Right,
            };
            clone.Accessories.AddRange(Accessories);
            foreach (var kv in stats) clone.SetStat(kv.Key, kv.Value);
            // 方向：传入链(基础+图效果) → 克隆体的链（⚠ 旧写法 CopyChain(BulletHit, bullet) 方向反了，克隆链全空）
            if (bullet != null) CopyChain(bullet, clone.BulletHit);
            if (enemy != null) CopyChain(enemy, clone.EnemyHit);
            if (destructible != null) CopyChain(destructible, clone.DestructibleHit);
            if (solid != null) CopyChain(solid, clone.SolidHit);
            if (end != null) CopyChain(end, clone.SlashEnd);
            return clone;
        }

        private static void CopyChain<T>(ModuleChain<T> from, ModuleChain<T> to) where T : SlashModule
        {
            to.Replacers.AddRange(from.Replacers);
            to.Addons.AddRange(from.Addons);
        }
    }
}
