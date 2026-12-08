using System.Collections.Generic;
using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 刀光轨迹：订阅 SlashTraced，把一次斩击的完整折线（含反弹角点）画成一闪而过的刀光。
    /// 双层线：白热核心（HDR，Bloom 拾取发光）+ 外层宽晕（低强度、柔和）。
    /// 2026-11-21 修正（对齐原型）：材质改成「透明 + 加色」并按寿命整体淡出；
    /// 之前用不透明的 Unlit，整条刀光像一根灰色钢管贴在地上，且到点直接消失。
    /// ⚠ 引擎坑：同一 GameObject 连续第二次 AddComponent&lt;LineRenderer&gt;() 会返回 null
    /// （本 Tuanjie 2022.3.62t18 实测，Awake 与运行期均复现）。因此两条线各自挂在独立子物体上，
    /// 懒创建 + 自愈：字段丢失时自动重建。
    /// </summary>
    public class SlashTrailRenderer : MonoBehaviour
    {
        [SerializeField] private float lifeTime = 0.28f;
        [Tooltip("武器未给 trailWidth 时的兜底总宽（世界单位）")]
        [SerializeField] private float width = 0.32f;
        [Tooltip("特效参数源（空=内置兜底）；刀光默认色由 VFXConfig.slashColor 决定")]
        [SerializeField] private VFXConfig profile;
        // 三色纪律：战斗刀光是纯白热光，青色只留给时停界膜（武器数据可覆盖本值）
        [SerializeField] private Color color = new Color(1.7f, 1.7f, 1.7f);

        private LineRenderer core;
        private LineRenderer glow;
        private Material coreMaterial;
        private Material glowMaterial;
        private Color coreBase = Color.white;
        private Color glowBase = Color.white;
        private readonly List<Vector3> rawPoints = new List<Vector3>(32);
        private readonly List<Vector3> pathPoints = new List<Vector3>(96);
        private Vector3[] positionsBuffer = new Vector3[0];
        private float timer;
        private float activeLife;
        private bool holding;      // 揭示中（dash/流斩推进）：持续刷新不衰减
        private float holdSilence; // 距上一条揭示帧的时长（防异常中断后刀光永驻）

        // 武器 trailWidth = 刀光/斩击总宽：亮核铺满 100%（填 0.4 就是 0.4 的亮带），外晕 1.3× 做柔光
        private const float CoreWidthScale = 1f;
        private const float GlowWidthScale = 1.3f;

        private LineRenderer Core => EnsureChild(ref core, ref coreMaterial, "TrailCore",
            width * CoreWidthScale, width * CoreWidthScale * 0.25f);
        private LineRenderer Glow => EnsureChild(ref glow, ref glowMaterial, "TrailGlow",
            width * GlowWidthScale, width * GlowWidthScale * 0.9f);

        /// <summary>
        /// 刀光宽度剖面：起手细 → 66% 处最粗 → 刀头细。
        /// ★ 用户口径（2026-11-21）：「从细到粗再从粗到细，在靠近结束点 66% 的地方最粗」。
        /// LineRenderer 的 widthCurve 沿折线长度归一化，正好对应刀路进度。
        /// </summary>
        private static AnimationCurve widthCurve;
        private static AnimationCurve WidthCurve
        {
            get
            {
                if (widthCurve != null) return widthCurve;
                widthCurve = new AnimationCurve(
                    new Keyframe(0f, 0.18f),
                    new Keyframe(0.66f, 1f),
                    new Keyframe(1f, 0.08f));
                for (int i = 0; i < widthCurve.length; i++)
                    widthCurve.SmoothTangents(i, 0.4f);
                widthCurve.preWrapMode = WrapMode.ClampForever;
                widthCurve.postWrapMode = WrapMode.ClampForever;
                return widthCurve;
            }
        }

        private LineRenderer EnsureChild(ref LineRenderer field, ref Material ownedMaterial, string childName,
            float startW, float endW)
        {
            if (field == null)
            {
                if (ownedMaterial != null) Destroy(ownedMaterial);
                ownedMaterial = null;
                GameObject host = new GameObject(childName);
                host.transform.SetParent(transform, false);
                LineRenderer lr = host.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 0;
                lr.startWidth = startW;
                lr.endWidth = endW;
                // 宽度曲线：细 → 粗（靠近终点 66% 处最粗）→ 细
                lr.widthCurve = WidthCurve;
                lr.widthMultiplier = startW;
                lr.numCapVertices = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.textureMode = LineTextureMode.Stretch;
                lr.sharedMaterial = BuildTrailMaterial(childName == "TrailCore");
                ownedMaterial = lr.sharedMaterial;
                field = lr;
            }
            return field;
        }

        private static Material BuildTrailMaterial(bool additive)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = additive ? "SlashTrail_Core" : "SlashTrail_Glow" };

            // 透明 +（核心）加色：亮线叠在场景上发光，不再是一根不透明的灰条
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend",
                (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        private void OnEnable() { EventBus.Subscribe<SlashTraced>(OnSlash); }
        private void OnDisable() { EventBus.Unsubscribe<SlashTraced>(OnSlash); }

        private void OnSlash(SlashTraced evt)
        {
            if (evt.Points == null || evt.Points.Count < 2) return;
            // 同步复制，不持有发布者会复用的列表；随后按弧长细分——
            // LineRenderer 的 widthCurve 只在顶点求值，真实一刀 3 个点会漏掉 2/3 处的最粗值
            rawPoints.Clear();
            rawPoints.AddRange(evt.Points);
            SlashPathUtil.Subdivide(rawPoints, pathPoints, 0.25f, 96);
            int count = pathPoints.Count;
            if (positionsBuffer.Length != count) positionsBuffer = new Vector3[count];
            pathPoints.CopyTo(positionsBuffer);

            // 武器刀光表现参数（SlashTraced 携带；零值/默认色=旧数据等场景，退回序列化默认）
            Color c = evt.Color != default ? evt.Color : VFXConfig.Resolve(profile).slashColor;
            float w = evt.TrailWidth > 0f ? evt.TrailWidth : width;
            activeLife = evt.TrailLifetime > 0f ? evt.TrailLifetime : lifeTime;

            coreBase = new Color(c.r * 1.05f, c.g * 1.05f, c.b * 1.05f, 1f);
            glowBase = new Color(c.r * 0.10f + 0.04f, c.g * 0.10f + 0.04f, c.b * 0.10f + 0.04f, 1f);

            // 武器 trailWidth = 刀光/斩击总宽：亮核铺满，外晕略宽做柔光
            // （地面刀痕最宽同样取 trailWidth，两条特效的亮带宽度一一对应）
            Core.widthMultiplier = w * CoreWidthScale;
            Glow.widthMultiplier = w * GlowWidthScale;

            // 沿刀路的亮度梯度：起刀暗、刀头亮（加色材质下 RGB 就是强度）
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(coreBase.r * 0.25f, coreBase.g * 0.25f, coreBase.b * 0.25f), 0f),
                    new GradientColorKey(coreBase, 1f),
                },
                new[] { new GradientAlphaKey(0.35f, 0f), new GradientAlphaKey(1f, 1f) });
            Core.colorGradient = grad;
            Glow.colorGradient = grad;

            Core.positionCount = count;
            Core.SetPositions(positionsBuffer);
            Glow.positionCount = count;
            Glow.SetPositions(positionsBuffer);

            ApplyIntensity(1f);

            if (evt.Final)
            {
                // 定版：开始衰减
                holding = false;
                timer = activeLife;
            }
            else
            {
                // 揭示帧：持续刷新保持满亮，等待定版
                holding = true;
                holdSilence = 0f;
            }
        }

        private void ApplyIntensity(float k)
        {
            k = Mathf.Clamp01(k);
            if (coreMaterial != null) SetBaseColor(coreMaterial, coreBase * k);
            if (glowMaterial != null) SetBaseColor(glowMaterial, glowBase * k);
        }

        private static void SetBaseColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            else if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        private void Update()
        {
            if (holding)
            {
                // 兜底：揭示流中断（取消/异常）却没等到定版 → 0.35s 后自动开始衰减
                holdSilence += PresentationClock.Unscaled;
                if (holdSilence > 0.35f)
                {
                    holding = false;
                    timer = activeLife;
                }
                return;
            }
            if (timer <= 0f) return;
            timer -= PresentationClock.Unscaled;
            float k = activeLife > 0f ? Mathf.Clamp01(timer / activeLife) : 0f;
            ApplyIntensity(k * k);
            if (timer <= 0f)
            {
                if (core != null) core.positionCount = 0;
                if (glow != null) glow.positionCount = 0;
            }
        }

        private void OnDestroy()
        {
            if (coreMaterial != null) Destroy(coreMaterial);
            if (glowMaterial != null) Destroy(glowMaterial);
        }
    }
}
