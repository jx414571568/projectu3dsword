using UnityEngine;

namespace Sword.Core.AI
{
    /// <summary>Put mutable data in host.Memory. World and player action clocks are intentionally distinct.</summary>
    public abstract class CharacterAbilityScript : ScriptableObject
    {
        public virtual void Attach(CharacterAbilityHost host) { }
        public virtual void Tick(CharacterAbilityHost host, float worldDelta, float actionDelta) { }
        public virtual void Detach(CharacterAbilityHost host) { }
    }
}
