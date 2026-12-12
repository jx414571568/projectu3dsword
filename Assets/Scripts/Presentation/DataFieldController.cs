using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 数据方块场控制器（2026-12-12 v4）：驱动 WireCube 的 4 级显示 LOD 与电子流闪烁。
    ///
    /// 分级（shader 内计算，取 max）：
    ///   · 稀疏：玩家 sparseRadius(10m) 内越近越多，但整体是**稀疏量级**（sparseStrength≈0.35）
    ///   · 标准：神龛附近**密集**（attnStrength≈1.0），越近越密
    ///   · 导航：**按到[玩家→神龛]路径的距离**决定密度（越近越密），navRadius 控制走廊半宽；navActive 渐隐
    /// 三者为 0 = 无。
    /// 闪烁 _DataTime 取自 TimeSystem.GameTime（时停冻结）；无 TimeSystem 回退编辑器时间。
    ///
    /// 编辑期本后台编辑器不稳定 tick ExecuteAlways 的 Update，故提供 ApplyNow() 供生成脚本显式调用。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class DataFieldController : MonoBehaviour
    {
        [Header("引用（留空自动查找）")]
        [SerializeField] private Transform player;
        [SerializeField] private Transform shrine;

        [Header("稀疏：玩家附近（量级压低）")]
        [SerializeField] private float sparseRadius = 10f;
        [SerializeField, Range(0f, 1f)] private float sparseStrength = 0.35f;

        [Header("标准：神龛注意力区（密集）")]
        [SerializeField] private float attnRadius = 7f;
        [SerializeField, Range(0f, 1f)] private float attnStrength = 1f;

        [Header("导航（按到路径距离的密度走廊）")]
        [SerializeField] private bool navActive = true;
        [SerializeField] private float navRadius = 3.5f;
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
        private static readonly int ID_LodOn = Shader.PropertyToID("_DataLodOn");
        private static readonly int ID_DataTime = Shader.PropertyToID("_DataTime");
        private static readonly int ID_NavAlpha = Shader.PropertyToID("_NavAlpha");

        private float navAlpha;

        public void SetNavActive(bool value) => navActive = value;

        private void OnEnable()
        {
            ResolveRefs();
            navAlpha = navActive ? 1f : 0f;
            ApplyNow();
        }

        private void OnDisable() => Shader.SetGlobalFloat(ID_NavAlpha, 0f);

        private void Update() => ApplyNow();

        /// <summary>一次性刷新全部全局参数（运行时每帧、编辑期由生成脚本显式调用）。</summary>
        public void ApplyNow()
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
            Shader.SetGlobalFloat(ID_LodOn, 1f);
            Shader.SetGlobalFloat(ID_DataTime, GameTime());

            float target = navActive ? 1f : 0f;
            float dt = Application.isPlaying ? Time.unscaledDeltaTime : 0.016f;
            navAlpha = Mathf.MoveTowards(navAlpha, target, Mathf.Max(0.01f, navFadeSpeed) * dt);
            Shader.SetGlobalFloat(ID_NavAlpha, navAlpha);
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
