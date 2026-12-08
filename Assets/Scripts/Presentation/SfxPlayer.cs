using System.Collections.Generic;
using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 战斗音效播放器（试装切片）：订阅 EventBus 战斗事件 → 按 Inspector 映射表播放 AudioClip。
    /// 纯表现层（Core 无感知）；2D 混音（demo 阶段不做空间衰减）；映射槽位为空 = 该事件静音，
    /// 换/配音效不改代码。SlashTraced 只在 Final 帧出声（dash 渐进揭示帧不重复播）。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class SfxPlayer : MonoBehaviour
    {
        /// <summary>战斗事件种类（与 EventBus 事件一一对应）。</summary>
        public enum SfxEventKind
        {
            SlashRelease,  // 出刀（完整轨迹定版）
            Shatter,       // 可破坏物碎裂
            EnemyDie,      // 敌人死亡
            EnemyHit,      // 敌人受击未死
            BulletSlashed, // 能量弹被斩碎
            ChargeFull,    // 蓄力到位（"满了"的确认音）
            NearHitBurst,   // 濒死青色爆发（战役「敌我都脆」）——尾部追加，保住既有映射的序列化索引
        }

        [System.Serializable]
        public sealed class EventSound
        {
            [Tooltip("事件种类")]
            public SfxEventKind kind;
            [Tooltip("音频（空 = 该事件静音）")]
            public AudioClip clip;
            [Range(0f, 1f)]
            [Tooltip("音量")]
            public float volume = 0.8f;
            [Range(0f, 0.3f)]
            [Tooltip("音高随机偏移（防重复机械感）")]
            public float pitchJitter = 0.08f;
        }

        [Tooltip("事件 → 音频映射（同事件多条取第一条；槽空 = 静音）")]
        [SerializeField] private List<EventSound> sounds = new List<EventSound>();

        private readonly Dictionary<SfxEventKind, EventSound> map = new Dictionary<SfxEventKind, EventSound>();
        private AudioSource source;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f; // 2D
        }

        private void OnEnable()
        {
            RebuildMap();
            EventBus.Subscribe<SlashTraced>(OnSlash);
            EventBus.Subscribe<Shattered>(OnShattered);
            EventBus.Subscribe<EnemyDied>(OnEnemyDied);
            EventBus.Subscribe<EnemyHit>(OnEnemyHit);
            EventBus.Subscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Subscribe<ChargeCompleted>(OnChargeCompleted);
            EventBus.Subscribe<NearHitBurst>(OnNearHitBurst);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<SlashTraced>(OnSlash);
            EventBus.Unsubscribe<Shattered>(OnShattered);
            EventBus.Unsubscribe<EnemyDied>(OnEnemyDied);
            EventBus.Unsubscribe<EnemyHit>(OnEnemyHit);
            EventBus.Unsubscribe<BulletSlashed>(OnBulletSlashed);
            EventBus.Unsubscribe<ChargeCompleted>(OnChargeCompleted);
            EventBus.Unsubscribe<NearHitBurst>(OnNearHitBurst);
        }

        private void RebuildMap()
        {
            map.Clear();
            foreach (var s in sounds)
                if (s.clip != null && !map.ContainsKey(s.kind)) map[s.kind] = s;
        }

        private void OnSlash(SlashTraced evt)
        {
            if (evt.Final) Play(SfxEventKind.SlashRelease);
        }

        private void OnShattered(Shattered evt) => Play(SfxEventKind.Shatter);
        private void OnEnemyDied(EnemyDied evt) => Play(SfxEventKind.EnemyDie);
        private void OnEnemyHit(EnemyHit evt) => Play(SfxEventKind.EnemyHit);
        private void OnBulletSlashed(BulletSlashed evt) => Play(SfxEventKind.BulletSlashed);
        private void OnChargeCompleted(ChargeCompleted evt) => Play(SfxEventKind.ChargeFull);
        private void OnNearHitBurst(NearHitBurst evt) => Play(SfxEventKind.NearHitBurst);

        private void Play(SfxEventKind kind)
        {
            if (!map.TryGetValue(kind, out var s) || s.clip == null) return;
            source.pitch = 1f + Random.Range(-s.pitchJitter, s.pitchJitter);
            source.PlayOneShot(s.clip, s.volume);
        }
    }
}
