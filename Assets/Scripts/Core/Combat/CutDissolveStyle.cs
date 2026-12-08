using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 斩切面数字溶解的运行时参数（2026-11-29 用户新增：斩切面用与地面刀痕同款的特效，
    /// 从切面逐渐溶解到整体，溶解色取刀光色）。
    /// 唯一编辑位置是表现资产 <c>Assets/Data/VFX/VFXConfig.asset</c>「斩切面数字溶解」区块，
    /// 由 ShatterVFX.Awake 反向写入这里（Core 不引用 Presentation，与 DebrisSpawner 同款模式）。
    /// 本类只保存「本帧用得到的」参数；shader 内的美术细节在
    /// <c>Assets/Art/Shaders/CutDissolveDigital.shader</c> 与材质模板 <c>Assets/Art/Materials/CutDissolveDigital.mat</c>。
    /// </summary>
    public static class CutDissolveStyle
    {
        public const string ShaderName = "Sword/CutDissolveDigital";

        /// <summary>溶解时长（游戏时间秒）：半体寿命的最后这段时间里走完「切面 → 整体」。</summary>
        public static float DissolveSeconds = 1.6f;
        /// <summary>侵蚀块密度（跨体直径的块数）。</summary>
        public static float Cells = 10f;
        /// <summary>块阈值抖动（缺口不齐）。</summary>
        public static float Jitter = 0.30f;
        /// <summary>数字强度（断面常驻 / 溶解前沿加强）。</summary>
        public static float GlyphStrength = 1f;
        /// <summary>数字沿世界上飘的速度。</summary>
        public static float GlyphDrift = 0.35f;
        /// <summary>刀光色溶解边缘强度。</summary>
        public static float GlowStrength = 1.1f;
        /// <summary>常驻数字质感强度。</summary>
        public static float DataStrength = 1f;
        /// <summary>断面底色倍率：1=完全沿用原生色（默认），小于 1 只用于主观压暗。</summary>
        public static float CutFaceTint = 1f;
        /// <summary>数字/数据强调色是否取自目标自身（有 _EdgeCol 用边缘色，否则用本色提亮）。</summary>
        public static bool AccentFromObject = true;
        /// <summary>关闭「取自目标」时使用的固定数据色（项目默认青白）。</summary>
        public static Color DataColor = new Color(0.35f, 1.5f, 1.8f, 1f);
        /// <summary>侵蚀软度（块边缘硬度）。</summary>
        public static float Softness = 0.12f;
        /// <summary>数据扫描带速度。</summary>
        public static float ScanSpeed = 0.5f;
        /// <summary>数据格密度（同时决定数字字号）。</summary>
        public static float DataCells = 5f;
        /// <summary>数据格点亮密度。</summary>
        public static float DataDensity = 0.4f;
        /// <summary>色散错位。</summary>
        public static float GlitchSplit = 0.03f;
        /// <summary>Error 红块概率。</summary>
        public static float ErrorChance = 0.08f;
        /// <summary>壳描边开关（全屏描边覆盖不到自绘 shader，见 shader 注释）。</summary>
        public static bool OutlineOn = true;
        /// <summary>壳描边宽度（物体空间米）。</summary>
        public static float OutlineWidth = 0.035f;
        /// <summary>暗物体的描边色（浅线，与 SceneOutline 的 _OutlineColorLight 同值）。</summary>
        public static Color OutlineLight = new Color(0.86f, 0.87f, 0.90f, 1f);
        /// <summary>材质模板：提供 shader 引用（Build 不剥离）与美术参数底子；空则运行时 Shader.Find 兜底。</summary>
        public static Material Template;
        /// <summary>拿不到刀光色（非斩击渠道击破）时的兜底溶解色。</summary>
        public static Color DefaultSlashColor = new Color(1.4f, 1.4f, 1.45f, 1f);
    }
}
