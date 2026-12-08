using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 蓄力表现（2026-11-21 对齐原型「charging / layer」状态；2026-11-26 手感升级）：
    ///   蓄力中 → 身周尘环向内收拢（粒子，游戏时间：时停里悬停）+ 呼吸光晕 + 收拢的地面环
    ///            + 两道反向环绕能量弧（转速随蓄力提升：越接近满蓄越「转」得凶）；
    ///   蓄满   → 由 CombatFeedbackFx 响应 ChargeCompleted 播爆发（这里只把光晕压到最亮，
    ///            并保持更快的脉冲节奏做「临界」持续提示）。
    /// 数据只读 PlayerController（Core），本组件纯表现，不改任何战斗数值。
    /// ⚠ 同一 GameObject 只能挂一个 LineRenderer（引擎坑），弧线各自独立子物体。
    /// </summary>
    public class ChargeAura : MonoBehaviour
    {
        [Header("引用（空=自动找）")]
        [SerializeField] private PlayerController player;

        [Header("尘环")]
        [SerializeField] private float dustRadius = 0.9f;
        [Tooltip("每秒粒子数（蓄满时再乘 1.6）")]
        [SerializeField] private float dustRate = 40f;
        [SerializeField] private float dustInwardSpeed = 0.75f;

        [Header("光晕")]
        [SerializeField] private float glowBaseSize = 1.15f;
        [SerializeField] private float glowGrowSize = 1.1f;

        [Header("环绕能量弧（2026-11-26）")]
        [SerializeField] private float arcRadiusOuter = 0.66f;
        [SerializeField] private float arcRadiusInner = 0.50f;
        [SerializeField] private float arcHeightOuter = 1.10f;
        [SerializeField] private float arcHeightInner = 0.55f;
        [Tooltip("单道弧的张角（度）")]
        [SerializeField] private float arcSpan = 132f;
        [Tooltip("蓄力刚开始的环绕角速度（度/秒）")]
        [SerializeField] private float arcSpeedBase = 110f;
        [Tooltip("蓄满时的环绕角速度（度/秒）")]
        [SerializeField] private float arcSpeedFull = 470f;
        [SerializeField] private float arcAlphaBase = 0.20f;
        [SerializeField] private float arcAlphaFull = 0.85f;

        private ParticleSystem dust;
        private Transform glow;
        private MeshRenderer glowRend;
        private MaterialPropertyBlock glowMpb;
        private LineRenderer ring;
        private CombatFeedbackFx feedback;
        private float pulseTimer;

        private LineRenderer arcA;
        private LineRenderer arcB;
        private Material arcMat;
        private Vector3[] arcBuf;
        private float arcAngleA;
        private float arcAngleB;

        // 回放覆盖：回放时玩家控制器停用，光环由 ReplayDirector 按录制窗口驱动
        private bool replayChargeActive;
        private float replayChargeProgress;
        private Vector3 replayChargePos;

        /// <summary>回放用：按录制进度显示蓄力光环（Position=录制时的玩家位置）。</summary>
        public void SetReplayCharge(float progress, Vector3 position)
        {
            replayChargeActive = true;
            replayChargeProgress = Mathf.Clamp01(progress);
            replayChargePos = position;
        }

        public void ClearReplayCharge() => replayChargeActive = false;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly Color Hot = new Color(2.2f, 2.2f, 2.2f, 1f);

        private void Awake()
        {
            BuildDust();
            BuildGlow();
            BuildRing();
            BuildArcs();
        }

        private void Start()
        {
            if (player == null) player = FindObjectOfType<PlayerController>();
            feedback = FindObjectOfType<CombatFeedbackFx>();
            SetVisible(false);
        }

        private void Update()
        {
            bool charging;
            float p;
            Vector3 feet;

            if (replayChargeActive)
            {
                charging = replayChargeProgress > 0.001f;
                p = replayChargeProgress;
                feet = replayChargePos;
            }
            else
            {
                if (player == null) return;
                charging = player.CurrentBehavior == PlayerController.Behavior.Charging
                           && player.ChargeProgress > 0.001f;
                p = Mathf.Clamp01(player.ChargeProgress);
                feet = player.transform.position;
            }

            if (!charging)
            {
                SetVisible(false);
                pulseTimer = 0f;
                return;
            }

            SetVisible(true);

            // ---- 蓄力呼吸脉冲：每 0.26s 一圈白环（蓄满后加快到 0.14s，临界更急） ----
            pulseTimer -= PresentationClock.Unscaled;
            if (pulseTimer <= 0f)
            {
                pulseTimer = p >= 0.999f ? 0.14f : 0.26f;
                if (feedback == null) feedback = FindObjectOfType<CombatFeedbackFx>();
                if (feedback != null) feedback.ChargePulse(feet, p);
            }

            // ---- 尘环：跟随玩家、向内收拢（蓄满时环流更快） ----
            if (dust != null)
            {
                dust.transform.position = feet + Vector3.up * 0.55f;
                var emission = dust.emission;
                emission.rateOverTime = dustRate * (1f + p * 0.6f);
                var vel = dust.velocityOverLifetime;
                vel.orbitalZ = new ParticleSystem.MinMaxCurve(0.9f + p * 3.4f);
            }

            // ---- 环绕能量弧：转速随蓄力平方提升（起手慢、将满时狂暴） ----
            float dt = PresentationClock.Unscaled;
            float spin = Mathf.Lerp(arcSpeedBase, arcSpeedFull, p * p);
            arcAngleA = Mathf.Repeat(arcAngleA + spin * dt, 360f);
            arcAngleB = Mathf.Repeat(arcAngleB - spin * 1.35f * dt, 360f);
            DrawArc(arcA, feet, arcAngleA, arcRadiusOuter, arcHeightOuter);
            DrawArc(arcB, feet, arcAngleB, arcRadiusInner, arcHeightInner);
            if (arcMat != null)
            {
                float flicker = 0.82f + 0.18f * Mathf.Sin(Time.unscaledTime * (p >= 0.999f ? 26f : 9f));
                float a = Mathf.Clamp01(Mathf.Lerp(arcAlphaBase, arcAlphaFull, p) * flicker);
                arcMat.SetColor(BaseColorId, new Color(Hot.r * 0.9f, Hot.g * 0.9f, Hot.b * 0.9f, a));
            }

            // ---- 呼吸光晕 ----
            if (glow != null)
            {
                float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 9f + p * 6f);
                float size = glowBaseSize + glowGrowSize * p;
                glow.position = feet + Vector3.up * 0.75f;
                Camera c = Camera.main;
                if (c != null) glow.rotation = Quaternion.LookRotation(c.transform.forward, c.transform.up);
                glow.localScale = new Vector3(size, size, 1f);
                SetGlowAlpha(0.10f + 0.26f * p * pulse + (p >= 0.999f ? 0.16f : 0f));
            }

            // ---- 地面收拢环 ----
            if (ring != null)
            {
                float radius = Mathf.Lerp(dustRadius, 0.34f, p * p);
                DrawCircle(ring, feet + Vector3.up * 0.045f, radius);
                Color c = Hot;
                c.a = 0.16f + 0.42f * p;
                if (ring.material != null)
                {
                    if (ring.material.HasProperty("_BaseColor")) ring.material.SetColor("_BaseColor", c);
                    else if (ring.material.HasProperty("_Color")) ring.material.SetColor("_Color", c);
                }
            }
        }

        private void SetVisible(bool on)
        {
            if (dust != null)
            {
                var emission = dust.emission;
                emission.rateOverTime = on ? dustRate : 0f;
            }
            if (glow != null) glow.gameObject.SetActive(on);
            if (ring != null) ring.enabled = on;
            if (arcA != null) arcA.enabled = on;
            if (arcB != null) arcB.enabled = on;
        }

        private void SetGlowAlpha(float a)
        {
            if (glowRend == null || glowMpb == null) return;
            Color c = Hot;
            c.a = Mathf.Clamp01(a);
            glowMpb.SetColor(BaseColorId, c);
            glowRend.SetPropertyBlock(glowMpb);
        }

        // ============================================================
        // 构建（运行时程序化，无资产依赖）
        // ============================================================

        private void BuildDust()
        {
            GameObject go = new GameObject("ChargeDust");
            go.transform.SetParent(transform, false);
            dust = go.AddComponent<ParticleSystem>();
            dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = dust.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 220;
            main.startSpeed = 0f;
            main.startLifetime = 0.55f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.13f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.6f, 1.6f, 1.6f, 1f), new Color(2.4f, 2.4f, 2.4f, 1f));
            main.gravityModifier = 0f;

            var shape = dust.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = dustRadius;
            shape.radiusThickness = 0.08f;
            shape.arc = 360f;

            var emission = dust.emission;
            emission.rateOverTime = 0f;

            var vel = dust.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.radial = new ParticleSystem.MinMaxCurve(-dustInwardSpeed);
            vel.orbitalZ = new ParticleSystem.MinMaxCurve(0.9f);

            var col = dust.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.85f, 0.85f, 0.87f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.25f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);

            var rend = dust.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = DotMaterial;
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.05f;
            rend.lengthScale = 1f;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            dust.Play();
        }

        private void BuildGlow()
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "ChargeGlow";
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(transform, false);

            glow = go.transform;
            glowRend = go.GetComponent<MeshRenderer>();
            glowRend.sharedMaterial = DotMaterial;
            glowRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowRend.receiveShadows = false;
            glowMpb = new MaterialPropertyBlock();
            go.SetActive(false);
        }

        private void BuildRing()
        {
            GameObject go = new GameObject("ChargeRing");
            go.transform.SetParent(transform, false);
            ring = go.AddComponent<LineRenderer>();
            ring.useWorldSpace = true;
            ring.loop = true;
            ring.positionCount = 40;
            ring.alignment = LineAlignment.View;
            ring.startWidth = 0.022f;
            ring.endWidth = 0.022f;
            ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.receiveShadows = false;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "ChargeRingMat" };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Hot);
            else if (m.HasProperty("_Color")) m.SetColor("_Color", Hot);
            ConfigureTransparent(m);
            ring.sharedMaterial = m;
            ring.enabled = false;
        }

        private static void DrawCircle(LineRenderer lr, Vector3 center, float radius)
        {
            int n = lr.positionCount;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                lr.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
        }

        // ---- 环绕能量弧（2026-11-26） ----

        private void BuildArcs()
        {
            arcBuf = new Vector3[26];
            arcMat = BuildArcMaterial();
            arcA = CreateArcLine("ChargeArcOuter", arcMat);
            arcB = CreateArcLine("ChargeArcInner", arcMat);
        }

        private LineRenderer CreateArcLine(string name, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = false;
            lr.positionCount = arcBuf.Length;
            lr.alignment = LineAlignment.View;
            lr.numCapVertices = 2;
            lr.numCornerVertices = 2;
            lr.widthMultiplier = 0.030f;
            lr.widthCurve = ArcWidthCurve;
            lr.colorGradient = ArcGradient();
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = mat;
            lr.enabled = false;
            return lr;
        }

        /// <summary>弧的形状：两端细、中段粗（视觉上像一道掠过的能量刃）。</summary>
        private static AnimationCurve arcWidthCurve;
        private static AnimationCurve ArcWidthCurve
        {
            get
            {
                if (arcWidthCurve != null) return arcWidthCurve;
                arcWidthCurve = new AnimationCurve(
                    new Keyframe(0f, 0.08f),
                    new Keyframe(0.5f, 1f),
                    new Keyframe(1f, 0.08f));
                for (int i = 0; i < arcWidthCurve.length; i++)
                    arcWidthCurve.SmoothTangents(i, 0.4f);
                return arcWidthCurve;
            }
        }

        /// <summary>弧的亮度：两端透明、中段最亮（头尾自然消失）。</summary>
        private static Gradient ArcGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 0.5f),
                    new GradientColorKey(Color.white, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.5f),
                    new GradientAlphaKey(0f, 1f),
                });
            return g;
        }

        private void DrawArc(LineRenderer lr, Vector3 feet, float angleDeg, float radius, float height)
        {
            if (lr == null || arcBuf == null) return;
            int n = arcBuf.Length;
            float spanRad = arcSpan * Mathf.Deg2Rad;
            float start = angleDeg * Mathf.Deg2Rad - spanRad * 0.5f;
            Vector3 c = feet + Vector3.up * height;
            for (int i = 0; i < n; i++)
            {
                float a = start + spanRad * (i / (float)(n - 1));
                arcBuf[i] = c + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            }
            lr.positionCount = n;
            lr.SetPositions(arcBuf);
        }

        private static Material BuildArcMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = "ChargeArcMat" };
            ConfigureTransparent(m);
            // 加色：弧叠在场景上发光（白色环境里靠 Bloom 起辉）
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
            m.SetColor(BaseColorId, Hot);
            return m;
        }

        private void OnDestroy()
        {
            if (arcMat != null) Destroy(arcMat);
            if (ring != null && ring.sharedMaterial != null) Destroy(ring.sharedMaterial);
        }

        // ---- 共享材质（柔光点 + 透明 Unlit） ----
        private static Material dotMat;
        private static Material DotMaterial
        {
            get
            {
                if (dotMat != null) return dotMat;
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                dotMat = new Material(sh) { name = "ChargeDotMat" };
                Texture2D tex = DotTexture;
                if (dotMat.HasProperty("_BaseMap")) dotMat.SetTexture("_BaseMap", tex);
                if (dotMat.HasProperty("_MainTex")) dotMat.SetTexture("_MainTex", tex);
                if (dotMat.HasProperty("_BaseColor")) dotMat.SetColor("_BaseColor", Color.white);
                if (dotMat.HasProperty("_Color")) dotMat.SetColor("_Color", Color.white);
                ConfigureTransparent(dotMat);
                return dotMat;
            }
        }

        private static Texture2D dotTex;
        private static Texture2D DotTexture
        {
            get
            {
                if (dotTex != null) return dotTex;
                const int size = 32;
                dotTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "ChargeDot",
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
                    a *= a;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
                dotTex.SetPixels32(px);
                dotTex.Apply(false, true);
                return dotTex;
            }
        }

        private static void ConfigureTransparent(Material m)
        {
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
    }
}
