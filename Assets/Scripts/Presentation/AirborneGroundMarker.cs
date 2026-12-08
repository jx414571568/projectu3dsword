using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 浮空单位的地面投影标识（2026-11-26 用户需求）：一根竖直细线从本体下沿连到正下方地面，
    /// 地面再画一个小环，标出「它正下方落在哪」。俯视角下用来读悬浮高度与落点。
    /// 纯表现：不参与判定、不进回放；unscaled 更新，时停中也稳定跟随。
    /// ⚠ 团结引擎坑：同一 GameObject 连续第二次 AddComponent&lt;LineRenderer&gt;() 返回 null——
    /// 竖线与圆环各自挂在独立子物体上，懒创建 + 自愈。
    /// </summary>
    [DisallowMultipleComponent]
    public class AirborneGroundMarker : MonoBehaviour
    {
        [Tooltip("地面探测层（默认全层；Awake 自动排除碎块/子弹层）")]
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private float beamWidth = 0.02f;
        [SerializeField] private float ringWidth = 0.024f;
        [SerializeField] private float ringRadius = 0.42f;
        [SerializeField, Range(8, 48)] private int ringSegments = 24;
        [Tooltip("标识颜色（半透明白灰；亮底/暗底都可读）")]
        [SerializeField] private Color color = new Color(0.74f, 0.80f, 0.88f, 0.34f);
        [Tooltip("本体下沿相对根节点的竖直偏移（0=自动从渲染器包围盒取一次）")]
        [SerializeField] private float bodyBottomOffset = 0f;

        private LineRenderer beam;
        private LineRenderer ring;
        private Material markerMaterial;
        private float cachedBottom;
        private bool bottomCached;
        private static readonly RaycastHit[] hitBuffer = new RaycastHit[8];

        private void Awake()
        {
            // 碎块/子弹不是「地面」，否则悬浮在碎块堆上时投影会乱跳
            int debris = ProjectLayers.DebrisLayer;
            if (debris >= 0) groundMask &= ~(1 << debris);
            int proj = ProjectLayers.ProjectileLayer;
            if (proj >= 0) groundMask &= ~(1 << proj);
            int playerProj = ProjectLayers.PlayerProjectileLayer;
            if (playerProj >= 0) groundMask &= ~(1 << playerProj);
        }

        private void LateUpdate()
        {
            Vector3 p = transform.position;

            // 正下方地面（取最高的非自身命中面；悬在箱子上就落在箱顶）
            float groundY = float.NaN;
            Vector3 origin = new Vector3(p.x, p.y + 0.5f, p.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, hitBuffer, 60f,
                groundMask, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                Collider hit = hitBuffer[i].collider;
                if (hit == null || hit.transform.IsChildOf(transform)) continue;
                if (hitBuffer[i].point.y > best) { best = hitBuffer[i].point.y; groundY = best; }
            }

            if (float.IsNaN(groundY))
            {
                Hide();
                return;
            }

            float bottom = p.y + BottomOffset();
            if (bottom <= groundY + 0.02f) { Hide(); return; } // 贴地单位不需要标识

            LineRenderer b = EnsureBeam();
            if (b != null)
            {
                b.enabled = true;
                b.positionCount = 2;
                b.SetPosition(0, new Vector3(p.x, bottom, p.z));
                b.SetPosition(1, new Vector3(p.x, groundY + 0.01f, p.z));
            }

            LineRenderer r = EnsureRing();
            if (r != null)
            {
                r.enabled = true;
                r.positionCount = ringSegments + 1;
                float y = groundY + 0.015f;
                for (int i = 0; i <= ringSegments; i++)
                {
                    float a = i / (float)ringSegments * Mathf.PI * 2f;
                    r.SetPosition(i, new Vector3(p.x + Mathf.Cos(a) * ringRadius, y, p.z + Mathf.Sin(a) * ringRadius));
                }
            }
        }

        private float BottomOffset()
        {
            if (bodyBottomOffset != 0f) return bodyBottomOffset;
            if (bottomCached) return cachedBottom;
            bool first = true;
            Bounds b = default;
            foreach (var rend in GetComponentsInChildren<Renderer>(true))
            {
                if (rend == null || rend is LineRenderer) continue;
                if (first) { b = rend.bounds; first = false; }
                else b.Encapsulate(rend.bounds);
            }
            cachedBottom = first ? -0.27f : b.min.y - transform.position.y;
            bottomCached = true;
            return cachedBottom;
        }

        private void Hide()
        {
            if (beam != null) beam.enabled = false;
            if (ring != null) ring.enabled = false;
        }

        private LineRenderer EnsureBeam()
        {
            if (beam != null) return beam;
            beam = CreateLine("Marker_Beam", beamWidth);
            if (beam != null) beam.numCapVertices = 2;
            return beam;
        }

        private LineRenderer EnsureRing()
        {
            if (ring != null) return ring;
            ring = CreateLine("Marker_Ring", ringWidth);
            return ring;
        }

        private LineRenderer CreateLine(string childName, float width)
        {
            GameObject host = new GameObject(childName);
            host.transform.SetParent(transform, false);
            LineRenderer lr = host.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 0;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.loop = false;
            lr.alignment = LineAlignment.View; // 俯视角下始终可见（TransformZ 会侧对相机）
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.textureMode = LineTextureMode.Stretch;
            lr.sharedMaterial = MarkerMaterial();
            return lr;
        }

        private Material MarkerMaterial()
        {
            if (markerMaterial != null) return markerMaterial;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "AirborneGroundMarker" };
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            markerMaterial = m;
            return m;
        }

        private void OnDestroy()
        {
            if (markerMaterial != null) Destroy(markerMaterial);
        }
    }
}
