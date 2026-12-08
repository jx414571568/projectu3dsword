using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 项目层名唯一事实源（2026-12-02 阶段1）。
    /// 目的：层名字符串不再散落在各系统里；改名只改这里，缺失层在启动时明确报错，
    /// 而不是让 LayerMask.NameToLayer 静默返回 -1。
    /// 层名与 ProjectSettings/TagManager.asset 必须一致。
    /// </summary>
    public static class ProjectLayers
    {
        public const string Player = "Player";
        public const string Debris = "Debris";
        public const string Projectile = "Projectile";
        public const string PlayerProjectile = "PlayerProjectile";
        public const string ShootThrough = "ShootThrough";

        /// <summary>所有运行时依赖的层名；新增层记得加进来。</summary>
        public static readonly string[] Required =
        {
            Player, Debris, Projectile, PlayerProjectile, ShootThrough,
        };

        public static int Layer(string name) => LayerMask.NameToLayer(name);

        public static int PlayerLayer => Layer(Player);
        public static int DebrisLayer => Layer(Debris);
        public static int ProjectileLayer => Layer(Projectile);
        public static int PlayerProjectileLayer => Layer(PlayerProjectile);
        public static int ShootThroughLayer => Layer(ShootThrough);

        /// <summary>按层名拼 LayerMask；缺层（-1）会被跳过，具体缺失由启动校验报错。</summary>
        public static int MaskOf(params string[] names)
        {
            int mask = 0;
            for (int i = 0; i < names.Length; i++)
            {
                int layer = Layer(names[i]);
                if (layer >= 0) mask |= 1 << layer;
            }
            return mask;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Validate()
        {
            var missing = new List<string>();
            for (int i = 0; i < Required.Length; i++)
            {
                if (Layer(Required[i]) < 0) missing.Add(Required[i]);
            }
            if (missing.Count == 0) return;
            Debug.LogError("[SWORD] ProjectLayers 缺失层：" + string.Join(", ", missing)
                + "。请在 ProjectSettings/TagManager.asset 补齐；缺失层会导致碰撞/斩击/子弹穿射静默失效。");
        }
    }
}
