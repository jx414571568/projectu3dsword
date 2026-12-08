using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core.Combat
{
    /// <summary>可装到饰品/技能图 destructible Addon：击破后连锁粉碎附近障碍，后段刀头重新查询改变后的世界。</summary>
    [CreateAssetMenu(fileName = "Mod_ChainBreakWave", menuName = "SWORD/斩切模块/连锁破障波")]
    public sealed class ChainBreakWaveModule : DestructibleHitModule
    {
        [Min(0f)] public float radius = 3f;
        [Min(0f)] public float damageMultiplier = 1f;
        public override void Handle(SlashContext ctx, IDestructible target, RaycastHit hit)
        {
            if (!(target is Destructible broken) || !broken.IsDestroyed) return;
            var seen = new HashSet<Destructible>();
            foreach (Collider col in Physics.OverlapSphere(hit.point, radius, ctx.HitMask, QueryTriggerInteraction.Ignore))
            {
                Destructible next = col.GetComponentInParent<Destructible>();
                if (next == null || next == broken || next.IsDestroyed || !seen.Add(next)) continue;
                string key = "break-wave:" + next.GetInstanceID();
                ctx.TryChain(key, () =>
                {
                    if (next.ApplyHit(ctx.Damage * damageMultiplier, hit.point, ctx.CurrentDir)) ctx.Breaks++;
                }, key); // 同根链同一目标只执行一次，且计入共享预算
            }
            Physics.SyncTransforms();
        }
    }
}
