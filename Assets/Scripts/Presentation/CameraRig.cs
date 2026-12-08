using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 正式运镜相机（战斗与回放共用）：
    /// - 旋转锁死（按 offset 计算的固定姿态，每帧强制写回——杜绝旋转漂移/还原异常）
    /// - 位置 = 滞后锚点 lagPoint + offset：SmoothDamp 限速追赶玩家——
    ///   正常移动（8u/s）一定追得上；dash 突进（60~90u/s）短暂甩开，凸显移速
    /// - 硬边界：玩家偏离锚点超过屏幕内切半径 × maxLagFactor（默认 0.5）即被拉回
    ///   ——连续斩击也保证玩家始终在「边缘到中心距离的 1/2」之内，绝不出画
    /// - 跟随平面随相机档案切换（M4）：俯视跟随 XZ（剥 Y）、侧视跟随 XY（剥 Z）
    /// - 回放期间同样走本跟随逻辑（ReplayDirector 用轨道驱动玩家本体，相机自然跟随）
    /// - 震屏（真实时间衰减）。
    /// </summary>
    public class CameraRig : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 offset = new Vector3(0f, 16f, -9f);
        [Tooltip("追赶平滑时间（真实秒）：越小越跟手。⚠ 与旧版字段名不同：旧场景的 smoothTime=10 残值不再生效")]
        [SerializeField] private float followSmoothTime = 0.08f;
        [Tooltip("追赶最大速度：必须高于玩家正常移速（能追上），低于 dash 突进速度（保留速度感）")]
        [SerializeField] private float followMaxSpeed = 24f;
        [Tooltip("玩家偏离画面中心的最大比例（屏幕内切半径的倍率）；0.5 = 边缘到中心的一半")]
        [Range(0.1f, 1f)]
        [SerializeField] private float maxLagFactor = 0.5f;

        /// <summary>跟随平面（由相机档案经 ApplyProfile 设置；默认俯视）。</summary>
        private CameraViewMode followMode = CameraViewMode.TopDown;

        private Vector3 lagPoint;          // 滞后锚点（相机跟随的目标点）
        private Vector3 lagVelocity;
        private Quaternion lockedRotation; // 锁死的固定姿态
        private bool lockedReady;
        private bool lagSnapped;
        private Camera cam;

        // ---- 震屏（真实时间衰减） ----
        private float shakeAmp;
        public void AddShake(float amplitude) { shakeAmp = Mathf.Max(shakeAmp, amplitude); }

        // ---- 推镜（真实时间衰减）：命中/击杀时瞬间压近，0.2s 内回到基准 ----
        // 与震屏一样走 unscaled：时停/顿帧中也会播完，不会永久卡在放大状态。
        private float zoomPunch;
        private float baseFov = 60f;
        private float baseOrthoSize = 10f;
        private bool baseCaptured;
        private const float ZoomPunchAmount = 0.14f; // 最大压缩 14%：够读，不晕
        public void AddZoom(float amount) => zoomPunch = Mathf.Max(zoomPunch, Mathf.Clamp01(amount));

        /// <summary>
        /// 应用关卡相机档案（M4；CameraProfileApplier 场景启动时调用）：
        /// 相机参数（offset/FOV/正交）+ 跟随平面一次写入；锚点重新吸附避免开场滑移。
        /// </summary>
        public void ApplyProfile(CameraProfile profile)
        {
            if (profile == null) return;
            offset = profile.offset;
            followMode = profile.viewMode;
            lockedReady = false; // 按新 offset 重算锁死姿态
            lagSnapped = false;  // 锚点重新吸附
            if (cam == null) cam = GetComponent<Camera>();
            if (cam != null)
            {
                cam.orthographic = profile.orthographic;
                if (profile.orthographic) cam.orthographicSize = profile.orthographicSize;
                else cam.fieldOfView = profile.fieldOfView;
                baseFov = profile.fieldOfView;
                baseOrthoSize = profile.orthographicSize;
                baseCaptured = true;
            }
        }

        private void CaptureBaseLens()
        {
            if (baseCaptured) return;
            if (cam == null) cam = GetComponent<Camera>();
            if (cam == null) return;
            baseFov = cam.fieldOfView > 0.01f ? cam.fieldOfView : 60f;
            baseOrthoSize = cam.orthographicSize > 0.01f ? cam.orthographicSize : 10f;
            baseCaptured = true;
        }

        private void LateUpdate()
        {
            if (target == null) return;
            CaptureBaseLens();

            // ---- 锁死旋转：按 offset 方向计算的固定姿态（每帧强制写回防漂移） ----
            if (!lockedReady)
            {
                lockedRotation = Quaternion.LookRotation(-offset.normalized, Vector3.up);
                lockedReady = true;
            }
            transform.rotation = lockedRotation;

            // ---- 推镜：命中瞬间压近，二次曲线回落（真实时间） ----
            if (zoomPunch > 0.0005f)
            {
                zoomPunch = Mathf.MoveTowards(zoomPunch, 0f, PresentationClock.Unscaled * 4.2f);
                float k = zoomPunch * zoomPunch * ZoomPunchAmount;
                if (cam != null)
                {
                    if (cam.orthographic) cam.orthographicSize = baseOrthoSize * (1f - k);
                    else cam.fieldOfView = baseFov * (1f - k);
                }
            }
            else if (cam != null)
            {
                // 回到基准（防止上一刀停在放大值上）
                if (cam.orthographic) cam.orthographicSize = baseOrthoSize;
                else cam.fieldOfView = baseFov;
            }

            // ---- 滞后锚点：正常移动必追上；dash 甩开制造速度感 ----
            Vector3 desired = ToPlane(target.position);
            if (!lagSnapped)
            {
                lagPoint = desired; // 首帧直接吸附，避免开场滑移
                lagVelocity = Vector3.zero;
                lagSnapped = true;
            }
            lagPoint = Vector3.SmoothDamp(lagPoint, desired, ref lagVelocity,
                followSmoothTime, followMaxSpeed, PresentationClock.Unscaled);

            // ---- 硬边界：玩家偏离锚点不得超过屏幕内切半径 × maxLagFactor ----
            // （连续斩击/瞬移也保证玩家在「边缘到中心距离 1/2」之内，绝不出画）
            Vector3 delta = desired - lagPoint;
            if (followMode == CameraViewMode.SideView) delta.z = 0f;
            else delta.y = 0f;
            float maxLag = MaxLagRadius();
            float dist = delta.magnitude;
            if (dist > maxLag)
                lagPoint = desired - delta * (maxLag / dist);

            transform.position = lagPoint + offset;
            lagPoint = ToPlane(transform.position - offset); // 防浮点累积

            if (shakeAmp > 0.0005f)
            {
                transform.position += Random.insideUnitSphere * shakeAmp;
                shakeAmp *= Mathf.Pow(0.0015f, PresentationClock.Unscaled); // 指数衰减
            }
        }

        /// <summary>把世界点投影到本档案的跟随平面：俯视剥 Y（XZ 平面）；侧视剥 Z（XY 平面）。</summary>
        private Vector3 ToPlane(Vector3 p) => followMode == CameraViewMode.SideView
            ? new Vector3(p.x, p.y, 0f)
            : new Vector3(p.x, 0f, p.z);

        /// <summary>
        /// 玩家平面上允许的最大偏离半径：由视锥在斜距处投影估算（内切半径，保守值）。
        /// 相机参数或 offset 变化自动适应，无需手调。
        /// </summary>
        private float MaxLagRadius()
        {
            if (cam == null) cam = GetComponent<Camera>();
            if (cam == null) return 4f; // 无相机组件（异常配置）时的安全值

            float dist = offset.magnitude;
            float halfH = cam.orthographic
                ? cam.orthographicSize
                : Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * dist;
            float halfW = halfH * cam.aspect;
            float inscribed = Mathf.Min(halfW, halfH);
            return Mathf.Max(1f, inscribed * maxLagFactor);
        }
    }
}
