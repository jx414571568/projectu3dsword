using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 数据方块场控制器（2026-12-12）：驱动 WireCube 的 4 级显示 LOD 与电子流闪烁。
    ///
    /// 分级（shader 内计算）：
    ///   · 稀疏：玩家 _DataSparseRadius(10m) 内越近越密 → 远至半径外为「无」
    ///   · 标准：神龛附近越近越密（注意力引导区）
    ///   · 稀疏与标准取 max；两者都为 0 = 无
    ///   · 导航（_LodMode=1）：与稀疏/标准无关，按 navActive 渐显/渐隐
    /// 闪烁 _DataTime 取自 TimeSystem.GameTime（时停冻结）；无 TimeSystem 回退编辑器时间。
    ///
    /// 注意：本后台编辑器在编辑期不会稳定 tick ExecuteAlways 的 Update，
    /// 所以另提供 ApplyNow() 供编辑期一次性刷新（生成脚本里调用）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class DataFieldController : MonoBehaviour
    {
        [Header("引用（留空自动查找）")]
        [SerializeField] private Transform player;
        [SerializeField] private Transform shrine;

        [Header("稀疏：玩家附近")]
        [SerializeField] private float sparseRadius = 10f;

        [Header("标准：神龛注意力区")]
        [SerializeField] private float attnRadius = 7f;
        [SerializeField, Range(0f, 1f)] private float attnStrength = 1f;

        [Header("导航条")]
        [SerializeField] private bool navActive = true;
        [SerializeField] private float navFadeSpeed = 2.5f;
        [SerializeField] private int navSegments = 20;
        [SerializeField] private float navTMin = 0.08f;
        [SerializeField] private float navTMax = 0.92f;
        [SerializeField] private Vector3 navSegSize = new Vector3(1.5f, 0.22f, 1f);
        [SerializeField] private float navSegScale = 0.5f;
        [SerializeField] private float navHoverY = 0.75f;

        private static readonly int ID_PlayerPos = Shader.PropertyToID("_DataPlayerPos");
        private static readonly int ID_SparseR = Shader.PropertyToID("_DataSparseRadius");
        private static readonly int ID_AttnPos = Shader.PropertyToID("_DataAttnPos");
        private static readonly int ID_AttnR = Shader.PropertyToID("_DataAttnRadius");
        private static readonly int ID_AttnS = Shader.PropertyToID("_DataAttnStrength");
        private static readonly int ID_LodOn = Shader.PropertyToID("_DataLodOn");
        private static readonly int ID_DataTime = Shader.PropertyToID("_DataTime");
        private static readonly int ID_NavAlpha = Shader.PropertyToID("_NavAlpha");

        private Transform navRoot;
        private Transform[] navSegs;
        private float navAlpha;

        public void SetNavActive(bool value) => navActive = value;

        private void OnEnable()
        {
            ResolveRefs();
            EnsureNav();
            navAlpha = navActive ? 1f : 0f;
            ApplyNow();
        }

        private void OnDisable()
        {
            Shader.SetGlobalFloat(ID_NavAlpha, 0f);
        }

        private void Update() => ApplyNow();

        /// <summary>一次性刷新全部全局参数与导航条（运行时每帧、编辑期由生成脚本显式调用）。</summary>
        public void ApplyNow()
        {
            ResolveRefs();

            Vector3 pPos = player != null ? player.position : new Vector3(0f, 0f, -6f);
            Vector3 sPos = shrine != null ? shrine.position : new Vector3(0f, 0f, 9.6f);

            Shader.SetGlobalVector(ID_PlayerPos, pPos);
            Shader.SetGlobalFloat(ID_SparseR, Mathf.Max(0.01f, sparseRadius));
            Shader.SetGlobalVector(ID_AttnPos, sPos);
            Shader.SetGlobalFloat(ID_AttnR, Mathf.Max(0.01f, attnRadius));
            Shader.SetGlobalFloat(ID_AttnS, attnStrength);
            Shader.SetGlobalFloat(ID_LodOn, 1f);
            Shader.SetGlobalFloat(ID_DataTime, GameTime());

            float target = navActive ? 1f : 0f;
            float dt = Application.isPlaying ? Time.unscaledDeltaTime : 0.016f;
            navAlpha = Mathf.MoveTowards(navAlpha, target, Mathf.Max(0.01f, navFadeSpeed) * dt);
            Shader.SetGlobalFloat(ID_NavAlpha, navAlpha);

            UpdateNavSegments(pPos, sPos);
        }

        private void ResolveRefs()
        {
            if (player == null)
            {
                var y = GameObject.Find("Yuka_mecanim");
                if (y != null) player = y.transform;
            }
            if (shrine == null)
            {
                // 神龛 = 核心光柱（coreColumn 在 z=9.6）；退而求其次用 CoreGlow/Core
                var col = GameObject.Find("coreColumn");
                if (col != null) shrine = col.transform;
                else
                {
                    var cg = GameObject.Find("CoreGlow");
                    shrine = cg != null ? cg.transform : GameObject.Find("Core")?.transform;
                }
            }
        }

        private void EnsureNav()
        {
            if (navRoot != null) return;
            navRoot = transform.Find("NavFlow");
            if (navRoot == null)
            {
                var g = new GameObject("NavFlow") { hideFlags = HideFlags.DontSave };
                g.transform.SetParent(transform, false);
                navRoot = g.transform;
            }

            var shader = Shader.Find("Sword/WireCube");
            var mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            if (shader == null || mesh == null) return;

            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            mat.SetFloat("_LodMode", 1f);
            mat.SetFloat("_FlowAmp", 0.65f);
            mat.SetFloat("_FlowSpeed", 4f);
            mat.SetFloat("_FlowScale", 3.2f);
            mat.SetFloat("_EdgeIntensity", 0.95f);
            mat.SetColor("_EdgeCol", new Color(0.55f, 0.92f, 1.18f, 1f));
            mat.SetFloat("_FaceAlpha", 0f);

            int n = Mathf.Max(1, navSegments);
            navSegs = new Transform[n];
            for (int i = 0; i < n; i++)
            {
                var go = new GameObject("navSeg" + i) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(navRoot, false);
                go.transform.localScale = navSegSize * navSegScale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                navSegs[i] = go.transform;
            }
        }

        private void UpdateNavSegments(Vector3 pPos, Vector3 sPos)
        {
            if (navSegs == null) return;
            Vector3 a = new Vector3(pPos.x, navHoverY, pPos.z);
            Vector3 b = new Vector3(sPos.x, navHoverY, sPos.z);
            Vector3 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.01f) return;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z).normalized;
            float yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;

            int n = navSegs.Length;
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Lerp(navTMin, navTMax, n <= 1 ? 0f : (float)i / (n - 1));
                var seg = navSegs[i];
                if (seg == null) continue;
                seg.position = Vector3.Lerp(a, b, t);
                seg.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        private float GameTime()
        {
            if (Sword.Core.TimeSystem.TryGet(out var ts) && Application.isPlaying)
                return ts.GameTime;
#if UNITY_EDITOR
            return Application.isPlaying ? Time.time : (float)UnityEditor.EditorApplication.timeSinceStartup;
#else
            return Time.time;
#endif
        }
    }
}
