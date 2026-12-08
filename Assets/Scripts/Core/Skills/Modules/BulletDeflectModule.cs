using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Skills.Modules
{
    /// <summary>
    /// 「弹反」模块（Replacer）：刀线遇到能量弹不再斩碎它——
    /// 而是把子弹沿刀线方向弹回去，保持原生子弹效果（伤害/外观），归属玩家方：
    /// 弹反弹命中敌人造成原生伤害，对玩家穿透无害。
    /// 与「切碎发射自己的子弹」（DeflectToProjectile，Addon）二选一或组合，蓝图拖装即选。
    /// 弹反演出经 DeferImpact 推迟到刀头到达——特效与角色同步。
    /// </summary>
    [CreateAssetMenu(fileName = "Mod_BulletDeflect", menuName = "SWORD/斩切模块/弹反子弹（原生效果弹回）", order = 24)]
    public sealed class BulletDeflectModule : BulletHitModule
    {
        [Header("弹反参数")]
        [Tooltip("弹反后的飞行速度（0 = 沿用子弹原生速度）")]
        public float deflectSpeed = 0f;

        public override void Handle(SlashContext ctx, EnemyBullet bullet, RaycastHit hit)
        {
            // 立即禁用碰撞（刀线穿透需要；Deflect 时会恢复并重设归属）
            bullet.PrepareSlashDestroy();
            ctx.BulletsSlashed++;

            EnemyBullet b = bullet;
            Vector3 dir = ctx.CurrentDir;
            Component owner = ctx.Owner;
            float spd = deflectSpeed;

            // 刀头到达时弹回：原生子弹效果 + 玩家方归属
            ctx.DeferImpact?.Invoke(() => b.Deflect(dir, spd, owner));
        }
    }
}
