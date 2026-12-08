using System.Collections.Generic;
using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 刀路细分工具：LineRenderer.widthCurve 与贴地网格的宽度都**只在顶点上求值**，
    /// 顶点之间线性插值。真实一刀往往只有 3 个点（起点/命中点/终点），2/3 处的最粗点
    /// 根本不在顶点上——填 0.4 实际只有 0.18（实测：trailWidth=2.0 时网格最大带宽仅 0.908）。
    /// 所以画刀光/刀痕前必须按弧长细分，保证宽度曲线被充分采样。
    /// </summary>
    public static class SlashPathUtil
    {
        /// <summary>按弧长把折线均匀细分成 dst（含首尾点；点数上限 maxPoints）。</summary>
        public static void Subdivide(List<Vector3> src, List<Vector3> dst, float maxStep, int maxPoints)
        {
            dst.Clear();
            if (src == null || src.Count < 2)
            {
                if (src != null) dst.AddRange(src);
                return;
            }

            int n = src.Count;
            var cum = new float[n];
            for (int i = 1; i < n; i++)
                cum[i] = cum[i - 1] + Vector3.Distance(src[i - 1], src[i]);
            float total = cum[n - 1];
            if (total <= 1e-5f)
            {
                dst.AddRange(src);
                return;
            }

            int wanted = Mathf.Clamp(
                Mathf.CeilToInt(total / Mathf.Max(0.01f, maxStep)) + 1,
                2, Mathf.Max(2, maxPoints));

            dst.Add(src[0]);
            int seg = 1;
            for (int k = 1; k < wanted - 1; k++)
            {
                float target = total * k / (wanted - 1);
                while (seg < n - 1 && cum[seg] < target) seg++;
                float segLen = Mathf.Max(1e-6f, cum[seg] - cum[seg - 1]);
                float t = Mathf.Clamp01((target - cum[seg - 1]) / segLen);
                dst.Add(Vector3.Lerp(src[seg - 1], src[seg], t));
            }
            dst.Add(src[n - 1]);
        }
    }
}
