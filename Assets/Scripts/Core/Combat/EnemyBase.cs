using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 敌人基类：HP、受击（接斩击 IDestructible 管线）、死亡碎裂爆开。
    /// 严格走游戏时间（scaled）——时停中敌人完全凝固（双时间轴验收点）。
    /// </summary>
    public abstract class EnemyBase : MonoBehaviour, IDestructible
    {
        // ---- 存活注册表（2026-12-02 阶段1）----
        // 目的：LevelDirector / PlayerHealth 不再每帧 FindObjectsOfType 全场景扫描。
        // 语义与 FindObjectsOfType<EnemyBase>(true) 对齐：包含失活、已死但尚未销毁的敌人；
        // 场景加载时由 LevelDirector 调 RebuildRegistry 兜底（失活对象不会跑 Awake）。
        private static readonly List<EnemyBase> AllEnemies = new List<EnemyBase>();
        private static readonly HashSet<EnemyBase> AllEnemySet = new HashSet<EnemyBase>();

        /// <summary>所有已实例化敌人（含失活/已死；只读遍历用）。</summary>
        public static IReadOnlyList<EnemyBase> All => AllEnemies;

        /// <summary>场景加载/关卡进入时重建一次；之后靠 Awake/OnDestroy 增量维护。</summary>
        public static void RebuildRegistry()
        {
            AllEnemies.Clear();
            AllEnemySet.Clear();
            foreach (var enemy in FindObjectsOfType<EnemyBase>(true))
            {
                if (enemy == null) continue;
                if (AllEnemySet.Add(enemy)) AllEnemies.Add(enemy);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry()
        {
            AllEnemies.Clear();
            AllEnemySet.Clear();
        }

        private void RegisterSelf()
        {
            if (AllEnemySet.Add(this)) AllEnemies.Add(this);
        }

        [Header("生命")]
        [SerializeField] private float maxHp = 2f;

        [Header("死亡碎裂")]
        [Tooltip("每轴碎块数（2 → 8 块）")]
        [SerializeField] private int piecesPerAxis = 2;
        [SerializeField] private float explosionForce = 7f;
        [Tooltip("碎块存留时长（游戏时间）")]
        [SerializeField] private float debrisLifetime = 5f;
        [SerializeField] private Material debrisMaterial;

        public float Hp { get; private set; }
        public float HpFraction => maxHp > 0f ? Mathf.Clamp01(Hp / maxHp) : 0f;
        /// <summary>
        /// 判活规则（2026-11-22 修复）：Awake 从未跑过（场景内初始失活的敌人——街头狙击手、
        /// 按阶段绑定后置激活的刷怪）之前 Hp 字段是 0——按序列化 maxHp 判活；
        /// 激活过的（含死亡后失活保留回放的）走真实 Hp。
        /// </summary>
        public bool IsAlive => hpInitialized ? Hp > 0f : maxHp > 0f;
        private bool hpInitialized;
        // 2026-12-01：图执行已并入 NpcAgent（EnemyGraphAgent 删除），
        // GraphOwnsBehaviour / StopGraphOnDeath 一并移除——图状态的清理由 NpcAgent.Graph.cs 的
        // TickGraph（死亡即退出）与 OnDisable（隐藏/禁用即退出）负责。

        protected virtual void Awake()
        {
            Hp = maxHp;
            hpInitialized = true;
            RegisterSelf();
        }

        protected virtual void OnDestroy()
        {
            AllEnemySet.Remove(this);
            AllEnemies.Remove(this);
        }

        /// <summary>
        /// 回放轨道自注册契约（2026-11-23 修复波次回放 bug）：录制器只在 Start 扫一次静态实体
        ///（不含失活对象）——运行中激活的敌人（波次绑定具现）必须自注册，否则波2/3 敌人在回放里
        /// 凭空消失。场景加载期录制器尚未实例化（Instance 为空），由其 Start 扫描兜底——不会重复注册；
        /// 回放重激活时 Recording=false，注册与具现事件双双跳过。
        /// </summary>
        protected virtual void OnEnable()
        {
            var recorder = Sword.Core.Replay.ReplayRecorder.Instance;
            if (recorder == null || !recorder.Recording) return;
            recorder.RegisterDynamic(transform, Sword.Core.Replay.ReplayShape.Capsule,
                new Vector3(0.55f, 0.95f, 0.55f));
            EventBus.Publish(new EnemyMaterialized(transform.position, transform.localScale));
        }

        public bool ApplyHit(float damage, Vector3 impactPoint, Vector3 direction)
        {
            if (!IsAlive) return false;
            Hp -= damage;
            if (Hp > 0f)
            {
                EventBus.Publish(new EnemyHit(impactPoint, direction, BodyRadius));
                return false;
            }
            VisualDie(impactPoint, direction);
            return true;
        }

        /// <summary>敌人判定半径（表现层按它把命中环/切口撑到目标大小）。</summary>
        public float BodyRadius
        {
            get
            {
                if (cachedRadius < 0f)
                {
                    Collider c = GetComponent<Collider>();
                    cachedRadius = c != null
                        ? Mathf.Max(0.25f, Mathf.Max(c.bounds.extents.x, c.bounds.extents.z))
                        : 0.5f;
                }
                return cachedRadius;
            }
        }

        private float cachedRadius = -1f;

        /// <summary>
        /// 斩击线路径专用：游戏死亡即刻（Hp 归零 + 碰撞体失效让刀线穿透），
        /// 视觉死亡（事件/碎块/隐藏）由 SlashExecutor 推迟到刀头到达时调 VisualDie——
        /// 特效与角色同步到达（直播与回放时间轴一致）。
        /// </summary>
        public bool ApplyHitDeferred(float damage, Vector3 impactPoint, Vector3 direction)
        {
            if (!IsAlive) return false;
            Hp -= damage;
            if (Hp > 0f)
            {
                EventBus.Publish(new EnemyHit(impactPoint, direction, BodyRadius));
                return false;
            }
            Collider col = GetComponent<Collider>();
            if (col != null)
            {
                deathBounds = col.bounds; // 失效前捕获（碎块生成用）
                col.enabled = false;
            }
            return true;
        }

        /// <summary>视觉死亡：事件/碎块/隐藏/回放轨道结束。立即路径（ApplyHit）或刀头到达时调用。
        /// slashId=触发本次死亡的斩击代：传给两半做「同一刀不再切自己」的免疫。</summary>
        public virtual void VisualDie(Vector3 impactPoint, Vector3 impactDir, int slashId = 0, Color slashColor = default)
        {
            EventBus.Publish(new EnemyDied(transform.position));
            EventBus.Publish(new Shattered(transform.position, impactPoint, impactDir,
                DebrisSpawner.SampleTint(debrisMaterial, new Color(0.85f, 0.08f, 0.06f)),
                ShatterSource.Enemy));

            Collider col = GetComponent<Collider>();
            Bounds b = col != null && col.enabled ? col.bounds : deathBounds;

            // 一分为二（2026-11-21）：整个敌人视觉层级（含蒙皮烘焙后的当前姿势）沿切面切成两半
            if (!SliceSpawner.SpawnHalves(gameObject, impactPoint, impactDir,
                    explosionForce * 1.6f, debrisLifetime, slashId, slashColor))
            {
                DebrisSpawner.SpawnCubeDebris(b, impactPoint, impactDir,
                    piecesPerAxis, explosionForce, debrisLifetime, debrisMaterial);
            }

            // 已死实体绝不保留任何碰撞（环形斩等立即路径击杀的敌人此前一直 enabled）
            if (col != null) col.enabled = false;

            // 保留实例供回放重演：结束轨道 + 隐藏（不销毁）
            Sword.Core.Replay.ReplayRecorder.Instance?.EndTrack(transform);
            gameObject.SetActive(false);
        }

        private Bounds deathBounds;
    }
}
