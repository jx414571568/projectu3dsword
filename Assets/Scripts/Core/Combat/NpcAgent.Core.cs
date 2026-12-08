using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// NpcAgent 共享助手（2026-12-01）：移动、朝向、视线。
    /// 行为模块（Simple / Graph / Senses）共用这里，避免各自复制一份实现。
    /// 全部走调用方传入的 dt（WorldDelta）——本文件不自己取时间。
    /// </summary>
    public sealed partial class NpcAgent
    {
        [Header("移动")]
        [Tooltip("移动碰撞探测半径")] [SerializeField] private float bodyRadius = 0.45f;

        private LayerMask solidMask;
        private bool solidMaskReady;

        /// <summary>阻挡掩码：碎块与投射物不算墙（否则时停碎块场会把敌人挡死）。</summary>
        private LayerMask SolidMask
        {
            get
            {
                if (!solidMaskReady)
                {
                    solidMask = ~0;
                    int debris = ProjectLayers.DebrisLayer;
                    if (debris >= 0) solidMask &= ~(1 << debris);
                    int proj = ProjectLayers.ProjectileLayer;
                    if (proj >= 0) solidMask &= ~(1 << proj);
                    // 可穿射栏栅（铁丝网语义）：视线穿过它、无 NavMesh 时的直移探测也不当它是墙。
                    // 「挡身体」由 NavMeshObstacle carving 负责，所以 AI 仍然绕不过去。
                    int gate = ProjectLayers.ShootThroughLayer;
                    if (gate >= 0) solidMask &= ~(1 << gate);
                    solidMaskReady = true;
                }
                return solidMask;
            }
        }

        /// <summary>沿方向走一步；被挡时分轴绕行（X 后 Z），全被挡则原地不动。</summary>
        private void MoveTowards(Vector3 direction, float speed, float dt)
        {
            Vector3 dir = direction;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();

            // NavMesh 优先：行为层只表达「往哪走 + 多快」，寻路交给 agent
            if (TryNavMove(dir, speed)) return;

            Vector3 p = transform.position;
            Vector3 target = p + dir * (speed * dt);
            target.y = p.y;

            if (!Blocked(target)) { transform.position = target; return; }
            Vector3 onlyX = new Vector3(target.x, p.y, p.z);
            if (Mathf.Abs(target.x - p.x) > 0.001f && !Blocked(onlyX)) { transform.position = onlyX; return; }
            Vector3 onlyZ = new Vector3(p.x, p.y, target.z);
            if (Mathf.Abs(target.z - p.z) > 0.001f && !Blocked(onlyZ)) { transform.position = onlyZ; }
        }

        /// <summary>水平朝向平滑旋转（转向不改变流速）。degreesPerSecond 为每秒最大转角。</summary>
        private void FaceTowards(Vector3 direction, float dt, float degreesPerSecond = 720f)
        {
            Vector3 flat = new Vector3(direction.x, 0f, direction.z);
            if (flat.sqrMagnitude < 0.0001f) return;
            Quaternion target = Quaternion.LookRotation(flat.normalized);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, degreesPerSecond * dt);
        }

        /// <summary>水平距离（忽略高度差）。</summary>
        private float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>从本体检视点到目标点的射线是否通畅（障碍物阻挡判定）。</summary>
        private bool HasClearLine(Vector3 targetPoint)
        {
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            Vector3 delta = targetPoint - eye;
            float dist = delta.magnitude;
            if (dist < 0.001f) return true;
            if (!Physics.Raycast(eye, delta / dist, out RaycastHit hit, dist, SolidMask, QueryTriggerInteraction.Ignore))
                return true;
            // 命中自己或玩家本身不算遮挡
            return hit.transform.IsChildOf(transform) || (Player != null && hit.transform.IsChildOf(Player));
        }

        /// <summary>朝向角是否落在扇形视野内（XZ 平面；0° = 正前方）。</summary>
        private bool IsInsideVisionCone(Vector3 targetPoint)
        {
            Vector3 to = targetPoint - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.0001f) return true;
            float angle = Vector3.Angle(transform.forward, to);
            return angle <= visionAngle * 0.5f;
        }

        private bool Blocked(Vector3 pos)
        {
            var hits = Physics.OverlapSphere(pos + Vector3.up * 0.5f, bodyRadius, SolidMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
                if (h.transform != transform && !h.transform.IsChildOf(transform)) return true;
            return false;
        }
    }
}
