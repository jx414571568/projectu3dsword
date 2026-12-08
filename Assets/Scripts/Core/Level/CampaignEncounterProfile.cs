using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 遭遇战内容档案（2026-12-02 阶段2-3 第一步）：
    /// 敌人类型/名字/坐标/血量从 CampaignAssetGenerator 代码搬到资产，改内容不再改 Editor 代码。
    /// 场景几何（地面/墙/掩体）仍由生成器构建，属于后续数据化范围。
    /// 资产固定路径：Assets/Data/Levels/Campaign_Arena_Encounter.asset（已登记编辑地图）。
    /// </summary>
    [CreateAssetMenu(fileName = "Campaign_Arena_Encounter", menuName = "SWORD/关卡/遭遇战内容档案", order = 13)]
    public sealed class CampaignEncounterProfile : ScriptableObject
    {
        public const string AssetPath = "Assets/Data/Levels/Campaign_Arena_Encounter.asset";

        [Serializable]
        public sealed class EnemySpawn
        {
            [Tooltip("敌人预制体（NpcAgent 模板，决定类型与外观）")]
            public GameObject prefab;
            [Tooltip("场景内实例名（诊断/回放排查用）")]
            public string name;
            [Tooltip("世界 XZ 坐标；Y 由预制体类型自动校准")]
            public Vector2 xz;
            [Tooltip("最大生命：标准 100（一刀）/ 精英 200（两刀）")]
            public float hp = 100f;
        }

        public List<EnemySpawn> enemies = new List<EnemySpawn>();
    }
}
