using UnityEngine;
using Sword.Core;

namespace Sword.UI
{
    /// <summary>调试 HUD：层数 / 流速 / 行为 / 蓄力条 / 血条 / 残敌计数（OnGUI 原型实现，M4 换正式 UI）。</summary>
    public class HUD_Proto : MonoBehaviour
    {
        private GUIStyle big;
        private GUIStyle small;
        private Texture2D tex;

        /// <summary>IMGUI 默认字体没有中文字形（会显示成方块）——用系统字体兜底，找不到再退回默认。</summary>
        private static Font cjkFont;
        private static Font CjkFont
        {
            get
            {
                if (cjkFont != null) return cjkFont;
                cjkFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC" }, 16);
                return cjkFont;
            }
        }

        private void OnGUI()
        {
            if (big == null)
            {
                Font cjk = CjkFont;
                big = new GUIStyle(GUI.skin.label) { fontSize = 28, font = cjk };
                small = new GUIStyle(GUI.skin.label) { fontSize = 16, font = cjk };
                tex = Texture2D.whiteTexture;
            }

            // 回放/结算阶段隐藏调试 HUD（画面由 ResultScreen 呈现）
            if (!GameplaySnapshotService.TryGet(out GameplaySnapshot s)) return;
            if (s.LevelState != "Playing") return;

            // 层数
            string layers = new string('★', s.CurrentLayers) + new string('☆', Mathf.Max(0, s.MaxLayers - s.CurrentLayers));
            GUI.Label(new Rect(10, 8, 300, 40), layers, big);

            // 层数耗尽提示（静止永不回层是核心机制，必须让玩家知道怎么充能）
            if (s.CurrentLayers <= 0)
                GUI.Label(new Rect(10, 118, 420, 22), "斩击层数耗尽——移动（WASD）充能", small);

            // 流速 / 视觉流速 / 行为 / 游戏时间 / 顿帧
            string hitStop = s.IsHitStopped ? "  ‹顿帧›" : "";
            GUI.Label(new Rect(10, 52, 700, 26),
                $"流速 {s.FlowRate:0.00}x  |  视觉 {s.VisualFlowRate:0.00}x  |  行为 {s.Behavior}  |  游戏时间 {s.GameTime:0.0}s{hitStop}",
                small);

            // 配装：武器 + 饰品（技能系统调试）
            GUI.Label(new Rect(10, 196, 700, 22),
                $"武器 {s.WeaponName}{(s.LoadoutFallback ? "（代码兜底）" : "")}  |  饰品 {s.AccessoryCount} 件",
                small);

            // 蓄力进度条
            if (s.Behavior == "Charging")
            {
                bool full = s.ChargeProgress >= 0.999f;
                GUI.color = full ? new Color(1f, 1f, 1f, 0.95f) : new Color(0.86f, 0.86f, 0.88f, 0.9f);
                GUI.DrawTexture(new Rect(10, 80, 220 * s.ChargeProgress, 10), tex);
                GUI.color = new Color(1f, 1f, 1f, 0.4f);
                GUI.DrawTexture(new Rect(10, 80, 220, 1), tex);
                GUI.DrawTexture(new Rect(10, 89, 220, 1), tex);
                GUI.color = Color.white;
                GUI.Label(new Rect(238, 74, 220, 20),
                    full ? "蓄力 已满 · 松手出刀" : $"蓄力 {s.ChargeProgress * 100:0}%", small);
            }

            // 流斩剩余
            if (s.Behavior == "FlowSlide")
                GUI.Label(new Rect(10, 100, 300, 22), "流斩中：左键开新刀 / 等待滑行结束", small);

            // 血条
            {
                Rect bg = new Rect(10, 140, 220, 12);
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(bg, tex);
                float hp01 = s.MaxHp > 0f ? Mathf.Clamp01(s.Hp / s.MaxHp) : 0f;
                GUI.color = hp01 > 0.35f ? new Color(0.85f, 0.15f, 0.35f) : new Color(1f, 0.25f, 0.15f);
                GUI.DrawTexture(new Rect(bg.x, bg.y, bg.width * hp01, bg.height), tex);
                GUI.color = Color.white;
                GUI.Label(new Rect(238, 136, 180, 20), $"HP {s.Hp:0} / {s.MaxHp:0}", small);
            }

            // 残敌计数
            GUI.Label(new Rect(10, 160, 420, 22),
                $"残敌 {s.RemainingEnemies} / {s.TotalEnemies}    击杀 {s.Kills}", small);
        }
    }
}
