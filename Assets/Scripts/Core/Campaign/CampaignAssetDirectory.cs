using System;
using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core
{
    [Serializable] public sealed class CampaignWeaponEntry { public string id; public WeaponConfig asset; }
    [Serializable] public sealed class CampaignAccessoryEntry { public string id; public AccessoryConfig asset; }
    [Serializable] public sealed class CampaignCharacterEntry { public string id; public CharacterConfig asset; }

    [Serializable]
    public sealed class CampaignLoadoutSnapshot
    {
        public string weaponId = "";
        public string characterId = "";
        public List<string> accessoryIds = new List<string>();
    }

    [CreateAssetMenu(fileName = "CampaignAssetDirectory", menuName = "SWORD/Campaign Asset Directory")]
    public sealed class CampaignAssetDirectory : ScriptableObject
    {
        public List<CampaignWeaponEntry> weapons = new List<CampaignWeaponEntry>();
        public List<CampaignAccessoryEntry> accessories = new List<CampaignAccessoryEntry>();
        public List<CampaignCharacterEntry> characters = new List<CampaignCharacterEntry>();

        public List<string> Validate()
        {
            var errors = new List<string>();
            var ids = new HashSet<string>();
            if (weapons == null || accessories == null || characters == null) { errors.Add("Directory collections must not be null."); return errors; }
            foreach (var entry in weapons) Check(entry != null ? entry.id : null, entry != null ? entry.asset : null, ids, errors);
            foreach (var entry in accessories) Check(entry != null ? entry.id : null, entry != null ? entry.asset : null, ids, errors);
            foreach (var entry in characters) Check(entry != null ? entry.id : null, entry != null ? entry.asset : null, ids, errors);
            var refs = new HashSet<UnityEngine.Object>();
            foreach (var e in weapons) if (e != null && e.asset != null && !refs.Add(e.asset)) errors.Add("Asset mapped twice: " + e.id);
            foreach (var e in accessories) if (e != null && e.asset != null && !refs.Add(e.asset)) errors.Add("Asset mapped twice: " + e.id);
            foreach (var e in characters) if (e != null && e.asset != null && !refs.Add(e.asset)) errors.Add("Asset mapped twice: " + e.id);
            return errors;
        }

        private static void Check(string id, UnityEngine.Object asset, HashSet<string> ids, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id) || asset == null) errors.Add("Invalid/duplicate directory ID or missing asset: " + id);
        }

        public bool TryCapture(PlayerLoadout loadout, out CampaignLoadoutSnapshot snapshot, out string error)
        {
            snapshot = new CampaignLoadoutSnapshot(); error = null;
            if (loadout == null) { error = "PlayerLoadout missing."; return false; }
            var weapon = loadout.Current.Weapon;
            // Resolver's fallback weapon is a runtime object, represented by the reserved empty ID.
            if (!loadout.Current.IsFallback && weapon != null)
            {
                var entry = weapons.Find(x => x != null && x.asset == weapon);
                if (entry == null) { error = "Weapon has no stable directory ID: " + weapon.name; return false; }
                snapshot.weaponId = entry.id;
            }
            if (loadout.Character != null)
            {
                var entry = characters.Find(x => x != null && x.asset == loadout.Character);
                if (entry == null) { error = "Character has no stable directory ID: " + loadout.Character.name; return false; }
                snapshot.characterId = entry.id;
            }
            foreach (var accessory in loadout.Accessories)
            {
                if (accessory == null) continue;
                var entry = accessories.Find(x => x != null && x.asset == accessory);
                if (entry == null) { error = "Accessory has no stable directory ID: " + accessory.name; return false; }
                snapshot.accessoryIds.Add(entry.id);
            }
            return true;
        }

        public bool TryRestore(PlayerLoadout loadout, CampaignLoadoutSnapshot snapshot, out string error)
        {
            error = null;
            if (loadout == null || snapshot == null || snapshot.accessoryIds == null) { error = "Missing loadout/snapshot."; return false; }
            var weapon = string.IsNullOrEmpty(snapshot.weaponId) ? null : weapons.Find(x => x != null && x.id == snapshot.weaponId);
            var character = string.IsNullOrEmpty(snapshot.characterId) ? null : characters.Find(x => x != null && x.id == snapshot.characterId);
            if ((!string.IsNullOrEmpty(snapshot.weaponId) && (weapon == null || weapon.asset == null)) ||
                (!string.IsNullOrEmpty(snapshot.characterId) && (character == null || character.asset == null)))
            { error = "Saved weapon/character ID cannot be resolved."; return false; }
            if (snapshot.accessoryIds.Count > loadout.AccessorySlots) { error = "Saved accessories exceed slots."; return false; }
            var resolved = new List<AccessoryConfig>();
            foreach (var id in snapshot.accessoryIds)
            {
                var entry = accessories.Find(x => x != null && x.id == id);
                if (entry == null || entry.asset == null || resolved.Contains(entry.asset)) { error = "Saved accessory ID is missing or duplicate: " + id; return false; }
                resolved.Add(entry.asset);
            }
            // Restore is atomic with respect to resolution; all IDs are checked before mutation.
            loadout.RestoreEquipment(character != null ? character.asset : null,
                weapon != null ? weapon.asset : null, resolved);
            return true;
        }
    }
}
