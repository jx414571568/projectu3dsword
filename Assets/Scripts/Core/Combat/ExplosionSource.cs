using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 爆炸结算器（2026-12-01）：球心 + 核心区 / 边缘区两段伤害 + 可选随机散射能量弹。
    /// 玩家技能、场景油桶、NpcAgent 死亡自爆共用这一份实现，保证分段规则只有一处定义。
    ///
    /// 用法（无需挂载任何组件，任意代码直接调静态方法）：
    ///     ExplosionSource.Detonate(transform.position, 2f, 4f, 300f, 100f, 5);
    ///     ExplosionSource.Detonate(ownerTransform, pos, 2f, 4f, 150f, 60f, 0); // 排除自己
    ///
    /// 时停语义：本方法是**一次性立即结算**（同步、无延迟、不读 WorldDelta）。
    /// 是否在时停中调用由调用方决定——时停里调用就等于在时停里炸开：碎块与散射弹走既有的
    /// scaled 物理，生成即悬浮，流速恢复瞬间齐飞，本类不需要任何特殊分支。
    ///
    /// 伤害对象：EnemyBase（含队友/连锁自爆）与 IDestructible（箱子等可破坏物）。
    /// 玩家侧规则未确定，这里**不伤害玩家**——命中玩家层级的碰撞体一律跳过。
    ///
    /// 连锁说明：爆炸打死另一个带自爆的 NpcAgent 时，对方会在自己的 VisualDie 里再炸一次，
    /// 天然形成连锁；本类不做深度限制（每个目标只会真正死一次，链式必然收敛）。
    /// </summary>
    public sealed class ExplosionSource : MonoBehaviour
    {
        /// <summary>散射弹的默认水平出膛距离（来源体积算不出来时使用）。</summary>
        private const float DefaultMuzzleAdvance = 0.9f;
        /// <summary>出膛点在自身体积外的余量：贴太近会被自身碰撞体挡住。</summary>
        private const float MuzzleClearance = 0.15f;
        /// <summary>
        /// 出膛点抬高（胸口高度）。地面放置在 y≈0 的敌人如果贴地发射，
        /// 子弹第一帧就与地板碰撞体相撞——EnemyBullet 撞非玩家碰撞体一律 Despawn，
        /// 整轮散射弹会"消失在脚下"。
        /// </summary>
        private const float MuzzleLift = 0.9f;

        /// <summary>
        /// 以 center 为球心结算一次爆炸（不排除任何来源）。
        /// 参数顺序即配置面板顺序：两个半径决定分区，两个伤害决定强度。
        /// </summary>
        /// <param name="center">球心（世界坐标）</param>
        /// <param name="coreRadius">核心区半径（水平距离 ≤ 该值 → coreDamage）</param>
        /// <param name="edgeRadius">边缘区半径（同时是 OverlapSphere 的查询半径）</param>
        /// <param name="coreDamage">核心区伤害</param>
        /// <param name="edgeDamage">边缘区伤害（散射弹也用这一档，见下方说明）</param>
        /// <param name="scatterBullets">随机散射能量弹数量，0 = 不发</param>
        /// <param name="bulletSpeed">散射弹速度</param>
        /// <param name="bulletLifetime">散射弹存续（游戏时间秒）</param>
        public static void Detonate(Vector3 center, float coreRadius, float edgeRadius,
            float coreDamage, float edgeDamage, int scatterBullets = 0,
            float bulletSpeed = 13f, float bulletLifetime = 7f)
        {
            DetonateCore(null, center, coreRadius, edgeRadius, coreDamage, edgeDamage,
                scatterBullets, bulletSpeed, bulletLifetime);
        }

        /// <summary>
        /// 同上，但排除 ignoreRoot 整个层级（含其子物体）。自杀式来源（NpcAgent 自爆）用它排除自己，
        /// 同时按该层级的碰撞体尺寸把散射弹出膛点推到体外。
        /// </summary>
        public static void Detonate(Transform ignoreRoot, Vector3 center, float coreRadius,
            float edgeRadius, float coreDamage, float edgeDamage, int scatterBullets = 0,
            float bulletSpeed = 13f, float bulletLifetime = 7f)
        {
            DetonateCore(ignoreRoot, center, coreRadius, edgeRadius, coreDamage, edgeDamage,
                scatterBullets, bulletSpeed, bulletLifetime);
        }

        private static void DetonateCore(Transform ignoreRoot, Vector3 center, float coreRadius,
            float edgeRadius, float coreDamage, float edgeDamage, int scatterBullets,
            float bulletSpeed, float bulletLifetime)
        {
            float coreR = Mathf.Max(0f, coreRadius);
            float edgeR = Mathf.Max(0f, edgeRadius);

            if (edgeR > 0f)
            {
                // m_AutoSyncTransforms = 0：刚移动/刚生成的目标，物理世界仍停在旧位置。
                // 自爆常常发生在"尸体刚被移到某处"的同一帧，不同步就会炸空气。
                Physics.SyncTransforms();

                // ~0 = 全层，Ignore = 不吃触发器（触发器碰撞体不代表实体本体）
                Collider[] hits = Physics.OverlapSphere(center, edgeR, ~0, QueryTriggerInteraction.Ignore);

                // 去重：一个敌人常挂多个碰撞体（本体 + 武器/头），必须按目标组件只结算一次
                HashSet<int> resolved = new HashSet<int>();

                foreach (Collider h in hits)
                {
                    if (h == null) continue;
                    Transform ht = h.transform;
                    if (ht == null) continue; // 同帧已被销毁的目标

                    // 跳过来源自身整个层级
                    if (ignoreRoot != null && (ht == ignoreRoot || ht.IsChildOf(ignoreRoot))) continue;

                    // 玩家侧规则未定：整条层级跳过，绝不误伤玩家
                    if (ht.GetComponentInParent<PlayerHealth>() != null) continue;

                    // —— 敌人（含队友）——
                    EnemyBase enemy = h.GetComponentInParent<EnemyBase>();
                    if (enemy != null)
                    {
                        if (!resolved.Add(enemy.GetInstanceID())) continue;
                        ApplySegmentDamage(center, coreR, coreDamage, edgeDamage, h,
                            enemy.transform.position, enemy);
                        continue;
                    }

                    // —— 其它可破坏物（箱子等）——
                    IDestructible dest = h.GetComponentInParent<IDestructible>();
                    Component destComponent = dest as Component;
                    if (destComponent == null) continue;
                    if (!resolved.Add(destComponent.GetInstanceID())) continue;
                    ApplySegmentDamage(center, coreR, coreDamage, edgeDamage, h,
                        destComponent.transform.position, dest);
                }
            }

            // ---- 随机散射能量弹（死亡自爆的"临死弹幕"）----
            // 伤害取 edgeDamage：核心区已经是最高伤害的瞬时爆发，散射弹是"逃出核心圈仍要被追打"
            // 的外围威胁，与边缘分段同档，避免同一次自爆对同一目标叠出两次核心级伤害。
            float bulletDamage = Mathf.Max(0f, edgeDamage);
            if (scatterBullets > 0 && bulletDamage > 0f)
            {
                float advance = ComputeMuzzleAdvance(ignoreRoot, center);
                Vector3 origin = center + Vector3.up * MuzzleLift; // 抬到胸口高度，别贴地

                for (int i = 0; i < scatterBullets; i++)
                {
                    // XZ 平面随机方向：insideUnitCircle 归一化；(0,0) 兜底为正前方
                    Vector2 r = Random.insideUnitCircle;
                    Vector3 dir = new Vector3(r.x, 0f, r.y);
                    if (dir.sqrMagnitude < 0.000001f) dir = Vector3.forward;
                    dir.Normalize();

                    // 枪口沿各自方向推出自身体积之外，避免生成在自身体内（出生即自撞消散）
                    Vector3 muzzle = origin + dir * advance;
                    EnemyBullet.Spawn(muzzle, dir, bulletSpeed, bulletDamage, bulletLifetime);
                }
            }
        }

        /// <summary>
        /// 计算散射弹出膛的水平偏移：取来源层级包围盒在水平面上离球心最远的距离 + 余量。
        /// 来源为空（玩家技能 / 油桶等）时退回默认值。
        /// </summary>
        private static float ComputeMuzzleAdvance(Transform sourceRoot, Vector3 center)
        {
            if (sourceRoot == null) return DefaultMuzzleAdvance;

            float need = 0f;
            Collider[] cols = sourceRoot.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null || !c.enabled) continue;
                Bounds b = c.bounds;
                float dx = Mathf.Abs(b.center.x - center.x) + b.extents.x;
                float dz = Mathf.Abs(b.center.z - center.z) + b.extents.z;
                need = Mathf.Max(need, Mathf.Sqrt(dx * dx + dz * dz));
            }

            return need > 0f ? Mathf.Max(DefaultMuzzleAdvance, need + MuzzleClearance)
                             : DefaultMuzzleAdvance;
        }

        /// <summary>
        /// 对单个目标结算一次分段伤害：按球心到目标的**水平距离**选核心/边缘档
        /// （水平距离忽略高度差，与敌人感知/近战的距离口径一致）。
        /// 超出核心但仍在查询半径内的一律 edgeDamage；查询半径外目标压根不会被枚举。
        /// </summary>
        private static void ApplySegmentDamage(Vector3 center, float coreRadius,
            float coreDamage, float edgeDamage, Collider hit, Vector3 targetPosition,
            IDestructible target)
        {
            float dx = targetPosition.x - center.x;
            float dz = targetPosition.z - center.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);

            float damage = dist <= coreRadius ? coreDamage : edgeDamage;
            if (damage <= 0f) return; // 该档配了 0 伤害：不结算（发一次无效调用没意义）

            // 命中点取碰撞体上离球心最近的点（球心在体内时即球心本身），切面方向由球心指向目标
            Vector3 point = hit.ClosestPoint(center);
            Vector3 dir = new Vector3(dx, 0f, dz);
            if (dir.sqrMagnitude < 0.000001f) dir = Vector3.forward; // 正上下方：给一个兜底切面
            dir.Normalize();

            // ApplyHit 对已死目标返回 false，本身就能防重复；上面的 HashSet 是显式去重
            target.ApplyHit(damage, point, dir);
        }
    }
}
