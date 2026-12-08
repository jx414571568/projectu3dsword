using System.Collections.Generic;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;

namespace Sword.Presentation
{
    /// <summary>
    /// 命中"切割瞬间"反馈（2026-11-21 新增）：命中点一团白热柔光 + 沿刀向的细长速度线，
    /// 0.06~0.09s 内炸开淡出——让"刀切开了"这一拍可读（碎块炸开之前先有白闪）。
    /// 全部走对象池 + 共享材质 + MaterialPropertyBlock（零 GC、零材质实例），scaled 时间
    /// （时停中凝固，与碎块/粒子同一时间语义）。
    /// </summary>
    public class ImpactFlashRenderer : MonoBehaviour
    {
        [Header("参数")]
        [Tooltip("普通命中闪光时长（游戏秒）")]
        [SerializeField] private float flashDuration = 0.07f;
        [Tooltip("速度线时长（略长于闪光，形成拖尾）")]
        [SerializeField] private float streakDuration = 0.11f;
        [Tooltip("碎裂闪光尺寸（世界单位）")]
        [SerializeField] private float shatterFlashSize = 1.15f;
        [Tooltip("每次碎裂的速度线条数")]
        [SerializeField] private int streaksPerShatter = 3;
        [Tooltip("池容量（同时存在的闪光面片上限）")]
        [SerializeField] private int poolSize = 40;
        [Tooltip("特效参数源（空=内置兜底）")]
        [SerializeField] private VFXConfig profile;

        private VFXConfig P => VFXConfig.Resolve(profile);

        private static readonly Color White = new Color(2.2f, 2.2f, 2.2f, 1f);
        private static readonly Color EnemyRed = new Color(2.4f, 0.30f, 0.22f, 1f);
        private static readonly Color DustWhite = new Color(1.5f, 1.5f, 1.55f, 1f);

        private readonly List<Flash> active = new List<Flash>(48);
        private readonly Stack<Flash> free = new Stack<Flash>(48);
        private Camera cam;

        private void OnEnable()
        {
            EventBus.Subscribe<Shattered>(OnShattered);
            EventBus.Subscribe<EnemyHit>(OnEnemyHit);
            EventBus.Subscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Subscribe<DebrisSlashed>(OnDebrisSlashed);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<Shattered>(OnShattered);
            EventBus.Unsubscribe<EnemyHit>(OnEnemyHit);
            EventBus.Unsubscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Unsubscribe<DebrisSlashed>(OnDebrisSlashed);
        }

        private Camera Cam => cam != null ? cam : cam = Camera.main;

        private void OnShattered(Shattered evt)
        {
            bool enemy = evt.Source == ShatterSource.Enemy;
            Color tint = evt.Tint != default ? evt.Tint : (enemy ? P.enemyTint : P.whiteTint);
            Color flashCol = Color.Lerp(DustWhite, White, P.Redness(tint));

            Spawn(evt.ImpactPoint, flashCol, shatterFlashSize, shatterFlashSize, flashDuration, null);
            for (int i = 0; i < streaksPerShatter; i++)
                Spawn(evt.ImpactPoint, flashCol, 0.06f, shatterFlashSize * (1.5f + Random.value), streakDuration, evt.Direction);
        }

        private void OnEnemyHit(EnemyHit evt)
            => Spawn(evt.Position, EnemyRed, 0.55f, 0.55f, flashDuration, null);

        private void OnBulletSlashed(BulletSlashed evt)
            => Spawn(evt.Position, White, 0.62f, 0.62f, flashDuration, null);

        private void OnDebrisSlashed(DebrisSlashed evt)
            => Spawn(evt.Position, DustWhite, 0.34f, 0.34f, flashDuration * 0.8f, null);

        private void Spawn(Vector3 at, Color color, float width, float height, float duration, Vector3? dir)
        {
            // 回放降级（2026-11-26 用户反馈「回放闪光太强烈」）：暗场静止世界里同帧重演大量碎裂事件，
            // 原强度（HDR 2.2）会盖住重演动作；回放期统一压到 40%（亮度降 60%）。
            if (ReplayDirector.IsReplaying) color *= 0.40f;

            Flash f = Take();
            if (f == null) return;

            f.Tr.position = at;
            f.Tr.localScale = new Vector3(width, height, 1f);
            f.BaseScale = f.Tr.localScale;
            f.Color = color;
            f.Timer = 0f;
            f.Duration = Mathf.Max(0.01f, duration);
            f.Axis = dir.HasValue && dir.Value.sqrMagnitude > 0.0001f
                ? dir.Value.normalized
                : (Vector3?)null;

            f.Go.SetActive(true);
            ApplyOrientation(f);
            ApplyAlpha(f, 1f);
            active.Add(f);
        }

        private void ApplyOrientation(Flash f)
        {
            Camera c = Cam;
            if (c == null) return;

            Vector3 forward = c.transform.forward;
            Vector3 up = c.transform.up;
            if (f.Axis.HasValue)
            {
                // 速度线：面片 up 对齐刀向在相机平面上的投影（形成"顺着刀锋"的拖尾）
                Vector3 flat = Vector3.ProjectOnPlane(f.Axis.Value, forward);
                if (flat.sqrMagnitude > 0.0001f) up = flat.normalized;
            }
            f.Tr.rotation = Quaternion.LookRotation(forward, up);
        }

        private void Update()
        {
            // 真实时间：命中闪光和屏幕级反馈一样必须「看得见地播完」——
            // 斩击流速 0.1 时按游戏时间算会被拉长 10 倍，糊成一团。
            float dt = PresentationClock.Unscaled;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Flash f = active[i];
                if (f.Go == null) { active.RemoveAt(i); continue; }

                f.Timer += dt;
                float t = Mathf.Clamp01(f.Timer / f.Duration);
                float ease = 1f - (1f - t) * (1f - t);

                // 炸开：横向快速外扩，纵向沿刀向拉长
                f.Tr.localScale = new Vector3(
                    f.BaseScale.x * Mathf.Lerp(1f, 1.6f, ease),
                    f.BaseScale.y * Mathf.Lerp(1f, 1.35f, ease),
                    1f);

                ApplyOrientation(f);
                ApplyAlpha(f, (1f - t) * (1f - t));

                if (t >= 1f)
                {
                    f.Go.SetActive(false);
                    active.RemoveAt(i);
                    free.Push(f);
                }
            }
        }

        private void ApplyAlpha(Flash f, float alpha)
        {
            Color c = f.Color;
            c.a *= alpha;
            f.Mpb.SetColor(BaseColorId, c);
            f.Rend.SetPropertyBlock(f.Mpb);
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private Flash Take()
        {
            while (free.Count > 0)
            {
                Flash candidate = free.Pop();
                if (candidate.Go != null) return candidate;
            }
            if (active.Count + free.Count >= poolSize) return null;
            return Create();
        }

        private Flash Create()
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "ImpactFlash";
            go.transform.SetParent(transform, false);
            Destroy(go.GetComponent<Collider>());

            var rend = go.GetComponent<Renderer>();
            rend.sharedMaterial = FlashMaterial;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            go.SetActive(false);

            return new Flash
            {
                Go = go,
                Tr = go.transform,
                Rend = rend,
                Mpb = new MaterialPropertyBlock(),
            };
        }

        private sealed class Flash
        {
            public GameObject Go;
            public Transform Tr;
            public Renderer Rend;
            public MaterialPropertyBlock Mpb;
            public Color Color;
            public Vector3 BaseScale;
            public Vector3? Axis;
            public float Timer;
            public float Duration;
        }

        private static Material flashMat;
        private static Material FlashMaterial
        {
            get
            {
                if (flashMat == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    flashMat = new Material(sh) { name = "VFX_ImpactFlash" };
                    Texture2D tex = SoftDotTexture;
                    if (tex != null)
                    {
                        if (flashMat.HasProperty("_BaseMap")) flashMat.SetTexture("_BaseMap", tex);
                        if (flashMat.HasProperty("_MainTex")) flashMat.SetTexture("_MainTex", tex);
                    }
                    if (flashMat.HasProperty("_BaseColor")) flashMat.SetColor("_BaseColor", Color.white);
                    if (flashMat.HasProperty("_Color")) flashMat.SetColor("_Color", Color.white);

                    flashMat.SetOverrideTag("RenderType", "Transparent");
                    if (flashMat.HasProperty("_Surface")) flashMat.SetFloat("_Surface", 1f);
                    if (flashMat.HasProperty("_Blend")) flashMat.SetFloat("_Blend", 0f);
                    if (flashMat.HasProperty("_SrcBlend")) flashMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    if (flashMat.HasProperty("_DstBlend")) flashMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    if (flashMat.HasProperty("_ZWrite")) flashMat.SetFloat("_ZWrite", 0f);
                    if (flashMat.HasProperty("_Cull")) flashMat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                    flashMat.DisableKeyword("_ALPHATEST_ON");
                    flashMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    flashMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                }
                return flashMat;
            }
        }

        /// <summary>程序化柔光点（无外部贴图依赖）：径向 alpha 衰减，让方块面片看起来是圆光。</summary>
        private static Texture2D softDot;
        private static Texture2D SoftDotTexture
        {
            get
            {
                if (softDot != null) return softDot;
                const int size = 32;
                softDot = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "VFX_SoftDot",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float v = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01(1f - r);
                    a *= a; // 中心实、边缘软
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
                softDot.SetPixels32(px);
                softDot.Apply(false, true);
                return softDot;
            }
        }

        private void OnDestroy()
        {
            foreach (Flash f in active)
                if (f.Go != null) Destroy(f.Go);
            while (free.Count > 0)
            {
                Flash f = free.Pop();
                if (f.Go != null) Destroy(f.Go);
            }
            active.Clear();
        }
    }
}
