using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Replay
{
    /// <summary>回放幽灵的几何形状。</summary>
    public enum ReplayShape { Capsule, Cube, Sphere }

    /// <summary>
    /// 一场战斗的录制数据（关键帧 + 事件，全部以真实时间轴为基准）。
    /// 关键帧方案：规避物理非确定性（ARCH §5 首选方案的简化落地——纯关键帧重演）。
    /// </summary>
    public sealed class ReplayData
    {
        public const float SampleRate = 30f;
        /// <summary>位姿采样最小间隔（真实秒）：按帧采样 + 显式时间戳——长帧只采一次，
        /// 不再按固定节拍补发（补发样本共用同帧位置却按均匀间隔索引，会让轨道时间轴漂移）。</summary>
        public const float MinSampleInterval = 1f / 60f;

        /// <summary>单个实体的位姿轨道：按帧采样（≥MinSampleInterval），Times 为每个样本的真实时间戳。</summary>
        /// <summary>网格快照幽灵的单个部件（切割两半可含多件子网格）。</summary>
        public sealed class GhostPart
        {
            public Mesh Mesh;          // 注册时 Instantiate 的网格副本（原件随半体销毁）
            public Material[] Materials;
        }

        public sealed class ActorTrack
        {
            public ReplayShape Shape;
            public Transform Source;                      // 重演实体（玩家/敌人/箱子）
            public Vector3 Scale;                        // 幽灵重演的尺寸（短命实体=其实际 scale）
            public Material Material;                    // 注册时捕获的渲染材质（幽灵重演还原外观）
            public bool GhostReplay;                     // 短命实体（碎块/能量弹/玩家投射物）：录制期被 Destroy，回放用幽灵替身
            public bool Ended;                           // 录制期内已死亡/消散（回放结束必须收回隐藏态，防复活残留）
            public float StartTime;                      // 首个样本时间
            public float EndTime = float.MaxValue;       // 末样本时间（Builder 构建时钳制）
            /// <summary>网格快照幽灵（2026-11-24 切割两半保真）：部件列表——半体可能多件子网格
            ///（敌人身体+枪管+眼各自切片）；快照副本由回放清理统一 Destroy。</summary>
            public List<GhostPart> GhostParts;
            public readonly List<float> Times = new List<float>(512);
            public readonly List<Vector3> Positions = new List<Vector3>(512);
            public readonly List<Quaternion> Rotations = new List<Quaternion>(512);
        }

        public sealed class SlashRec
        {
            public float Time;
            public Vector3[] Points;
            public bool Final = true;
            public Color Color = default;
            public float TrailWidth;
            public float TrailLifetime;
        }
        public sealed class Vec3Rec { public float Time; public Vector3 A; public Vector3 B; public Vector3 C; }
        public sealed class FlowRec { public float Time; public float Rate; }

        /// <summary>出刀瞬间（起手环/闪光/推镜；A=位置 B=方向 P=蓄力进度 Full=蓄满）。</summary>
        public sealed class CastRec
        {
            public float Time;
            public Vector3 A;
            public Vector3 B;
            public float P;
            public bool Full;
        }

        /// <summary>切开接缝（A=中心 B=切口法线 C=刀向 L=长度 H=高度）。</summary>
        public sealed class SeamRec
        {
            public float Time;
            public Vector3 A;
            public Vector3 B;
            public Vector3 C;
            public float L;
            public float H;
            public Color T = Color.white;
        }

        /// <summary>蓄满爆发（ChargeCompleted：多圈环/闪光/推镜）。</summary>
        public sealed class ChargeRec
        {
            public float Time;
            public Vector3 A;
            public bool Full;
        }

        /// <summary>蓄力窗口（Start/End 为真实时间；A=释放时的玩家位置）——回放重演蓄力光环。</summary>
        public sealed class ChargeWindow
        {
            public float Start;
            public float End;
            public Vector3 A;
        }

        /// <summary>顿帧记录（回放仅重放 Kill/Break 级——顿帧优先级覆盖回放剪辑）。</summary>
        public sealed class HitStopRec
        {
            public float Time;
            public float Duration;
            public int Priority; // (int)HitStopPriority
        }

        public readonly List<ActorTrack> Actors = new List<ActorTrack>();
        public readonly List<SlashRec> Slashes = new List<SlashRec>();
        public readonly List<Vec3Rec> Shatters = new List<Vec3Rec>(); // A=位置 B=受击点 C=方向
        public readonly List<Vec3Rec> Deaths = new List<Vec3Rec>();   // A=位置
        public readonly List<Vec3Rec> BulletSlashes = new List<Vec3Rec>(); // A=位置（回放重放斩弹火花）
        public readonly List<CastRec> Casts = new List<CastRec>();       // 出刀瞬间（起手反馈）
        public readonly List<ChargeRec> ChargeCompletes = new List<ChargeRec>(); // 蓄满爆发
        public readonly List<ChargeWindow> ChargeWindows = new List<ChargeWindow>(); // 蓄力光环窗口
        public readonly List<SeamRec> Seams = new List<SeamRec>();       // 切开接缝
        public readonly List<FlowRec> Flows = new List<FlowRec>();
        public readonly List<HitStopRec> HitStops = new List<HitStopRec>();
        public readonly List<float> BehaviorTimes = new List<float>(4096);
        public readonly List<int> BehaviorCodes = new List<int>(4096);
        /// <summary>新录制已使用世界推进+动作过程的时间，不做二次行为压缩。</summary>
        public bool UsesResolvedClock;
        public float Duration;
    }
}
