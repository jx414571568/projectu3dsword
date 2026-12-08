using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Skills.Modules
{
    /// <summary>
    /// 「破墙回响」模块（Replacer）：击破可破坏物的瞬间刀线不再穿透，
    /// 而是从破口表面镜面反弹——砍碎墙壁之类的东西也触发反弹。
    /// 未破时维持默认入射角规则。碎裂演出与破墙顿帧推迟到刀头到达。
    /// ⚠ Unity 要求 MonoBehaviour 类名=文件名（MonoScript 映射）：一个模块类一个文件。
    /// </summary>
    [CreateAssetMenu(fileName = "Mod_BounceOnBreak", menuName = "SWORD/斩切模块/击破可破坏物触发反弹", order = 22)]
    public sealed class BounceOnBreakModule : DestructibleHitModule
    {
        public override void Handle(SlashContext ctx, IDestructible target, RaycastHit hit)
        {
            Destructible ds = target as Destructible;
            bool broke = ds != null
                ? ds.ApplyHitDeferred(ctx.Damage, hit.point, ctx.CurrentDir)
                : target.ApplyHit(ctx.Damage, hit.point, ctx.CurrentDir);
            if (broke)
            {
                // 击破：反弹几何即刻；破墙顿帧+视觉碎裂推迟到刀头到达
                ctx.Breaks++;
                ctx.RequestBounce(hit.point, hit.normal);
                Vector3 pt = hit.point; Vector3 dir = ctx.CurrentDir;
                float stop = ctx.Loadout.Get(StatKey.HitStopOnBreak);
                ctx.DeferImpact?.Invoke(() =>
                {
                    if (ds != null) ds.VisualShatter(pt, dir, ctx.SlashId,
                        ctx.Loadout != null ? ctx.Loadout.TrailColor : default);
                    ctx.RequestHitStop(stop, HitStopPriority.Break);
                });
            }
            else
            {
                // 未破：维持默认保底（入射角规则：反弹/流斩/停止）
                BounceRule.ApplySurfaceRule(ctx, hit);
            }
        }
    }
}
