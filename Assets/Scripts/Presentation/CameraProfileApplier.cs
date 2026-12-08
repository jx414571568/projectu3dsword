using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 关卡相机档案应用器（M4）：场景启动时把 LevelDirector.config.cameraProfile
    /// 应用到 CameraRig（相机参数 + 跟随平面），并按视角模式映射玩家的移动平面
    /// （ARCH §7：Core 只认抽象 MovementPlane，输入平面映射归 Presentation）。
    /// config 未接线（灰盒/旧场景）时不做任何事——场景序列化状态即最终状态。
    /// 挂载位置：主相机（与 CameraRig 同物体），生成器接线。
    /// </summary>
    [RequireComponent(typeof(CameraRig))]
    public class CameraProfileApplier : MonoBehaviour
    {
        private void Start()
        {
            LevelDirector director = LevelDirector.Instance;
            if (director == null || director.Config == null) return;
            CameraProfile profile = director.Config.cameraProfile;
            if (profile == null) return;

            GetComponent<CameraRig>().ApplyProfile(profile);

            // 视角模式 → 玩家移动/瞄准平面（俯视 XZ / 侧视 XY）：发请求，由 Core 决定
            MovementPlane plane = profile.viewMode == CameraViewMode.SideView
                ? MovementPlane.SideView
                : MovementPlane.TopDown;
            EventBus.Publish(new MovementPlaneRequested(plane));
        }
    }
}
