using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>武器行动类型。M2 框架落地 ChargeSlash（蓄力斩）；新类型=新 ActionConfig + 执行逻辑。</summary>
    public enum SlashActionType
    {
        None = 0,
        ChargeSlash = 1,
    }

    /// <summary>武器单个按键（左/右键）的底子配置。</summary>
    [Serializable]
    public sealed class SlashActionConfig
    {
        [Tooltip("行动类型：None=该键无效")]
        public SlashActionType actionType = SlashActionType.ChargeSlash;

        [Tooltip("斩击伤害")]
        public float damage = 1f;

        [Header("蓄力与距离（设计单位，unitScale 换算为世界单位）")]
        public float minDistance = 450f;
        public float maxDistance = 800f;
        [Tooltip("蓄力满时间（真实秒）")]
        public float chargeFullTime = 0.15f;
        [Tooltip("蓄力进度(0~1)→距离插值系数曲线；线性(0,0)-(1,1) 即纯线性")]
        public AnimationCurve chargeCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        [Tooltip("单次斩击消耗层数")]
        public int layerCost = 1;
    }

    /// <summary>
    /// 武器数据资产：决定左右键的底子（行动+数值）、斩切手感（突进速度/顿帧/反弹规则）
    /// 与自带的斩切模块槽位。所有可被饰品修改的数值走 GetBaseStat 映射。
    /// </summary>
    [CreateAssetMenu(fileName = "Weapon_New", menuName = "SWORD/武器 WeaponConfig", order = 0)]
    public sealed class WeaponConfig : ScriptableObject
    {
        [Header("基础")]
        public string displayName = "太刀·试作";
        [TextArea(2, 4)] public string description = "";

        [Tooltip("刀光颜色（HDR，Bloom 拾取发光）")]
        public Color trailColor = new Color(0.45f, 2.2f, 2.6f);

        [Header("刀光表现（表现模块化：宽度/寿命/辉光，逐武器可调）")]
        [Tooltip("刀光/斩击总宽（世界单位，含外晕）：核芯亮线取 45%，外晕铺满；地面刀痕最宽同步此值")]
        public float trailWidth = 0.32f;
        [Tooltip("刀光存留时长（真实秒，定版后衰减）")]
        public float trailLifetime = 0.28f;
        [Tooltip("外层辉光线相对核心线的宽度倍率")]
        public float trailGlowScale = 3.4f;

        [Header("左右键底子")]
        public SlashActionConfig leftAction = new SlashActionConfig();
        [Tooltip("右键底子（None=无右键功能）")]
        public SlashActionConfig rightAction = new SlashActionConfig { actionType = SlashActionType.None };

        [Header("斩击手感")]
        [Tooltip("斩切突进速度（世界单位/真实秒）。0=瞬移（刀快过时间的极限表现）；>0=玩家沿刀线路径推进，镜头跟拍")]
        public float dashSpeed = 60f;
        [Tooltip("斩击推进期间的游戏流速档（0.00=凝固中出刀 / 0.10=慢镜突进）")]
        [Range(0f, 1f)] public float slashFlowRate = 0.10f;
        [Tooltip("设计单位→世界单位换算")]
        public float unitScale = 0.01f;

        [Header("顿帧（真实时间停顿秒数，命中打击感）")]
        [Tooltip("命中敌人未死")] [Range(0f, 0.3f)] public float hitStopOnHit = 0.05f;
        [Tooltip("击杀敌人")] [Range(0f, 0.3f)] public float hitStopOnKill = 0.12f;
        [Tooltip("击破可破坏物（突破墙壁）")] [Range(0f, 0.3f)] public float hitStopOnBreak = 0.10f;

        [Header("反弹规则（GDD 3.3 定稿参数化）")]
        [Tooltip("反弹入射角阈值（度）：小于此值反弹，否则进入流斩/停止判定")]
        public float bounceAngle = 45f;
        [Tooltip("反弹后剩余距离衰减系数")]
        public float bounceFactor = 0.8f;
        [Tooltip("单次斩击最大反弹次数")]
        public int maxBounces = 8;

        [Header("流斩")]
        public float flowSlideSpeed = 30f;

        [Header("层数资源")]
        public int maxLayers = 2;
        [Tooltip("游戏时间每累计此值（秒）回复 1 层")]
        public float layerRegenInterval = 0.5f;

        [Header("武器自带模块槽（与饰品模块同规则合并）")]
        public List<ModuleBinding> modules = new List<ModuleBinding>();

        [Header("技能图（行为起点→斩击→效果；空=走上方 legacy 左右键底子）")]
        [Tooltip("武器可携带一张技能图：左键/右键/受击等触发器连接不同参数的斩击，斩击再连接效果模块。")]
        public SkillGraph graph;

        /// <summary>武器域数值基础值（角色域 key 返回 NaN=未定义，由 Resolver 用 PlayerController 默认值补齐）。</summary>
        public float GetBaseStat(StatKey key)
        {
            switch (key)
            {
                case StatKey.SlashDamage: return leftAction.damage;
                case StatKey.MinDistance: return leftAction.minDistance;
                case StatKey.MaxDistance: return leftAction.maxDistance;
                case StatKey.ChargeFullTime: return leftAction.chargeFullTime;
                case StatKey.MaxLayers: return maxLayers;
                case StatKey.LayerCost: return leftAction.layerCost;
                case StatKey.LayerRegenInterval: return layerRegenInterval;
                case StatKey.DashSpeed: return dashSpeed;
                case StatKey.SlashFlowRate: return slashFlowRate;
                case StatKey.FlowSlideSpeed: return flowSlideSpeed;
                case StatKey.HitStopOnHit: return hitStopOnHit;
                case StatKey.HitStopOnKill: return hitStopOnKill;
                case StatKey.HitStopOnBreak: return hitStopOnBreak;
                case StatKey.BounceAngle: return bounceAngle;
                case StatKey.BounceFactor: return bounceFactor;
                case StatKey.MaxBounces: return maxBounces;
                default: return float.NaN;
            }
        }

        /// <summary>
        /// 代码级默认武器（保底素材）：与 M1 灰盒手感一致。
        /// 场景未配置 PlayerLoadout / 武器引用丢失时自动兜底，保证项目永远可玩。
        /// </summary>
        public static WeaponConfig CreateRuntimeDefault()
        {
            WeaponConfig w = CreateInstance<WeaponConfig>();
            w.name = "DefaultKatana(Runtime)";
            return w;
        }
    }
}
