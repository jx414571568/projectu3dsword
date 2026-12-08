using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Presentation
{
    /// <summary>
    /// 斩切面数字溶解的调试场景驱动器（2026-11-30 用户要求）：
    /// 把目标排成一行按间隔循环切开，走与游戏**完全相同**的 SliceSpawner 路径，
    /// 并且每帧把 VFXConfig 的「斩切面数字溶解」参数反向写入 CutDissolveStyle——
    /// 所以在 Inspector 里改数值立刻生效，不必重进 Play。
    ///
    /// 快捷键：Space 立即切当前槽 / Tab 换目标 / R 清场 / 1-3 直接切对应槽 / P 暂停自动循环。
    /// 本组件只服务调试场景（Assets/Scenes/Debug/CutDissolveLab.unity），不参与正式关卡。
    /// </summary>
    public class CutDissolveLab : MonoBehaviour
    {
        [System.Serializable]
        public class Entry
        {
            public string label = "目标";
            public Material material;
            public Vector3 size = new Vector3(1.0f, 1.4f, 0.9f);
            [Tooltip("相对槽位的 Y 偏移（0 = 底面贴地）")]
            public float yOffset;
        }

        [Header("参数源（Inspector 改动实时生效）")]
        [SerializeField] private VFXConfig profile;

        [Header("循环切割")]
        [SerializeField] private bool autoLoop = true;
        [Tooltip("每隔多少真实秒切一刀")]
        [SerializeField] private float interval = 3.2f;
        [Tooltip("半体寿命（游戏秒）：溶解在这段寿命的最后 cutDissolveSeconds 内开始")]
        [SerializeField] private float lifetime = 3.2f;
        [SerializeField] private float force = 2.2f;
        [Tooltip("刀光色（默认樱花刀 HDR 暖白，= SakuraBlade.trailColor）")]
        [SerializeField] private Color slashColor = new Color(2.55f, 2.35f, 2.3f, 1f);
        [Tooltip("刀向：切面法线 = up × 刀向；right → 两块沿镜头前后分开、切面朝向镜头")]
        [SerializeField] private Vector3 slashDirection = Vector3.right;

        [Header("槽位")]
        [Tooltip("槽位 X 坐标；默认单槽居中——循环在同一位置换目标材质最方便对比")]
        [SerializeField] private float[] slotX = { 0f };
        [Tooltip("调试场景里强制关闭时停鱼眼（_TimeStopIntensity=0），避免边缘六边形影响配色判断")]
        [SerializeField] private bool suppressTimeStopFx = true;

        [Header("目标定义（空 = 运行时内置白/红/构件三种）")]
        [SerializeField] private List<Entry> entries = new List<Entry>();

        [Header("调试显示")]
        [SerializeField] private bool showHud = true;

        private float timer;
        private int entryIndex;
        private int slashCounter;
        private float fps;
        private Font hudFont;

        private void Awake()
        {
            if (entries == null || entries.Count == 0) entries = BuildDefaultEntries();
            hudFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 14);
            PushStyle();
        }

        private void Update()
        {
            PushStyle(); // 实时：Inspector 改 VFXConfig 立刻作用于下一次切块
            if (suppressTimeStopFx) Shader.SetGlobalFloat("_TimeStopIntensity", 0f);

            HandleHotkeys();

            fps = Mathf.Lerp(fps, 1f / Mathf.Max(1e-4f, PresentationClock.Unscaled), 0.1f);
            timer += PresentationClock.Unscaled;
            if (autoLoop && timer >= Mathf.Max(0.2f, interval))
            {
                timer = 0f;
                CutSlot(entryIndex);
                entryIndex = (entryIndex + 1) % Mathf.Max(1, entries.Count);
            }
        }

        private void PushStyle()
        {
            VFXConfig pp = VFXConfig.Resolve(profile);
            CutDissolveStyle.DissolveSeconds = Mathf.Max(0.2f, pp.cutDissolveSeconds);
            CutDissolveStyle.Cells = Mathf.Max(2f, pp.cutErodeCells);
            CutDissolveStyle.Jitter = Mathf.Clamp(pp.cutErodeJitter, 0f, 0.5f);
            CutDissolveStyle.GlyphStrength = Mathf.Max(0f, pp.cutGlyphStrength);
            CutDissolveStyle.GlyphDrift = Mathf.Max(0f, pp.cutGlyphDrift);
            CutDissolveStyle.GlowStrength = Mathf.Max(0f, pp.cutGlowStrength);
            CutDissolveStyle.DataStrength = Mathf.Max(0f, pp.cutDataStrength);
            CutDissolveStyle.CutFaceTint = Mathf.Clamp(pp.cutFaceTint, 0.3f, 1.2f);
            CutDissolveStyle.AccentFromObject = pp.cutAccentFromObject;
            CutDissolveStyle.DataColor = pp.cutDataColor;
            CutDissolveStyle.Softness = Mathf.Clamp(pp.cutErodeSoftness, 0.01f, 0.6f);
            CutDissolveStyle.ScanSpeed = Mathf.Max(0f, pp.cutScanSpeed);
            CutDissolveStyle.DataCells = Mathf.Max(1f, pp.cutDataCells);
            CutDissolveStyle.DataDensity = Mathf.Clamp01(pp.cutDataDensity);
            CutDissolveStyle.GlitchSplit = Mathf.Clamp(pp.cutGlitchSplit, 0f, 0.2f);
            CutDissolveStyle.ErrorChance = Mathf.Clamp(pp.cutErrorChance, 0f, 0.5f);
            CutDissolveStyle.OutlineOn = pp.cutOutlineOn;
            CutDissolveStyle.OutlineWidth = Mathf.Max(0f, pp.cutOutlineWidth);
            CutDissolveStyle.OutlineLight = pp.cutOutlineLight;
            CutDissolveStyle.Template = pp.cutDissolveMaterial;
            CutDissolveStyle.DefaultSlashColor = pp.slashColor;
        }

        private void HandleHotkeys()
        {
            if (Input.GetKeyDown(KeyCode.Space)) CutSlot(entryIndex);
            if (Input.GetKeyDown(KeyCode.Tab)) entryIndex = (entryIndex + 1) % Mathf.Max(1, entries.Count);
            if (Input.GetKeyDown(KeyCode.R)) ClearAll();
            if (Input.GetKeyDown(KeyCode.P)) autoLoop = !autoLoop;
            for (int i = 0; i < 3; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) CutSlot(i);
        }

        /// <summary>在槽位生成目标并沿刀面一分为二（与游戏同一条 SliceSpawner 路径）。</summary>
        public void CutSlot(int index)
        {
            if (entries == null || entries.Count == 0) return;
            Entry e = entries[Mathf.Clamp(index, 0, entries.Count - 1)];
            if (e == null || e.material == null) return;

            // 单槽：所有目标都切在同一个位置；多槽：每个目标用各自的槽（便于并排对比）
            float x = slotX == null || slotX.Length == 0 ? 0f
                : slotX.Length == 1 ? slotX[0]
                : slotX[Mathf.Clamp(index, 0, slotX.Length - 1)];
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "LabTarget_" + e.label;
            go.transform.position = new Vector3(x, e.size.y * 0.5f + 0.01f + e.yOffset, 0f);
            go.transform.localScale = e.size;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.GetComponent<Renderer>().sharedMaterial = e.material;

            Vector3 dir = slashDirection.sqrMagnitude > 0.0001f ? slashDirection.normalized : Vector3.right;
            bool ok = SliceSpawner.SpawnHalves(go, go.transform.position, dir,
                Mathf.Max(0.2f, force), Mathf.Max(0.6f, lifetime), ++slashCounter, slashColor);
            Destroy(go);
            if (!ok) Debug.LogWarning("[CutDissolveLab] 切分失败：" + e.label + "（网格不可读？）");
        }

        public void ClearAll()
        {
            foreach (var h in FindObjectsOfType<SlicedHalfPiece>())
                if (h != null) Destroy(h.gameObject);
        }

        private void OnGUI()
        {
            if (!showHud) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
            if (hudFont != null) style.font = hudFont;
            GUILayout.BeginArea(new Rect(12, 12, 430, 330), GUI.skin.box);
            GUILayout.Label("<b>Cut Dissolve Lab</b>  斩切面数字溶解调试", style);
            GUILayout.Label($"循环: {(autoLoop ? "开" : "关")}   间隔 {interval:F2}s   寿命 {lifetime:F2}s   FPS {fps:F0}", style);
            GUILayout.Label($"下一目标: [{entryIndex}] {(entries.Count > entryIndex ? entries[entryIndex].label : "-")}", style);
            GUILayout.Space(4);
            VFXConfig pp = VFXConfig.Resolve(profile);
            GUILayout.Label($"溶解 {pp.cutDissolveSeconds:F2}s   块密度 {pp.cutErodeCells:F0}   抖动 {pp.cutErodeJitter:F2}", style);
            GUILayout.Label($"数字 {pp.cutGlyphStrength:F2}   上飘 {pp.cutGlyphDrift:F2}   刀光边 {pp.cutGlowStrength:F2}", style);
            GUILayout.Label($"数据 {pp.cutDataStrength:F2}   断面底色 ×{pp.cutFaceTint:F2}   强调色 {(pp.cutAccentFromObject ? "取目标" : "固定")}", style);
            GUILayout.Label($"软度 {pp.cutErodeSoftness:F2}   扫描 {pp.cutScanSpeed:F2}   数据格 {pp.cutDataCells:F0}/密度 {pp.cutDataDensity:F2}", style);
            GUILayout.Label($"色散 {pp.cutGlitchSplit:F2}   Error 概率 {pp.cutErrorChance:F2}", style);
            GUILayout.Space(4);
            GUILayout.Label("Space 切 / Tab 换目标 / R 清场 / P 暂停循环 / 1-3 指定槽", style);
            GUILayout.Label("调参数：Assets/Data/VFX/VFXConfig.asset（本场景实时生效）", style);
            GUILayout.EndArea();
        }

        private List<Entry> BuildDefaultEntries()
        {
            var list = new List<Entry>(3);

            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var white = new Material(lit) { name = "Lab_WhiteLit" };
            white.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.93f, 1f));
            list.Add(new Entry { label = "白物（Lit 白）", material = white, size = new Vector3(0.95f, 1.35f, 0.85f) });

            var red = new Material(lit) { name = "Lab_RedLit" };
            red.SetColor("_BaseColor", new Color(0.85f, 0.08f, 0.06f, 1f));
            red.EnableKeyword("_EMISSION");
            red.SetColor("_EmissionColor", new Color(0.45f, 0.03f, 0.02f, 1f));
            list.Add(new Entry { label = "敌人（Lit 红 + 自发光）", material = red, size = new Vector3(0.85f, 1.45f, 0.8f) });

            var panelShader = Shader.Find("Sword/CuttablePanel");
            if (panelShader != null)
            {
                var panel = new Material(panelShader) { name = "Lab_CuttablePanel" };
                panel.SetColor("_BaseCol", new Color(0.014f, 0.009f, 0.016f, 1f));
                panel.SetColor("_EdgeCol", new Color(1.0f, 0.22f, 0.58f, 1f));
                panel.SetFloat("_EdgeStrength", 0.85f);
                list.Add(new Entry { label = "可斩构件（CuttablePanel）", material = panel, size = new Vector3(1.1f, 2.2f, 1.1f) });
            }
            return list;
        }
    }
}
