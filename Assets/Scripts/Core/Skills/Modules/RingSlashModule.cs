using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core.Skills.Modules
{
    /// <summary>
    /// 「终焉环刃」模块（Addon）：斩击终点以水平圆环展开一次环形斩切——
    /// 圆环范围内的敌人/可破坏物/能量弹全部被斩中。
    /// 走完整伤害管线（击杀→击杀顿帧、破墙→破墙顿帧、子弹→斩碎火花），
    /// 并发布环形刀光轨迹（表现层 SlashTraced 自动渲染成环）。
    /// 饰品示例：RingSlashRelic（斩击终点额外附赠环形斩切，樱花刀配套）。
    /// </summary>
    [CreateAssetMenu(fileName = "Mod_RingSlash", menuName = "SWORD/斩切模块/终点环形斩切", order = 23)]
    public sealed class RingSlashModule : SlashEndModule
    {
        [Header("环形斩参数")]
        [Tooltip("环半径（世界单位）")]
        public float radius = 2.2f;

        [Tooltip("环斩伤害 = 斩击伤害 × 此倍率")]
        public float damageMultiplier = 0.5f;

        [Header("刀光（视觉）")]
        [Tooltip("环形刀光的折线段数")]
        public int visualSegments = 28;

        public override void Handle(SlashContext ctx, Vector3 endPoint)
        {
            // ---- 判定：终点为圆心的水平圆环 ----
            Collider[] hits = Physics.OverlapSphere(endPoint, radius, ctx.HitMask, QueryTriggerInteraction.Ignore);
            HashSet<Component> processed = new HashSet<Component>();
            float damage = ctx.Damage * damageMultiplier;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i];

                // 能量弹：斩碎
                EnemyBullet bullet = col.GetComponentInParent<EnemyBullet>();
                if (bullet != null)
                {
                    if (processed.Add(bullet))
                    {
                        bullet.SlashDestroy();
                        ctx.BulletsSlashed++;
                    }
                    continue;
                }

                // 敌人 / 可破坏物：走伤害管线 + 顿帧
                IDestructible target = col.GetComponentInParent<IDestructible>();
                if (target != null)
                {
                    Component comp = target as Component;
                    if (comp == null || !processed.Add(comp)) continue;
                    if (target.ApplyHit(damage, endPoint, Vector3.zero))
                    {
                        if (target is EnemyBase)
                        {
                            ctx.Kills++;
                            ctx.RequestHitStop(ctx.Loadout.Get(StatKey.HitStopOnKill), HitStopPriority.Kill);
                        }
                        else
                        {
                            ctx.Breaks++;
                            ctx.RequestHitStop(ctx.Loadout.Get(StatKey.HitStopOnBreak), HitStopPriority.Break);
                        }
                    }
                }
            }

            // ---- 表现：环形刀光（闭合折线近似圆） ----
            if (visualSegments >= 3)
            {
                List<Vector3> ring = new List<Vector3>(visualSegments + 1);
                for (int s = 0; s <= visualSegments; s++)
                {
                    float a = s / (float)visualSegments * Mathf.PI * 2f;
                    ring.Add(endPoint + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
                }
                EventBus.Publish(new SlashTraced(ring,
                    ctx.Loadout != null ? ctx.Loadout.TrailColor : default));
            }
        }
    }
}
