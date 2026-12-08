using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 蓄力瞄准线（2026-11-26 手感升级）：蓄力期间把「这一刀够得着哪里」画给玩家看。
    ///
    /// 三层：
    ///   灰色流动虚线 = 满蓄最大射程（潜在范围）
    ///   墨黑实线     = 当前蓄力的实际射程（随蓄力由短变长，蓄满与虚线重合）
    ///   地面准星环   = 当前射程终点（蓄满时放大 + 脉动）
    ///
    /// 颜色纪律：环境是白色，白线在白天花板上不可读——瞄准线走墨色（与玩家剪影同一语汇）。
    /// 命中墙/箱子时按射线命中点截断，显示的就是真实可达距离。
    /// 时间语义：真实时间——蓄力中世界近静止，瞄准线必须跟手。
    /// ⚠ 同一 GameObject 只能挂一个 LineRenderer（引擎坑），三条线各自独立子物体。
    /// </summary>
    public class ChargeAimLine : MonoBehaviour
    {
        [Header("引用（空=自动找）")]
        [SerializeField] private PlayerController player;

        [Header("几何")]
        [Tooltip("射线起点从角色中心向前推出的距离（避开自身胶囊）")]
        [SerializeField] private float noseOffset = 0.45f;
        [Tooltip("射程下限（世界单位）：蓄力刚开始也要有一小截可读的线")]
        [SerializeField] private float minReach = 1.5f;
        [Tooltip("射程上限（防止异常武器数据把线拉出世界）")]
        [SerializeField] private float maxReach = 40f;
        [Tooltip("遮挡判定层（默认全部；Awake 会剔除 Player 层）")]
        [SerializeField] private LayerMask blockMask = ~0;

        [Header("显隐")]
        [SerializeField] private float fadeInTime = 0.09f;
        [SerializeField] private float fadeOutTime = 0.14f;

        [Header("外观")]
        [SerializeField] private float guideWidth = 0.024f;
        [SerializeField] private float fillWidth = 0.060f;
        [Tooltip("引导虚线色（中灰：深色地面与白地面都可读）")]
        [SerializeField] private Color guideColor = new Color(0.42f, 0.42f, 0.44f, 1f);
        [Tooltip("当前射程实线色（HDR 白：深色地面上起辉）")]
        [SerializeField] private Color inkColor = new Color(1.9f, 1.9f, 1.95f, 1f);
        [Tooltip("准星底色（中灰外圈，白地面可读）")]
        [SerializeField] private Color reticleBackColor = new Color(0.34f, 0.34f, 0.36f, 1f);
        [SerializeField] private float reticleBaseRadius = 0.20f;
        [SerializeField] private float reticleGrow = 0.16f;
        [Tooltip("虚线纹理每世界单位的重复次数")]
        [SerializeField] private float dashDensity = 1.6f;
        [Tooltip("虚线流动速度（每秒图案数）")]
        [SerializeField] private float dashScrollSpeed = 0.9f;

        private LineRenderer guide;
        private LineRenderer fill;
        private LineRenderer reticle;
        private LineRenderer reticleBack;
        private Material guideMat;
        private Material fillMat;
        private Material reticleMat;
        private Material reticleBackMat;

        private float alphaK;
        private float scroll;
        private Vector3[] ringPoints;
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");

        private void Awake()
        {
            int playerLayer = ProjectLayers.PlayerLayer;
            if (playerLayer >= 0) blockMask &= ~(1 << playerLayer);

            ringPoints = new Vector3[28];
            BuildGuide();
            BuildFill();
            BuildReticle();
            SetVisible(false);
        }

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (player == null) player = FindObjectOfType<PlayerController>();
        }

        private void OnDestroy()
        {
            if (guideMat != null) Destroy(guideMat);
            if (fillMat != null) Destroy(fillMat);
            if (reticleMat != null) Destroy(reticleMat);
        }

        private void LateUpdate()
        {
            float dt = Mathf.Clamp(PresentationClock.Unscaled, 0f, 0.1f);
            scroll += dt * dashScrollSpeed;

            bool charging = player != null
                            && player.CurrentBehavior == PlayerController.Behavior.Charging
                            && player.ChargeProgress > 0.001f;

            float target = charging ? 1f : 0f;
            float speed = target > alphaK ? 1f / Mathf.Max(0.01f, fadeInTime) : 1f / Mathf.Max(0.01f, fadeOutTime);
            alphaK = Mathf.MoveTowards(alphaK, target, dt * speed);

            if (alphaK <= 0.001f)
            {
                SetVisible(false);
                return;
            }

            SetVisible(true);
            float p = Mathf.Clamp01(player.ChargeProgress);

            Vector3 origin = player.transform.position + Vector3.up * player.AimHeightOffset;
            Vector3 dir = player.AimDirectionNow;
            if (dir.sqrMagnitude < 0.0001f) dir = player.transform.forward;
            origin += dir * noseOffset;

            // 满蓄最大射程（灰色引导线）与当前实际射程（墨色实线）
            float fullReach = EvaluateReach(1f);
            float nowReach = EvaluateReach(p);
            fullReach = BlockedDistance(origin, dir, fullReach);
            nowReach = Mathf.Min(BlockedDistance(origin, dir, nowReach), fullReach);

            DrawSegment(guide, origin, dir * fullReach);
            DrawSegment(fill, origin, dir * nowReach);

            // 虚线流动
            if (guideMat != null)
            {
                guideMat.SetTextureScale(MainTexId, new Vector2(fullReach * dashDensity, 1f));
                guideMat.SetTextureOffset(MainTexId, new Vector2(-scroll, 0f));
            }

            // 准星：当前射程终点投影到地面（灰外圈 + 白热内圈，深/浅底都读得出）
            Vector3 end = origin + dir * nowReach;
            float radius = reticleBaseRadius + reticleGrow * p;
            radius *= 1f + (p >= 0.999f ? 0.10f * Mathf.Sin(Time.unscaledTime * 12f) : 0f);
            Vector3 ringCenter = new Vector3(end.x, 0.045f, end.z);
            DrawGroundRing(reticleBack, ringCenter, radius * 1.20f);
            DrawGroundRing(reticle, ringCenter, radius);

            // 线宽随蓄力加粗；蓄满时再压一档强调
            if (fill != null) fill.widthMultiplier = fillWidth * (0.55f + 0.45f * p) * (p >= 0.999f ? 1.18f : 1f);
            if (guide != null) guide.widthMultiplier = guideWidth;

            // 颜色走材质（可 HDR → Bloom 起辉），顶点色只负责形状透明度
            ApplyAlpha(guideMat, alphaK, guideColor);
            ApplyAlpha(fillMat, alphaK, inkColor);
            ApplyAlpha(reticleMat, alphaK, inkColor);
            ApplyAlpha(reticleBackMat, alphaK, reticleBackColor);
        }

        private float EvaluateReach(float progress)
        {
            float reach = minReach;
            if (player != null && player.ChargeAction.IsUsable)
                reach = player.ChargeAction.EvaluateDistance(progress);
            return Mathf.Clamp(reach, minReach, maxReach);
        }

        /// <summary>沿射线找最近的实体遮挡，返回可用长度。</summary>
        private float BlockedDistance(Vector3 origin, Vector3 dir, float distance)
        {
            if (distance <= 0f) return 0f;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, distance, blockMask, QueryTriggerInteraction.Ignore))
                return Mathf.Max(0f, hit.distance - 0.05f);
            return distance;
        }

        private void DrawSegment(LineRenderer lr, Vector3 origin, Vector3 offset)
        {
            if (lr == null) return;
            if (offset.sqrMagnitude < 0.0001f)
            {
                lr.positionCount = 0;
                return;
            }
            lr.positionCount = 2;
            lr.SetPosition(0, origin);
            lr.SetPosition(1, origin + offset);
        }

        private void DrawGroundRing(LineRenderer lr, Vector3 center, float radius)
        {
            if (lr == null) return;
            int n = ringPoints.Length;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                ringPoints[i] = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            }
            lr.loop = true;
            lr.positionCount = n;
            lr.SetPositions(ringPoints);
        }

        /// <summary>顶点色只写一次（白色，透明度由材质统一控制；每帧重设会持续产生垃圾）。</summary>
        private void SetVertexColor(LineRenderer lr, Color color)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f),
                });
            lr.colorGradient = g;
        }

        private static void ApplyAlpha(Material m, float a, Color tint)
        {
            if (m == null) return;
            Color c = tint;
            c.a = Mathf.Clamp01(a);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        private void SetVisible(bool on)
        {
            if (guide != null) guide.enabled = on;
            if (fill != null) fill.enabled = on;
            if (reticle != null) reticle.enabled = on;
            if (reticleBack != null) reticleBack.enabled = on;
        }

        // ============================================================
        // 构建
        // ============================================================

        private void BuildGuide()
        {
            guide = CreateLine("AimGuide", out guideMat, BuildInkMaterial("AimGuideMat", true));
            guide.widthMultiplier = guideWidth;
            SetVertexColor(guide, guideColor);
        }

        private void BuildFill()
        {
            fill = CreateLine("AimFill", out fillMat, BuildInkMaterial("AimFillMat", false));
            fill.widthMultiplier = fillWidth;
            SetVertexColor(fill, inkColor);
        }

        private void BuildReticle()
        {
            reticleBack = CreateLine("AimReticleBack", out reticleBackMat, BuildInkMaterial("AimReticleBackMat", false));
            reticleBack.widthMultiplier = 0.024f;
            reticleBack.loop = true;
            reticleBack.numCornerVertices = 2;
            SetVertexColor(reticleBack, reticleBackColor);

            reticle = CreateLine("AimReticle", out reticleMat, BuildInkMaterial("AimReticleMat", false));
            reticle.widthMultiplier = 0.040f;
            reticle.loop = true;
            reticle.numCornerVertices = 2;
            SetVertexColor(reticle, inkColor);
        }

        private LineRenderer CreateLine(string childName, out Material mat, Material material)
        {
            GameObject host = new GameObject(childName);
            host.transform.SetParent(transform, false);
            LineRenderer lr = host.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 0;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Tile;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = material;
            mat = material;
            return lr;
        }

        private static Material BuildInkMaterial(string name, bool dashed)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = name };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", dashed ? DashTexture : Texture2D.whiteTexture);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", dashed ? DashTexture : Texture2D.whiteTexture);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        private static Texture2D dashTex;
        private static Texture2D DashTexture
        {
            get
            {
                if (dashTex != null) return dashTex;
                const int w = 32, h = 4;
                dashTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    name = "AimDash",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    // 一个周期里 55% 实、45% 空，边缘柔化
                    float d = Mathf.Clamp01(Mathf.Abs(Mathf.Repeat(u + 0.225f, 1f) - 0.5f) / 0.225f);
                    float a = 1f - Mathf.Clamp01((d - 0.82f) / 0.18f);
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
                dashTex.SetPixels32(px);
                dashTex.Apply(false, true);
                return dashTex;
            }
        }
    }
}
