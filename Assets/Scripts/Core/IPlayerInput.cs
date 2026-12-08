using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 玩家输入抽象（2026-12-02 阶段 3-5）：Core 只消费意图，不直接读 Input。
    /// Presentation 提供 Unity 实现，并在场景加载后注入 PlayerController。
    /// </summary>
    public interface IPlayerInput
    {
        /// <summary>移动意图（-1..1，已含 fresh-key 屏蔽；SideView 下 y 由实现置 0）。</summary>
        Vector2 Move { get; }

        bool CancelPressed { get; }
        /// <summary>结算界面重试（R）。</summary>
        bool RetryPressed { get; }
        /// <summary>结算界面下一关（N）。</summary>
        bool NextLevelPressed { get; }
        /// <summary>街头演出/交互推进（E）。</summary>
        bool InteractPressed { get; }

        /// <summary>0=左键底子，1=右键底子。</summary>
        bool AttackDown(int actionIndex);
        bool AttackUp(int actionIndex);

        /// <summary>街头交接：当前按住的移动键在松开重按前不产生移动意图。</summary>
        void SuppressHeldMovementUntilRelease();
    }

    /// <summary>
    /// 瞄准投影抽象（2026-12-02 阶段 3-5）：把屏幕光标投影到玩家移动平面，返回世界方向。
    /// Core 不假设相机角度；实现可以是俯视、正交或未来的其他视角。
    /// </summary>
    public interface IAimProjector
    {
        Vector3 ProjectAim(Vector3 playerPosition, float aimHeight);
    }
}
