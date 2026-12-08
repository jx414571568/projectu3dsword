using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 重力档案（ARCH §7）：开关 + 方向与强度。
    /// - 关（俯视关默认）：玩家强制贴地（PlayerController.ClampToGround 接管 Y），物理重力维持引擎默认——碎块照常落地。
    /// - 开（平视平台关）：Physics.gravity 应用档案矢量；玩家改走 CharacterController 重力积分（真实时间——玩家免于世界时间，时停中下落依然可行）。
    /// </summary>
    [CreateAssetMenu(fileName = "GravityProfile", menuName = "SWORD/重力档案 GravityProfile", order = 11)]
    public sealed class GravityProfile : ScriptableObject
    {
        [Tooltip("本关是否启用重力（平视平台跳跃关开；俯视清版关关）")]
        public bool enabled;

        [Tooltip("重力矢量（方向与强度）。开档时写入 Physics.gravity，并对玩家 CharacterController 生效")]
        public Vector3 gravity = new Vector3(0f, -20f, 0f);
    }
}
