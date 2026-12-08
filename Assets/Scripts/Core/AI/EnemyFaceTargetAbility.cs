using UnityEngine;

namespace Sword.Core.AI
{
    [CreateAssetMenu(menuName = "SWORD/AI/节点能力/面向目标")]
    public sealed class EnemyFaceTargetAbility : EnemyNodeScript
    {
        [Min(0)] public float degreesPerWorldSecond = 180;
        public override void Tick(EnemyGraphContext context, float worldDelta)
        {
            if (context.Target == null || worldDelta <= 0) return;
            var direction = context.Target.position - context.Transform.position; direction.y = 0;
            if (direction.sqrMagnitude < 0.0001f) return;
            context.Transform.rotation = Quaternion.RotateTowards(context.Transform.rotation,
                Quaternion.LookRotation(direction), degreesPerWorldSecond * worldDelta);
        }
    }
}
