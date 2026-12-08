using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core.Combat
{
    /// <summary>命中未破表面的响应：反弹 / 流斩 / 停止。</summary>
    public enum SurfaceResponse
    {
        Bounce = 0,
        FlowSlide = 1,
        Stop = 2,
    }

    /// <summary>
    /// 入射角规则（GDD 3.3 定稿）的纯函数化——默认保底与饰品模块共用同一套数学。
    /// 入射角 = 斩击线与表面法线的夹角（光学定义）：
    /// - 小于阈值 → 镜面反射反弹（剩余距离×衰减系数，可连锁）
    /// - 阈值~90° → 流斩贴面滑行
    /// - 其余（退化几何）→ 停止
    /// </summary>
    public static class BounceRule
    {
        /// <summary>计算光学入射角（0°=垂直撞面，90°=平行表面）。</summary>
        public static float IncidenceAngle(Vector3 dir, Vector3 surfaceNormal)
        {
            return Vector3.Angle(dir, -surfaceNormal);
        }

        /// <summary>判定表面响应。Bounce 时 out 出射方向（镜面反射，单位向量）。</summary>
        public static SurfaceResponse Resolve(Vector3 dir, Vector3 surfaceNormal,
            float angleThreshold, out Vector3 reflectDir)
        {
            float incidence = IncidenceAngle(dir, surfaceNormal);
            if (incidence < angleThreshold)
            {
                reflectDir = Vector3.Reflect(dir, surfaceNormal).normalized;
                return SurfaceResponse.Bounce;
            }
            if (incidence <= 90.5f)
            {
                reflectDir = default;
                return SurfaceResponse.FlowSlide;
            }
            reflectDir = default;
            return SurfaceResponse.Stop;
        }

        /// <summary>
        /// 表面规则应用到斩击上下文：推进到命中点并按入射角反弹/流斩/停止
        /// （反弹参数全部读自 ctx.Loadout——武器与饰品共用同一套数值）。
        /// 默认保底（命中墙/未破目标）与饰品模块（破墙反弹等）共用。
        /// </summary>
        public static void ApplySurfaceRule(SlashContext ctx, RaycastHit hit)
        {
            ctx.Traveled += hit.distance; // 路径累计：冲击延迟到达的计时基准
            ctx.Cursor = hit.point - ctx.CurrentDir * ctx.Skin;
            ctx.RemainingDistance = Mathf.Max(0f, ctx.RemainingDistance - hit.distance);

            SurfaceResponse response = Resolve(ctx.CurrentDir, hit.normal,
                ctx.Loadout.Get(StatKey.BounceAngle), out Vector3 reflectDir);

            switch (response)
            {
                case SurfaceResponse.Bounce:
                    ctx.CurrentDir = reflectDir;
                    ctx.RemainingDistance *= ctx.Loadout.Get(StatKey.BounceFactor);
                    ctx.BouncesUsed++;
                    ctx.Trace.Add(ctx.Cursor);
                    break;

                case SurfaceResponse.FlowSlide:
                    ctx.Trace.Add(ctx.Cursor);
                    ctx.RequestFlowSlide(ctx.Cursor, hit.normal);
                    break;

                default: // Stop：退化几何（正常游玩不可达，保底安全阀）
                    ctx.Trace.Add(ctx.Cursor);
                    ctx.StopSlash();
                    break;
            }
        }
    }
}
