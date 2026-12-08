using System;
using System.Collections.Generic;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 单个斩切槽位的稳定定义：枚举值 + 稳定 ID + 显示名 + 技能图端口 + 模块基类名。
    /// - <see cref="id"/>：跨版本持久化标识（ModuleBinding.hookId 存它），**永不随枚举/端口改名**；
    /// - <see cref="graphPort"/>：技能图连线的端口字符串（SkillGraphEdge.fromPort）；
    /// - <see cref="displayName"/>：编辑器/HUD 中文显示名；
    /// - <see cref="moduleBaseType"/>：槽位抽象基类名（仅供外部工具/调试读取，类型过滤用 BaseTypeOf）。
    /// </summary>
    [Serializable]
    public sealed class SlashHookInfo
    {
        public SlashHook hook;
        public string id;
        public string displayName;
        public string graphPort;
        public string moduleBaseType;

        public SlashHookInfo() { }

        public SlashHookInfo(SlashHook hook, string id, string displayName, string graphPort, string moduleBaseType)
        {
            this.hook = hook;
            this.id = id;
            this.displayName = displayName;
            this.graphPort = graphPort;
            this.moduleBaseType = moduleBaseType;
        }

        /// <summary>浅拷贝（SlashHookTable 幂等填充用，避免共享同一实例）。</summary>
        public SlashHookInfo Clone() =>
            new SlashHookInfo(hook, id, displayName, graphPort, moduleBaseType);
    }

    /// <summary>
    /// 斩切槽位注册表（静态真值）：5 个槽位的枚举 / 稳定 ID / 图端口 / 显示名 / 模块基类的**唯一来源**。
    /// 约定：
    /// - 枚举数值与顺序是资产序列化的既有契约，**不得改动**（旧资产按数值反序列化）；
    /// - 端口字符串只允许出现在这里（其他地方一律通过 PortOf/ByPort 获取）；
    /// - 槽位基类映射（BaseTypeOf 的 switch）全项目只允许此一处。
    /// 兼容：旧模块资产 hookId 为空时，按 legacy 的 hook 枚举槽位解析（见 ResolveHook）。
    /// </summary>
    public static class SlashHookRegistry
    {
        /// <summary>5 条内置定义（顺序 = 枚举顺序 = 图端口纵排顺序）。</summary>
        private static readonly SlashHookInfo[] Definitions;

        /// <summary>五个图端口的字符串数组（顺序与 Definitions 一致；供 Array.IndexOf / Contains 使用）。</summary>
        public static readonly string[] Ports;

        static SlashHookRegistry()
        {
            Definitions = new[]
            {
                Info(SlashHook.OnBulletHit, "bullet-hit", "斩碎子弹", "bullet"),
                Info(SlashHook.OnEnemyHit, "enemy-hit", "命中敌人", "enemy"),
                Info(SlashHook.OnDestructibleHit, "destructible-hit", "命中可破坏物", "destructible"),
                Info(SlashHook.OnSolidHit, "solid-hit", "命中墙体", "solid"),
                Info(SlashHook.OnSlashEnd, "slash-end", "斩击终点", "end"),
            };

            Ports = new string[Definitions.Length];
            for (int i = 0; i < Definitions.Length; i++)
                Ports[i] = Definitions[i].graphPort;
        }

        private static SlashHookInfo Info(SlashHook hook, string id, string displayName, string graphPort) =>
            new SlashHookInfo(hook, id, displayName, graphPort, BaseTypeOf(hook).Name);

        /// <summary>全部槽位定义（只读视图）。</summary>
        public static IReadOnlyList<SlashHookInfo> All => Definitions;

        // ---- 稳定 ID ----

        /// <summary>按稳定 ID 查定义（未找到返回 null）。</summary>
        public static SlashHookInfo ById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Definitions.Length; i++)
                if (string.Equals(Definitions[i].id, id, StringComparison.Ordinal))
                    return Definitions[i];
            return null;
        }

        // ---- 图端口 ----

        /// <summary>按图端口查定义（未找到返回 null）。</summary>
        public static SlashHookInfo ByPort(string port)
        {
            if (string.IsNullOrEmpty(port)) return null;
            for (int i = 0; i < Definitions.Length; i++)
                if (string.Equals(Definitions[i].graphPort, port, StringComparison.Ordinal))
                    return Definitions[i];
            return null;
        }

        /// <summary>按枚举查定义（未找到返回 null）。</summary>
        public static SlashHookInfo For(SlashHook hook)
        {
            for (int i = 0; i < Definitions.Length; i++)
                if (Definitions[i].hook == hook)
                    return Definitions[i];
            return null;
        }

        // ---- 便捷取值（未知枚举回落到枚举名，保证不为 null） ----

        public static string IdOf(SlashHook hook) => For(hook)?.id ?? hook.ToString();

        public static string LabelOf(SlashHook hook) => For(hook)?.displayName ?? hook.ToString();

        public static string PortOf(SlashHook hook) => For(hook)?.graphPort ?? string.Empty;

        public static string BaseTypeNameOf(SlashHook hook) => BaseTypeOf(hook).Name;

        // ---- 槽位基类（全项目唯一的 hook→Type switch） ----

        /// <summary>槽位对应的模块抽象基类（用于类型过滤与编辑器 ObjectField 约束）。未知值回落到 SlashModule。</summary>
        public static Type BaseTypeOf(SlashHook hook)
        {
            switch (hook)
            {
                case SlashHook.OnBulletHit: return typeof(BulletHitModule);
                case SlashHook.OnEnemyHit: return typeof(EnemyHitModule);
                case SlashHook.OnDestructibleHit: return typeof(DestructibleHitModule);
                case SlashHook.OnSolidHit: return typeof(SolidHitModule);
                case SlashHook.OnSlashEnd: return typeof(SlashEndModule);
                default: return typeof(SlashModule);
            }
        }

        // ---- 类型 → 槽位（无 switch：基于 BaseTypeOf 判定） ----

        /// <summary>模块类型所属槽位。非模块类型回落到 OnSlashEnd（沿用旧编辑器行为）。</summary>
        public static SlashHook HookOfType(Type moduleType)
        {
            if (moduleType != null)
                for (int i = 0; i < Definitions.Length; i++)
                    if (BaseTypeOf(Definitions[i].hook).IsAssignableFrom(moduleType))
                        return Definitions[i].hook;
            return SlashHook.OnSlashEnd;
        }

        /// <summary>模块类型所属槽位的中文标签（未知返回 "?"，沿用旧 SlotLabel 约定）。</summary>
        public static string LabelOfType(Type moduleType)
        {
            if (moduleType == null) return "?";
            for (int i = 0; i < Definitions.Length; i++)
                if (BaseTypeOf(Definitions[i].hook).IsAssignableFrom(moduleType))
                    return Definitions[i].displayName;
            return "?";
        }

        // ---- 兼容：ModuleBinding 的有效槽位 ----

        /// <summary>
        /// 解析绑定的有效槽位：hookId 非空且可识别时优先（稳定 ID 为准），
        /// 否则回落到 legacy 的 hook 枚举（旧资产 hookId 为空）。
        /// </summary>
        public static SlashHook ResolveHook(ModuleBinding binding)
        {
            if (binding == null) return default;
            if (!string.IsNullOrEmpty(binding.hookId))
            {
                SlashHookInfo info = ById(binding.hookId);
                if (info != null) return info.hook;
            }
            return binding.hook;
        }

        /// <summary>
        /// 取绑定应持久化的稳定 ID：已有 hookId 原样返回，否则按当前 hook 枚举映射
        /// （编辑器写回/迁移用；不写资产，仅返回值）。
        /// </summary>
        public static string GetHookId(ModuleBinding binding)
        {
            if (binding == null) return string.Empty;
            if (!string.IsNullOrEmpty(binding.hookId)) return binding.hookId;
            return IdOf(binding.hook);
        }
    }
}
