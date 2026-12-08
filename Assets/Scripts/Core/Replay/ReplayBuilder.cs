using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Replay
{
    /// <summary>
    /// 剪辑管线（GDD §5）：真实时间轴 → 回放时间轴。
    /// 静止段跳剪（速率 0）/ 蓄力段 10 倍速 / 移动·流斩·斩击推进段 1 倍速。
    /// 行为码须与 PlayerController.Behavior 一致：0=Idle 1=Moving 2=Charging 3=FlowSlide 4=Slashing。
    /// </summary>
    public sealed class ReplayBuilder
    {
        public sealed class Segment
        {
            public float SrcStart, SrcEnd; // 录制时间轴区间
            public float Rate;             // 回放速率（10 = 十倍速快进）
            public float DstStart;         // 回放时间轴起点
            public float DstDuration => (SrcEnd - SrcStart) / Rate;
        }

        public readonly List<Segment> Segments = new List<Segment>();
        public float Duration { get; private set; }

        public void Build(ReplayData data)
        {
            Segments.Clear();
            Duration = 0f;

            // 轨道末时间统一钳制到录制总长
            for (int a = 0; a < data.Actors.Count; a++)
                if (data.Actors[a].EndTime > data.Duration) data.Actors[a].EndTime = data.Duration;

            if (data.UsesResolvedClock)
            {
                float start = 0f;
                Close(data.Duration, ref start, 1);
                return;
            }

            int n = data.BehaviorTimes.Count;
            if (n == 0) return;

            int curRate = RateOf(data.BehaviorCodes[0]);
            float segStart = data.BehaviorTimes[0];

            for (int i = 1; i < n; i++)
            {
                int rate = RateOf(data.BehaviorCodes[i]);
                if (rate == curRate) continue;
                Close(data.BehaviorTimes[i], ref segStart, curRate);
                curRate = rate;
            }
            Close(data.Duration, ref segStart, curRate);
        }

        private void Close(float end, ref float segStart, int rate)
        {
            if (rate > 0 && end > segStart)
            {
                Segments.Add(new Segment
                {
                    SrcStart = segStart,
                    SrcEnd = end,
                    Rate = rate,
                    DstStart = Duration
                });
                Duration += (end - segStart) / rate;
            }
            segStart = end;
        }

        private static int RateOf(int behavior)
        {
            if (behavior == 2) return 10;  // Charging：10 倍速快进
            if (behavior == 0) return 0;   // Idle：跳剪
            return 1;                      // Moving / FlowSlide / Slashing：原速（斩击推进是高光，保留）
        }

        /// <summary>回放时间 → 录制时间（逐段线性映射；超出末尾钳制）。</summary>
        public float MapToSource(float dst)
        {
            // Build 生成按时间递增的保留段；找首个结束时间严格大于 dst 的段。
            // 边界保持旧语义：dst 恰好落在段尾时进入下一段（越过静止跳剪）。
            int lo = 0, hi = Segments.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                Segment s = Segments[mid];
                if (dst < s.DstStart + s.DstDuration) hi = mid;
                else lo = mid + 1;
            }
            if (lo < Segments.Count)
            {
                Segment s = Segments[lo];
                return s.SrcStart + (dst - s.DstStart) * s.Rate;
            }
            return Segments.Count > 0 ? Segments[Segments.Count - 1].SrcEnd : 0f;
        }

        /// <summary>录制时间 → 回放时间。被剪掉的静止段时间吸附到下一保留段起点。</summary>
        public float MapToDest(float src)
        {
            // 找首个结束时间 >= src 的保留段；空隙仍吸附到下一保留段起点。
            int lo = 0, hi = Segments.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (src <= Segments[mid].SrcEnd) hi = mid;
                else lo = mid + 1;
            }
            if (lo < Segments.Count)
            {
                Segment s = Segments[lo];
                if (src <= s.SrcStart) return s.DstStart;
                return s.DstStart + (src - s.SrcStart) / s.Rate;
            }
            return Duration;
        }
    }
}
