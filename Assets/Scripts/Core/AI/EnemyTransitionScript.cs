using UnityEngine;

namespace Sword.Core.AI
{
    public abstract class EnemyTransitionScript : ScriptableObject
    {
        public abstract bool Evaluate(EnemyGraphContext context);
    }
}
