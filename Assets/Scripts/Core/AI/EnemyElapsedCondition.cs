using UnityEngine;

namespace Sword.Core.AI
{
    [CreateAssetMenu(menuName = "SWORD/AI/脚本条件/状态计时")]
    public sealed class EnemyElapsedCondition : EnemyTransitionScript
    {
        [Min(0)] public float seconds = 1;
        public override bool Evaluate(EnemyGraphContext context) => context.Elapsed >= seconds;
    }
}
