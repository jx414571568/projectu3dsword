using UnityEngine;
using UnityEngine.AI;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent · NavMesh 移动后端（2026-12-01）。
    /// 设计：行为模块继续按「方向 + 速度」表达移动意图（MoveTowards），
    /// 这里负责把它翻译成 NavMeshAgent 的寻路请求——行为逻辑与移动实现解耦，
    /// 关掉 useNavMesh 就退回直移 + 分轴绕障（无 NavMesh 的场景/测试环境仍能跑）。
    ///
    /// 关键约束：
    /// - 移动只由 NavMeshAgent 单方面驱动，绝不与 transform 直写混用（否则互相覆盖抖动）；
    /// - NavMeshAgent 的位移按 Time.timeScale 积分，而视觉减速斜坡期间 timeScale 高于 FlowRate，
    ///   所以速度必须按 flow/timeScale 补偿，并在无移动意图时主动 HaltNav（见下）；
    /// - 旋转由本组件的 FaceTowards 控制，故关掉 agent 的 updateRotation；
    /// - 每帧最多一次 SetDestination，且位移超过 navRepathDistance 才重设。
    /// </summary>
    public sealed partial class NpcAgent
    {
        [Header("寻路")]
        [Tooltip("勾上走 NavMesh；场景里没有 NavMesh / 不在网格上时自动退回直移")]
        [SerializeField] private bool useNavMesh = true;
        [Tooltip("重设目标点所需的最小位移（米），避免每帧 SetDestination")]
        [SerializeField] private float navRepathDistance = 0.6f;
        [Tooltip("方向前瞻距离（米）：以「当前位置 + 方向×该值」作为寻路目标")]
        [SerializeField] private float navLookahead = 2f;

        private NavMeshAgent nav;
        private bool navCached;
        private bool navMoveRequested;

        private void CacheNav()
        {
            if (navCached) return;
            navCached = true;
            nav = GetComponent<NavMeshAgent>();
            if (nav == null) return;
            nav.updateRotation = false; // 朝向由 FaceTowards 管，避免两边抢
            nav.autoBraking = false;    // 由行为层决定停；自动刹车会让贴近判定抖动
            nav.stoppingDistance = 0f;
            // 默认加速度只有 8：速度补偿后目标速度每帧都可能变（flow 跟随玩家输入），
            // 加速度太小会让提速/收速本身耗时 0.8s 以上，又变成「先滑一段」——
            // 这里抬高到接近瞬时，让 speed 赋值当帧就生效。
            nav.acceleration = 1000f;
        }

        /// <summary>
        /// 尝试用 NavMesh 执行一次移动意图。返回 true 表示已接管（调用方不再直写 transform）。
        /// </summary>
        private bool TryNavMove(Vector3 direction, float speed)
        {
            CacheNav();
            if (!useNavMesh || nav == null) return false;
            if (!nav.enabled || !nav.isOnNavMesh) return false;

            Vector3 flat = new Vector3(direction.x, 0f, direction.z);
            if (flat.sqrMagnitude < 0.0001f) return false;
            flat.Normalize();

            // HaltNav 会把 agent 置为 isStopped（时停/死亡时刹车），恢复移动前必须解除
            nav.isStopped = false;

            // 流速补偿：NavMeshAgent 的位移 = speed × timeScale × unscaledDelta，
            // 乘上 flow/timeScale 之后实际位移 = speed × WorldDelta，与玩法时钟严格一致
            // （与 GameplayBody 对子弹的补偿同一套思路）。视觉斜坡期间 flow=0 时
            // speed 落到下限 0.01，位移≈0；蓄力 0.10x 时敌人只按游戏时间挪动。
            float scale = Time.timeScale;
            TimeSystem clock = TimeSystem.Require;
            float flow = clock.FlowRate;
            float compensation = scale > 0.0001f ? Mathf.Clamp01(flow / scale) : 0f;
            nav.speed = Mathf.Max(0.01f, speed * compensation);
            Vector3 target = transform.position + flat * Mathf.Max(1f, navLookahead);

            // 目标点变化足够大才重设，避免每帧一次寻路
            if (!nav.hasPath || (nav.destination - target).sqrMagnitude > navRepathDistance * navRepathDistance)
                nav.SetDestination(target);

            navMoveRequested = true;
            return true;
        }

        /// <summary>
        /// 立即刹车（时停 / 死亡时由主 Update 调用）。
        /// 为什么不能只依赖 LateNavUpdate：时停当帧主 Update 提前 return，LateNavUpdate 根本不会执行，
        /// 而 agent 的 destination 仍留在网格上，视觉减速斜坡（timeScale 尚未归零）会把它继续推行一段。
        /// 这里同时清路径 + 清速度 + 置 isStopped，位移当场归零。
        /// </summary>
        private void HaltNav()
        {
            if (!navCached || nav == null || !nav.isOnNavMesh) { navMoveRequested = false; return; }
            if (nav.hasPath) nav.ResetPath();
            nav.velocity = Vector3.zero;
            nav.isStopped = true;
            navMoveRequested = false;
        }

        /// <summary>
        /// 帧末收口：本帧没有移动意图 → 停住 agent，防止它继续走上一帧的目标。
        /// 由主 Update 在 Tick* 之后调用。
        /// </summary>
        private void LateNavUpdate()
        {
            if (!navCached || nav == null || !nav.isOnNavMesh) { navMoveRequested = false; return; }
            if (!navMoveRequested)
            {
                if (nav.hasPath) nav.ResetPath();
                nav.velocity = Vector3.zero;
            }
            navMoveRequested = false;
        }
    }
}
