using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 一次斩击的运行时上下文：SlashExecutor 维护几何推进，模块通过控制标志改写流程。
    /// 模块可调用的请求（对 Replacer/Addon 均开放）：
    /// - RequestHitStop：请求顿帧（真实时间冻结演出）
    /// - RequestBounce：从指定点让刀线镜面反弹（与墙体反弹同一套规则参数）
    /// - RequestFlowSlide：转入流斩贴面滑行
    /// - StopSlash：立即终止整条斩击
    /// </summary>
    public sealed class SlashContext
    {
        // ---- 输入（斩击发起时确定） ----
        public ChainContext Chain = new ChainContext();
        /// <summary>衍生效果复用根链；组名可用于互斥，不创建独立无界队列。</summary>
        public bool TryChain(string key, System.Action action, string exclusiveGroup = null)
            => Chain.TryRun(key, action, exclusiveGroup);
        public ResolvedLoadout Loadout;
        public Component Owner;        // 发起斩击的玩家组件（模块生成投射物时忽略其碰撞）
        public Vector3 Origin;
        public Vector3 Direction;      // 初始方向（单位向量）
        public float Damage;           // 本次斩击伤害（左右底子各自解析值）
        public int BouncesUsed;

        // ---- 几何推进（SlashExecutor 维护；模块只读） ----
        public Vector3 Cursor;         // 当前判定点
        public Vector3 CurrentDir;     // 当前扫掠方向
        public float RemainingDistance;
        public float Traveled;         // 已走路径累计长度（含反弹段；冲击延迟到达的计时基准）
        public float CurrentHitDistance; // 当前命中的射线距离（DispatchHit 注入；模块 defer 用）
        public float Skin = 0.05f;     // 判定线贴表面的回退距离（执行器注入）
        public LayerMask HitMask = ~0; // 可命中层掩码（执行器注入；环形斩等范围判定用）
        public readonly List<Vector3> Trace = new List<Vector3>(16);
        /// <summary>本刀已处理过的子弹碰撞体（弹反等"不碎"模式防重复命中/死循环；穿透时跳过）。</summary>
        public readonly HashSet<Collider> ProcessedBullets = new HashSet<Collider>();
        /// <summary>当前斩击代（SlashExecutor 静态递增）：本刀衍生的小碎块对本刀刀线穿透免疫。</summary>
        public int SlashId;
        /// <summary>本刀已处理过的碎块碰撞体（再斩防重复；穿透时跳过）。</summary>
        public readonly HashSet<Collider> ProcessedDebris = new HashSet<Collider>();

        /// <summary>
        /// 兼容旧模块的到达回调（executor 注入；动态刀头已到命中点，立即执行）。
        /// 模块生成投射物/触发特效应经此延迟——与玩家 dash 到达同步，直播与回放时间轴一致。
        /// </summary>
        public System.Action<System.Action> DeferImpact;

        // ---- 统计（表现层/调试 HUD 用） ----
        public int Kills;
        public int Breaks;
        public int BulletsSlashed;

        // ---- 流程控制（模块设置，执行器消费） ----
        public bool StopRequested;
        public bool BounceRequested;
        public Vector3 BouncePoint;
        public Vector3 BounceNormal;
        public bool FlowSlideRequested;
        public Vector3 SlidePoint;
        public Vector3 SlideNormal;

        // ---- 请求接口（模块调用） ----

        public void RequestHitStop(float duration, HitStopPriority priority)
        {
            if (duration <= 0f) return;
            TimeSystem ts = TimeSystem.Require;
            if (ts == null) return;
            ts.RequestHitStop(duration, priority);
            EventBus.Publish(new HitStopTriggered(duration, priority));
        }

        /// <summary>模块版反弹：从命中点以 normal 镜面反射（复用武器反弹参数：衰减/次数上限由执行器裁决）。</summary>
        public void RequestBounce(Vector3 point, Vector3 normal)
        {
            BounceRequested = true;
            BouncePoint = point;
            BounceNormal = normal;
        }

        public void RequestFlowSlide(Vector3 point, Vector3 normal)
        {
            FlowSlideRequested = true;
            SlidePoint = point;
            SlideNormal = normal;
        }

        public void StopSlash() => StopRequested = true;
    }
}
