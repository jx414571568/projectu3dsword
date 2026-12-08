using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core
{
    /// <summary>
    /// 角色配置（M5 角色系统的数据核心）：流速表 + 角色域数值 = 角色的灵魂差异化。
    /// 域纪律（与 LoadoutResolver 合并规则严格对齐）：
    /// - 角色域键（MoveSpeed/TurnSpeed/IdleFlowRate/ChargingFlowRate/MovingFlowRate）基础值来自本档案；
    /// - 武器域键（层数/回层/突进/斩击流速/顿帧/反弹…）不归角色管——武器说了算，饰品按序修改。
    /// 灰盒兼容：PlayerLoadout 未设角色时回退 PlayerController Inspector 序列化值（M1 手感基准）。
    /// 皮肤（visualPrefab）是纯表现替换槽位——付费红线的落点：皮肤绝不携带数值。
    /// </summary>
    [CreateAssetMenu(fileName = "CharacterConfig", menuName = "SWORD/角色配置 CharacterConfig", order = 20)]
    public sealed class CharacterConfig : ScriptableObject
    {
        [Header("基础")]
        [Tooltip("角色显示名（选择界面/结算用）")]
        public string displayName = "新角色";

        [TextArea(2, 4)]
        [Tooltip("角色一句话简介（选择界面显示）")]
        public string description = "";

        [Header("流速表（角色灵魂——各行为下世界时间的流速）")]
        [Range(0f, 2f)]
        [Tooltip("静止（含转向）：0.00 = 世界完全凝固（标准型）；>0 = 静止也有微流（激进型：发呆有代价）")]
        public float idleFlowRate = 0.00f;
        [Range(0f, 2f)]
        [Tooltip("斩击蓄力中")]
        public float chargingFlowRate = 0.10f;
        [Range(0f, 2f)]
        [Tooltip("移动中：1.00 = 常速；>1 = 世界飞快（高风险高节奏）")]
        public float movingFlowRate = 1.00f;

        [Header("角色域数值")]
        [Tooltip("移动速度（世界单位/真实秒）")]
        public float moveSpeed = 8f;
        [Tooltip("转身速度（度/真实秒）")]
        public float turnSpeed = 720f;

        [Header("皮肤槽（M5 后期：纯表现替换，绝不携带数值——付费红线）")]
        [Tooltip("角色模型 prefab；空 = 场景现有占位视觉")]
        public GameObject visualPrefab;

        /// <summary>角色域基础值（LoadoutResolver 合并时的 playerDefaults 来源）。</summary>
        public Dictionary<StatKey, float> BuildDefaults()
        {
            return new Dictionary<StatKey, float>
            {
                { StatKey.MoveSpeed, moveSpeed },
                { StatKey.TurnSpeed, turnSpeed },
                { StatKey.IdleFlowRate, idleFlowRate },
                { StatKey.ChargingFlowRate, chargingFlowRate },
                { StatKey.MovingFlowRate, movingFlowRate },
            };
        }
    }
}
