using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent · Simple 模式（2026-12-01）：勾选式行为，勾什么会什么。
    /// 状态机：巡逻 → 察觉（调查可疑点）→ 交战（接近 / 保持距离）→ 近战 / 射击。
    ///
    /// 分工约定：
    /// - 感知（Alert / LastKnownPosition / SeesPlayerNow）由 Senses 模块写入，本文件只消费，绝不回写 Alert；
    /// - 计时器 MeleeTimer / ShootTimer 归主文件统一倒计时，本文件只负责置位；
    /// - 近战前摇与调查停顿需要本文件私有的计时字段，一律放在这里，不给主文件加序列化字段；
    /// - 一切节奏走传入的 dt（WorldDelta），本文件不自己取 Time.deltaTime，时停中自然凝固。
    /// 死亡表现与自爆由其它模块负责，本文件不碰。
    /// </summary>
    public sealed partial class NpcAgent
    {
        // ---- 本文件私有运行时状态（不进 Inspector）----
        private bool simpleInitialized;
        private Vector3 patrolAnchor;        // 巡逻锚点：首次 Tick 时的位置
        private Vector3 patrolTarget;        // 当前巡逻目标点
        private float patrolRepathTimer;     // 巡逻点重选倒计时（超时也换点，防止卡死在挡墙后）
        private float playerSearchTimer;     // 玩家实体补找节流（生成晚于本敌人时）

        private AlertState lastAlert;        // Alert 边沿检测：换状态时清空本文件内的临时判断
        private bool investigateGivenUp;     // 调查超时后的本地「放弃」标记（Senses 仍报 Suspicious 时按巡逻走）
        private float investigateTimer;      // 前往可疑点的耗时
        private float observeTimer;          // 到达可疑点后的原地观察时长

        private bool meleeWinding;           // 近战前摇进行中
        private float meleeWindupTimer;      // 前摇剩余时间（游戏秒，本文件内部计时）

        // ---- 本文件内部阈值（主文件没有对应字段，故在此集中命名）----
        private const float ArriveEpsilon = 0.35f;      // 到达判定
        private const float ChestHeight = 0.9f;         // 玩家胸口高度（瞄准 / 视线校验）
        private const float MeleeCancelFactor = 1.4f;   // 前摇取消半径 = meleeRange × 该系数
        private const float ObserveDuration = 1.4f;     // 到达可疑点后原地观察时长
        private const float InvestigateTimeout = 6f;    // 追可疑点的最长耗时（走不到就回巡逻）
        private const float RepathFallback = 4f;        // 巡逻点自然重选间隔
        private const float ShootKeepAwayFactor = 0.55f;// 低于 shootRange × 该值就后撤，避免贴身推挤

        partial void TickSimple(float dt)
        {
            EnsureSimpleInit();

            // 前摇独占：起手后不再走状态机（目标脱离会自行取消）
            if (meleeWinding)
            {
                TickMeleeWindup(dt);
                return;
            }

            // Alert 边沿：Senses 是唯一写入方，本文件只在「变化时」重置本地判断
            if (Alert != lastAlert) OnAlertChanged(Alert);

            // 玩家可能晚于敌人生成（波次 / 演出绑定）：低频补找一次，不做每帧 Find
            if (Player == null)
            {
                playerSearchTimer -= dt;
                if (playerSearchTimer <= 0f)
                {
                    playerSearchTimer = 0.5f;
                    CachePlayer();
                }
            }

            switch (Alert)
            {
                case AlertState.Unaware:
                    DoPatrol(dt);
                    break;
                case AlertState.Suspicious:
                    if (investigateGivenUp) DoPatrol(dt);
                    else DoInvestigate(dt);
                    break;
                default:
                    DoCombat(dt);
                    break;
            }
        }

        private void EnsureSimpleInit()
        {
            if (simpleInitialized) return;
            simpleInitialized = true;
            patrolAnchor = transform.position;
            lastAlert = Alert;
            PickPatrolTarget();
        }

        private void OnAlertChanged(AlertState now)
        {
            lastAlert = now;
            investigateGivenUp = false;
            investigateTimer = 0f;
            observeTimer = 0f;

            if (now == AlertState.Unaware)
            {
                // 目标彻底丢失：未完成的挥砍作废，并从新的巡逻点重新起步
                meleeWinding = false;
                PickPatrolTarget();
            }
        }

        // ---------------- 巡逻 ----------------

        private void DoPatrol(float dt)
        {
            // 炮台型（doPatrol=false）：原地悬停，不移动也不累积巡逻计时
            if (!doPatrol) return;

            patrolRepathTimer -= dt;

            Vector3 to = patrolTarget - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist <= ArriveEpsilon || patrolRepathTimer <= 0f)
            {
                PickPatrolTarget();
                return;
            }

            Vector3 dir = to / dist;
            MoveTowards(dir, patrolSpeed, dt);
            FaceTowards(dir, dt); // 非前摇：朝移动方向
        }

        private void PickPatrolTarget()
        {
            Vector2 r = Random.insideUnitCircle * Mathf.Max(0.1f, patrolRadius);
            patrolTarget = patrolAnchor + new Vector3(r.x, 0f, r.y);
            patrolRepathTimer = RepathFallback;
        }

        // ---------------- 调查（Suspicious）----------------

        private void DoInvestigate(float dt)
        {
            Vector3 to = LastKnownPosition - transform.position;
            to.y = 0f;
            float dist = to.magnitude;

            if (dist > ArriveEpsilon)
            {
                investigateTimer += dt;
                if (investigateTimer > InvestigateTimeout)
                {
                    // 走不到（被墙隔开 / 目标点在远处）：本地放弃，先回巡逻；
                    // 不改 Alert——“降级”是 Senses 的职责，这里只是本模式的行为退让。
                    investigateGivenUp = true;
                    PickPatrolTarget();
                    return;
                }

                Vector3 dir = to / dist;
                MoveTowards(dir, patrolSpeed, dt); // 调查用巡逻速度，不冲刺
                FaceTowards(dir, dt);
                return;
            }

            // 到达可疑点：原地停顿观察，时限到了回巡逻
            observeTimer += dt;
            FaceTowards(to, dt); // 方向近似为零时 FaceTowards 会自行忽略
            if (observeTimer >= ObserveDuration)
            {
                investigateGivenUp = true;
                PickPatrolTarget();
            }
        }

        // ---------------- 交战（Alert）----------------

        private void DoCombat(float dt)
        {
            if (Player == null)
            {
                // 没有玩家实体可打（尚未生成 / 已销毁）：退化为巡逻
                DoPatrol(dt);
                return;
            }

            float dist = FlatDistance(transform.position, Player.position);

            // 放弃追击：超出 视野距离 × chaseGiveUpFactor
            if (dist > visionRange * chaseGiveUpFactor)
            {
                DoPatrol(dt); // Alert 是否降级由 Senses 决定，本文件不插手
                return;
            }

            Vector3 dirToPlayer = FlatDir(Player.position - transform.position, dist);

            bool inMelee = doMelee && dist <= meleeRange;
            bool inShoot = doShoot && dist <= shootRange;

            if (inMelee)
            {
                // 已在近战距离：不推进（避免把玩家顶着走），站着朝向前摇
                FaceTowards(dirToPlayer, dt);
                TryStartMelee(dist);
            }
            else if (inShoot)
            {
                // 射程内保持距离：太近先后撤，否则驻守开火
                if (doChase && dist < shootRange * ShootKeepAwayFactor)
                    MoveTowards(-dirToPlayer, chaseSpeed, dt);
                FaceTowards(dirToPlayer, dt);
                TickShoot(dt);
            }
            else
            {
                // 接近：看得见就冲玩家，看不见就去最后已知位置。
                // 只勾近战（doChase 未勾）也要贴到 meleeRange 内，所以近战同样视为「允许接近」。
                bool canApproach = doChase || doMelee;
                Vector3 goal = SeesPlayerNow ? Player.position : LastKnownPosition;
                Vector3 toGoal = goal - transform.position;
                toGoal.y = 0f;
                float goalLen = toGoal.magnitude;

                if (canApproach && goalLen > 0.0001f)
                {
                    Vector3 dir = toGoal / goalLen;
                    MoveTowards(dir, chaseSpeed, dt);
                    FaceTowards(dir, dt);
                }
                else
                {
                    FaceTowards(dirToPlayer, dt);
                }

                TickShoot(dt); // 射程外：内部距离判定直接返回
            }
        }

        // ---------------- 近战 ----------------

        private void TryStartMelee(float dist)
        {
            if (!doMelee) return;
            if (MeleeTimer > 0f) return;   // 冷却由主文件统一倒计时
            if (dist > meleeRange) return;
            if (PlayerHealth == null) return;

            meleeWinding = true;
            meleeWindupTimer = meleeWindup;
        }

        private void TickMeleeWindup(float dt)
        {
            meleeWindupTimer -= dt;

            if (Player == null)
            {
                meleeWinding = false;
                return;
            }

            Vector3 to = Player.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;

            // 前摇期间目标脱离：取消，不进冷却（可以立刻再起手）
            if (dist > meleeRange * MeleeCancelFactor)
            {
                meleeWinding = false;
                return;
            }

            FaceTowards(to, dt); // 起手追踪目标
            if (meleeWindupTimer > 0f) return;

            // 前摇结束：目标仍在范围内且视线通畅才结算伤害
            meleeWinding = false;
            Vector3 chest = Player.position + Vector3.up * ChestHeight;
            if (PlayerHealth != null && HasClearLine(chest))
                PlayerHealth.TakeDamage(meleeDamage, transform.position);
            MeleeTimer = meleeInterval;
        }

        // ---------------- 射击 ----------------

        private void TickShoot(float dt)
        {
            if (!doShoot || Player == null) return;
            if (ShootTimer > 0f) return;
            if (FlatDistance(transform.position, Player.position) > shootRange) return;

            Vector3 chest = Player.position + Vector3.up * ChestHeight;
            if (shootRequireLineOfSight && !HasClearLine(chest)) return;

            Vector3 aim = chest - transform.position;
            float aimLen = aim.magnitude;
            if (aimLen < 0.001f) return;
            Vector3 dir = aim / aimLen;

            // 水平朝向玩家（炮口跟着朝向走）
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude > 0.0001f) FaceTowards(flat, dt);

            // 出膛点：沿朝向推出到自体碰撞体之外（同 EnemyTurret 的做法），
            // 半径取「移动探测半径」与「碰撞体判定半径」的较大者，避免生成在自身体内。
            float muzzleOffset = Mathf.Max(bodyRadius, BodyRadius) + 0.5f;
            Vector3 muzzle = transform.position + dir * muzzleOffset;

            ShootTimer = shootInterval;
            EnemyBullet.Spawn(muzzle, dir, bulletSpeed, shootDamage, bulletLifetime);
            EventBus.Publish(new BulletFired(muzzle, dir));
        }

        // ---------------- 小工具 ----------------

        /// <summary>水平单位方向；长度过小时退回当前朝前，避免除零与无效旋转。</summary>
        private Vector3 FlatDir(Vector3 delta, float knownLength = -1f)
        {
            delta.y = 0f;
            float len = knownLength >= 0f ? knownLength : delta.magnitude;
            if (len < 0.0001f) return new Vector3(transform.forward.x, 0f, transform.forward.z);
            return delta / len;
        }
    }
}
