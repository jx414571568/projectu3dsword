using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 平面镜反射（2026-12-10，B 方向：深空荧光）。
    /// 参考 Ghostrunner 的 Cybervoid：地面的"数字感"主要来自镜面倒影，而不是网格线。
    ///
    /// 做法：每帧用一台镜像相机渲染半分辨率 RT，地面材质按**屏幕 UV** 采样。
    /// 因为镜面是水平面，镜像相机的投影与主相机一致，倒影落在同一屏幕位置，
    /// 所以直接用当前像素的屏幕坐标采样即可，无需反射矩阵。
    ///
    /// 约束：
    /// - 地面自身必须被镜像相机的 cullingMask 排除，否则会自我递归。
    /// - 本组件挂在需要反射的地面物体上（Renderer）。
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    [ExecuteAlways]
    public sealed class PlanarReflectionMirror : MonoBehaviour
    {
        [Tooltip("参与反射的层（务必排除地面自身所在层）")]
        [SerializeField] private LayerMask reflectLayers = ~0;

        [Tooltip("反射分辨率比例")]
        [SerializeField, Range(0.25f, 1f)] private float resolutionScale = 0.5f;

        [Tooltip("镜面高度（世界 Y），默认 0")]
        [SerializeField] private float planeHeight = 0f;

        private Camera mirrorCamera;
        private RenderTexture target;
        private Material material;

        private void Awake()
        {
            var renderer = GetComponent<Renderer>();
            // 运行时用材质实例（RT 不能落进资产）；编辑期用共享材质仅供预览，
            // 使用后必须把 _ReflectionTex 清掉再保存资产。
#if UNITY_EDITOR
            material = Application.isPlaying ? renderer.material : renderer.sharedMaterial;
#else
            material = renderer.material;
#endif

            var go = new GameObject("~PlanarReflectionCamera");
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(null, false);
            mirrorCamera = go.AddComponent<Camera>();
            mirrorCamera.enabled = false;
        }

        private void OnDisable()
        {
            if (target != null)
            {
                target.Release();
                SafeDestroy(target);
                target = null;
            }

            if (material != null) material.SetTexture("_ReflectionTex", null);

            if (mirrorCamera != null)
            {
                SafeDestroy(mirrorCamera.gameObject);
                mirrorCamera = null;
            }
        }

        /// <summary>编辑期也必须用 DestroyImmediate，否则 Unity 拒绝销毁并留下泄漏对象。</summary>
        private static void SafeDestroy(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void LateUpdate()
        {
            RenderReflection();
        }

        private void RenderReflection()
        {
            Camera main = Camera.main;
            if (main == null || mirrorCamera == null || material == null) return;

            int w = Mathf.Max(16, Mathf.RoundToInt(Screen.width * resolutionScale));
            int h = Mathf.Max(16, Mathf.RoundToInt(Screen.height * resolutionScale));
            if (target == null || target.width != w || target.height != h)
            {
                if (target != null) { target.Release(); SafeDestroy(target); }
                target = new RenderTexture(w, h, 16, RenderTextureFormat.Default)
                {
                    name = "~PlanarReflection",
                    hideFlags = HideFlags.DontSave,
                };
                target.Create();
            }

            // 镜像主相机：位置与朝向按水平面翻转
            Transform t = main.transform;
            Vector3 pos = t.position;
            pos.y = 2f * planeHeight - pos.y;

            Vector3 forward = t.forward;
            forward.y = -forward.y;
            Vector3 up = t.up;
            up.y = -up.y;

            mirrorCamera.CopyFrom(main);
            mirrorCamera.enabled = false;
            mirrorCamera.targetTexture = target;
            mirrorCamera.cullingMask = reflectLayers;
            // 关键：镜像相机不能渲染天空盒/背景，否则整片地面会被背景色染色
            mirrorCamera.clearFlags = CameraClearFlags.SolidColor;
            mirrorCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            mirrorCamera.transform.position = pos;
            mirrorCamera.transform.rotation = Quaternion.LookRotation(forward, up);
            mirrorCamera.Render();

            // 用镜像相机的视图投影矩阵把世界坐标投影到 RT 的 UV：
            // 这样采样与「屏幕 UV」无关，不受渲染缩放/截图尺寸影响。
            Matrix4x4 vp = mirrorCamera.projectionMatrix * mirrorCamera.worldToCameraMatrix;
            Shader.SetGlobalMatrix("_MirrorVP", vp);

            material.SetTexture("_ReflectionTex", target);
        }
    }
}
