using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent 死亡结算（2026-12-01）：死亡自爆。
    /// 行为逻辑拆分在 partial 文件：NpcAgent.Simple.cs / NpcAgent.Graph.cs / NpcAgent.Senses.cs / 本文件。
    ///
    /// 顺序契约（重要）：**先结算自爆，再调 base.VisualDie**。
    /// base.VisualDie 会生成碎块、禁用碰撞体并 SetActive(false)；一旦失活，
    /// 取 transform.position、Physics.OverlapSphere 找目标、EnemyBullet.Spawn 出生枪口全部失效。
    ///
    /// 结算本体一律走 ExplosionSource.Detonate（与玩家技能 / 场景油桶共用同一套分段规则，
    /// 本文件不复制第二份伤害代码）。
    /// 时停语义：VisualDie 由 ApplyHit 立即调用，本文件不做任何延迟——时停中被打死即在时停中炸开，
    /// 碎块与散射弹按既有 scaled 物理凝固，流速恢复瞬间齐飞。
    /// </summary>
    public sealed partial class NpcAgent
    {
        /// <summary>运行时一次性标记（非序列化）：自爆只结算一次，防止重复 VisualDie 炸两次。</summary>
        private bool deathExplosionDone;

        /// <summary>
        /// 视觉死亡覆写：自爆在此刻先结算，然后交回基类做碎裂 / 事件 / 回放轨道收尾。
        /// 参数原样透传（slashId / slashColor 用于两半碎块的"同一刀不再切自己"免疫）。
        /// </summary>
        public override void VisualDie(Vector3 impactPoint, Vector3 impactDir,
            int slashId = 0, Color slashColor = default)
        {
            // 1) 先自爆：此刻本物体仍激活、碰撞体仍有效，位置与生成子弹都还能用
            if (doExplode && !deathExplosionDone)
            {
                deathExplosionDone = true;
                // ignoreRoot = 自己：OverlapSphere 会命中自身碰撞体，必须整条层级排除（含子碰撞体）。
                // 弹速/存续沿用本组件的射击弹参数（bulletSpeed / bulletLifetime，默认 13 / 7）。
                ExplosionSource.Detonate(transform, transform.position,
                    coreRadius, edgeRadius, coreDamage, edgeDamage,
                    scatterBullets, bulletSpeed, bulletLifetime);
            }

            // 2) 再做基类视觉死亡（事件 / 一分为二 / 结束回放轨道 / SetActive(false)）
            base.VisualDie(impactPoint, impactDir, slashId, slashColor);
        }
    }
}
