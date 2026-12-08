using System;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 全部可配数值的键。武器提供基础值（WeaponConfig），饰品按装备顺序叠加修改。
    /// 角色域参数（移动/流速表）基础值来自 PlayerController 序列化默认值——M3 CharacterConfig 落地后迁移。
    /// </summary>
    public enum StatKey
    {
        // ---- 斩击域（基础值=武器） ----
        SlashDamage = 0,       // 斩击伤害（作用于左右两个 action）
        MinDistance = 1,       // 轻点斩击距离（设计单位）
        MaxDistance = 2,       // 满蓄斩击距离（设计单位）
        ChargeFullTime = 3,    // 蓄力满时间（真实秒）
        MaxLayers = 4,         // 斩击层数上限
        LayerCost = 5,         // 单次斩击消耗层数
        LayerRegenInterval = 6,// 游戏时间每累计此值回 1 层（秒）
        DashSpeed = 7,         // 斩切突进速度（世界单位/真实秒；0=瞬移）
        SlashFlowRate = 8,    // 斩击推进期间的游戏流速档（0.10=慢镜突进）
        FlowSlideSpeed = 9,   // 流斩贴面滑行速度（世界单位/真实秒）

        // ---- 顿帧域（基础值=武器；真实时间停顿秒数） ----
        HitStopOnHit = 10,     // 命中敌人未死
        HitStopOnKill = 11,    // 击杀敌人
        HitStopOnBreak = 12,   // 击破可破坏物（突破墙壁）

        // ---- 反弹规则域（基础值=武器） ----
        BounceAngle = 13,      // 反弹入射角阈值（度；小于此值反弹，否则流斩）
        BounceFactor = 14,     // 反弹后剩余距离衰减系数
        MaxBounces = 15,       // 单次斩击最大反弹次数

        // ---- 角色域（基础值=PlayerController 序列化默认） ----
        MoveSpeed = 16,
        TurnSpeed = 17,
        IdleFlowRate = 18,
        ChargingFlowRate = 19,
        MovingFlowRate = 20,
    }

    /// <summary>修改操作：Override 覆盖 / Add 加算 / Multiply 乘算。结算顺序=饰品装备顺序。</summary>
    public enum StatOp
    {
        Override = 0,
        Add = 1,
        Multiply = 2,
    }

    /// <summary>一条数值修改（饰品可携带多条）。</summary>
    [Serializable]
    public sealed class StatModifier
    {
        public StatKey key = StatKey.SlashDamage;
        public StatOp op = StatOp.Add;
        public float value = 1f;

        public float Apply(float input)
        {
            switch (op)
            {
                case StatOp.Override: return value;
                case StatOp.Add: return input + value;
                case StatOp.Multiply: return input * value;
                default: return input;
            }
        }
    }

    /// <summary>StatKey 的中文标签（编辑器下拉/HUD 显示共用）。</summary>
    public static class StatKeyNames
    {
        public static readonly StatKey[] All = (StatKey[])Enum.GetValues(typeof(StatKey));
        public static readonly string[] Labels = Array.ConvertAll(All, Label);

        public static string Label(StatKey key)
        {
            switch (key)
            {
                case StatKey.SlashDamage: return "斩击伤害";
                case StatKey.MinDistance: return "轻点距离";
                case StatKey.MaxDistance: return "满蓄距离";
                case StatKey.ChargeFullTime: return "蓄力满时间";
                case StatKey.MaxLayers: return "层数上限";
                case StatKey.LayerCost: return "单斩耗层";
                case StatKey.LayerRegenInterval: return "回层间隔";
                case StatKey.DashSpeed: return "斩击突进速度";
                case StatKey.SlashFlowRate: return "斩击流速档";
                case StatKey.FlowSlideSpeed: return "流斩滑速";
                case StatKey.HitStopOnHit: return "命中顿帧";
                case StatKey.HitStopOnKill: return "击杀顿帧";
                case StatKey.HitStopOnBreak: return "破墙顿帧";
                case StatKey.BounceAngle: return "反弹角阈值";
                case StatKey.BounceFactor: return "反弹衰减";
                case StatKey.MaxBounces: return "反弹次数上限";
                case StatKey.MoveSpeed: return "移动速度";
                case StatKey.TurnSpeed: return "转向速度";
                case StatKey.IdleFlowRate: return "静止流速";
                case StatKey.ChargingFlowRate: return "蓄力流速";
                case StatKey.MovingFlowRate: return "移动流速";
                default: return key.ToString();
            }
        }
    }
}
