using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Skills.Modules
{
    /// <summary>
    /// 「碎裂回响」核心模块（Replacer）：斩碎子弹后刀线不再穿透，而是从命中点镜面反弹。
    /// 饰品示例：ShatterRebound（砍碎了也触发反弹）。
    /// 斩碎演出经 DeferImpact 推迟到刀头到达——特效与角色同步。
    /// ⚠ Unity 要求 MonoBehaviour 类名=文件名（MonoScript 映射）：一个模块类一个文件。
    /// </summary>
    [CreateAssetMenu(fileName = "Mod_BounceOnBulletShatter", menuName = "SWORD/斩切模块/斩碎子弹触发反弹", order = 20)]
    public sealed class BounceOnBulletShatterModule : BulletHitModule
    {
        public override void Handle(SlashContext ctx, EnemyBullet bullet, RaycastHit hit)
        {
            bullet.PrepareSlashDestroy();                  // 游戏死亡即刻（穿透+反弹几何需要）
            ctx.BulletsSlashed++;
            ctx.RequestBounce(hit.point, hit.normal);      // 反弹几何即刻（路径计算）
            EnemyBullet b = bullet;
            ctx.DeferImpact?.Invoke(() => b.SlashDestroy()); // 斩碎演出推迟到刀头到达
        }
    }
}
