using System.Collections.Generic;
using UnityEngine;
using Sword.Core;
using Sword.Core.Combat;

namespace Sword.Presentation
{
    /// <summary>
    /// 斩击「手感层」（2026-11-21 对齐 HTML 原型）：
    /// - 起手（SlashCast）：地面冲击环 + 白芯环 + 定向火花 + 屏幕闪光 + 推镜 + 震屏
    /// - 命中敌人（EnemyHit）：冲击环 + 折射切口 + 刀疤 + 火花 + 小闪光 + 推镜
    /// - 击杀/破物（Shattered）：大冲击环 + 白芯环 + 火花 + 屏幕闪光 + 推镜
    /// - 切弹（BulletSlashed）：小环 + 子弹对切两片 + 火花
    /// - 蓄满（ChargeCompleted）：多圈环 + 定向火花 + 闪光 + 推镜
    ///
    /// 时间语义（原型口径，35-combat.js updateFx）：
    ///   环 / 切口 / 刀疤 / 屏幕闪光 / 推镜 / 震屏 = 真实时间（unscaled）——时停里也会播完；
    ///   火花粒子 = 游戏时间（scaled）——时停中悬停，恢复流速继续飞。
    /// 全部对象池化 + 共享材质 + MaterialPropertyBlock（零 GC、零材质实例）。
    /// </summary>
    public class CombatFeedbackFx : MonoBehaviour
    {
        [Header("参数源（空=内置兜底）")]
        [SerializeField] private VFXConfig profile;

        [Header("容量")]
        [SerializeField] private int ringPoolSize = 56;
        [SerializeField] private int streakPoolSize = 32;

        [Header("屏幕闪光")]
        [Tooltip("全局倍率；0=关闭屏幕闪光（白环境里过亮时调小）")]
        [SerializeField, Range(0f, 1.5f)] private float screenFlashScale = 0.75f;

        [Header("推镜")]
        [Tooltip("全局推镜倍率；0=不推镜")]
        [SerializeField, Range(0f, 1.5f)] private float zoomScale = 1f;

        private VFXConfig P => VFXConfig.Resolve(profile);

        private static readonly Color WhiteHot = new Color(2.4f, 2.4f, 2.4f, 1f);
        private static readonly Color WhiteCore = new Color(3.1f, 3.1f, 3.1f, 1f);

        // ---- 环 / 切口 / 刀疤 池 ----
        private sealed class Sprite
        {
            public GameObject Go;
            public Transform Tr;
            public MeshRenderer Rend;
            public MaterialPropertyBlock Mpb;
            public Color Color;
            public float Timer;
            public float Duration;
            public float StartSize;
            public float EndSize;
            public float SizeY;
            public float EndSizeY;
            public float MaxAlpha = 1f;
            public Vector3 Axis;   // 非零 = 沿该向量在相机平面内拉长（切口/速度线）
            public bool Ground;    // true = 平铺地面（XZ），false = 面向相机
        }

        private readonly List<Sprite> ringsActive = new List<Sprite>(32);
        private readonly Stack<Sprite> ringsFree = new Stack<Sprite>(32);
        private readonly List<Sprite> streaksActive = new List<Sprite>(16);
        private readonly Stack<Sprite> streaksFree = new Stack<Sprite>(16);
        private readonly List<Sprite> seamsActive = new List<Sprite>(8);
        private readonly Stack<Sprite> seamsFree = new Stack<Sprite>(8);

        private ParticleSystem sparks;
        private Camera cam;
        private CameraRig rig;
        private float flashAlpha;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private void Awake()
        {
            BuildSparkSystem();
        }

        private void Start()
        {
            rig = (CameraRig)FindObjectOfType(typeof(CameraRig));
        }

        private void OnEnable()
        {
            EventBus.Subscribe<SlashCast>(OnSlashCast);
            EventBus.Subscribe<ChargeCompleted>(OnChargeCompleted);
            EventBus.Subscribe<EnemyHit>(OnEnemyHit);
            EventBus.Subscribe<Shattered>(OnShattered);
            EventBus.Subscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Subscribe<DebrisSlashed>(OnDebrisSlashed);
            EventBus.Subscribe<EnemyDied>(OnEnemyDied);
            EventBus.Subscribe<CutSeam>(OnCutSeam);
            EventBus.Subscribe<NearHitBurst>(OnNearHitBurst);
            EventBus.Subscribe<BulletFired>(OnBulletFired);
            EventBus.Subscribe<EnemyMaterialized>(OnEnemyMaterialized);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<SlashCast>(OnSlashCast);
            EventBus.Unsubscribe<ChargeCompleted>(OnChargeCompleted);
            EventBus.Unsubscribe<EnemyHit>(OnEnemyHit);
            EventBus.Unsubscribe<Shattered>(OnShattered);
            EventBus.Unsubscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Unsubscribe<DebrisSlashed>(OnDebrisSlashed);
            EventBus.Unsubscribe<EnemyDied>(OnEnemyDied);
            EventBus.Unsubscribe<CutSeam>(OnCutSeam);
            EventBus.Unsubscribe<NearHitBurst>(OnNearHitBurst);
            EventBus.Unsubscribe<BulletFired>(OnBulletFired);
            EventBus.Unsubscribe<EnemyMaterialized>(OnEnemyMaterialized);
        }

        private Camera Cam => cam != null ? cam : cam = Camera.main;

        // ============================================================
        // 事件 → 表现
        // ============================================================

        private void OnSlashCast(SlashCast evt)
        {
            Vector3 at = evt.Position;
            Color hot = WhiteHot;
            float charge = Mathf.Clamp01(evt.ChargeProgress);

            SpawnRing(at, 0.18f, 1.05f + charge * 0.55f, 0.28f, hot);
            SpawnRing(at, 0.10f, 0.62f + charge * 0.25f, 0.20f, WhiteCore);
            EmitDirected(at, evt.Direction, 8, 3.4f, 6.5f, hot);
            if (evt.Charged) EmitDirected(at, evt.Direction, 8, 4.5f, 8f, WhiteCore);

            AddScreenFlash(0.05f + (evt.Charged ? 0.06f : 0f));
            Zoom(0.30f + (evt.Charged ? 0.35f : 0f));
            Shake(evt.Charged ? 0.10f : 0.06f);
        }

        private void OnChargeCompleted(ChargeCompleted evt)
        {
            Vector3 at = evt.Position;
            Color hot = WhiteHot;
            SpawnRing(at, 0.25f, 1.35f, 0.34f, hot);
            SpawnRing(at, 0.15f, 0.85f, 0.26f, WhiteCore);
            EmitSphere(at + Vector3.up * 0.15f, 14, 4.2f, 7f, hot);
            AddScreenFlash(0.22f);
            Zoom(0.50f);
            Shake(0.12f);
        }

        private void OnEnemyHit(EnemyHit evt)        {
            float r = evt.Radius > 0.01f ? evt.Radius : 0.45f;
            Vector3 at = evt.Position;
            Color hot = Color.Lerp(WhiteHot, new Color(2.9f, 0.55f, 0.40f, 1f), 0.55f);

            SpawnRing(at, 0.12f, 0.9f + r * 1.6f, 0.24f, hot);
            SpawnRing(at, 0.08f, 0.55f + r, 0.16f, WhiteCore);
            // 折射切口 + 残留刀疤（沿刀向、贴在命中点上）
            SpawnStreak(at, evt.Direction, r * 3.2f, 0.055f, 0.18f, WhiteCore);
            SpawnStreak(at, evt.Direction, r * 2.4f, 0.030f, 0.50f, new Color(1.2f, 1.2f, 1.22f, 1f));
            EmitDirected(at, evt.Direction, 9, 3.8f, 7f, hot);

            AddScreenFlash(0.08f);
            Zoom(0.38f);
            Shake(0.08f);
        }

        private void OnShattered(Shattered evt)
        {
            bool enemy = evt.Source == ShatterSource.Enemy;
            float r = 0.5f;
            Color tint = evt.Tint != default ? evt.Tint : (enemy ? P.enemyTint : P.whiteTint);
            Color hot = Color.Lerp(WhiteHot, new Color(2.8f, 0.6f, 0.45f, 1f), P.Redness(tint) * 0.7f);

            SpawnRing(evt.ImpactPoint, 0.2f, (enemy ? 2.1f : 1.7f) + r, 0.34f, hot);
            SpawnRing(evt.ImpactPoint, 0.12f, enemy ? 1.1f : 0.85f, 0.24f, WhiteCore);
            EmitDirected(evt.ImpactPoint, evt.Direction, enemy ? 16 : 10, 4.5f, 8f, hot);

            AddScreenFlash(enemy ? 0.30f : 0.22f);
            Zoom(enemy ? 0.75f : 0.6f);
        }

        private void OnEnemyDied(EnemyDied evt)
        {
            EmitSphere(evt.Position + Vector3.up * 0.2f, 10, 3.2f, 6f, WhiteHot);
        }

        private void OnBulletSlashed(BulletSlashed evt)
        {
            Vector3 at = evt.Position;
            SpawnRing(at, 0.08f, 0.46f, 0.16f, WhiteCore);

            // 子弹对切：沿刀面左右各留一片亮痕（时停下也读得出「被切成两片」）
            Vector3 dir = evt.Direction.sqrMagnitude > 0.0001f ? evt.Direction.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            if (side.sqrMagnitude < 0.001f) side = Vector3.right;
            side.Normalize();
            SpawnStreak(at + side * 0.10f, dir, 0.22f, 0.045f, 0.22f, WhiteHot);
            SpawnStreak(at - side * 0.10f, dir, 0.22f, 0.045f, 0.22f, WhiteHot);

            EmitDirected(at, dir, 5, 3.2f, 5.5f, WhiteHot);
            AddScreenFlash(0.02f);
            Zoom(0.14f);
        }

        private void OnDebrisSlashed(DebrisSlashed evt)
        {
            SpawnRing(evt.Position, 0.06f, 0.30f, 0.14f, WhiteHot);
            EmitDirected(evt.Position, evt.Direction, 4, 2.6f, 4.5f, WhiteHot);
        }

        /// <summary>
        /// 濒死弹刀（2026-11-29 用户要求「加强过程特效」）：四层同心青环 + 八向放射刀气 +
        /// 横向刀线十字 + 双层火花 + 屏幕闪光/震屏/推镜。回放中整体降级 50%（避免盖住重演）。
        /// Core 已在发布前完成弹/敌清理，这里纯表现。
        /// </summary>
        private void OnNearHitBurst(NearHitBurst evt)
        {
            Vector3 at = evt.Position;
            float r = Mathf.Max(1f, evt.Radius);
            Color cyan = P.burstTint;
            float k = ReplayDirector.IsReplaying ? 0.5f : 1f;

            // 四层同心青环：白热内芯 → 青环 → 更大冲击环
            SpawnRing(at, 0.20f, r * 0.45f, 0.18f, WhiteHot);
            SpawnRing(at, 0.28f, r * 0.85f, 0.30f, cyan);
            SpawnRing(at, 0.36f, r * 1.35f, 0.46f, cyan);
            SpawnRing(at, 0.55f, r * 2.10f, 0.62f,
                new Color(cyan.r * 0.55f, cyan.g * 0.85f, cyan.b * 1.10f, 1f));

            // 八向放射刀气：交替白热/青，读作「四面八方被弹开」
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 2f / 8f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0.06f, Mathf.Sin(a)).normalized;
                SpawnStreak(at + Vector3.up * 0.5f, dir, r * 1.10f, 0.055f, 0.30f,
                    i % 2 == 0 ? WhiteHot : cyan);
            }
            // 横向刀线十字：弹刀的主体动作轮廓
            SpawnStreak(at + Vector3.up * 0.5f, Vector3.right, r * 1.6f, 0.09f, 0.34f, WhiteHot);
            SpawnStreak(at + Vector3.up * 0.5f, Vector3.forward, r * 1.6f, 0.09f, 0.34f, WhiteHot);

            // 双层火花：慢青屑 + 快白热芯
            EmitSphere(at + Vector3.up * 0.4f, 36, 6.5f, 10f, cyan);
            EmitSphere(at + Vector3.up * 0.4f, 14, 3.0f, 6f, WhiteHot);

            AddScreenFlash(0.24f * k);
            Shake(0.34f * k);
            Zoom(0.30f * k);
        }

        /// <summary>能量弹发射（炮台枪口）：品红枪口环 + 顺弹向流光 + 少量火花（补完特效，2026-11-23）。</summary>
        private void OnBulletFired(BulletFired evt)
        {
            Vector3 at = evt.Position;
            Color magenta = new Color(1.6f, 0.5f, 1.5f, 1f);
            SpawnRing(at, 0.10f, 0.62f, 0.16f, magenta);
            SpawnStreak(at, evt.Direction, 0.55f, 0.05f, 0.12f, new Color(1.9f, 0.75f, 1.9f, 1f));
            EmitDirected(at, evt.Direction, 6, 3.2f, 6f, magenta);
            AddScreenFlash(0.02f);
        }

        /// <summary>
        /// 波次具现（数字空间 2026-11-23 补完特效）：双环 + 三道纵向数据流条 + 低速球状粒子。
        /// 刻意不加屏幕闪光/推镜——多敌同帧具现时刷屏；青白语汇＝「数据生成」读法。
        /// </summary>
        private void OnEnemyMaterialized(EnemyMaterialized evt)
        {
            Vector3 at = evt.Position;
            Color cyan = new Color(0.55f, 1.5f, 1.7f, 1f);
            SpawnRing(at, 0.22f, 1.5f, 0.30f, cyan);
            SpawnRing(at, 0.12f, 0.9f, 0.22f, new Color(1.4f, 1.4f, 1.45f, 1f));
            SpawnStreak(at + Vector3.up * 0.2f, Vector3.up, 2.0f, 0.05f, 0.26f, cyan);
            SpawnStreak(at + Vector3.up * 0.6f + Vector3.right * 0.35f, Vector3.up, 1.5f, 0.04f, 0.22f, cyan);
            SpawnStreak(at + Vector3.up * 0.4f - Vector3.right * 0.35f, Vector3.up, 1.5f, 0.04f, 0.22f, cyan);
            EmitSphere(at + Vector3.up * 0.5f, 8, 1.5f, 3f, cyan);
        }

        // ============================================================
        // 屏幕级反馈（真实时间）
        // ============================================================

        private void AddScreenFlash(float amount)
        {
            if (screenFlashScale <= 0f) return;
            // 回放降级（2026-11-26 用户反馈）：回放全屏白闪压到 35%（降 65%），避免盖住重演动作
            if (ReplayDirector.IsReplaying) amount *= 0.35f;
            flashAlpha = Mathf.Min(0.55f, flashAlpha + amount * screenFlashScale);
        }

        private void Zoom(float amount)
        {
            if (rig != null && zoomScale > 0f) rig.AddZoom(amount * zoomScale);
        }

        private void Shake(float amount)
        {
            if (rig != null) rig.AddShake(amount);
        }

        private void OnCutSeam(CutSeam evt)
        {
            SpawnSeam(evt.Center, evt.PlaneNormal, evt.CutDir, evt.Length, evt.Height, evt.Tint);
        }

        /// <summary>蓄力呼吸脉冲（ChargeAura 每 0.26s 调一次）：一圈从脚边扩散的白环。</summary>
        public void ChargePulse(Vector3 at, float progress)
        {
            SpawnRing(at, 0.42f, 1.0f + Mathf.Clamp01(progress) * 0.55f, 0.34f,
                new Color(1.5f, 1.5f, 1.55f, 1f));
        }

        /// <summary>
        /// 起步 / 停步脚下尘（PlayerMotionFx 调用，2026-11-26 手感升级）。
        /// 尘环走真实时间（跟着脚步当即扩散）；起步的尘点走游戏时间——
        /// 停步时世界即将冻结，尘点会吊在半空，因此停步只留尘环。
        /// </summary>
        public void Footstep(Vector3 at, float intensity, bool stopping)
        {
            float k = Mathf.Clamp01(intensity);
            Color dust = new Color(0.78f, 0.78f, 0.80f, 1f);
            SpawnRing(at, 0.10f, (stopping ? 0.40f : 0.32f) + 0.14f * k, 0.22f, dust);
            if (stopping)
                SpawnRing(at, 0.05f, 0.20f, 0.13f, new Color(0.55f, 0.55f, 0.58f, 1f));
            else
                EmitSphere(at + Vector3.up * 0.06f, 3 + Mathf.RoundToInt(3f * k), 1.0f, 2.2f, dust);
        }

        // ============================================================
        // 冲击环 / 切口 / 白热接缝
        // ============================================================

        private bool GroundRings
        {
            get
            {
                Camera c = Cam;
                return c == null || c.transform.forward.y < -0.35f;
            }
        }

        private void SpawnRing(Vector3 at, float startRadius, float endRadius, float life, Color color)
        {
            Sprite s = Take(ringsActive, ringsFree, ringPoolSize, RingMaterial);
            if (s == null) return;

            Vector3 p = at;
            bool ground = GroundRings;
            if (ground) p.y = 0.035f; // 贴地（水平竞技场）
            s.Tr.position = p;
            s.Ground = ground;
            s.Axis = Vector3.zero;
            s.StartSize = startRadius * 2f;
            s.EndSize = endRadius * 2f;
            s.SizeY = s.StartSize;
            s.EndSizeY = s.EndSize;
            s.MaxAlpha = 1f;
            s.Duration = Mathf.Max(0.02f, life);
            // 白环境里环很容易被 Bloom 推成一片白墙——统一压一档强度
            s.Color = new Color(color.r * 0.62f, color.g * 0.62f, color.b * 0.62f, color.a);
            s.Timer = 0f;
            s.Tr.localScale = new Vector3(s.StartSize, s.SizeY, 1f);
            ApplyOrientation(s);
            ApplySpriteAlpha(s, s.MaxAlpha);
            s.Go.SetActive(true);
        }

        private void SpawnStreak(Vector3 at, Vector3 axis, float length, float width, float life, Color color)
        {
            Sprite s = Take(streaksActive, streaksFree, streakPoolSize, StreakMaterial);
            if (s == null) return;

            s.Tr.position = at;
            s.Ground = false;
            s.Axis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.zero;
            s.StartSize = length;
            s.EndSize = length * 1.35f;
            s.SizeY = width;
            s.EndSizeY = width * 0.65f;
            s.MaxAlpha = 1f;
            s.Duration = Mathf.Max(0.02f, life);
            s.Color = color;
            s.Timer = 0f;
            s.Tr.localScale = new Vector3(s.StartSize, s.SizeY, 1f);
            ApplyOrientation(s);
            ApplySpriteAlpha(s, s.MaxAlpha);
            s.Go.SetActive(true);
        }

        /// <summary>切口白热薄片：躺在切割平面里，沿刀向 × 高度铺开，快速淡出。</summary>
        private void SpawnSeam(Vector3 center, Vector3 planeNormal, Vector3 cutDir, float length, float height, Color tint)
        {
            Sprite s = Take(seamsActive, seamsFree, 8, SeamMaterial);
            if (s == null) return;

            Color hot = Color.Lerp(WhiteCore, new Color(tint.r * 2.4f, tint.g * 2.4f, tint.b * 2.4f, 1f), 0.35f);
            s.Tr.position = center;
            s.Ground = false;
            s.Axis = Vector3.zero;
            s.StartSize = Mathf.Max(0.15f, length) * 0.98f;
            s.EndSize = s.StartSize * 1.06f;
            s.SizeY = Mathf.Max(0.15f, height) * 0.98f;
            s.EndSizeY = s.SizeY * 1.06f;
            s.MaxAlpha = 0.70f;
            s.Duration = 0.20f;
            s.Color = hot;
            s.Timer = 0f;
            s.Tr.localScale = new Vector3(s.StartSize, s.SizeY, 1f);

            // 平面法线 + 世界上方：局部 X 自动落在刀向（normal = up × cutDir）
            Vector3 up = Vector3.up;
            if (Mathf.Abs(Vector3.Dot(planeNormal, up)) > 0.95f) up = cutDir;
            s.Tr.rotation = Quaternion.LookRotation(planeNormal, up);

            ApplySpriteAlpha(s, s.MaxAlpha);
            s.Go.SetActive(true);
        }

        private Sprite Take(List<Sprite> active, Stack<Sprite> free, int cap, Material mat)
        {
            Sprite s = null;
            while (free.Count > 0)
            {
                Sprite candidate = free.Pop();
                if (candidate.Go != null) { s = candidate; break; }
            }
            if (s == null)
            {
                if (active.Count + free.Count >= cap) return null;
                s = CreateSprite(mat);
            }
            active.Add(s);
            return s;
        }

        private Sprite CreateSprite(Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "CombatFx";
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(transform, false);

            var rend = go.GetComponent<MeshRenderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            go.SetActive(false);
            return new Sprite
            {
                Go = go,
                Tr = go.transform,
                Rend = rend,
                Mpb = new MaterialPropertyBlock(),
            };
        }

        private void ApplyOrientation(Sprite s)
        {
            if (s.Ground)
            {
                s.Tr.rotation = Quaternion.Euler(90f, 0f, 0f);
                return;
            }
            Camera c = Cam;
            if (c == null) return;
            Vector3 forward = c.transform.forward;
            Vector3 up = c.transform.up;
            if (s.Axis.sqrMagnitude > 0.0001f)
            {
                Vector3 flat = Vector3.ProjectOnPlane(s.Axis, forward);
                if (flat.sqrMagnitude > 0.0001f) up = flat.normalized;
            }
            s.Tr.rotation = Quaternion.LookRotation(forward, up);
        }

        private void ApplySpriteAlpha(Sprite s, float alpha)
        {
            Color c = s.Color;
            c.a *= alpha;
            s.Mpb.SetColor(BaseColorId, c);
            s.Rend.SetPropertyBlock(s.Mpb);
        }

        private void Update()
        {
            float dt = PresentationClock.Unscaled;

            if (flashAlpha > 0.0005f)
                flashAlpha = Mathf.Max(0f, flashAlpha - dt * 5.2f);

            Tick(ringsActive, ringsFree, dt, 1.06f);
            Tick(streaksActive, streaksFree, dt, 1.06f);
            Tick(seamsActive, seamsFree, dt, 1.0f);
        }

        private void Tick(List<Sprite> active, Stack<Sprite> free, float dt, float expand)
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Sprite s = active[i];
                if (s.Go == null) { active.RemoveAt(i); continue; }

                s.Timer += dt;
                float k = Mathf.Clamp01(s.Timer / s.Duration);
                float ease = 1f - (1f - k) * (1f - k);

                float sx = Mathf.LerpUnclamped(s.StartSize, s.EndSize * expand, ease);
                float sy = Mathf.LerpUnclamped(s.SizeY, s.EndSizeY * expand, ease);
                s.Tr.localScale = new Vector3(sx, sy, 1f);

                ApplySpriteAlpha(s, s.MaxAlpha * (1f - k) * (1f - k));

                if (k >= 1f)
                {
                    s.Go.SetActive(false);
                    active.RemoveAt(i);
                    free.Push(s);
                }
            }
        }

        // ============================================================
        // 火花粒子（游戏时间：时停中悬停）
        // ============================================================

        private void BuildSparkSystem()
        {
            GameObject go = new GameObject("FeedbackSparks");
            go.transform.SetParent(transform, false);
            sparks = go.AddComponent<ParticleSystem>();
            sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = sparks.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 512;
            main.startSpeed = 0f;
            main.startLifetime = 0.25f;
            main.gravityModifier = 0.55f;

            var emission = sparks.emission;
            emission.enabled = false;
            var shape = sparks.shape;
            shape.enabled = false;

            var rend = sparks.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = SparkMaterial;
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.06f;
            rend.lengthScale = 1.4f;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            sparks.Play();
        }

        private void EmitDirected(Vector3 at, Vector3 dir, int count, float speedMin, float speedMax, Color color)
        {
            if (sparks == null) return;
            bool directional = dir.sqrMagnitude > 0.0001f;
            Vector3 axis = directional ? dir.normalized : Vector3.up;
            for (int i = 0; i < count; i++)
            {
                Vector3 vel;
                if (directional)
                {
                    float spread = Random.Range(-0.55f, 0.55f);
                    Vector3 side = Vector3.Cross(axis, Vector3.up);
                    if (side.sqrMagnitude < 0.001f) side = Vector3.right;
                    vel = (axis + side * spread).normalized * Random.Range(speedMin, speedMax);
                }
                else
                {
                    vel = Random.onUnitSphere * Random.Range(speedMin, speedMax);
                    vel.y = Mathf.Abs(vel.y) * 0.6f + 0.4f;
                }
                EmitSpark(at, vel, Random.Range(0.05f, 0.11f), Random.Range(0.14f, 0.28f), color);
            }
        }

        private void EmitSphere(Vector3 at, int count, float speedMin, float speedMax, Color color)
        {
            if (sparks == null) return;
            for (int i = 0; i < count; i++)
            {
                Vector3 vel = Random.onUnitSphere * Random.Range(speedMin, speedMax);
                vel.y = Mathf.Abs(vel.y) * 0.7f + 0.5f;
                EmitSpark(at, vel, Random.Range(0.05f, 0.12f), Random.Range(0.16f, 0.32f), color);
            }
        }

        private void EmitSpark(Vector3 pos, Vector3 vel, float size, float life, Color color)
        {
            var ep = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = vel,
                startSize = size,
                startLifetime = life,
                startColor = color,
            };
            sparks.Emit(ep, 1);
        }

        // ============================================================
        // 材质 / 贴图（程序化，无外部依赖）
        // ============================================================

        private static Texture2D ringTex;
        private static Texture2D RingTexture
        {
            get
            {
                if (ringTex != null) return ringTex;
                const int size = 64;
                ringTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "VFX_Ring",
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
                    float band = Mathf.Clamp01(1f - Mathf.Abs(r - 0.90f) / 0.075f);
                    band *= band;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(band) * 255f));
                }
                ringTex.SetPixels32(px);
                ringTex.Apply(false, true);
                return ringTex;
            }
        }

        private static Texture2D dotTex;
        private static Texture2D DotTexture
        {
            get
            {
                if (dotTex != null) return dotTex;
                const int size = 32;
                dotTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "VFX_Dot",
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
                dotTex.SetPixels32(px);
                dotTex.Apply(false, true);
                return dotTex;
            }
        }

        private static Material ringMat;
        private static Material RingMaterial => ringMat != null ? ringMat : ringMat = BuildSpriteMaterial("VFX_RingMat", RingTexture);

        private static Material streakMat;
        private static Material StreakMaterial => streakMat != null ? streakMat : streakMat = BuildSpriteMaterial("VFX_StreakMat", DotTexture);

        private static Material seamMat;
        private static Material SeamMaterial => seamMat != null ? seamMat : seamMat = BuildSpriteMaterial("VFX_SeamMat", Texture2D.whiteTexture);

        private static Material sparkMat;
        private static Material SparkMaterial
        {
            get
            {
                if (sparkMat != null) return sparkMat;
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                sparkMat = new Material(sh) { name = "VFX_SparkMat" };
                if (sparkMat.HasProperty("_BaseMap")) sparkMat.SetTexture("_BaseMap", DotTexture);
                if (sparkMat.HasProperty("_MainTex")) sparkMat.SetTexture("_MainTex", DotTexture);
                SetBaseColor(sparkMat, Color.white);
                ConfigureTransparent(sparkMat, additive: true);
                return sparkMat;
            }
        }

        private static Material BuildSpriteMaterial(string name, Texture2D tex)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            SetBaseColor(m, Color.white);
            ConfigureTransparent(m, additive: false);
            return m;
        }

        private static void SetBaseColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            else if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        private static void ConfigureTransparent(Material m, bool additive)
        {
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend",
                (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        // ---- 全屏白闪（IMGUI 覆盖层，真实时间衰减） ----
        private void OnGUI()
        {
            if (flashAlpha <= 0.002f) return;
            Color old = GUI.color;
            GUI.color = new Color(1f, 0.985f, 0.96f, flashAlpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void OnDestroy()
        {
            foreach (Sprite s in ringsActive) if (s.Go != null) Destroy(s.Go);
            foreach (Sprite s in streaksActive) if (s.Go != null) Destroy(s.Go);
            foreach (Sprite s in seamsActive) if (s.Go != null) Destroy(s.Go);
            while (ringsFree.Count > 0) { Sprite s = ringsFree.Pop(); if (s.Go != null) Destroy(s.Go); }
            while (streaksFree.Count > 0) { Sprite s = streaksFree.Pop(); if (s.Go != null) Destroy(s.Go); }
            while (seamsFree.Count > 0) { Sprite s = seamsFree.Pop(); if (s.Go != null) Destroy(s.Go); }
            ringsActive.Clear(); streaksActive.Clear(); seamsActive.Clear();
        }
    }
}
