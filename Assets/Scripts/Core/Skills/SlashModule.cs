using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 斩切模块化：一次斩击生命周期的全部可挂载槽位。
    /// 每个槽位支持「替换器（Replacer，替换默认保底行为）」与「追加器（Addon，在保底行为之后追加）」两种绑定；
    /// 槽位为空时执行 SlashExecutor 内置的默认保底逻辑（GDD 定稿行为：斩子弹穿透 / 45°反弹 / 流斩…）。
    /// </summary>
    public enum SlashHook
    {
        /// <summary>刀线命中能量弹。默认保底：斩碎并穿透继续（不耗距离）。</summary>
        OnBulletHit = 0,

        /// <summary>刀线命中敌人。默认保底：结算伤害；未死→命中顿帧，击杀→击杀顿帧；穿透继续。</summary>
        OnEnemyHit = 1,

        /// <summary>刀线命中可破坏物（箱/墙块等非敌人）。默认保底：结算伤害；击破→破墙顿帧+穿透，未破→走入射角规则。</summary>
        OnDestructibleHit = 2,

        /// <summary>刀线命中不可破坏表面（或未破可破坏物表面）。默认保底：入射角规则（&lt;阈值反弹 / 阈值~90°流斩 / 其余停止）。</summary>
        OnSolidHit = 3,

        /// <summary>整次斩击路径终点（含流斩终点）。默认保底：无效果（保底为空）。</summary>
        OnSlashEnd = 4,
    }

    /// <summary>模块槽位绑定语义：Replacer=替换默认保底；Addon=在保底/替换器之后追加执行。</summary>
    public enum ModuleRole
    {
        Replacer = 0,
        Addon = 1,
    }

    /// <summary>斩切模块非泛型基类：ModuleBinding 用它引用任意槽位的模块（运行时按槽位类型过滤）。</summary>
    public abstract class SlashModule : ScriptableObject
    {
        [Tooltip("中文显示名（蓝图节点/模块库/配装界面显示；空=回退脚本类名）")]
        public string displayName = "";
        [TextArea(1, 3)]
        [Tooltip("一句话说明（蓝图节点副行显示）")]
        public string description = "";

        /// <summary>节点/库存显示标题：中文名优先，否则脚本类名。</summary>
        public string Title => string.IsNullOrEmpty(displayName)
            ? GetType().Name.Replace("Module", "")
            : displayName;

        /// <summary>所属槽位中文标签（库存显示用）；槽位→标签映射统一由 SlashHookRegistry 提供。</summary>
        public string SlotLabel() => SlashHookRegistry.LabelOfType(GetType());
    }

    // ---- 各槽位抽象基类：实现签名即模块契约；FallbackHint=默认保底说明（编辑器展示用） ----

    /// <summary>OnBulletHit 槽：命中能量弹。默认保底=斩碎+穿透。</summary>
    public abstract class BulletHitModule : SlashModule
    {
        public const string FallbackHint = "默认：斩碎子弹并穿透继续（不耗距离）";
        public abstract void Handle(Sword.Core.Combat.SlashContext ctx,
            Sword.Core.Combat.EnemyBullet bullet, RaycastHit hit);
    }

    /// <summary>OnEnemyHit 槽：命中敌人。默认保底=伤害+顿帧+穿透。</summary>
    public abstract class EnemyHitModule : SlashModule
    {
        public const string FallbackHint = "默认：结算伤害；未死→命中顿帧 / 击杀→击杀顿帧；穿透继续";
        public abstract void Handle(Sword.Core.Combat.SlashContext ctx,
            Sword.Core.Combat.EnemyBase enemy, RaycastHit hit);
    }

    /// <summary>OnDestructibleHit 槽：命中可破坏物。默认保底=伤害结算（击破→破墙顿帧+穿透；未破→入射角规则）。</summary>
    public abstract class DestructibleHitModule : SlashModule
    {
        public const string FallbackHint = "默认：结算伤害；击破→破墙顿帧+穿透；未破→入射角规则（反弹/流斩/停止）";
        public abstract void Handle(Sword.Core.Combat.SlashContext ctx,
            Sword.Core.Combat.IDestructible target, RaycastHit hit);
    }

    /// <summary>OnSolidHit 槽：命中不可破坏表面。默认保底=入射角规则。</summary>
    public abstract class SolidHitModule : SlashModule
    {
        public const string FallbackHint = "默认：入射角规则——小于阈值反弹（距离×衰减系数），阈值~90°流斩，其余停止";
        public abstract void Handle(Sword.Core.Combat.SlashContext ctx, RaycastHit hit);
    }

    /// <summary>OnSlashEnd 槽：斩击路径终点。默认保底=无效果。</summary>
    public abstract class SlashEndModule : SlashModule
    {
        public const string FallbackHint = "默认：无（终点不触发任何效果）";
        public abstract void Handle(Sword.Core.Combat.SlashContext ctx, Vector3 endPoint);
    }
}
