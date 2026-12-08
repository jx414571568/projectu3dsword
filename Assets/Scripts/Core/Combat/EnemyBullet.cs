using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 能量弹：物理飞行（scaled time）——时停中凝固在空中，玩家移动瞬间齐飞（招牌画面）。
    /// 可被斩击线摧毁（斩子弹）：SlashExecutor 命中即摧毁并穿透。
    /// </summary>
    public class EnemyBullet : MonoBehaviour
    {
        [SerializeField] private float damage = 10f;

        private float lifetime;
        private float timer;
        private Vector3 baseVelocity; // 真实流速下的速度（表现减速期间由 GameplayBody 补偿）
        private Rigidbody body;
        private static Material mat;

        // 活跃敌弹注册表：OnEnable 加入、OnDisable 移除。替代热路径上的 FindObjectsOfType
        // （濒死爆发等每次扫描全场景的调用点）。仅含启用中的弹体，与原扫描的 isActiveAndEnabled 语义一致。
        private static readonly System.Collections.Generic.List<EnemyBullet> live =
            new System.Collections.Generic.List<EnemyBullet>();

        /// <summary>当前启用中的敌弹（只读快照视图，遍历期间请勿增删；需要修改集合的调用方先 ToArray）。</summary>
        public static System.Collections.Generic.IReadOnlyList<EnemyBullet> Live => live;

        /// <summary>生成一颗能量弹（无人机炮台调用）。</summary>
        public static EnemyBullet Spawn(Vector3 position, Vector3 direction, float speed,
            float damage, float lifetimeSeconds)
        {
            // 网格/渲染器由表现层工厂创建；碰撞体（SphereCollider r=0.5）由 PrimitiveBody 按基线添加。
            GameObject go = PrimitiveBody.Create(PrimitiveType.Sphere, new Vector3(0.18f, 0.18f, 0.5f));
            go.name = "EnemyBullet";
            int projLayer = ProjectLayers.ProjectileLayer;
            if (projLayer >= 0) go.layer = projLayer;
            go.transform.SetPositionAndRotation(position,
                Quaternion.LookRotation(direction.normalized));
            if (!ShatterVisualServices.TryAssignBodyMaterial(go, BoltMaterial))
            {
                Renderer fallbackRenderer = go.GetComponent<Renderer>();
                if (fallbackRenderer != null) fallbackRenderer.sharedMaterial = BoltMaterial;
            }

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.velocity = direction.normalized * speed; // scaled 物理：时停中速度冻结

            EnemyBullet bullet = go.AddComponent<EnemyBullet>();
            bullet.damage = damage;
            bullet.lifetime = lifetimeSeconds;
            bullet.body = rb;
            bullet.baseVelocity = direction.normalized * speed;

            // 回放录制：能量弹作为动态实体注册（ghostReplay：录制期内会被 Destroy，回放用幽灵重演）
            Sword.Core.Replay.ReplayRecorder.Instance?.RegisterDynamic(
                go.transform, Sword.Core.Replay.ReplayShape.Sphere, go.transform.localScale, ghostReplay: true);
            return bullet;
        }

        private static Material BoltMaterial
        {
            get
            {
                if (mat == null)
                {
                    // 材质创建下沉表现层（ShatterVisualServices）：shader 查找/兜底在工厂里。
                    mat = ShatterVisualServices.GetUnlitMaterial(
                        "Universal Render Pipeline/Particles/Unlit", "Sprites/Default");
                    Color c = new Color(2.6f, 0.5f, 1.3f, 1f); // HDR 品红：配合 Bloom 发光
                    if (mat != null)
                    {
                        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
                        if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
                    }
                }
                return mat;
            }
        }

        private void OnEnable()
        {
            live.Add(this);
            // 流速切换当帧就把速度压到位：FixedUpdate 只在物理步采样，若事件落在两次物理步之间，
            // 会残留最多一步的旧速度（表现为玩家停手后子弹还往前挪一下）。保证严格跟玩法时钟。
            EventBus.Subscribe<FlowRateChanged>(OnFlowRateChanged);
        }

        private void OnDisable()
        {
            live.Remove(this);
            EventBus.Unsubscribe<FlowRateChanged>(OnFlowRateChanged);
        }

        private void OnFlowRateChanged(FlowRateChanged evt)
        {
            GameplayBody.SetVelocity(body, baseVelocity);
            // 流速归零（玩家停手 / 顿帧）：斜坡期间 timeScale 还 > 0，把速度直接压成 0，
            // 避免「事件已到、下一物理步还没补偿」的窗口里继续前移。
            if (evt.FlowRate <= 0f && body != null) body.velocity = Vector3.zero;
        }

        private void FixedUpdate()
        {
            // 表现减速（timeScale 斜坡）不得拖慢玩法弹道：按真实流速补偿
            GameplayBody.SetVelocity(body, baseVelocity);
        }

        private void Update()
        {
            // 存续按真实游戏时间：时停中不增长（WorldDelta 不受视觉斜坡影响）
            timer += TimeSystem.Require.WorldDelta;
            if (timer >= lifetime) Despawn();
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (isDeflected)
            {
                // 弹反弹（归属玩家方）：应用原生子弹效果打敌方目标
                IDestructible target = collision.collider.GetComponentInParent<IDestructible>();
                if (target != null)
                    target.ApplyHit(damage, collision.GetContact(0).point, transform.forward);
                Despawn(); // 命中敌人 / 掩体 / 墙：消散
                return;
            }

            PlayerHealth target2 = collision.collider.GetComponentInParent<PlayerHealth>();
            if (target2 != null)
                target2.TakeDamage(damage, transform.position);
            Despawn(); // 命中玩家 / 撞墙 / 掩体 / 碎块：一律消散
        }

        /// <summary>
        /// 斩击线路径：碰撞体即刻失效（刀线穿透需要），视觉斩碎（事件+消散）由
        /// SlashExecutor 推迟到刀头到达时再调 SlashDestroy——特效与角色同步到达。
        /// </summary>
        public void PrepareSlashDestroy()
        {
            Collider col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
        }

        /// <summary>被斩击线摧毁（斩子弹；刀头到达时调用或模块直接调用）。dir=刀向，用于把子弹切成两片。</summary>
        public void SlashDestroy(Vector3 dir = default)
        {
            EventBus.Publish(new BulletSlashed(transform.position, dir));
            Despawn();
        }

        /// <summary>濒死青色爆发清除（PlayerHealth 调用）：碰撞体即刻失效（清掉的同刻弹不再命中）+ 消散。</summary>
        public void BurstClear()
        {
            Collider col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            Despawn();
        }

        /// <summary>
        /// 被刀面弹开（弹反）：保持原生子弹效果（伤害/外观），但归属玩家方——
        /// 反弹后命中敌人/可破坏物造成原生伤害，对发起者（玩家）穿透无害。
        /// speed≤0 = 沿用子弹原生速度。刀头到达时由弹反模块调用。
        /// </summary>
        public void Deflect(Vector3 newDirection, float speed, Component ignoreOwner)
        {
            Rigidbody rb = GetComponent<Rigidbody>();
            float s = speed > 0f ? speed : baseVelocity.magnitude;
            if (s <= 0.001f) s = 12f;
            baseVelocity = newDirection.normalized * s;
            if (rb != null) GameplayBody.SetVelocity(rb, baseVelocity);
            transform.rotation = Quaternion.LookRotation(newDirection.normalized);
            isDeflected = true;

            // 反弹后对玩家穿透（弹反不该自伤）；恢复碰撞（若此前为刀线穿透被禁用）
            Collider self = GetComponent<Collider>();
            if (self != null) self.enabled = true;
            if (ignoreOwner != null)
                foreach (Collider col in ignoreOwner.GetComponentsInChildren<Collider>())
                    if (col != null) Physics.IgnoreCollision(self, col, true);
        }

        private bool isDeflected;

        private void Despawn()
        {
            gameObject.SetActive(false); // 立即从物理/射线中消失
            Destroy(gameObject);
        }
    }
}
