using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 战斗特效「三色语汇 + 节奏」的唯一编辑位置（2026-11-21 特效优化 P3）。
    /// 数据资产：Assets/Data/VFX/VFXConfig.asset（已登记编辑地图）。
    /// 纪律：白热/红敌/白物灰尘都在这里定色；青色不属于战斗特效（青只属于时停界膜）。
    /// 组件未指定本资产时回退到 <see cref="Fallback"/>（代码内置默认，自愈，不会空引用）。
    /// </summary>
    [CreateAssetMenu(menuName = "SWORD/VFX Profile", fileName = "VFXConfig")]
    public class VFXConfig : ScriptableObject
    {
        [Header("三色板（战斗特效）")]
        [Tooltip("敌人本色（碎屑/命中火花的基色）")]
        public Color enemyTint = new Color(0.85f, 0.08f, 0.06f, 1f);
        [Tooltip("白物本色（碎屑基色）")]
        public Color whiteTint = new Color(0.92f, 0.92f, 0.93f, 1f);
        [Tooltip("红系目标的碎屑高光（白热芯）")]
        public Color hotCore = new Color(1f, 0.85f, 0.75f, 1f);
        [Tooltip("白系目标的碎屑主体（偏暗，白底可读）")]
        public Color dustLight = new Color(0.62f, 0.62f, 0.64f, 1f);
        [Tooltip("白系目标的碎屑尾色")]
        public Color dustDark = new Color(0.42f, 0.42f, 0.44f, 1f);

        [Header("刀光 / 刀痕")]
        [Tooltip("刀光默认色（HDR 白热；武器数据 trailColor 优先）")]
        public Color slashColor = new Color(1.7f, 1.7f, 1.7f, 1f);
        [Tooltip("地面刀痕默认色（HDR）")]
        public Color scarColor = new Color(1.4f, 1.4f, 1.45f, 1f);

        [Header("地面刀痕（数字乱码消散）")]
        [Tooltip("刀痕材质（Sword/GroundScarDigital；空=运行时 Shader.Find 兜底）。引用它也保证 Build 不剥离 shader")]
        public Material scarMaterial;
        [Tooltip("起点宽度（世界单位）：起刀处窄")]
        public float scarWidthStart = 0.05f;
        [Tooltip("最粗处宽度（世界单位）；武器 trailWidth>0 时改用「武器刀光/斩击总宽」")]
        public float scarWidthMax = 0.4f;
        [Tooltip("收口宽度（世界单位）：刀头收拢")]
        public float scarWidthEnd = 0.08f;
        [Tooltip("最粗处位置（沿刀路归一化；0.66 = 斩击 2/3 处）")]
        [Range(0.2f, 0.95f)] public float scarWidthPeak = 0.66f;
        [Tooltip("刀痕存留时长（游戏时间秒）——时停中不流逝")]
        public float scarLifetime = 1.8f;
        [Tooltip("寿命中开始数字消散的比例（0.45=前 45% 保持，后 55% 乱码侵蚀）")]
        [Range(0f, 0.9f)] public float scarDissolveStart = 0.45f;
        [Tooltip("沿刀向乱码块数（越大块越细，越像数据流）")]
        [Range(4f, 160f)] public float scarGlitchCellsAlong = 56f;
        [Tooltip("横向乱码块数（刀痕宽向的块数）")]
        [Range(1f, 12f)] public float scarGlitchCellsAcross = 3f;
        [Tooltip("乱码高光强度（前沿字符残片/扫描条亮度）")]
        [Range(0f, 2f)] public float scarGlitchStrength = 1f;
        [Tooltip("侵蚀前沿块状横向错位（数据损坏撕裂感）")]
        [Range(0f, 0.3f)] public float scarGlitchShift = 0.1f;

        [Header("斩切面数字溶解（一分为二：从切面到整体）")]
        [Tooltip("材质模板（Sword/CutDissolveDigital；引用它也保证 Build 不剥离 shader）。美术细节在 Assets/Art/Shaders/CutDissolveDigital.shader")]
        public Material cutDissolveMaterial;
        [Tooltip("溶解时长（游戏时间秒）：半体寿命的最后这段时间里从切面溶解到整体")]
        [Range(0.2f, 6f)] public float cutDissolveSeconds = 1.6f;
        [Tooltip("侵蚀块密度（跨体直径的块数）")]
        [Range(2f, 40f)] public float cutErodeCells = 10f;
        [Tooltip("块阈值抖动（缺口不齐的程度）")]
        [Range(0f, 0.5f)] public float cutErodeJitter = 0.30f;
        [Tooltip("数字强度（切面常驻 / 溶解前沿加强）")]
        [Range(0f, 2f)] public float cutGlyphStrength = 1f;
        [Tooltip("数字沿世界上飘的速度（消散飘出）")]
        [Range(0f, 2f)] public float cutGlyphDrift = 0.35f;
        [Tooltip("刀光色溶解边缘强度（溶解色 = 武器刀光色）")]
        [Range(0f, 3f)] public float cutGlowStrength = 1.1f;
        [Tooltip("常驻数字质感强度（数据格/比特/扫描带）")]
        [Range(0f, 2f)] public float cutDataStrength = 1f;
        [Tooltip("断面底色倍率：1=完全沿用原生色（默认）；<1 才压暗，别把断面色带偏")]
        [Range(0.3f, 1.2f)] public float cutFaceTint = 1f;
        [Tooltip("数字/数据强调色取自目标自身（有 _EdgeCol 用边缘色，否则用本色提亮）；关掉则用下面的固定色")]
        public bool cutAccentFromObject = true;
        [Tooltip("固定数据色（仅当「强调色取自目标」关闭时使用）")]
        public Color cutDataColor = new Color(0.35f, 1.5f, 1.8f, 1f);
        [Tooltip("侵蚀软度：越小块边越硬（0.01=硬块，0.6=羽化）")]
        [Range(0.01f, 0.6f)] public float cutErodeSoftness = 0.12f;
        [Tooltip("数据扫描带速度")]
        [Range(0f, 4f)] public float cutScanSpeed = 0.5f;
        [Tooltip("数据格密度（同时决定数字字号）")]
        [Range(1f, 16f)] public float cutDataCells = 5f;
        [Tooltip("数据格点亮密度")]
        [Range(0f, 1f)] public float cutDataDensity = 0.4f;
        [Tooltip("色散错位（冷暖边）")]
        [Range(0f, 0.2f)] public float cutGlitchSplit = 0.03f;
        [Tooltip("Error 红块概率（溶解前沿闪烁的红块）")]
        [Range(0f, 0.5f)] public float cutErrorChance = 0.08f;
        [Tooltip("壳描边：全屏描边覆盖不到自绘 shader，切块在 shader 内自带一圈轮廓")]
        public bool cutOutlineOn = true;
        [Tooltip("壳描边宽度（物体空间米；0.01≈游戏视距下 1.5~2px）")]
        [Range(0f, 0.06f)] public float cutOutlineWidth = 0.035f;
        [Tooltip("暗物体的描边色（浅线，与 SceneOutline._OutlineColorLight 一致）")]
        public Color cutOutlineLight = new Color(0.86f, 0.87f, 0.90f, 1f);

        [Header("震屏（按事件分级）")]
        public float shakeOnHit = 0.08f;
        public float shakeOnKill = 0.20f;
        public float shakeOnBreak = 0.25f;

        [Header("濒死青色爆发（战役「敌我都脆」）")]
        [Tooltip("爆发色（HDR 青）。Three-Level 硬规则 2 的显式例外：青属爆发/时停/目标——不是战斗特效日常色")]
        public Color burstTint = new Color(0.4f, 2.6f, 2.9f, 1f);

        [Header("后处理 Bloom")]
        public float bloomIntensity = 1.1f;
        [Tooltip("阈值 1.15：白环境 base 0.92 不泛雾，只有 HDR 光源起辉")]
        public float bloomThreshold = 1.15f;

        [Header("碎块")]
        [Tooltip("同时存在的碎块上限（对象池容量上限）")]
        public int debrisPoolMax = 150;
        [Tooltip("断面白热时长（游戏时间秒）")]
        public float debrisHeatSeconds = 0.12f;

        [Header("碎块爆发手感（2026-12-02 接入）")]
        [Tooltip("起始矢量增益：explosionForce × 此倍率 = 初速")]
        public float debrisBurstGain = 6.5f;
        [Tooltip("线性阻尼（1/s）：越小飞得越远")]
        public float debrisBurstDrag = 1.2f;
        [Tooltip("角阻尼：越大翻滚停得越快")]
        public float debrisAngularDrag = 2.5f;
        [Tooltip("碎块再斩衍生小块的爆发力")]
        public float debrisSubBurstForce = 2.2f;
        [Tooltip("断面白热强度（HDR）")]
        public float debrisHeatIntensity = 2.2f;

        [Header("切半飞行手感（2026-12-02 接入）")]
        public float sliceLinearDrag = 0.9f;
        public float sliceAngularDrag = 2.2f;
        [Tooltip("左右分开时叠加的前向比例（0.9≈42°）")]
        public float sliceDiagonalForward = 0.9f;
        [Tooltip("击飞窗口时长（真实秒）")]
        public float sliceFlightSeconds = 0.6f;
        [Tooltip("击飞速度倍率")]
        public float sliceFlightSpeedScale = 0.32f;
        [Tooltip("击飞窗口内的重力")]
        public float sliceFlightGravity = 5f;
        [Tooltip("出生翻滚角（度）")]
        public float sliceSpinRollAngle = 26f;
        [Tooltip("翻滚角速度（度/秒）")]
        public float sliceSpinRate = 11f;

        private static VFXConfig fallback;

        /// <summary>内置兜底：组件未指定资产时使用（不写盘、不参与构建）。</summary>
        public static VFXConfig Fallback
        {
            get
            {
                if (fallback == null)
                {
                    fallback = CreateInstance<VFXConfig>();
                    fallback.name = "VFXConfig_Fallback";
                    fallback.hideFlags = HideFlags.DontSave;
                }
                return fallback;
            }
        }

        public static VFXConfig Resolve(VFXConfig profile) => profile != null ? profile : Fallback;

        /// <summary>目标本色偏红程度（0=白物，1=红敌）：碎屑/白热强度都按此插值。</summary>
        public float Redness(Color tint) => Mathf.Clamp01((tint.r - tint.g) * 3f);

        public Color BodyColor(Color tint)
            => Color.Lerp(dustLight, hotCore, Redness(tint));

        public Color DimColor(Color tint)
            => Color.Lerp(dustDark, new Color(tint.r * 0.9f, tint.g * 0.9f, tint.b * 0.9f, 1f), Redness(tint));
    }
}
