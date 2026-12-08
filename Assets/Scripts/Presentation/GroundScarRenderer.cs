using System.Collections.Generic;
using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 地面刀痕：订阅定版斩击轨迹（SlashTraced Final），把折线投影到地面留下发光裂痕。
    /// 2026-11-29 重做（用户定稿）：
    /// - 宽度剖面：起点窄 → 斩击 2/3 处粗至真实斩切范围（= 武器刀光/斩击总宽 trailWidth）→ 收口；
    /// - 消散改为「数字乱码侵蚀」（GroundScarDigital）：乱码块从中心线向外、从两侧边缘向内、
    ///   从刀路两端与 2/3 最粗处同时推进，逐块吞掉刀痕；前沿有字符残片与亮沿，块熄灭 = 地面被修复；
    /// - 几何用**贴地网格条带**而不是 LineRenderer：LineAlignment.View 会把条带朝相机立起来，
    ///   俯视下有一半插进地板被深度裁掉（实测 0.4 只显示约 0.22）——贴地网格才能让宽度等于设定值；
    /// - 走游戏时间（PresentationClock.Visual）——时停中刀痕凝固（双时间轴美学）；
    /// - 宽度/寿命/乱码参数唯一编辑位置：VFXConfig「地面刀痕（数字乱码消散）」区块；
    ///   本组件只保留场景相关的贴地高度。
    /// </summary>
    public class GroundScarRenderer : MonoBehaviour
    {
        [Header("刀痕")]
        [Tooltip("特效参数源（空=内置兜底）；宽度/寿命/乱码参数都在 VFXConfig")]
        [SerializeField] private VFXConfig profile;
        [Tooltip("刀痕贴地高度（防 Z-fighting）")]
        [SerializeField] private float groundY = 0.03f;

        private const int MaxScars = 16;

        private static readonly int ScarColorId = Shader.PropertyToID("_ScarColor");
        private static readonly int GlitchColorId = Shader.PropertyToID("_GlitchColor");
        private static readonly int ErodeId = Shader.PropertyToID("_Erode");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int PeakUId = Shader.PropertyToID("_PeakU");
        private static readonly int CellUId = Shader.PropertyToID("_CellU");
        private static readonly int CellVId = Shader.PropertyToID("_CellV");
        private static readonly int GlitchAmountId = Shader.PropertyToID("_GlitchAmount");
        private static readonly int GlitchShiftId = Shader.PropertyToID("_GlitchShift");
        private static readonly int AspectId = Shader.PropertyToID("_Aspect");

        private sealed class Scar
        {
            public Mesh Mesh;
            public Material Mat;
            public GameObject Go;
            public float Timer;
            public float Life;
            public float DissolveStart;
            public Color BaseColor;
            public bool Digital;
        }

        private readonly List<Scar> scars = new List<Scar>(MaxScars);

        private void OnEnable() { EventBus.Subscribe<SlashTraced>(OnSlash); }
        private void OnDisable() { EventBus.Unsubscribe<SlashTraced>(OnSlash); }

        private void OnSlash(SlashTraced evt)
        {
            // 只落定版轨迹；dash/流斩的揭示帧不留痕（落痕随定版一次成型）
            if (!evt.Final || evt.Points == null || evt.Points.Count < 2) return;

            // 侧视关（M4）跳过地面刀痕：刀线在 XY 竖直面内，投影到地面会压成一条
            // 竖直刀痕甚至一个点——侧视下刀光本身（SlashTrailRenderer）已完整可见
            LevelDirector director = LevelDirector.Instance;
            if (director != null && director.Config != null
                && director.Config.cameraProfile != null
                && director.Config.cameraProfile.viewMode == CameraViewMode.SideView) return;

            // 刀痕沿用刀光本色（红武器→红痕，白武器→白痕）；三色纪律：不再强制偏青
            VFXConfig cfg = VFXConfig.Resolve(profile);
            Color c = evt.Color != default ? evt.Color * 0.75f : cfg.scarColor;
            Spawn(evt.Points, c, evt.TrailWidth, cfg);
        }

        private void Spawn(List<Vector3> points, Color color, float trailWidth, VFXConfig cfg)
        {
            // 上限控制：最老的刀痕先让位
            if (scars.Count >= MaxScars)
            {
                Scar oldest = scars[0];
                scars.RemoveAt(0);
                ReleaseScar(oldest);
            }

            GameObject go = new GameObject("GroundScar");
            go.transform.SetParent(transform, false);

            // 宽度剖面：起点窄 → 2/3 处粗至真实斩切范围 → 收口
            // evt.TrailWidth = 武器刀光/斩击总宽 → 刀痕最宽与刀光亮带同宽
            float maxWidth = trailWidth > 0f ? trailWidth : cfg.scarWidthMax;
            if (maxWidth <= 0f) maxWidth = 0.4f;
            AnimationCurve widths = BuildWidthCurve(cfg, maxWidth);

            bool digital = cfg.scarMaterial != null
                ? cfg.scarMaterial.shader != null && cfg.scarMaterial.shader.name == "Sword/GroundScarDigital"
                : Shader.Find("Sword/GroundScarDigital") != null;

            Material mat;
            if (digital)
            {
                Shader sh = cfg.scarMaterial != null
                    ? cfg.scarMaterial.shader
                    : Shader.Find("Sword/GroundScarDigital");
                mat = cfg.scarMaterial != null ? new Material(cfg.scarMaterial) : new Material(sh);
                mat.name = "GroundScar_Digital";
                mat.SetColor(ScarColorId, color);
                mat.SetColor(GlitchColorId, GlitchHot(color));
                mat.SetFloat(ErodeId, 0f);
                mat.SetFloat(SeedId, Random.value * 100f);
                mat.SetFloat(PeakUId, Mathf.Clamp(cfg.scarWidthPeak, 0.2f, 0.95f));
                mat.SetFloat(CellUId, Mathf.Max(4f, cfg.scarGlitchCellsAlong));
                mat.SetFloat(CellVId, Mathf.Max(1f, cfg.scarGlitchCellsAcross));
                mat.SetFloat(GlitchAmountId, Mathf.Max(0f, cfg.scarGlitchStrength));
                mat.SetFloat(GlitchShiftId, Mathf.Clamp(cfg.scarGlitchShift, 0f, 0.3f));
                // 数据格按长宽比归一：无论刀痕多长多宽，数字像素都接近正方形
                float pathLength = 0f;
                for (int i = 1; i < points.Count; i++)
                    pathLength += Vector3.Distance(points[i - 1], points[i]);
                mat.SetFloat(AspectId, pathLength / Mathf.Max(0.01f, maxWidth));
            }
            else
            {
                // 兜底：shader 未导入时退回旧的加色渐暗材质，保证永远可见
                mat = BuildFallbackMaterial();
                SetBaseColor(mat, color);
            }

            Mesh mesh = BuildRibbon(points, widths, groundY, transform.worldToLocalMatrix);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            float life = cfg.scarLifetime > 0f ? cfg.scarLifetime : 1.8f;
            scars.Add(new Scar
            {
                Mesh = mesh,
                Mat = mat,
                Go = go,
                Timer = life,
                Life = life,
                DissolveStart = Mathf.Clamp01(cfg.scarDissolveStart),
                BaseColor = color,
                Digital = digital,
            });
        }

        /// <summary>
        /// 沿刀路宽度剖面：起点窄 → 最粗处（默认 2/3）粗至真实斩切范围 → 刀头收口。
        /// 曲线横轴是沿刀路的归一化进度，纵轴是刀痕宽度（世界单位，全宽）。
        /// </summary>
        private static AnimationCurve BuildWidthCurve(VFXConfig cfg, float maxWidth)
        {
            float peak = Mathf.Clamp(cfg.scarWidthPeak, 0.2f, 0.95f);
            float start = Mathf.Clamp(cfg.scarWidthStart, 0.005f, maxWidth);
            float end = Mathf.Clamp(cfg.scarWidthEnd, 0.005f, maxWidth);

            var curve = new AnimationCurve(
                new Keyframe(0f, start),
                new Keyframe(peak, maxWidth),
                new Keyframe(1f, end));
            for (int i = 0; i < curve.length; i++)
                curve.SmoothTangents(i, 0.35f);
            curve.preWrapMode = WrapMode.ClampForever;
            curve.postWrapMode = WrapMode.ClampForever;
            return curve;
        }

        /// <summary>
        /// 贴地条带网格：顶点直接铺在 XZ 平面（宽度沿地面内法线），uv.x=沿刀路、uv.y=横截面，
        /// 与 GroundScarDigital 的坐标契约一致。任何刀向（含沿 Z 轴直斩）都不会退化。
        /// </summary>
        private static Mesh BuildRibbon(List<Vector3> raw, AnimationCurve widths, float y, Matrix4x4 toLocal)
        {
            // 按弧长细分：宽度曲线只在顶点求值，真实一刀 3 个点会漏掉 2/3 处的最粗值
            var points = new List<Vector3>(raw.Count * 4);
            SlashPathUtil.Subdivide(raw, points, 0.25f, 96);
            int n = points.Count;
            var cum = new float[n];
            for (int i = 1; i < n; i++)
            {
                Vector3 a = points[i - 1]; a.y = 0f;
                Vector3 b = points[i]; b.y = 0f;
                cum[i] = cum[i - 1] + Vector3.Distance(a, b);
            }
            float total = Mathf.Max(0.0001f, cum[n - 1]);

            var verts = new List<Vector3>(n * 2);
            var uvs = new List<Vector2>(n * 2);
            var tris = new List<int>((n - 1) * 6);

            for (int i = 0; i < n; i++)
            {
                Vector3 dir = i == 0 ? points[1] - points[0]
                    : i == n - 1 ? points[n - 1] - points[n - 2]
                    : points[i + 1] - points[i - 1];
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-8f) dir = Vector3.forward;
                dir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, dir); // 地面内法线（单位向量）

                float u = cum[i] / total;
                float half = Mathf.Max(0.001f, widths.Evaluate(u) * 0.5f);
                Vector3 p = new Vector3(points[i].x, y, points[i].z);
                verts.Add(toLocal.MultiplyPoint3x4(p - side * half));
                verts.Add(toLocal.MultiplyPoint3x4(p + side * half));
                uvs.Add(new Vector2(u, 0f));
                uvs.Add(new Vector2(u, 1f));

                if (i < n - 1)
                {
                    int b = i * 2;
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                    tris.Add(b + 1); tris.Add(b + 2); tris.Add(b + 3);
                }
            }

            var mesh = new Mesh { name = "GroundScarRibbon" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>乱码高光色：刀痕本色拉亮（白热残片），不引入青/粉。</summary>
        private static Color GlitchHot(Color c)
            => new Color(c.r * 1.8f + 0.18f, c.g * 1.8f + 0.18f, c.b * 1.8f + 0.18f, 1f);

        /// <summary>兜底材质：透明 + 加色（旧实现），仅当自定义 shader 缺失时使用。</summary>
        private static Material BuildFallbackMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "GroundScar_Fallback" };
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        private static void SetBaseColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            else if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        private void Update()
        {
            float dt = PresentationClock.Visual; // 游戏时间：时停中刀痕凝固
            for (int i = scars.Count - 1; i >= 0; i--)
            {
                Scar s = scars[i];
                if (s.Go == null) { ReleaseScar(s); scars.RemoveAt(i); continue; }

                s.Timer -= dt;
                float t = s.Life > 0f ? Mathf.Clamp01(1f - s.Timer / s.Life) : 1f;

                if (s.Digital)
                {
                    // 前段保持完好，后段进入数字乱码侵蚀；侵蚀在寿命 96% 前走完，收尾不留残块突灭
                    float p = s.DissolveStart >= 0.96f
                        ? 1f
                        : Mathf.InverseLerp(s.DissolveStart, 0.96f, t);
                    s.Mat.SetFloat(ErodeId, p);
                }
                else
                {
                    // 兜底路径：HDR 渐暗（宽度剖面保持不变，靠亮度消失）
                    float k = 1f - t;
                    SetBaseColor(s.Mat, s.BaseColor * (k * k));
                }

                if (s.Timer <= 0f)
                {
                    ReleaseScar(s);
                    scars.RemoveAt(i);
                }
            }
        }

        private void ReleaseScar(Scar scar)
        {
            if (scar.Mesh != null) Destroy(scar.Mesh);
            if (scar.Mat != null) Destroy(scar.Mat);
            if (scar.Go != null) Destroy(scar.Go);
        }

        private void OnDestroy()
        {
            // 宿主销毁时清理全部刀痕（网格/材质实例防泄漏）
            for (int i = 0; i < scars.Count; i++)
                ReleaseScar(scars[i]);
            scars.Clear();
        }
    }
}
