using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.AI
{
    /// <summary>Optional player/prefab extension seam. CharacterConfig remains a compatible stat asset.</summary>
    [DisallowMultipleComponent]
    public sealed class CharacterAbilityHost : MonoBehaviour
    {
        public List<CharacterAbilityScript> abilities = new List<CharacterAbilityScript>();
        public Dictionary<object, object> Memory { get; } = new Dictionary<object, object>();
        private readonly List<CharacterAbilityScript> active = new List<CharacterAbilityScript>();
        private void OnEnable()
        {
            foreach (var ability in abilities)
                if (ability != null)
                {
                    active.Add(ability);
                    try { ability.Attach(this); } catch (Exception exception) { Debug.LogException(exception, this); }
                }
        }
        private void Update()
        {
            TimeSystem clock = TimeSystem.Require;
            float world = clock.WorldDelta;
            float action = clock.ActionDelta;
            if (world <= 0 && action <= 0) return;
            foreach (var ability in active) ability.Tick(this, world, action);
        }
        private void OnDisable()
        {
            foreach (var ability in active) if (ability != null) ability.Detach(this);
            active.Clear(); Memory.Clear();
        }
    }
}
