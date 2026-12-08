using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 时停表现（界膜方案，v2）：流速 0 → 边缘荧光青灰底 + 鱼眼凸变拉伸；流速 1 → 完全正常，中心视野恒原色。
    /// 强度经全局 shader 参数 _TimeStopIntensity 驱动 TimeStopFisheyeFeature 的全屏 pass
    /// （材质与 Feature 已挂到 URP-HighFidelity-Renderer；美术参数在 TimeStopFisheye 材质上可调）。
    /// _TimeStopRealTime 用 unscaledTime：世界全灰凝固，界膜荧光仍流动——真实时间恒流的视觉宣言。
    /// Bloom 保留：荧光边缘被 Bloom 拾取成辉光。原全局去饱和方案（辨识弱、玩家也被灰掉）已移除。
    /// </summary>
    public class FlowFilterController : MonoBehaviour
    {
        [Tooltip("强度过渡速率（每秒，unscaled）：5 → 约 0.2s 切满/切空")]
        [SerializeField] private float lerpSpeed = 5f;
        [Tooltip("特效参数源（空=内置兜底）；Bloom 与进入冲击参数以 VFXConfig 为准")]
        [SerializeField] private VFXConfig vfxProfile;

        private Volume volume;
        private Bloom bloom;
        private VolumeProfile runtimeProfile;
        private float targetIntensity;
        private float currentIntensity;

        private static readonly int IntensityId = Shader.PropertyToID("_TimeStopIntensity");
        private static readonly int RealTimeId = Shader.PropertyToID("_TimeStopRealTime");

        private void Awake()
        {
            // 自愈：URP 相机数据组件缺失时补建，并打开 Post Processing——否则 Volume 后处理全部无效
            var camData = GetComponent<UniversalAdditionalCameraData>();
            if (camData == null) camData = gameObject.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;

            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            runtimeProfile = profile;

            // Bloom：HDR 辉光的来源（HDR 色 > 阈值即辉光——刀光/子弹/余烬/时停荧光共用）
            // 参数以 VFXConfig 为准：白环境 base 0.92 落在阈值下不泛雾，只有真正的 HDR 光源才 bloom
            // （2026-11-21 特效优化：原 0.85 会让白墙/白地板整体发糊，描边锐度被吃掉）
            VFXConfig pp = VFXConfig.Resolve(vfxProfile);
            bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(pp.bloomIntensity);
            bloom.threshold.Override(pp.bloomThreshold);

            volume.sharedProfile = profile;
            targetIntensity = 0f;
            currentIntensity = 0f;
            Shader.SetGlobalFloat(IntensityId, 0f);
        }

        private void OnEnable()
        {
            EventBus.Subscribe<FlowRateChanged>(OnFlowChanged);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<FlowRateChanged>(OnFlowChanged);
        }

        private void OnDestroy()
        {
            // Add<Bloom> 生成的 override 也是独立的运行时 Unity 对象，需逐项释放。
            if (volume != null)
            {
                volume.sharedProfile = null;
                Destroy(volume);
            }
            if (runtimeProfile == null) return;
            foreach (VolumeComponent component in runtimeProfile.components)
                if (component != null) Destroy(component);
            Destroy(runtimeProfile);
        }

        private void OnFlowChanged(FlowRateChanged evt)
        {
            // 流速 0（静止）→ 强度 1（界膜全开）；1（移动）→ 0（完全正常）；蓄力 0.1x → 0.9
            targetIntensity = 1f - Mathf.Clamp01(evt.FlowRate);
        }

        private void Update()
        {
            // unscaled：时停中（scaled 时间凝固）界膜的展开/收拢与呼吸依然流畅
            currentIntensity = Mathf.MoveTowards(currentIntensity, targetIntensity, lerpSpeed * PresentationClock.Unscaled);

            Shader.SetGlobalFloat(IntensityId, currentIntensity);
            Shader.SetGlobalFloat(RealTimeId, Time.unscaledTime);
        }
    }
}
