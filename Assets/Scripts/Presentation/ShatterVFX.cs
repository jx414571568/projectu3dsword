using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;

namespace Sword.Presentation
{
    /// <summary>
    /// 战斗反馈 VFX（粒子/冲击波走游戏时间——时停中凝固在空中，流速恢复继续）：
    /// 碎裂爆散（碎屑 + 冲击波壳 + 相机震动）/ 敌人受击火花 / 子弹被斩火花 / 枪口闪光。
    /// 三色纪律（2026-11-21）：战斗特效只用「白热 + 目标本色」——红敌碎成红屑带白热芯，
    /// 白物碎成偏暗灰尘（白底靠阴影/描边可读）。青色只属于时停界膜，此处禁止出现。
    /// </summary>
    public class ShatterVFX : MonoBehaviour
    {
        [Header("参数来源（空=内置兜底）")]
        [SerializeField] private VFXConfig profile;

        [Header("爆散")]
        [SerializeField] private int emberCount = 18;
        [SerializeField] private float emberSpeed = 5f;
        [SerializeField] private float shockwaveMaxScale = 2.6f;
        // 2026-11-26 用户口径：斩开敌人的椭圆冲击波总时长两轮各减半（0.18s → 0.09s → 0.045s）
        [SerializeField] private float shockwaveDuration = 0.045f;

        private VFXConfig P => VFXConfig.Resolve(profile);

        private CameraRig rig;

        private void Awake()
        {
            // 材质工厂注册（2026-12-02 阶段 2-2）：Core 的碎块/子弹/切面材质创建走表现层，
            // 必须在任何一次碎裂/切块之前就绪（本组件 Awake 早于玩家输入）。
            ShatterVisualFactory.Register();

            // 碎块池参数与断面白热时长由表现资产统一驱动（Core 不引用 Presentation，反向写入）
            VFXConfig pp = P;
            DebrisSpawner.MaxActivePieces = Mathf.Max(16, pp.debrisPoolMax);
            DebrisSpawner.HeatSeconds = Mathf.Max(0f, pp.debrisHeatSeconds);
            DebrisSpawner.BurstGain = Mathf.Max(0.1f, pp.debrisBurstGain);
            DebrisSpawner.BurstDrag = Mathf.Max(0f, pp.debrisBurstDrag);
            DebrisSpawner.BurstAngularDrag = Mathf.Max(0f, pp.debrisAngularDrag);
            DebrisSpawner.SubBurstForce = Mathf.Max(0f, pp.debrisSubBurstForce);
            DebrisSpawner.HeatIntensity = Mathf.Max(0f, pp.debrisHeatIntensity);
            SliceSpawner.LinearDrag = Mathf.Max(0f, pp.sliceLinearDrag);
            SliceSpawner.AngularDrag = Mathf.Max(0f, pp.sliceAngularDrag);
            SliceSpawner.DiagonalForward = Mathf.Max(0f, pp.sliceDiagonalForward);
            SliceSpawner.FlightSeconds = Mathf.Max(0.01f, pp.sliceFlightSeconds);
            SliceSpawner.FlightSpeedScale = Mathf.Max(0f, pp.sliceFlightSpeedScale);
            SliceSpawner.FlightGravity = pp.sliceFlightGravity;
            SliceSpawner.SpinRollAngle = pp.sliceSpinRollAngle;
            SliceSpawner.SpinRate = pp.sliceSpinRate;

            // 斩切面数字溶解（2026-11-29）：同样反向写入 Core 静态参数，唯一编辑位置仍是 VFXConfig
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

        private void Start()
        {
            rig = (CameraRig)FindObjectOfType(typeof(CameraRig));
        }

        private void OnEnable()
        {
            EventBus.Subscribe<Shattered>(OnShattered);
            EventBus.Subscribe<EnemyHit>(OnEnemyHit);
            EventBus.Subscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Subscribe<DebrisSlashed>(OnDebrisSlashed);
            EventBus.Subscribe<BulletFired>(OnBulletFired);
            EventBus.Subscribe<ProjectileDespawned>(OnProjectileDespawned);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<Shattered>(OnShattered);
            EventBus.Unsubscribe<EnemyHit>(OnEnemyHit);
            EventBus.Unsubscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Unsubscribe<DebrisSlashed>(OnDebrisSlashed);
            EventBus.Unsubscribe<BulletFired>(OnBulletFired);
            EventBus.Unsubscribe<ProjectileDespawned>(OnProjectileDespawned);
        }

        private void OnShattered(Shattered evt)
        {
            bool enemy = evt.Source == ShatterSource.Enemy;
            Color tint = evt.Tint != default
                ? evt.Tint
                : (enemy ? P.enemyTint : P.whiteTint);

            // 红敌：满密度碎屑 + 白热芯；白物：减半密度、偏暗灰尘（白底上过亮的粒子等于隐形）
            int count = enemy ? emberCount : Mathf.Max(6, emberCount / 2);
            PlayEmbers(evt.ImpactPoint, count, emberSpeed * 1.6f, evt.Direction, tint);
            PlayVectorShock(evt.ImpactPoint, evt.Direction, tint);
            if (rig != null) rig.AddShake(enemy ? P.shakeOnKill : P.shakeOnBreak);
        }

        private void OnEnemyHit(EnemyHit evt)
        {
            PlayEmbers(evt.Position, 10, 4f, default, P.enemyTint);
            if (rig != null) rig.AddShake(P.shakeOnHit);
        }

        private void OnBulletSlashed(BulletSlashed evt)
            => PlayEmbers(evt.Position, 14, 5f, default, P.whiteTint);

        private void OnDebrisSlashed(DebrisSlashed evt)
            => PlayEmbers(evt.Position, 8, 4f, evt.Direction, P.whiteTint);

        private void OnBulletFired(BulletFired evt)
            => PlayEmbers(evt.Position, 5, 1.5f, default, P.enemyTint);

        private void OnProjectileDespawned(ProjectileDespawned evt)
            => PlayEmbers(evt.Position, 8, 3f, default, P.whiteTint);

        private void PlayEmbers(Vector3 at, int count, float speed, Vector3 dir, Color tint)
        {
            GameObject go = new GameObject("EmberBurst");
            go.transform.position = at;
            ParticleSystem ps = go.AddComponent<ParticleSystem>();

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (renderer != null) renderer.sharedMaterial = EmberMaterial;

            var main = ps.main;
            main.loop = false;
            main.playOnAwake = true;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
            main.gravityModifier = 0.45f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            // 矢量模式：沿斩击方向的锥形喷流（爆发感与刀向一致）；无方向时球形均匀爆散
            bool directional = dir.sqrMagnitude > 0.001f;
            var shape = ps.shape;
            if (directional)
            {
                go.transform.rotation = Quaternion.LookRotation(dir.normalized);
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 26f;   // 收窄锥：喷流而非圆爆
                shape.radius = 0.18f;
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.25f;
            }

            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.9f);
            main.startColor = new ParticleSystem.MinMaxGradient(DeriveBodyColor(tint), DeriveDimColor(tint));

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = BuildFadeGradient(tint);

            ps.Play();
            // 游戏时间自毁：时停中碎屑凝固（scaled 生命计时，不用 DebrisPiece——那是碎块池的成员）
            go.AddComponent<ScaledLifetime>().Init(3f);
        }

        /// <summary>红系目标：白热芯 → 红；白系目标：浅灰 → 中灰（白底上靠暗差可读）。</summary>
        private Color DeriveBodyColor(Color tint) => P.BodyColor(tint);

        private Color DeriveDimColor(Color tint) => P.DimColor(tint);

        private Gradient BuildFadeGradient(Color tint)
        {
            float redness = P.Redness(tint);
            Color core = Color.Lerp(new Color(0.78f, 0.78f, 0.80f), Color.white, redness);
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(core, 0f),
                        new GradientColorKey(DeriveBodyColor(tint), 0.35f),
                        new GradientColorKey(DeriveDimColor(tint), 1f) },
                new[] { new GradientAlphaKey(1f, 0f),
                        new GradientAlphaKey(0.75f, 0.45f),
                        new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>
        /// 碎屑材质：HDR 白底 × 逐粒子颜色。
        /// 白色 1.4 让红余烬越过 Bloom 阈值（发光），而白物灰尘（≈0.62×1.4=0.87）不发光。
        /// </summary>
        private static Material emberMat;
        private static Material EmberMaterial
        {
            get
            {
                if (emberMat == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    emberMat = new Material(sh) { name = "VFX_Ember" };
                    Texture2D dot = SoftDotTexture;
                    if (dot != null)
                    {
                        if (emberMat.HasProperty("_BaseMap")) emberMat.SetTexture("_BaseMap", dot);
                        if (emberMat.HasProperty("_MainTex")) emberMat.SetTexture("_MainTex", dot);
                    }
                    Color c = new Color(1.4f, 1.4f, 1.4f, 1f);
                    if (emberMat.HasProperty("_BaseColor")) emberMat.SetColor("_BaseColor", c);
                    if (emberMat.HasProperty("_Color")) emberMat.SetColor("_Color", c);
                    ConfigureTransparent(emberMat, additive: false);
                }
                return emberMat;
            }
        }

        private static Material shockMat;
        private static Material ShockwaveMaterial
        {
            get
            {
                if (shockMat == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    shockMat = new Material(sh) { name = "VFX_Shock" };
                    Color c = new Color(1.6f, 1.6f, 1.6f, 1f);
                    if (shockMat.HasProperty("_BaseColor")) shockMat.SetColor("_BaseColor", c);
                    if (shockMat.HasProperty("_Color")) shockMat.SetColor("_Color", c);
                    ConfigureTransparent(shockMat, additive: false);
                }
                return shockMat;
            }
        }

        /// <summary>程序化柔光点：不给粒子贴图时默认是白色方块，碎屑会变成"马赛克方片"。</summary>
        private static Texture2D softDot;
        private static Texture2D SoftDotTexture
        {
            get
            {
                if (softDot != null) return softDot;
                const int size = 32;
                softDot = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "VFX_EmberDot",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float v = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01(1f - r);
                    a *= a;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
                softDot.SetPixels32(px);
                softDot.Apply(false, true);
                return softDot;
            }
        }

        private static void ConfigureTransparent(Material m, bool additive)
        {            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend",
                (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        /// <summary>
        /// 定向冲击波：沿斩击方向拉长的扁光带，快速前冲膨胀并淡出——矢量的"斩劲"。
        /// 颜色跟随目标本色（红敌白热、白物灰白），scaled 时间（时停中凝固）。
        /// </summary>
        private void PlayVectorShock(Vector3 at, Vector3 dir, Color tint)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "VectorShock";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = at;
            if (dir.sqrMagnitude > 0.001f)
                go.transform.rotation = Quaternion.LookRotation(dir.normalized);
            go.GetComponent<Renderer>().sharedMaterial = ShockwaveMaterial;

            float redness = P.Redness(tint);
            Color shell = Color.Lerp(new Color(0.78f, 0.78f, 0.80f, 0.55f),
                                     new Color(1.6f, 1.6f, 1.6f, 0.65f), redness);
            go.AddComponent<VectorShockAnim>().Init(shockwaveMaxScale, shockwaveDuration, shell);
        }

        /// <summary>定向冲击波：scaled 时间沿自身 Z（斩向）膨胀淡出——时停中凝固。</summary>
        private sealed class VectorShockAnim : MonoBehaviour
        {
            private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
            private static readonly int ColorId = Shader.PropertyToID("_Color");

            private float maxScale;
            private float duration;
            private float timer;
            private Color baseColor;
            private Renderer rend;
            private MaterialPropertyBlock mpb;
            private int colorId;

            public void Init(float maxScale, float duration, Color color)
            {
                this.maxScale = maxScale;
                this.duration = duration;
                baseColor = color;

                rend = GetComponent<Renderer>();
                mpb = new MaterialPropertyBlock();
                colorId = rend.sharedMaterial != null && rend.sharedMaterial.HasProperty("_BaseColor")
                    ? BaseColorId : ColorId;

                // 扁锥起始：横向窄、纵向（斩向）长
                transform.localScale = new Vector3(0.4f, 0.4f, 0.8f);
            }

            private void Update()
            {
                timer += PresentationClock.Visual; // 游戏时间
                float t = Mathf.Clamp01(timer / duration);
                float ease = 1f - (1f - t) * (1f - t); // ease-out：出膛快、收尾慢
                // 横向扩张有限、纵向沿斩向冲出：矢量爆发的轮廓
                float xz = Mathf.Lerp(0.4f, 0.9f, ease);
                float z = Mathf.Lerp(0.8f, maxScale * 0.9f, ease);
                transform.localScale = new Vector3(xz, xz, z);

                Color c = baseColor;
                c.a *= (1f - t) * (1f - t);
                if (rend != null)
                {
                    mpb.SetColor(colorId, c);
                    rend.SetPropertyBlock(mpb);
                }
                if (t >= 1f) Destroy(gameObject);
            }
        }

        /// <summary>scaled 时间自毁（游戏时间）：时停中不流逝——用于碎屑等短命表现物。</summary>
        private sealed class ScaledLifetime : MonoBehaviour
        {
            private float ttl;
            private float timer;

            public void Init(float seconds) => ttl = seconds;

            private void Update()
            {
                timer += PresentationClock.Visual;
                if (timer >= ttl) Destroy(gameObject);
            }
        }
    }
}
