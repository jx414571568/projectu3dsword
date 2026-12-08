using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Replay;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 被切开的一半（2026-11-21「一分为二」）：保留原模型的切分网格与原材质，
    /// 走游戏时间生命周期；可被再次斩中继续一分为二，小到阈值后消散。
    /// 与 DebrisPiece 的区别：不参与方块池（网格各不相同），但同样登记回放轨道。
    /// </summary>
    public class SlicedHalfPiece : MonoBehaviour
    {
        /// <summary>小于此整体尺寸的一半不再细分（再斩即消散）。</summary>
        public const float MinSliceExtent = 0.55f;

        private float lifetime;
        private float timer;
        private float extent;
        private Mesh[] ownedMeshes;
        private Material[] ownedMaterials;
        private bool destroyed;

        // ---- 数字溶解（2026-11-29） ----
        // 寿命末段把「到切面的距离」画成溶解阈值：切面先碎、本体后碎，走完即整块消失。
        // 进度写进材质 _Erode（scaled 时间：时停中冻结，符合双时间轴纪律）。
        private static readonly int ErodeId = Shader.PropertyToID("_Erode");
        private float dissolveStart;
        private float dissolveDuration;

        // ---- 击飞窗口（真实时间） ----
        // 用户口径（2026-11-21）：切开后不要立刻被时停钉住，先给 0.35s 让两半按冲击矢量飞出去、
        // 衰减，再交回 TimeSystem（静止时就是冻结在空中）。这是唯一允许绕过 scaled 时间的世界物体动效，
        // 属于「演出窗口」：只在出生后的 0.35s 内生效，之后一律回到物理/游戏时间。
        private const float FlightDrag = 3.2f;
        private bool flying;
        private float flightTimer;
        private float flightTotal;
        private float flightGravity;
        private Vector3 flightVelocity;
        private Vector3 flightAxis = Vector3.up;
        private float flightAngularSpeed;
        private Rigidbody body;

        /// <summary>进入击飞窗口：手动积分位移与自旋（unscaled），结束后把剩余动量交还刚体。</summary>
        public void BeginFlight(Vector3 velocity, Vector3 spinAxis, float spinSpeed, float seconds, float gravity)
        {
            body = GetComponent<Rigidbody>();
            flightVelocity = velocity;
            flightAxis = spinAxis.sqrMagnitude > 0.0001f ? spinAxis.normalized : Vector3.up;
            flightAngularSpeed = spinSpeed;
            flightGravity = gravity;
            flightTimer = Mathf.Max(0f, seconds);
            flightTotal = Mathf.Max(0.0001f, flightTimer);
            flying = flightTimer > 0f;

            if (body != null) body.isKinematic = flying; // 窗口内由本组件积分，避免和物理/时间缩放打架
            if (!flying) EndFlight();
        }

        private void TickFlight()
        {
            // 窗口时长按**真实时间**走满 0.35s（编辑器长帧不能把演出拖长）；
            // 位移积分单独钳制单帧步长，避免一大帧把碎块瞬移出画面。
            float rawDt = Time.unscaledDeltaTime;
            float dt = Mathf.Min(rawDt, 1f / 30f);
            flightTimer -= rawDt;

            // 线性收尾（2026-11-26 用户口径）：前 40% 保持演出速度，后 60% 线性减速到 0。
            // 不再按世界流速门控——实测斩击期间流速只有 0.1x，门控后几乎看不出减速。
            float progress = Mathf.Clamp01(flightTimer / flightTotal);
            float ease = Mathf.Clamp01(progress / 0.6f);

            flightVelocity += Vector3.down * flightGravity * dt * ease;
            transform.position += flightVelocity * (ease * dt);
            transform.rotation = Quaternion.AngleAxis(flightAngularSpeed * ease * dt, flightAxis) * transform.rotation;

            // 指数衰减：出去快、收尾慢——"被撞飞然后回到时停"的减速过程
            float damp = Mathf.Exp(-FlightDrag * dt);
            flightVelocity *= damp;
            flightAngularSpeed *= damp;

            if (flightTimer <= 0f) EndFlight();
        }

        private void EndFlight()
        {
            flying = false;
            if (body == null) body = GetComponent<Rigidbody>();
            if (body == null) return;
            body.isKinematic = false;
            // 线性减速已在窗口末段把速度收束到 0：交还刚体不带残留动量，避免收尾一帧硬起步。
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        /// <summary>出生斩击代（本刀衍生的小块对本刀刀线穿透免疫）。</summary>
        public int BornSlash { get; private set; }

        /// <summary>本次切开的刀光色（再斩时继承，保证溶解边缘色不断档）。</summary>
        public Color SlashColor { get; private set; }

        /// <summary>整体尺寸（世界包围盒对角线长），用于决定还能不能继续切。</summary>
        public float Extent => extent;

        public float RemainingLifetime => Mathf.Max(0.5f, lifetime - timer);

        public void Init(float lifetimeSeconds, float extentValue, int bornSlash, Vector3 ghostSize,
            Mesh[] meshes, Material[] materials = null, Color slashColor = default)
        {
            lifetime = lifetimeSeconds;
            extent = extentValue;
            ownedMeshes = meshes;
            ownedMaterials = materials;
            BornSlash = bornSlash;
            SlashColor = slashColor == default(Color) ? CutDissolveStyle.DefaultSlashColor : slashColor;
            timer = 0f;

            // 数字溶解窗口：寿命最后 DissolveSeconds 秒走完「切面 → 整体」，走完正好销毁
            dissolveDuration = ownedMaterials != null && ownedMaterials.Length > 0
                ? Mathf.Clamp(CutDissolveStyle.DissolveSeconds, 0.05f, Mathf.Max(0.05f, lifetime))
                : 0f;
            dissolveStart = Mathf.Max(0f, lifetime - dissolveDuration);
            if (ownedMaterials != null)
                for (int i = 0; i < ownedMaterials.Length; i++)
                    if (ownedMaterials[i] != null) ownedMaterials[i].SetFloat(ErodeId, 0f);

            // 回放保真（2026-11-24 用户反馈「尸体不是两半」）：注册网格快照幽灵——
            // ⚠半体网格挂在子物体上（每件 Renderer 切片一个子 MeshFilter），根上只有碰撞/刚体；
            // 敌人可多部件（身体+枪管+眼）——必须逐子物体建快照（组合式幽灵），
            // 在根上 GetComponent<MeshFilter> 只会拿到 null→回退立方体（上一版修错位置的根因）。
            // 材质必须复制：本体销毁时溶解材质会被释放，幽灵继续引用就会变洋红。
            var parts = new List<ReplayData.GhostPart>();
            foreach (Transform child in transform)
            {
                var mf = child.GetComponent<MeshFilter>();
                var mr = child.GetComponent<MeshRenderer>();
                if (mf == null || mf.sharedMesh == null) continue;
                parts.Add(new ReplayData.GhostPart
                {
                    Mesh = Instantiate(mf.sharedMesh),
                    Materials = CloneMaterials(mr != null ? mr.sharedMaterials : null),
                });
            }
            ReplayRecorder.Instance?.RegisterDynamic(transform, ReplayShape.Cube, ghostSize, ghostReplay: true,
                parts.Count > 0 ? parts : null);
        }

        private static Material[] CloneMaterials(Material[] source)
        {
            if (source == null || source.Length == 0) return null;
            var copy = new Material[source.Length];
            for (int i = 0; i < source.Length; i++)
                copy[i] = source[i] != null ? Instantiate(source[i]) : null;
            return copy;
        }

        private void Update()
        {
            if (flying) TickFlight();
            timer += Time.deltaTime; // 游戏时间：时停中不增长

            // 数字溶解：最后一段寿命里推进，切面（距离 0）先碎、本体后碎
            if (ownedMaterials != null && dissolveDuration > 0f && timer >= dissolveStart)
            {
                float erode = Mathf.Clamp01((timer - dissolveStart) / dissolveDuration);
                for (int i = 0; i < ownedMaterials.Length; i++)
                    if (ownedMaterials[i] != null) ownedMaterials[i].SetFloat(ErodeId, erode);
            }

            if (timer >= lifetime) DestroyPiece();
        }

        /// <summary>被再次斩中：一分为二（继承剩余寿命与刀光色）；已足够小则直接消散。</summary>
        public void SlashShatter(Vector3 impactPoint, Vector3 impactDir, int slashId)
        {
            EventBus.Publish(new DebrisSlashed(transform.position, impactDir));

            if (extent >= MinSliceExtent)
                SliceSpawner.SpawnHalves(gameObject, impactPoint, impactDir,
                    3f, RemainingLifetime, slashId, SlashColor);

            DestroyPiece();
        }

        private void DestroyPiece()
        {
            if (destroyed) return;
            destroyed = true;

            ReplayRecorder.Instance?.EndTrack(transform);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            // 任何销毁路径都要结束回放轨道（外部 Destroy/场景卸载时 DestroyPiece 可能没被调用）
            ReplayRecorder.Instance?.EndTrack(transform);

            // 切分网格与断面材质都是运行时新建的，必须显式释放（Destroy 半体时也会走到这里）
            if (ownedMeshes != null)
            {
                for (int i = 0; i < ownedMeshes.Length; i++)
                    if (ownedMeshes[i] != null) Destroy(ownedMeshes[i]);
                ownedMeshes = null;
            }
            if (ownedMaterials != null)
            {
                for (int i = 0; i < ownedMaterials.Length; i++)
                    if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
                ownedMaterials = null;
            }
        }
    }
}
