using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 碎块生命周期：按游戏时间（Time.deltaTime）计——
    /// 时停（0.00x）中碎块永不消失，与"悬浮齐爆"共享同一时间语义。
    /// 碎块可再斩（2026-11-15 用户需求）：被刀线砍中——大块再分成小块、小块化齑粉。
    /// 2026-11-21 池化：到期/再斩/超限一律回 <see cref="DebrisSpawner"/> 池，不再 Destroy；
    /// 出生瞬间带"断面白热"（红敌接近白，白物微亮），0.12s 内衰减回本色。
    /// </summary>
    public class DebrisPiece : MonoBehaviour
    {
        /// <summary>小于此最小边长的碎块再被斩中 → 齑粉（消散+火花），不再细分。</summary>
        public const float DustMinSize = 0.2f;

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private float lifetime;
        private float timer;
        private float heatTotal;
        private float heatLeft;
        private float heatScale = 1f;
        private MaterialPropertyBlock mpb;
        private Collider col;
        private Rigidbody rb;
        private Renderer rend;

        /// <summary>出生斩击代（SlashExecutor 静态计数）：本刀衍生的小块对本刀刀线穿透免疫。</summary>
        public int BornSlash { get; private set; }

        /// <summary>原始材质（再斩时派生新碎块用；不是白热变体）。</summary>
        public Material SourceMaterial { get; private set; }

        /// <summary>剩余存续（游戏时间）——再分出的小块继承衰减进度，不重置寿命。</summary>
        public float RemainingLifetime => Mathf.Max(0.5f, lifetime - timer);

        public Collider Col => col != null ? col : col = GetComponent<Collider>();
        public Rigidbody Rb => rb != null ? rb : rb = GetComponent<Rigidbody>();
        public Renderer Rend => rend != null ? rend : rend = GetComponent<Renderer>();

        public void SetSourceMaterial(Material source) => SourceMaterial = source;

        public void Launch(Vector3 velocity, Vector3 angularVelocity)
        {
            Rigidbody body = Rb;
            if (body == null) return;
            body.isKinematic = false;
            body.velocity = velocity;
            body.angularVelocity = angularVelocity;
        }

        public void Init(float lifetimeSeconds, int bornSlash = 0, float heatSeconds = 0f)
        {
            lifetime = lifetimeSeconds;
            timer = 0f;
            BornSlash = bornSlash;

            heatTotal = Mathf.Max(0.0001f, heatSeconds);
            heatLeft = Mathf.Max(0f, heatSeconds);
            heatScale = ResolveHeatScale();
            ApplyHeat(heatLeft > 0f ? 1f : 0f);

            // 回放录制：碎块作为动态实体注册（关键帧方案，ARCH §5）；
            // ghostReplay——碎块录制期内会被回收，回放改用幽灵替身重演
            Sword.Core.Replay.ReplayRecorder.Instance?.RegisterDynamic(
                transform, Sword.Core.Replay.ReplayShape.Cube, transform.localScale, ghostReplay: true);
        }

        private void Update()
        {
            float dt = Time.deltaTime; // 游戏时间：静止时不增长

            if (heatLeft > 0f)
            {
                heatLeft -= dt;
                ApplyHeat(Mathf.Clamp01(heatLeft / heatTotal));
            }

            timer += dt;
            if (timer >= lifetime)
                DebrisSpawner.Recycle(this);
        }

        /// <summary>
        /// 被斩击线砍中（刀头到达时由 SlashExecutor 调用）：
        /// 大块 → 再分成 2×2×2 小块；小块 → 齑粉消散（均发小火花）。
        /// 结束回放轨道 + 回收实体。
        /// </summary>
        public void SlashShatter(Vector3 impactPoint, Vector3 impactDir, int slashId)
        {
            EventBus.Publish(new DebrisSlashed(transform.position, impactDir));

            Vector3 s = transform.localScale;
            if (Mathf.Min(s.x, Mathf.Min(s.y, s.z)) >= DustMinSize)
                DebrisSpawner.ShatterPiece(this, impactPoint, impactDir, slashId);

            // EditMode（自测驱动 live slash）下回收池会留下已销毁引用，分流 DestroyImmediate
            if (Application.isPlaying) DebrisSpawner.Recycle(this);
            else DestroyImmediate(gameObject);
        }

        /// <summary>白热强度按目标本色分级：红敌接近全白爆闪，白物只轻微提亮（白底靠阴影/描边读）。</summary>
        private float ResolveHeatScale()
        {
            Color c = DebrisSpawner.SampleTint(SourceMaterial, new Color(0.92f, 0.92f, 0.93f));
            float redness = Mathf.Clamp01((c.r - c.g) * 3f);
            return Mathf.Lerp(0.35f, DebrisSpawner.HeatIntensity, redness);
        }

        private void ApplyHeat(float t)
        {
            Renderer r = Rend;
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();

            r.GetPropertyBlock(mpb);
            Color e = Color.white * (heatScale * t);
            mpb.SetColor(EmissionId, e);
            r.SetPropertyBlock(mpb);
        }
    }
}
