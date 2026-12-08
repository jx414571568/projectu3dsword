using UnityEngine;

namespace Sword.Core
{
    /// <summary>相机视角模式：决定 CameraRig 的跟随平面与玩家输入平面的映射（ARCH §7）。</summary>
    public enum CameraViewMode
    {
        /// <summary>俯视角：相机俯视，玩家在 XZ 平面移动，鼠标瞄准打在水平面上。</summary>
        TopDown = 0,
        /// <summary>平视角（侧视）：相机水平看向 +Z，玩家在 XY 平面移动，重力沿 -Y（平台跳跃元素）。</summary>
        SideView = 1,
    }

    /// <summary>
    /// 相机档案（ARCH §7 关卡与视角档案）：每关固定一种视角，不做运行时无缝切换。
    /// 纯数据：由 Presentation 侧 CameraProfileApplier 消费（应用到 CameraRig，
    /// 并把视角模式映射成玩家控制器的抽象移动平面）——Core 逻辑层不读取本档案的相机语义。
    /// </summary>
    [CreateAssetMenu(fileName = "CameraProfile", menuName = "SWORD/关卡相机档案 CameraProfile", order = 10)]
    public sealed class CameraProfile : ScriptableObject
    {
        [Tooltip("视角模式：俯视（清版推图）/ 平视侧视（平台跳跃元素）")]
        public CameraViewMode viewMode = CameraViewMode.TopDown;

        [Tooltip("相机相对跟随锚点的位置偏移（决定姿态与距离）")]
        public Vector3 offset = new Vector3(0f, 16f, -9f);

        [Tooltip("透视 FOV（orthographic 关闭时生效）")]
        public float fieldOfView = 60f;

        [Tooltip("是否使用正交投影（俯视档案可用；平视默认透视保留景深感）")]
        public bool orthographic = false;

        [Tooltip("正交半高（orthographic 开启时生效）")]
        public float orthographicSize = 10f;
    }
}
