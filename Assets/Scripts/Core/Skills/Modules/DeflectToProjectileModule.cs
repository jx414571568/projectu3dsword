using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Skills.Modules
{
    /// <summary>
    /// 「偏转星弹」模块（Addon）：斩碎子弹的瞬间，弹体化为玩家投射物沿斩击方向飞出。
    /// 出膛经 DeferImpact 推迟到刀头到达——与斩碎演出同步。
    /// ⚠ Unity 要求 MonoBehaviour 类名=文件名（MonoScript 映射）：一个模块类一个文件。
    /// </summary>
    [CreateAssetMenu(fileName = "Mod_DeflectToProjectile", menuName = "SWORD/斩切模块/斩碎子弹化为投射物", order = 21)]
    public sealed class DeflectToProjectileModule : BulletHitModule
    {
        [Header("投射物参数")]
        [Tooltip("飞行速度（世界单位/秒，scaled）")]
        public float speed = 18f;
        [Tooltip("伤害")]
        public float damage = 1f;
        [Tooltip("存续时长（游戏时间秒）")]
        public float lifetime = 3f;

        public override void Handle(SlashContext ctx, EnemyBullet bullet, RaycastHit hit)
        {
            // 默认保底/替换器已处理穿透与反弹；投射物出膛推迟到刀头到达（与斩碎同步）
            Vector3 at = hit.point;
            Vector3 dir = ctx.CurrentDir;
            Color c = ctx.Loadout != null ? ctx.Loadout.TrailColor : Color.cyan;
            Component owner = ctx.Owner;
            float spd = speed, dmg = damage, life = lifetime;
            ctx.DeferImpact?.Invoke(() =>
                PlayerProjectile.Spawn(at, dir, spd, dmg, life, c, owner));
        }
    }
}
