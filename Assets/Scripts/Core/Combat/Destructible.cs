using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>可被斩击破坏的物体接口。</summary>
    public interface IDestructible
    {
        /// <summary>受击结算；返回 true 表示已被摧毁（碎裂让路，斩击穿透继续）。</summary>
        bool ApplyHit(float damage, Vector3 impactPoint, Vector3 direction);
    }

    /// <summary>
    /// 可破坏物（灰盒：箱子）。HP 归 0 → 预切割碎裂爆开。
    /// 碎块使用 Rigidbody 物理（scaled time）：时停中生成即悬浮，
    /// 流速恢复瞬间齐爆——招牌时刻由双时间轴自然导出，零特殊代码。
    /// </summary>
    public class Destructible : MonoBehaviour, IDestructible
    {
        [Header("耐久")]
        [SerializeField] private float maxDurability = 1f;

        [Header("碎裂")]
        [Tooltip("每轴碎块数（2 → 8 块，3 → 27 块）")]
        [SerializeField] private int piecesPerAxis = 2;
        [SerializeField] private float explosionForce = 5f;
        [Tooltip("碎块存留时长（游戏时间）——时停中不衰减")]
        [SerializeField] private float pieceLifetime = 8f;
        [SerializeField] private Material pieceMaterial;

        [Header("爆炸（炸药箱：击破即爆；不勾=普通可斩物）")]
        [Tooltip("勾上后击破的同时以本体为球心结算一次爆炸——与敌人自爆、玩家技能共用 " +
                 "ExplosionSource 的分段规则（本文件不复制第二份伤害代码）")]
        [SerializeField] private bool explodeOnBreak;
        [SerializeField] private float coreRadius = 2f;
        [SerializeField] private float edgeRadius = 3.5f;
        [SerializeField] private float coreDamage = 200f;
        [SerializeField] private float edgeDamage = 80f;
        [Tooltip("爆炸时向随机方向发射的散射能量弹数量，0 = 不发")]
        [SerializeField] private int scatterBullets;
        [SerializeField] private float bulletSpeed = 13f;
        [SerializeField] private float bulletLifetime = 7f;

        /// <summary>一次性标记：连锁爆炸时同一个箱子只能炸一次（ExplosionSource 的链式结算靠它收敛）。</summary>
        private bool detonated;

        public float Durability { get; private set; }
        /// <summary>是否已被砍碎——已死不再结算任何受击（镜像 EnemyBase.IsAlive，防重复碎裂）。</summary>
        public bool IsDestroyed => Durability <= 0f;

        private void Awake()
        {
            Durability = maxDurability;
        }

        public bool ApplyHit(float damage, Vector3 impactPoint, Vector3 direction)
        {
            if (IsDestroyed) return false;
            Durability -= damage;
            if (Durability > 0f) return false;

            VisualShatter(impactPoint, direction);
            return true;
        }

        /// <summary>斩击线路径专用：游戏死亡即刻（耐久归零+碰撞体失效让刀线穿透），视觉碎裂推迟到刀头到达。</summary>
        public bool ApplyHitDeferred(float damage, Vector3 impactPoint, Vector3 direction)
        {
            if (IsDestroyed) return false;
            Durability -= damage;
            if (Durability > 0f) return false;

            Collider col = GetComponent<Collider>();
            if (col != null)
            {
                deathBounds = col.bounds; // 失效前捕获（碎块生成用）
                col.enabled = false;
            }
            return true;
        }

        /// <summary>视觉碎裂：事件/碎块/隐藏/回放轨道结束。立即路径（ApplyHit）或刀头到达时调用。
        /// slashId=触发本次碎裂的斩击代：传给两半做「同一刀不再切自己」的免疫（否则同一刀会把两半再切成四块）。</summary>
        public void VisualShatter(Vector3 impactPoint, Vector3 impactDir, int slashId = 0, Color slashColor = default)
        {
            // 爆炸必须先于碎裂/失活结算：此刻本体仍激活、碰撞体仍有效，位置与散射弹出膛都还能用
            //（与 NpcAgent.VisualDie 的自爆时序契约一致）。
            if (explodeOnBreak && !detonated)
            {
                detonated = true;
                ExplosionSource.Detonate(transform, transform.position, coreRadius, edgeRadius,
                    coreDamage, edgeDamage, scatterBullets, bulletSpeed, bulletLifetime);
            }

            EventBus.Publish(new Shattered(transform.position, impactPoint, impactDir,
                DebrisSpawner.SampleTint(pieceMaterial, new Color(0.92f, 0.92f, 0.93f)),
                ShatterSource.Destructible));

            Collider self = GetComponent<Collider>();
            Bounds b = self != null && self.enabled ? self.bounds : deathBounds;

            // 一分为二（2026-11-21）：沿切面把原模型切成两半并向两侧推开；网格不可读时才回退方块碎块
            if (!SliceSpawner.SpawnHalves(gameObject, impactPoint, impactDir,
                    explosionForce * 2f, pieceLifetime, slashId, slashColor))
            {
                DebrisSpawner.SpawnCubeDebris(b, impactPoint, impactDir,
                    piecesPerAxis, explosionForce, pieceLifetime, pieceMaterial);
            }

            // 已死实体绝不保留任何碰撞（立即路径击破的箱子此前一直 enabled——
            // 回放复活残留会挡玩家去路，还会被再次砍碎）
            if (self != null) self.enabled = false;

            // 保留实例供回放重演：结束轨道 + 隐藏（不销毁）
            Sword.Core.Replay.ReplayRecorder.Instance?.EndTrack(transform);
            gameObject.SetActive(false);
        }

        private Bounds deathBounds;
    }
}
