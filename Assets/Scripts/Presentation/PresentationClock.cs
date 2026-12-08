using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 表现层统一时钟（2026-12-02 阶段 3-8）：相机/特效/UI 不再直接读 Unity Time，
    /// 而是走 TimeSystem 的 UnscaledDelta / VisualDelta；TimeSystem 缺失时退回 Unity Time
    /// 以便纯编辑器工具场景仍可运行。游戏运行时 TimeSystem 必在（3-6 的 Require 已强制）。
    /// </summary>
    public static class PresentationClock
    {
        public static float Unscaled =>
            TimeSystem.TryGet(out TimeSystem time) ? time.UnscaledDelta : Time.unscaledDeltaTime;

        public static float Visual =>
            TimeSystem.TryGet(out TimeSystem time) ? time.VisualDelta : Time.deltaTime;
    }
}
