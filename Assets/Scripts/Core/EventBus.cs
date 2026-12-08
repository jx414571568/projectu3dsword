using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 轻量静态事件总线：Core 只发布，Presentation 只订阅（架构铁律见 CODELY.md）。
    /// 事件为 readonly struct，避免 GC 压力。
    /// </summary>
    public static class EventBus
    {
        private static readonly Dictionary<Type, Delegate> Handlers = new Dictionary<Type, Delegate>();

        // 关闭 Domain Reload 时静态委托仍会跨 Play 会话存活；只在子系统初始化时归零，
        // 不在场景切换时清空，以保留跨场景存活订阅者的原有契约。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetHandlers() => Handlers.Clear();

        public static void Subscribe<T>(Action<T> handler) where T : struct
        {
            Handlers.TryGetValue(typeof(T), out Delegate existing);
            Handlers[typeof(T)] = Delegate.Combine(existing, handler);
        }

        public static void Unsubscribe<T>(Action<T> handler) where T : struct
        {
            if (!Handlers.TryGetValue(typeof(T), out Delegate existing)) return;
            Delegate result = Delegate.Remove(existing, handler);
            if (result == null) Handlers.Remove(typeof(T));
            else Handlers[typeof(T)] = result;
        }

        public static void Publish<T>(T evt) where T : struct
        {
            if (Handlers.TryGetValue(typeof(T), out Delegate d) && d is Action<T> action)
                action(evt);
        }
    }

    // ---- 事件定义 ----

    /// <summary>流速档位变化（0=凝固 / 0.1=慢镜 / 1=常速）。</summary>
    public readonly struct FlowRateChanged
    {
        public readonly float FlowRate;
        public FlowRateChanged(float flowRate) => FlowRate = flowRate;
    }

    /// <summary>斩击层数变化。</summary>
    public readonly struct LayersChanged
    {
        public readonly int Current;
        public readonly int Max;
        public LayersChanged(int current, int max)
        {
            Current = current;
            Max = max;
        }
    }

    /// <summary>碎裂来源：表现层按此分级震屏与配色（红敌=白热芯，白物=灰尘）。</summary>
    public enum ShatterSource
    {
        Destructible = 0,
        Enemy = 1,
    }

    /// <summary>
    /// 物体碎裂（表现层订阅：音效 / 余烬 / 屏幕震动）。
    /// Tint=被切物体的本色（红敌→红、白物→白），表现层据此派生碎屑色——
    /// 三色体系纪律：战斗特效不出现青色（青只属于时停界膜）。
    /// </summary>
    public readonly struct Shattered
    {
        public readonly Vector3 Position;
        public readonly Vector3 ImpactPoint;
        public readonly Vector3 Direction;
        public readonly Color Tint;
        public readonly ShatterSource Source;
        /// <summary>true=回放重演（表现层照常播放；计分/统计/成长等玩法系统必须忽略）。</summary>
        public readonly bool IsReplay;

        public Shattered(Vector3 position, Vector3 impactPoint, Vector3 direction,
            Color tint = default, ShatterSource source = ShatterSource.Destructible, bool isReplay = false)
        {
            Position = position;
            ImpactPoint = impactPoint;
            Direction = direction;
            Tint = tint;
            Source = source;
            IsReplay = isReplay;
        }
    }

    /// <summary>
    /// 一次斩击的轨迹折线（含反弹角点；表现层画刀光）。Color=武器刀光色（clear=用默认色）。
    /// Final=true：完整轨迹（回放重放/瞬移斩/流斩收尾）；false：dash 推进中的渐进揭示帧
    /// （跟随玩家逐步展开，由表现层持续刷新、不衰减）。
    /// TrailWidth/TrailLifetime=武器表现参数（0=表现层用自身默认值）。
    /// </summary>
    public readonly struct SlashTraced
    {
        public readonly List<Vector3> Points;
        public readonly Color Color;
        public readonly bool Final;
        public readonly float TrailWidth;
        public readonly float TrailLifetime;
        /// <summary>true=回放重演（录制器忽略；表现层照常画刀光）。</summary>
        public readonly bool IsReplay;
        public SlashTraced(List<Vector3> points, Color color = default, bool final = true,
            float trailWidth = 0f, float trailLifetime = 0f, bool isReplay = false)
        {
            Points = points;
            Color = color;
            Final = final;
            TrailWidth = trailWidth;
            TrailLifetime = trailLifetime;
            IsReplay = isReplay;
        }
    }

    // ---- 敌人 / 战斗扩展事件（demo 切片）----

    /// <summary>
    /// 出刀瞬间（起手帧）：表现层在人物身上播起手环/白芯环/火花/闪光/推镜。
    /// 与 SlashTraced 分开——那是「刀光已经画到哪」，这是「人挥出去了」的那一下。
    /// 回放按时间戳重演（同一条真实时间轴）。
    /// </summary>
    public readonly struct SlashCast
    {
        public readonly Vector3 Position;
        public readonly Vector3 Direction;
        /// <summary>本次蓄力进度 0~1（0=点按即出）。</summary>
        public readonly float ChargeProgress;
        public readonly bool Charged;
        /// <summary>true=回放重演（录制器/听觉等玩法系统忽略；表现层照常播起手）。</summary>
        public readonly bool IsReplay;
        public SlashCast(Vector3 position, Vector3 direction, float chargeProgress, bool charged,
            bool isReplay = false)
        {
            Position = position;
            Direction = direction;
            ChargeProgress = chargeProgress;
            Charged = charged;
            IsReplay = isReplay;
        }
    }

    /// <summary>蓄力首次到位：表现层播满蓄爆发（多圈环 + 定向火花 + 闪光 + 推镜）。</summary>
    public readonly struct ChargeCompleted
    {
        public readonly Vector3 Position;
        public readonly bool Full;
        /// <summary>true=回放重演（录制器忽略；表现层照常播满蓄）。</summary>
        public readonly bool IsReplay;
        public ChargeCompleted(Vector3 position, bool full, bool isReplay = false)
        {
            Position = position;
            Full = full;
            IsReplay = isReplay;
        }
    }

    /// <summary>
    /// 切开瞬间的「白热接缝」：表现层在切口平面铺一张发光薄片，0.25s 内淡出。
    /// 与 Shattered 分开——Shattered 是「碎了」的通用事件（音效/碎屑/震屏），
    /// 接缝只在真的切出两半时才有（网格不可读回退方块碎块时不该出现）。
    /// </summary>
    public readonly struct CutSeam
    {
        public readonly Vector3 Center;
        public readonly Vector3 PlaneNormal;
        public readonly Vector3 CutDir;
        public readonly float Length;
        public readonly float Height;
        public readonly Color Tint;
        /// <summary>true=回放重演（录制器忽略；表现层照常铺接缝）。</summary>
        public readonly bool IsReplay;
        public CutSeam(Vector3 center, Vector3 planeNormal, Vector3 cutDir,
            float length, float height, Color tint, bool isReplay = false)
        {
            Center = center;
            PlaneNormal = planeNormal;
            CutDir = cutDir;
            Length = length;
            Height = height;
            Tint = tint;
            IsReplay = isReplay;
        }
    }

    /// <summary>敌人受击未死（表现层：命中火花 / 折射切口 / 刀疤）。Direction=刀向，Radius=敌人判定半径。</summary>
    public readonly struct EnemyHit
    {
        public readonly Vector3 Position;
        public readonly Vector3 Direction;
        public readonly float Radius;
        public EnemyHit(Vector3 position, Vector3 direction = default, float radius = 0f)
        {
            Position = position;
            Direction = direction;
            Radius = radius;
        }
    }

    /// <summary>敌人死亡（计分 / 特效 / 回放）。</summary>
    public readonly struct EnemyDied
    {
        public readonly Vector3 Position;
        /// <summary>true=回放重演（计分/成长/统计必须忽略）。</summary>
        public readonly bool IsReplay;
        public EnemyDied(Vector3 position, bool isReplay = false)
        {
            Position = position;
            IsReplay = isReplay;
        }
    }

    /// <summary>能量弹发射（枪口特效）。</summary>
    public readonly struct BulletFired
    {
        public readonly Vector3 Position;
        public readonly Vector3 Direction;
        public BulletFired(Vector3 position, Vector3 direction)
        {
            Position = position;
            Direction = direction;
        }
    }

    /// <summary>
    /// 敌人上场具现（波次激活/运行中刷出）：表现层播数字化具现特效；
    /// 回放不重放（纯表现）。仅在录制中发布——场景加载期的初始敌人不刷屏。
    /// </summary>
    public readonly struct EnemyMaterialized
    {
        public readonly Vector3 Position;
        public readonly Vector3 Scale;
        public EnemyMaterialized(Vector3 position, Vector3 scale)
        {
            Position = position;
            Scale = scale;
        }
    }

    /// <summary>能量弹被斩击线摧毁（火花特效——斩子弹！）。Direction=刀向（用于把子弹切成两片）。</summary>
    public readonly struct BulletSlashed
    {
        public readonly Vector3 Position;
        public readonly Vector3 Direction;
        /// <summary>true=回放重演（录制器忽略；表现层照常播火花）。</summary>
        public readonly bool IsReplay;
        public BulletSlashed(Vector3 position, Vector3 direction = default, bool isReplay = false)
        {
            Position = position;
            Direction = direction;
            IsReplay = isReplay;
        }
    }

    /// <summary>碎块被再斩（分成小块/齑粉；表现层：小火花）。</summary>
    public readonly struct DebrisSlashed
    {
        public readonly Vector3 Position;
        public readonly Vector3 Direction;
        public DebrisSlashed(Vector3 position, Vector3 direction)
        {
            Position = position;
            Direction = direction;
        }
    }

    /// <summary>玩家受击。</summary>
    public readonly struct PlayerDamaged
    {
        public readonly float Current;
        public readonly float Max;
        public readonly Vector3 From;
        public PlayerDamaged(float current, float max, Vector3 from)
        {
            Current = current;
            Max = max;
            From = from;
        }
    }

    /// <summary>玩家死亡（关卡失败）。</summary>
    public readonly struct PlayerDied { }

    /// <summary>
    /// 濒死青色爆发（战役「敌我都脆」Three-Level 硬规则 2：尚有余命被命中时，
    /// 先清范围内敌弹与敌人，再交表现层播青色爆发）。Core 已完成清理才发布本事件；
    /// Cleared* 为本次实际清除数（表现层可按量分级反馈）。
    /// </summary>
    public readonly struct NearHitBurst
    {
        public readonly Vector3 Position;
        public readonly float Radius;
        public readonly int ClearedBullets;
        public readonly int ClearedEnemies;
        public NearHitBurst(Vector3 position, float radius, int clearedBullets, int clearedEnemies)
        {
            Position = position;
            Radius = radius;
            ClearedBullets = clearedBullets;
            ClearedEnemies = clearedEnemies;
        }
    }

    /// <summary>关卡完成（敌人全灭）：驱动回放与结算。</summary>
    public readonly struct LevelComplete
    {
        public readonly float RealTimeSeconds;
        public readonly float GameTimeSeconds;
        public readonly int Kills;
        public LevelComplete(float realTimeSeconds, float gameTimeSeconds, int kills)
        {
            RealTimeSeconds = realTimeSeconds;
            GameTimeSeconds = gameTimeSeconds;
            Kills = kills;
        }
    }

    /// <summary>回放结束（表现层/UI 订阅；替代 Presentation 直接调用 UI）。</summary>
    public readonly struct ReplayFinished { }

    /// <summary>UI 请求开始游戏（由 LevelDirector 决定是否接受）。</summary>
    public readonly struct BeginGameplayRequested { }

    /// <summary>表现层请求切换玩家移动平面（由 PlayerController 消费）。</summary>
    public readonly struct MovementPlaneRequested
    {
        public readonly MovementPlane Plane;
        public MovementPlaneRequested(MovementPlane plane) => Plane = plane;
    }

    /// <summary>表现层请求强制流速（由 TimeSystem 消费；Clear=true 表示清除）。</summary>
    public readonly struct ForcedFlowRequested
    {
        public readonly float Rate;
        public readonly bool Clear;
        public ForcedFlowRequested(float rate, bool clear = false)
        {
            Rate = rate;
            Clear = clear;
        }
    }

    // ---- 技能系统扩展事件（M2 武器/饰品） ----

    /// <summary>顿帧优先级：Hit=普通命中；Kill=击杀；Break=突破墙壁。回放仅重放 Kill 及以上。</summary>
    public enum HitStopPriority
    {
        None = 0,
        Hit = 1,
        Kill = 2,
        Break = 3,
    }

    /// <summary>
    /// 顿帧请求已受理（TimeSystem 将在真实时间轴上冻结世界 duration 秒）。
    /// ReplayRecorder 订阅录制；ReplayDirector 回放时仅重放 Priority ≥ Kill 的记录。
    /// </summary>
    public readonly struct HitStopTriggered
    {
        public readonly float Duration;
        public readonly HitStopPriority Priority;
        public HitStopTriggered(float duration, HitStopPriority priority)
        {
            Duration = duration;
            Priority = priority;
        }
    }

    /// <summary>
    /// 斩击推进窗口边界（SlashExecutor 发布；回放剪辑的权威输入）。
    /// 背景：帧内即完成的短 dash 可能被行为轮询采样漏掉（记成 Idle 而被剪掉）——
    /// 窗口事件保证斩击段在回放中原速保留（用户定稿：只有未操作时间与蓄力时间可压缩）。
    /// </summary>
    public readonly struct SlashDashWindow
    {
        public readonly bool Open;
        public SlashDashWindow(bool open) => Open = open;
    }

    /// <summary>配装变更（换武器 / 装备卸下饰品）。HUD 订阅显示。</summary>
    public readonly struct LoadoutChanged
    {
        public readonly string WeaponName;
        public readonly int AccessoryCount;
        public readonly bool IsFallback;
        public LoadoutChanged(string weaponName, int accessoryCount, bool isFallback)
        {
            WeaponName = weaponName;
            AccessoryCount = accessoryCount;
            IsFallback = isFallback;
        }
    }

    /// <summary>玩家投射物消散（命中墙/超时；表现层火花）。</summary>
    public readonly struct ProjectileDespawned
    {
        public readonly Vector3 Position;
        public ProjectileDespawned(Vector3 position) => Position = position;
    }
}
