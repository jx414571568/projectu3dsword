using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 玩家投射物：饰品模块（偏转/环刃衍生）生成的己方弹药。
    /// 严格走游戏时间（scaled）——时停中凝固在空中，流速恢复继续飞行（双时间轴一致性）。
    /// 专属 PlayerProjectile 层：不被玩家斩击线命中、不与玩家自身碰撞；
    /// 可拦截敌方能量弹（物理碰撞互消）。
    /// </summary>
    public sealed class PlayerProjectile : MonoBehaviour
    {
        [SerializeField] private float damage = 1f;
        [SerializeField] private float lifetime = 3f;

        private float timer;
        private Vector3 baseVelocity; // 真实流速下的速度（表现减速期间由 GameplayBody 补偿）
        private Rigidbody body;
        private static Material mat;

        /// <summary>
        /// 生成一颗玩家投射物。owner 传发起者（通常 ctx.Owner），其碰撞体被忽略。
        /// </summary>
        public static PlayerProjectile Spawn(Vector3 position, Vector3 direction, float speed,
            float damage, float lifetimeSeconds, Color color, Component owner)
        {
            // 网格/渲染器由表现层工厂创建；碰撞体（SphereCollider r=0.5）由 PrimitiveBody 按基线添加。
            GameObject go = PrimitiveBody.Create(PrimitiveType.Sphere, new Vector3(0.16f, 0.16f, 0.45f));
            go.name = "PlayerProjectile";
            int layer = ProjectLayers.PlayerProjectileLayer;
            if (layer >= 0) go.layer = layer;
            go.transform.SetPositionAndRotation(position,
                Quaternion.LookRotation(direction.normalized));
            Material bodyMat = GetMaterial(color);
            if (!ShatterVisualServices.TryAssignBodyMaterial(go, bodyMat))
            {
                Renderer fallbackRenderer = go.GetComponent<Renderer>();
                if (fallbackRenderer != null) fallbackRenderer.sharedMaterial = bodyMat;
            }

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.velocity = direction.normalized * speed; // scaled 物理：时停中速度冻结

            // 与发起者碰撞互忽略（出膛点贴着玩家胶囊）
            if (owner != null)
                foreach (Collider ownerCol in owner.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(go.GetComponent<Collider>(), ownerCol, true);

            PlayerProjectile p = go.AddComponent<PlayerProjectile>();
            p.damage = damage;
            p.lifetime = lifetimeSeconds;
            p.body = rb;
            p.baseVelocity = direction.normalized * speed;

            Sword.Core.Replay.ReplayRecorder.Instance?.RegisterDynamic(
                go.transform, Sword.Core.Replay.ReplayShape.Sphere, go.transform.localScale, ghostReplay: true);
            return p;
        }

        private static Material GetMaterial(Color color)
        {
            // 按颜色缓存（同色复用同一材质实例）
            if (mat == null || lastColor != color)
            {
                // 材质创建下沉表现层（ShatterVisualServices）：shader 查找/兜底在工厂里。
                mat = ShatterVisualServices.GetUnlitMaterial(
                    "Universal Render Pipeline/Particles/Unlit", "Sprites/Default");
                Color c = new Color(color.r * 2f, color.g * 2f, color.b * 2f, 1f); // 拉高 HDR 亮度供 Bloom
                if (mat != null)
                {
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
                }
                lastColor = color;
            }
            return mat;
        }
        private static Color lastColor = Color.clear;

        private void OnEnable()
        {
            // 流速切换当帧就把速度压到位：FixedUpdate 只在物理步采样，若事件落在两次物理步之间，
            // 会残留最多一步的旧速度（表现为玩家停手后投射物还往前挪一下）。保证严格跟玩法时钟。
            EventBus.Subscribe<FlowRateChanged>(OnFlowRateChanged);
        }

        private void OnDisable()
        {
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
            // 命中敌人/可破坏物：走伤害管线（敌人未死时其内部已发布 EnemyHit 火花事件）
            IDestructible target = collision.collider.GetComponentInParent<IDestructible>();
            if (target != null)
                target.ApplyHit(damage, collision.GetContact(0).point, transform.forward);
            Despawn(); // 命中任何东西（敌人/墙/掩体/敌方能量弹拦截）一律消散
        }

        private void Despawn()
        {
            EventBus.Publish(new ProjectileDespawned(transform.position));
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
