using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 玩法刚体（子弹）的流速补偿（2026-11-26）：
    /// TimeSystem 的视觉减速（visualStopRamp）只应拖慢表现物（碎块/粒子/动画），
    /// 但 Rigidbody 的速度由全局 Time.timeScale 积分——不补偿的话，时停瞬间子弹会
    /// 跟着「视觉斜坡」继续飞最多一整秒（用户实测 bug）。
    /// 这里把刚体速度换算成「真实流速 / 当前 timeScale」：物理积分后正好等于
    /// baseVelocity × FlowRate → 世界静止时立即为 0，蓄力慢镜时按 0.1x 滑行。
    /// </summary>
    internal static class GameplayBody
    {
        /// <summary>每物理步调用（FixedUpdate）：把 baseVelocity 换算成当前表现时基下的刚体速度。</summary>
        public static void SetVelocity(Rigidbody body, Vector3 baseVelocity)
        {
            if (body == null) return;
            float scale = Time.timeScale;
            TimeSystem clock = TimeSystem.Require;
            float flow = clock.FlowRate;
            if (scale <= 0.0001f) { body.velocity = Vector3.zero; return; }
            body.velocity = baseVelocity * (flow / scale);
        }
    }
}
