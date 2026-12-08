using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NPC 预设（2026-12-01）：**只是编辑器套用工具，运行时零读取**。
    /// 用法：在 NpcAgent 的 Inspector 选一张预设 → 点「套用到本实例」→ 值写进组件，此后实例自己说了算。
    /// 这样避免了「模板资产 + 实例字段」双数据源，也不会出现改资产没反应的坑。
    /// </summary>
    [CreateAssetMenu(fileName = "NpcArchetype", menuName = "SWORD/NPC 预设", order = 30)]
    public sealed class NpcArchetype : ScriptableObject
    {
        [Header("模式")]
        public NpcAgent.BrainMode mode = NpcAgent.BrainMode.Simple;
        [Tooltip("精英/Boss 行为图；仅 Graph 模式生效")]
        public AI.EnemyGraph graph;

        [Header("感知 · 视觉")]
        public bool useVision = true;
        public float visionRange = 8f;
        public float visionAngle = 90f;
        public float detectTime = 0.2f;
        public float loseSightGrace = 2f;
        public float nearSenseRadius = 1.5f;
        public float eyeHeight = 0.9f;

        [Header("感知 · 听觉")]
        public bool useHearing;
        public float hearingRadius = 6f;
        [Range(0f, 1f)] public float hearingSensitivity = 0.3f;

        [Header("感知 · 呼叫")]
        public bool useCall;
        public float callRadius = 10f;
        public float callCooldown = 3f;
        public int callChainDepth = 1;

        [Header("行为 · 巡逻")]
        public bool doPatrol = true;
        public float patrolSpeed = 1.6f;
        public float patrolRadius = 4f;

        [Header("行为 · 追击")]
        public bool doChase = true;
        public float chaseSpeed = 3.6f;
        public float chaseGiveUpFactor = 1.3f;

        [Header("行为 · 近战")]
        public bool doMelee = true;
        public float meleeDamage = 100f;
        public float meleeRange = 1.7f;
        public float meleeWindup = 0.45f;
        public float meleeInterval = 1.2f;

        [Header("行为 · 射击")]
        public bool doShoot;
        public float shootDamage = 100f;
        public float shootRange = 16f;
        public float shootInterval = 1.7f;
        public float bulletSpeed = 13f;
        public float bulletLifetime = 7f;
        public bool shootRequireLineOfSight = true;

        [Header("行为 · 自爆")]
        public bool doExplode;
        public float coreDamage = 300f;
        public float edgeDamage = 100f;
        public float coreRadius = 2f;
        public float edgeRadius = 4f;
        public int scatterBullets = 5;
    }
}
