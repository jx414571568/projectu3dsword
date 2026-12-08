using System.Linq;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core
{
    /// <summary>
    /// 玩家生命：两种规则（2026-11-22 战役「敌我都脆」落地）——
    /// - LegacyHp（Demo 旧规则）：连续 HP + 受击无敌帧（真实时间，时停中受击反馈依然即时）。
    /// - CampaignPips（战役规则，Three-Level-Requirements 硬规则 2）：生命 = 1~3 格；
    ///   有效命中一律扣一格，不播挨打硬直、不赠无敌；尚有余命被命中 → 濒死青色爆发
    ///   清除范围内敌弹与敌人；最后一格致死且不爆发。
    ///   箱庭内不回血；下一箱庭/重试/读档满血由 LevelDirector 入口存档语义负责。
    /// 死亡发布 PlayerDied（关卡失败 → 结算）。
    /// </summary>
    public class PlayerHealth : MonoBehaviour
    {
        public enum HealthRule { LegacyHp = 0, CampaignPips = 1 }

        [Header("规则：Demo=LegacyHp；战役场景=CampaignPips")]
        [SerializeField] private HealthRule rule = HealthRule.LegacyHp;
        [SerializeField] private float maxHp = 100f;
        [Tooltip("受击后的无敌时间（真实秒；仅 LegacyHp 规则生效）")]
        [SerializeField] private float invulnSeconds = 0.5f;

        [Header("战役格（仅 CampaignPips）")]
        [Tooltip("生命格数（设计默认 2；1~3）")]
        [SerializeField, Range(1, 3)] private int campaignPips = 2;
        [Tooltip("濒死青色爆发的清除半径")]
        [SerializeField, Min(0.5f)] private float burstRadius = 5f;

        public float Current { get; private set; }
        public float Max => rule == HealthRule.CampaignPips ? campaignPips : maxHp;
        public bool IsDead => Current <= 0f;
        public HealthRule Rule => rule;

        private float invulnTimer;

        private void Awake()
        {
            Current = Max;
        }

        /// <summary>Entry checkpoint/restoration; no damage event or on-hit skill side effects.</summary>
        public void RestoreSnapshot(float hp)
        {
            if (float.IsNaN(hp) || float.IsInfinity(hp)) hp = Max;
            Current = Mathf.Clamp(hp, 0f, Max);
            invulnTimer = 0f;
            enabled = Current > 0f;
        }

        public void RestoreFull() => RestoreSnapshot(Max);

        private void Update()
        {
            if (invulnTimer > 0f) invulnTimer -= Time.unscaledDeltaTime;
        }

        /// <summary>
        /// 受击入口（敌人攻击/能量弹调用）。返回是否实际造成伤害。
        /// CampaignPips：无无敌概念，命中必扣格；LegacyHp：无敌帧内返回 false。
        /// </summary>
        public bool TakeDamage(float amount, Vector3 from)
        {
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount) || IsDead) return false;
            var director = LevelDirector.Instance;
            if (director != null && (director.State != LevelDirector.LevelState.Playing || director.IsTransitioning)) return false;

            if (rule == HealthRule.CampaignPips)
            {
                if (Current <= 1f) // 最后一格：致死且不爆发（硬规则 2）
                {
                    Current = 0f;
                    EventBus.Publish(new PlayerDamaged(0f, Max, from));
                    EventBus.Publish(new PlayerDied());
                    enabled = false;
                    return true;
                }
                Current -= 1f;
                EventBus.Publish(new PlayerDamaged(Current, Max, from));
                NearHitBurstClear();
                return true;
            }

            if (invulnTimer > 0f) return false;
            Current = Mathf.Max(0f, Current - amount);
            invulnTimer = invulnSeconds;
            EventBus.Publish(new PlayerDamaged(Current, maxHp, from));
            if (Current <= 0f)
            {
                EventBus.Publish(new PlayerDied());
                enabled = false;
            }
            return true;
        }

        /// <summary>
        /// 濒死青色爆发：清除半径内敌弹（碰撞体即刻失效——清掉的同刻弹不再命中）与
        /// 敌人（走 ApplyHit 致死路径——EnemyDied/Shattered 事件链、回放、碎裂表现免费继承）。
        /// 判定与发布同刻完成；「清掉的同刻弹不再命中，未清掉的可继续结算」。
        /// </summary>
        private void NearHitBurstClear()
        {
            Vector3 center = transform.position;
            float sqr = burstRadius * burstRadius;
            int bullets = 0, enemies = 0;

            // 先快照：BurstClear 会使弹体 OnDisable 并从注册表移除，直接遍历会改集合
            foreach (var bullet in EnemyBullet.Live.ToArray())
            {
                if (bullet == null || !bullet.isActiveAndEnabled) continue;
                if ((bullet.transform.position - center).sqrMagnitude > sqr) continue;
                bullet.BurstClear();
                bullets++;
            }
            foreach (var enemy in EnemyBase.All)
            {
                if (enemy == null || !enemy.isActiveAndEnabled || !enemy.IsAlive) continue;
                Vector3 to = enemy.transform.position - center;
                if (to.sqrMagnitude > sqr) continue;
                Vector3 dir = to.sqrMagnitude > 0.0001f ? to.normalized : Vector3.up;
                if (enemy.ApplyHit(float.MaxValue, center, dir)) enemies++;
            }

            EventBus.Publish(new NearHitBurst(center, burstRadius, bullets, enemies));
        }
    }
}
