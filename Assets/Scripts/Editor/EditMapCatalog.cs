using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Editor
{
    /// <summary>编辑地图条目类型：决定「定位」按钮的直达行为。</summary>
    public enum EditMapEntryKind
    {
        /// <summary>项目资产（材质/脚本/场景/数据资产…）→ Project 窗口 ping 高亮。</summary>
        Asset = 0,
        /// <summary>场景内对象（组件 Inspector 参数即编辑接口）→ 打开所属场景并选中。</summary>
        SceneObject = 1,
        /// <summary>项目文档（docs/** 等）→ 系统默认程序打开。</summary>
        Document = 2,
    }

    /// <summary>一条「编辑位置/接口」登记：title 是什么、description 干什么用、editHint 改哪里。</summary>
    [Serializable]
    public class EditMapEntry
    {
        public string title = "新条目";
        [TextArea(2, 4)] public string description = "";
        [TextArea(1, 3)] public string editHint = "";
        public EditMapEntryKind kind = EditMapEntryKind.Asset;

        // kind == Asset：任意资产引用（含 MonoScript / SceneAsset / Material / ScriptableObject）
        public UnityEngine.Object assetRef;

        // kind == SceneObject：场景路径 + 对象层级路径（自场景根开始，用 / 分隔，如 "Player/Visual/Scarf"）
        public string scenePath = "";
        public string objectPath = "";

        // kind == Document：相对项目根的路径（如 docs/01-GDD.md）
        public string documentPath = "";
    }

    /// <summary>地图模块：一组同类内容（双时间轴 / 战斗斩击 / 玩家 …），带区分色。</summary>
    [Serializable]
    public class EditMapModule
    {
        public string moduleName = "新模块";
        public Color color = new Color(0.30f, 0.85f, 1f, 1f);
        public List<EditMapEntry> entries = new List<EditMapEntry>();
    }

    /// <summary>
    /// 编辑地图登记表 —— CODELY.md 核心架构原则 6「编辑可达性」的数据载体。
    /// 一切新内容（系统/资产/场景对象/文档）落地时必须登记于此，未登记 = 交付未完成。
    /// </summary>
    public class EditMapCatalog : ScriptableObject
    {
        /// <summary>登记表固定路径：它本身也是一个「编辑位置」，创建后不得改名或移动。</summary>
        public const string AssetPath = "Assets/Data/EditMapCatalog.asset";

        public List<EditMapModule> modules = new List<EditMapModule>();
    }
}
