using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 角色运动表现（2026-11-26 手感升级）：Visual 容器姿态的**唯一 owner**。
    ///
    /// 为什么合并成一个组件：待机呼吸 / 蓄力上浮 / 移动前倾 / 行走起伏都会写同一个
    /// Visual 变换，拆成多个组件必然互相覆盖（后写者赢）。这里统一算一次合成姿态。
    ///
    /// 内容：
    ///   · 移动前倾——沿「世界移动方向」倾斜（不是朝向），走位有惯性感；
    ///   · 行走起伏——移动时全身上下的步频微起伏；
    ///   · 待机呼吸——时停中角色仍活着（世界不动，你不静止）；
    ///   · 蓄力姿态——缓慢上浮，蓄满时高频颤抖（危险感）；
    ///   · 起停尘——起步/停步脚下尘环（复用 CombatFeedbackFx 的对象池）。
    ///
    /// 时间语义：全部真实时间（unscaled）。本组件不写任何战斗数值。
    /// </summary>
    public class PlayerMotionFx : MonoBehaviour
    {
        [Header("引用（空=自动找）")]
        [SerializeField] private PlayerController player;
        [SerializeField] private CombatFeedbackFx feedback;
        [Tooltip("视觉容器名（玩家子物体；皮肤实例也挂在它下面）")]
        [SerializeField] private string visualContainerName = "Visual";

        [Header("移动前倾")]
        [Tooltip("满速时的前倾角（度）")]
        [SerializeField] private float maxLean = 11f;
        [Tooltip("倾斜跟随速度（越大越跟手）")]
        [SerializeField] private float leanSharpness = 9f;

        [Header("起伏 / 呼吸")]
        [Tooltip("移动时上下起伏幅度")]
        [SerializeField] private float stepBobAmplitude = 0.020f;
        [Tooltip("步频（Hz）")]
        [SerializeField] private float stepBobFrequency = 3.4f;
        [Tooltip("待机呼吸幅度")]
        [SerializeField] private float breathAmplitude = 0.013f;
        [Tooltip("呼吸频率（Hz）")]
        [SerializeField] private float breathFrequency = 0.85f;

        [Header("蓄力姿态")]
        [Tooltip("蓄满时的上浮高度")]
        [SerializeField] private float chargeRise = 0.035f;
        [Tooltip("蓄满时的高频颤抖幅度")]
        [SerializeField] private float chargeTremble = 0.005f;
        [Tooltip("颤抖频率（Hz）")]
        [SerializeField] private float trembleFrequency = 34f;

        [Header("起停尘")]
        [Tooltip("判定为「在移动」的速度阈值（世界单位/秒）")]
        [SerializeField] private float moveThreshold = 0.7f;
        [Tooltip("停下来多久后才算停步（秒），避免抖动反复触发")]
        [SerializeField] private float stopDebounce = 0.10f;

        private Transform visual;
        private Vector3 visualBaseLocalPos;
        private Quaternion visualBaseLocalRot = Quaternion.identity;

        private Vector3 lastWorldPos;
        private float moveSpeed;
        private float smoothLean;
        private Vector3 leanAxis = Vector3.right;
        private bool wasMoving;
        private float stillTimer;
        private float walkPhase;
        private float clock;

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            visual = transform.Find(visualContainerName);
            if (visual != null)
            {
                visualBaseLocalPos = visual.localPosition;
                visualBaseLocalRot = visual.localRotation;
            }
            lastWorldPos = transform.position;
            if (feedback == null) feedback = FindObjectOfType<CombatFeedbackFx>();
        }

        private void LateUpdate()
        {
            if (player == null || visual == null) return;

            float dt = Mathf.Clamp(PresentationClock.Unscaled, 0f, 0.1f);
            if (dt <= 0f) return;
            clock += dt;

            // ---- 速度与移动方向（世界空间） ----
            Vector3 delta = transform.position - lastWorldPos;
            lastWorldPos = transform.position;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float rawSpeed = flat.magnitude / dt;
            moveSpeed = Mathf.Lerp(moveSpeed, rawSpeed, 1f - Mathf.Exp(-14f * dt));
            if (flat.sqrMagnitude > 0.000001f) leanAxis = Vector3.Cross(Vector3.up, flat.normalized).normalized;
            if (leanAxis.sqrMagnitude < 0.0001f) leanAxis = Vector3.right;

            bool skillActive = player.IsSkillActive;
            float moveK = Mathf.Clamp01(moveSpeed / 7f);
            if (skillActive) moveK = 1f; // 突进期身体交给斩击系统：只保留前倾，不加起伏

            // ---- 起停尘（突进由刀光/残影表达，不撒尘） ----
            if (!skillActive)
            {
                bool movingNow = moveSpeed > moveThreshold;
                if (movingNow) stillTimer = 0f; else stillTimer += dt;
                if (movingNow && !wasMoving) Footstep(false);
                else if (!movingNow && wasMoving && stillTimer >= stopDebounce) Footstep(true);
                wasMoving = movingNow;
            }
            else
            {
                wasMoving = true;
                stillTimer = 0f;
            }

            // ---- 前倾（沿世界移动方向，平滑跟随） ----
            float targetLean = maxLean * moveK;
            smoothLean = Mathf.Lerp(smoothLean, targetLean, 1f - Mathf.Exp(-leanSharpness * dt));

            // ---- 垂直位移合成 ----
            float bob = 0f;
            if (!skillActive && moveK > 0.05f)
            {
                walkPhase += dt * stepBobFrequency * Mathf.PI * 2f;
                bob += Mathf.Sin(walkPhase) * stepBobAmplitude * moveK;
            }

            float breath = 0f;
            bool idle = player.CurrentBehavior == PlayerController.Behavior.Idle;
            if (idle) breath = Mathf.Sin(clock * breathFrequency * Mathf.PI * 2f) * breathAmplitude;

            float charge = 0f;
            float tremble = 0f;
            if (player.CurrentBehavior == PlayerController.Behavior.Charging)
            {
                float p = Mathf.Clamp01(player.ChargeProgress);
                charge = p * chargeRise;
                if (p >= 0.97f)
                    tremble = Mathf.Sin(clock * trembleFrequency * Mathf.PI * 2f) * chargeTremble;
            }

            // ---- 应用（世界空间：前倾绕世界移动方向的垂直轴） ----
            Vector3 baseWorldPos = transform.TransformPoint(visualBaseLocalPos);
            visual.position = baseWorldPos + Vector3.up * (bob + breath + charge + tremble);

            Quaternion tilt = smoothLean > 0.01f
                ? Quaternion.AngleAxis(smoothLean, leanAxis)
                : Quaternion.identity;
            visual.rotation = tilt * transform.rotation;
        }

        private void Footstep(bool stopping)
        {
            if (feedback == null) feedback = FindObjectOfType<CombatFeedbackFx>();
            if (feedback == null) return;
            Vector3 feet = transform.position;
            feet.y = Mathf.Max(0.03f, feet.y - 1f);
            feedback.Footstep(feet, Mathf.Clamp01(moveSpeed / 8f), stopping);
        }
    }
}
