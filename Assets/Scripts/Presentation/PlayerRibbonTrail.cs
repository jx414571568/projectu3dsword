using System.Collections.Generic;
using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 角色飘带（2026-11-26 手感升级）：替换占位 Scarf 方块的程序化布带。
    ///
    /// 数据流：锚点位置历史 → 按弧长摊开成节点链 → 逐节点阻尼跟随 → 双层线渲染。
    /// 移动时节点沿「玩家实际走过的路径」摊开（天然产生拖尾与甩动）；静止超过 restDelay 后
    /// 改为「贴背静置」姿态（沿朝向后方），避免历史残留把飘带钉在旧路线上。
    ///
    /// 时间语义：游戏时间（PresentationClock.Visual）——**受时停影响**，玩家不动时飘带与整个世界一起定格；
    /// 「是不是在动」用真实时间判定（事实与时间缩放无关）。
    /// 颜色纪律：中灰主体（深浅底都能读）+ 白热脊线（深色地面起辉）。
    ///
    /// ⚠ 引擎坑（Tuanjie 2022.3.62t18 实测）：同一 GameObject 连续第二次
    /// AddComponent&lt;LineRenderer&gt;() 会返回 null。因此两条线各自独立子物体，懒创建 + 自愈重建。
    /// </summary>
    public class PlayerRibbonTrail : MonoBehaviour
    {
        [Header("引用（空=自动找）")]
        [SerializeField] private PlayerController player;

        [Header("几何")]
        [Tooltip("节点数：越多越柔顺，16~24 合适")]
        [SerializeField, Range(6, 40)] private int nodeCount = 18;
        [Tooltip("飘带总长（世界单位）")]
        [SerializeField] private float ribbonLength = 1.7f;
        [Tooltip("找不到 Scarf 锚点时的兜底：高度（相对玩家中心）")]
        [SerializeField] private float fallbackAnchorHeight = 0.30f;
        [Tooltip("找不到 Scarf 锚点时的兜底：向身后偏移")]
        [SerializeField] private float fallbackAnchorBack = 0.45f;

        [Header("跟随手感")]
        [Tooltip("根部跟随刚度（越大越紧）")]
        [SerializeField] private float rootStiffness = 30f;
        [Tooltip("尖端跟随刚度（越小拖得越远）")]
        [SerializeField] private float tipStiffness = 8f;
        [Tooltip("静止多久后改为「向下垂落」静置姿态（秒，真实时间判定）")]
        [SerializeField] private float restDelay = 0.22f;
        [Tooltip("静置姿态的跟随刚度倍率（垂落要在世界冻结前完成）")]
        [SerializeField] private float restStiffnessScale = 2.5f;
        [Tooltip("静置姿态根部下俯角（度）：0=水平向后，90=竖直下垂")]
        [SerializeField] private float restRootPitch = 52f;
        [Tooltip("静置时布料触地高度（触地后沿地面铺开，不钻地）")]
        [SerializeField] private float restGroundY = 0.12f;
        [Tooltip("垂直下垂（每节点累计）")]
        [SerializeField] private float sagPerNode = 0.004f;
        [Tooltip("横向微摆振幅（让静止时也不死板）")]
        [SerializeField] private float waveAmplitude = 0.045f;
        [Tooltip("横向微摆频率")]
        [SerializeField] private float waveFrequency = 1.7f;

        [Header("外观")]
        [Tooltip("飘带根部宽度")]
        [SerializeField] private float bodyWidth = 0.30f;
        [Tooltip("尖端宽度 / 根部宽度")]
        [SerializeField, Range(0.02f, 0.6f)] private float tipWidthRatio = 0.10f;
        [Tooltip("主体色（中灰：深色 Cyber 地面与白地面都可读；纯黑在深色地面上会消失）")]
        [SerializeField] private Color bodyColor = new Color(0.38f, 0.38f, 0.42f, 1f);
        [Tooltip("白热脊线宽度")]
        [SerializeField] private float heatWidth = 0.085f;
        [Tooltip("高速白热尖端颜色（HDR 白）")]
        [SerializeField] private Color heatColor = new Color(2.0f, 2.0f, 2.05f, 1f);
        [Tooltip("白热开始的速度（世界单位/秒）")]
        [SerializeField] private float heatSpeed = 6f;
        [Tooltip("白热全开的速度")]
        [SerializeField] private float heatFullSpeed = 16f;

        [Header("占位")]
        [Tooltip("隐藏场景里静态的 Scarf 方块渲染（保留其变换作锚点）")]
        [SerializeField] private bool hidePlaceholderScarf = true;

        private Transform anchor;
        private MeshRenderer scarfRenderer;
        private LineRenderer body;
        private LineRenderer heat;
        private Material bodyMaterial;
        private Material heatMaterial;

        private readonly List<Vector3> history = new List<Vector3>(96);
        private Vector3[] nodes;
        private Vector3[] targets;
        private Vector3[] renderPoints;

        private Vector3 lastRootPos;
        private Vector3 lastHistoryRootPos;
        private float idleTimer;
        private float heatLevel;
        private float wavePhase;
        private Vector3 restDir = Vector3.back;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private float SegmentLength => Mathf.Max(0.02f, ribbonLength / Mathf.Max(1, nodeCount - 1));

        private void Awake()
        {
            nodes = new Vector3[Mathf.Max(2, nodeCount)];
            targets = new Vector3[nodes.Length];
            renderPoints = new Vector3[nodes.Length];
            BuildLines();
        }

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            ResolveAnchor();
            ResetChain();
        }

        private void OnDestroy()
        {
            if (bodyMaterial != null) Destroy(bodyMaterial);
            if (heatMaterial != null) Destroy(heatMaterial);
        }

        // ============================================================
        // 锚点
        // ============================================================

        private void ResolveAnchor()
        {
            if (anchor != null) return;
            Transform visual = transform.Find("Visual");
            if (visual != null)
            {
                anchor = visual.Find("Scarf");
                if (anchor != null && hidePlaceholderScarf && scarfRenderer == null)
                {
                    scarfRenderer = anchor.GetComponent<MeshRenderer>();
                    if (scarfRenderer != null) scarfRenderer.enabled = false;
                }
            }
        }

        private Vector3 AnchorWorld
        {
            get
            {
                if (anchor != null) return anchor.position;
                return transform.position
                       + Vector3.up * fallbackAnchorHeight
                       - transform.forward * fallbackAnchorBack;
            }
        }

        // ============================================================
        // 每帧
        // ============================================================

        private void LateUpdate()
        {
            if (player == null) { ResolveAnchor(); if (player == null) return; }
            if (anchor == null) ResolveAnchor();

            // 双时钟（2026-11-26 用户口径：飘带要受时停影响）：
            //   simDt = 游戏时间（PresentationClock.Visual，含 timeScale）→ 世界冻结时飘带完全定格；
            //   realDt = 真实时间，只用于「是否在动」的判定与速度估计（事实与时间缩放无关）。
            float realDt = Mathf.Clamp(PresentationClock.Unscaled, 0.0001f, 1f / 20f);
            float simDt = Mathf.Clamp(PresentationClock.Visual, 0f, 1f / 20f);

            Vector3 anchorPos = AnchorWorld;
            // 「是否在动」必须看角色根节点：锚点挂在 Visual 下，呼吸/起伏会持续微动，
            // 用锚点判定会让飘带永远进不了垂落姿态（2026-11-26 实测踩到）。
            Vector3 rootPos = transform.position;
            float moved = Vector3.Distance(rootPos, lastRootPos);
            float speed = moved / realDt;
            lastRootPos = rootPos;
            if (moved > 0.004f) idleTimer = 0f; else idleTimer += realDt;

            if (simDt <= 0.00001f) return; // 时停：飘带定格（不采样、不推进、不摆）

            // 历史采样：位置取锚点（跟随上半身），是否采样由根节点位移决定（滤掉呼吸抖动）
            if (history.Count == 0 || Vector3.Distance(rootPos, lastHistoryRootPos) > 0.02f)
            {
                history.Add(anchorPos);
                lastHistoryRootPos = rootPos;
                if (history.Count > 96) history.RemoveAt(0);
            }

            // 静置方向：在动=沿来路（历史）；静止=贴背
            Vector3 flatForward = transform.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.0001f) flatForward = Vector3.forward;
            flatForward.Normalize();
            Vector3 desiredRest = -flatForward;
            restDir = Vector3.Slerp(restDir, desiredRest, 1f - Mathf.Exp(-6f * simDt)).normalized;

            bool restMode = idleTimer > restDelay;

            BuildTargets(anchorPos, restMode, restDir);
            Simulate(anchorPos, simDt, restMode);
            wavePhase += simDt * waveFrequency;
            WritePositions(speed);

            // 白热强度：速度驱动；出刀（突进/流斩）直接拉满
            float heatTarget = Mathf.Clamp01((speed - heatSpeed) / Mathf.Max(0.01f, heatFullSpeed - heatSpeed));
            if (player.IsSkillActive) heatTarget = Mathf.Max(heatTarget, 0.85f);
            heatLevel = Mathf.Lerp(heatLevel, heatTarget, 1f - Mathf.Exp(-10f * simDt));
            ApplyHeat();
        }

        /// <summary>
        /// 目标节点位置：
        ///   移动中 → 按弧长摊到「历史路径」上（历史不够长沿 restDir 外推）；
        ///   静止   → 布料垂落姿态：从锚点出发方向由「向后」逐渐转为「向下」，触地后沿地面铺开。
        /// </summary>
        private void BuildTargets(Vector3 anchorPos, bool restMode, Vector3 dir)
        {
            targets[0] = anchorPos;

            if (restMode)
            {
                BuildRestTargets(anchorPos, dir);
                return;
            }

            float seg = SegmentLength;
            Vector3 cursor = anchorPos;
            int hi = history.Count - 1; // 最新端
            float remaining = seg;

            for (int i = 1; i < nodes.Length; i++)
            {
                while (remaining > 0.0001f && hi > 0)
                {
                    Vector3 next = history[hi - 1];
                    float d = Vector3.Distance(cursor, next);
                    if (d < 0.0001f) { hi--; continue; }
                    if (d >= remaining)
                    {
                        cursor = Vector3.Lerp(cursor, next, remaining / d);
                        remaining = 0f;
                    }
                    else
                    {
                        cursor = next;
                        remaining -= d;
                        hi--;
                    }
                }
                if (remaining > 0.0001f)
                {
                    cursor += dir * remaining;
                    remaining = 0f;
                }
                targets[i] = cursor;
                remaining = seg;
            }
        }

        /// <summary>
        /// 垂落静置姿态：从锚点出发方向由「斜下」逐渐转到「竖直下垂」，触地后沿地面铺开。
        /// 世界冻结时不会再有推进机会，所以启动/静止都必须能直接得到这个姿态。
        /// </summary>
        private void BuildRestTargets(Vector3 anchorPos, Vector3 dir)
        {
            float seg = SegmentLength;
            Vector3 cursor = anchorPos;
            targets[0] = cursor;
            for (int i = 1; i < nodes.Length; i++)
            {
                float t = i / (float)(nodes.Length - 1);
                float pitch = Mathf.Lerp(restRootPitch, 88f, t) * Mathf.Deg2Rad;
                Vector3 stepDir = (dir * Mathf.Cos(pitch) + Vector3.down * Mathf.Sin(pitch)).normalized;
                cursor += stepDir * seg;
                if (cursor.y < restGroundY)
                {
                    // 触地：剩余位移转成贴地铺开（不钻地、不堆成一坨）
                    float overshoot = restGroundY - cursor.y;
                    cursor.y = restGroundY;
                    cursor += dir * (overshoot * 0.85f);
                }
                targets[i] = cursor;
            }
        }

        /// <summary>
        /// 逐节点阻尼跟随（根部紧、尖端松）。静置姿态用更高刚度：
        /// 世界会在 0.8s 内收到静止，垂落必须在冻结前完成，否则会僵在半空。
        /// </summary>
        private void Simulate(Vector3 anchorPos, float dt, bool restMode)
        {
            int n = nodes.Length;
            nodes[0] = anchorPos;
            float scale = restMode ? restStiffnessScale : 1f;
            for (int i = 1; i < n; i++)
            {
                float f = i / (float)(n - 1);
                float stiffness = Mathf.Lerp(rootStiffness, tipStiffness, f) * scale;
                float k = 1f - Mathf.Exp(-stiffness * dt);
                nodes[i] = Vector3.Lerp(nodes[i], targets[i], k);
            }
        }

        private void WritePositions(float speed)
        {
            int n = nodes.Length;
            Vector3 side = Vector3.Cross(Vector3.up, restDir);
            if (side.sqrMagnitude < 0.0001f) side = Vector3.right;
            side.Normalize();

            float t = wavePhase;
            for (int i = 0; i < n; i++)
            {
                float f = i / (float)(n - 1);
                Vector3 p = nodes[i];
                p += side * (Mathf.Sin(t + f * 2.6f) * waveAmplitude * f);
                p += Vector3.down * (sagPerNode * i);
                if (p.y < 0.08f) p.y = 0.08f; // 不钻地
                renderPoints[i] = p;
            }

            if (body != null)
            {
                body.positionCount = n;
                body.SetPositions(renderPoints);
            }
            if (heat != null)
            {
                heat.positionCount = n;
                heat.SetPositions(renderPoints);
            }
        }

        private void ApplyHeat()
        {
            if (heat == null) return;
            // 2026-11-26 实测修正：本作关卡地面是 Cyber 深色，纯黑飘带在深色场景不可见——
            // 白热脊线改为「常驻」，静止时是一条低强度亮线（深色地面可读），
            // 移动/出刀时强度拉满（浅色地面也不会消失，仍有黑主体做剪影）。
            heat.enabled = true;
            float k = Mathf.Clamp01(0.35f + 1.25f * heatLevel);
            Color c = heatColor * k;
            c.a = Mathf.Clamp01(0.30f + 0.70f * Mathf.Max(heatLevel, 0.25f));
            heatMaterial.SetColor(BaseColorId, c);
            heat.widthMultiplier = heatWidth * (0.7f + 0.6f * heatLevel);
        }

        private void ResetChain()
        {
            history.Clear();
            Vector3 a = AnchorWorld;
            lastRootPos = transform.position;
            lastHistoryRootPos = lastRootPos;

            // 开局直接给「垂落」姿态：世界起始就可能是冻结的（待机 0x），
            // 不预置静置姿态的话飘带会僵在半空（用户反馈的「不动时抬起来」）。
            Vector3 flatBack = transform.forward;
            flatBack.y = 0f;
            if (flatBack.sqrMagnitude < 0.0001f) flatBack = Vector3.forward;
            flatBack = -flatBack.normalized;
            restDir = flatBack;

            BuildRestTargets(a, flatBack);
            for (int i = 0; i < nodes.Length; i++)
            {
                nodes[i] = targets[i];
                renderPoints[i] = targets[i];
            }
            wavePhase = 0f;
            WritePositions(0f);
            history.Add(a);
        }

        // ============================================================
        // 构建（独立子物体：规避同物体二次 AddComponent<LineRenderer> 返回 null）
        // ============================================================

        private void BuildLines()
        {
            body = CreateLine("RibbonBody", out bodyMaterial, BuildBodyMaterial());
            body.widthMultiplier = bodyWidth;
            body.widthCurve = TaperCurve();
            body.colorGradient = BodyGradient();
            body.numCapVertices = 2;
            body.numCornerVertices = 2;
            body.alignment = LineAlignment.View;

            heat = CreateLine("RibbonHeat", out heatMaterial, BuildHeatMaterial());
            heat.widthMultiplier = heatWidth;
            heat.widthCurve = TaperCurve();
            heat.colorGradient = HeatGradient();
            heat.alignment = LineAlignment.View;
        }

        private LineRenderer CreateLine(string childName, out Material mat, Material material)
        {
            GameObject host = new GameObject(childName);
            host.transform.SetParent(transform, false);
            LineRenderer lr = host.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 0;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = material;
            mat = material;
            return lr;
        }

        /// <summary>宽度剖面：根部粗、尖端细（沿折线长度归一化）。</summary>
        private AnimationCurve TaperCurve()
        {
            return new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.35f, 0.92f),
                new Keyframe(1f, tipWidthRatio));
        }

        private Gradient BodyGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(bodyColor, 0f),
                    new GradientColorKey(bodyColor, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(bodyColor.a, 0f),
                    new GradientAlphaKey(bodyColor.a * 0.96f, 0.55f),
                    new GradientAlphaKey(0.10f, 1f),
                });
            return g;
        }

        private Gradient HeatGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0.55f, 0f),
                    new GradientAlphaKey(0.75f, 0.55f),
                    new GradientAlphaKey(1f, 1f),
                });
            return g;
        }

        private Material BuildBodyMaterial()
        {
            // Sprites/Default 会乘顶点色（LineRenderer 的颜色梯度），且默认 ZWrite Off / 透明混合
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = "Ribbon_Body" };
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", bodyColor);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        private Material BuildHeatMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = "Ribbon_Heat" };
            ConfigureTransparent(m, additive: true);
            m.SetColor(BaseColorId, heatColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", heatColor);
            // 脊线必须画在黑色主体「之后」（同路径，靠渲染顺序叠上去）
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 1;
            return m;
        }

        private static void ConfigureTransparent(Material m, bool additive)
        {
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend",
                (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
    }
}
