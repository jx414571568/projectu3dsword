using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 数据方块场控制器（2026-12-12 v6）：驱动 WireCube 的 4 级显示 LOD 与电子流闪烁。
    /// 分级（shader 内取 max）：稀疏=玩家附近(稀疏量级) / 标准=神龛附近(密集) / 导航=到[玩家→神龛]路径的距离密度；全 0=无。
    /// 闪烁 _DataTime=TimeSystem.GameTime（时停冻结），无 TimeSystem 回退编辑器时间。
    ///
    /// 关键：每块方块的 _Rnd（密度阈值）存在 MaterialPropertyBlock 里，而 MPB **不会被序列化**，
    /// 场景保存/重载会丢（回落材质默认 0.5 → 稀疏块被挡掉）。故本组件在 OnEnable 里按子物体序号
    /// 确定性地重刷每块 _Rnd（序号稳定），确保每次加载都恢复。
    /// 导航密度的独立调节用 navStrength（只作用于导航项，不影响稀疏/标准）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class DataFieldController : MonoBehaviour
    {
        [Header("引用（留空自动查找）")]
        [SerializeField] private Transform player;
        [SerializeField] private Transform shrine;

        [Header("稀疏：玩家附近（量级压低）")]
        [SerializeField] private float sparseRadius = 4.2f;
        [SerializeField, Range(0f, 1f)] private float sparseStrength = 0.35f;

        [Header("标准：神龛注意力区（密集）")]
        [SerializeField] private float attnRadius = 7f;
        [SerializeField, Range(0f, 1f)] private float attnStrength = 1f;

        [Header("导航（按到路径距离的密度走廊）")]
        [SerializeField] private bool navActive = true;
        [SerializeField] private float navRadius = 0.5f;
        [SerializeField, Range(0f, 1f)] private float navStrength = 0.5f;
        [SerializeField] private float navFadeSpeed = 2.5f;

        private static readonly int ID_PlayerPos = Shader.PropertyToID("_DataPlayerPos");
        private static readonly int ID_SparseR = Shader.PropertyToID("_DataSparseRadius");
        private static readonly int ID_SparseS = Shader.PropertyToID("_DataSparseStrength");
        private static readonly int ID_AttnPos = Shader.PropertyToID("_DataAttnPos");
        private static readonly int ID_AttnR = Shader.PropertyToID("_DataAttnRadius");
        private static readonly int ID_AttnS = Shader.PropertyToID("_DataAttnStrength");
        private static readonly int ID_NavFrom = Shader.PropertyToID("_DataNavFrom");
        private static readonly int ID_NavTo = Shader.PropertyToID("_DataNavTo");
        private static readonly int ID_NavR = Shader.PropertyToID("_DataNavRadius");
        private static readonly int ID_NavS = Shader.PropertyToID("_DataNavStrength");
        private static readonly int ID_LodOn = Shader.PropertyToID("_DataLodOn");
        private static readonly int ID_DataTime = Shader.PropertyToID("_DataTime");
        private static readonly int ID_NavAlpha = Shader.PropertyToID("_NavAlpha");
        private static readonly int ID_Rnd = Shader.PropertyToID("_Rnd");

        private float navAlpha;
        private MeshRenderer[] cubeRenderers;
        private MaterialPropertyBlock mpb;

        public void SetNavActive(bool value) => navActive = value;

        private void OnEnable()
        {
            ResolveRefs();
            CacheCubes();
            ApplyPerCubeRnd();
            navAlpha = navActive ? 1f : 0f;
            ApplyGlobals();
        }

        private void OnDisable() => Shader.SetGlobalFloat(ID_NavAlpha, 0f);

        private void Update() => ApplyGlobals();

        /// <summary>编辑期显式刷新（本后台编辑器 ExecuteAlways 的 Update 不 tick）：重刷每块 _Rnd + 全局。</summary>
        public void ApplyNow()
        {
            cubeRenderers = null;
            CacheCubes();
            ApplyPerCubeRnd();
            ApplyGlobals();
        }

        private void CacheCubes()
        {
            if (cubeRenderers != null) return;
            var list = new System.Collections.Generic.List<MeshRenderer>();
            foreach (Transform c in transform)
            {
                if (c.name == "NavFlow") continue;
                var mr = c.GetComponent<MeshRenderer>();
                if (mr != null) list.Add(mr);
            }
            cubeRenderers = list.ToArray();
        }

        /// <summary>按子物体序号确定性重刷每块 _Rnd（MPB 不序列化，需每次加载恢复）。</summary>
        private void ApplyPerCubeRnd()
        {
            if (cubeRenderers == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            for (int i = 0; i < cubeRenderers.Length; i++)
            {
                var mr = cubeRenderers[i];
                if (mr == null) continue;
                mr.GetPropertyBlock(mpb);
                mpb.SetFloat(ID_Rnd, Hash(i));
                mr.SetPropertyBlock(mpb);
            }
        }

        private static float Hash(int i)
        {
            float v = Mathf.Sin((i + 1) * 12.9898f) * 43758.5453f;
            return v - Mathf.Floor(v);
        }

        private void ApplyGlobals()
        {
            ResolveRefs();

            Vector3 pPos = player != null ? player.position : new Vector3(0f, 0f, -6f);
            Vector3 sPos = shrine != null ? shrine.position : new Vector3(0f, 0f, 9.6f);

            Shader.SetGlobalVector(ID_PlayerPos, pPos);
            Shader.SetGlobalFloat(ID_SparseR, Mathf.Max(0.01f, sparseRadius));
            Shader.SetGlobalFloat(ID_SparseS, Mathf.Clamp01(sparseStrength));
            Shader.SetGlobalVector(ID_AttnPos, sPos);
            Shader.SetGlobalFloat(ID_AttnR, Mathf.Max(0.01f, attnRadius));
            Shader.SetGlobalFloat(ID_AttnS, Mathf.Clamp01(attnStrength));
            Shader.SetGlobalVector(ID_NavFrom, pPos);
            Shader.SetGlobalVector(ID_NavTo, sPos);
            Shader.SetGlobalFloat(ID_NavR, Mathf.Max(0.01f, navRadius));
            Shader.SetGlobalFloat(ID_NavS, Mathf.Clamp01(navStrength));
            Shader.SetGlobalFloat(ID_LodOn, 1f);
            Shader.SetGlobalFloat(ID_DataTime, GameTime());

            // 回放时不展示导航条（ReplayDirector.IsReplaying）
            bool replaying = ReplayDirector.IsReplaying;
            float target = (navActive && !replaying) ? 1f : 0f;
            float dt = Application.isPlaying ? Time.unscaledDeltaTime : 0.016f;
            navAlpha = Mathf.MoveTowards(navAlpha, target, Mathf.Max(0.01f, navFadeSpeed) * dt);
            Shader.SetGlobalFloat(ID_NavAlpha, replaying ? 0f : navAlpha);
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
                var col = GameObject.Find("coreColumn");
                if (col != null) shrine = col.transform;
                else
                {
                    var cg = GameObject.Find("CoreGlow");
                    shrine = cg != null ? cg.transform : GameObject.Find("Core")?.transform;
                }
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
