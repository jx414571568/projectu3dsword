using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Sword.Core
{
    public enum CampaignSaveLoadResult { Missing, Loaded, Recovered, Corrupt, UnsupportedVersion }

    [Serializable]
    public sealed class CampaignSaveData
    {
        public int version = CampaignSaveStore.CurrentVersion;
        public string campaignId;
        public string levelId;
        public string sandboxId;
        public bool atRest;
        public bool campaignComplete;
        public float entryHealth = 100f;
        public CampaignLoadoutSnapshot loadout = new CampaignLoadoutSnapshot();
        public List<string> flags = new List<string>();
        public List<string> completedObjectives = new List<string>();
        public long revision;
    }

    /// <summary>Slot-isolated checksummed saves. A valid previous commit survives interrupted writes.</summary>
    public sealed class CampaignSaveStore
    {
        public const int CurrentVersion = 1;
        private readonly string root;
        [Serializable] private sealed class Envelope { public int version; public string payload; public string checksum; }
        public CampaignSaveStore(string directory = null)
        { root = directory ?? Path.Combine(Application.persistentDataPath, "Campaign"); }

        public string GetSlotPath(string slot)
        {
            if (string.IsNullOrEmpty(slot) || slot.Length > 64) throw new ArgumentException("Invalid campaign slot.", nameof(slot));
            foreach (char c in slot)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
                    throw new ArgumentException("Slot accepts ASCII letters/digits/_/- only.", nameof(slot));
            return Path.Combine(root, slot + ".json");
        }

        public CampaignSaveLoadResult Load(string slot, out CampaignSaveData data, out string error)
        {
            data = null; error = null;
            string primary;
            try { primary = GetSlotPath(slot); }
            catch (Exception ex) { error = ex.Message; return CampaignSaveLoadResult.Corrupt; }
            return LoadPath(primary, out data, out error, out _);
        }

        private static CampaignSaveLoadResult LoadPath(string primary, out CampaignSaveData data, out string error, out string source)
        {
            data = null; error = null; source = null;
            bool found = false;
            string[] candidates = { primary, primary + ".bak", primary + ".tmp" };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!File.Exists(candidates[i])) continue;
                found = true;
                bool future;
                string problem;
                CampaignSaveData candidate;
                if (TryRead(candidates[i], out candidate, out future, out problem))
                {
                    data = candidate;
                    source = candidates[i];
                    error = i == 0 ? null : "Recovered checkpoint from " + Path.GetFileName(candidates[i]);
                    return i == 0 ? CampaignSaveLoadResult.Loaded : CampaignSaveLoadResult.Recovered;
                }
                // Do not roll an unknown newer format backward, even if an old backup is readable.
                if (future) { error = problem; return CampaignSaveLoadResult.UnsupportedVersion; }
                error = problem;
            }
            return found ? CampaignSaveLoadResult.Corrupt : CampaignSaveLoadResult.Missing;
        }

        public bool Save(string slot, CampaignSaveData data, out string error)
        {
            error = null;
            try
            {
                string path = GetSlotPath(slot);
                if (!IsValid(data)) throw new InvalidDataException("Checkpoint payload has invalid fields.");
                CampaignSaveData previous;
                string loadError;
                string source;
                var result = LoadPath(path, out previous, out loadError, out source);
                if (result == CampaignSaveLoadResult.UnsupportedVersion || result == CampaignSaveLoadResult.Corrupt)
                    throw new InvalidDataException("Refusing to overwrite unreadable checkpoint: " + loadError);
                if (previous != null && previous.campaignId != data.campaignId)
                    throw new InvalidDataException("Slot belongs to a different campaign. Select another slot.");
                Directory.CreateDirectory(root);
                // The load source matters, not file existence: both primary and backup
                // can exist but be unreadable. Keep staging intact until the copy verifies.
                if (source == path + ".tmp")
                {
                    using (var staging = File.OpenRead(source))
                    using (var backup = new FileStream(path + ".bak", FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        staging.CopyTo(backup);
                        backup.Flush(true);
                    }
                    if (!TryRead(path + ".bak", out var recovered, out _, out var recoveryError)
                        || recovered.revision != previous.revision || recovered.campaignId != previous.campaignId)
                        throw new IOException("Could not preserve staging checkpoint: " + recoveryError);
                }
                long oldRevision = data.revision;
                try
                {
                    data.revision = checked(Math.Max(data.revision, previous != null ? previous.revision : 0) + 1);
                    string payload = JsonUtility.ToJson(data);
                    string json = JsonUtility.ToJson(new Envelope { version = CurrentVersion, payload = payload, checksum = Digest(payload) });
                    // Flush the stream to disk before publishing the filename.
                    using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    CampaignSaveData ignored;
                    bool future;
                    string problem;
                    if (!TryRead(path + ".tmp", out ignored, out future, out problem)) throw new IOException("Checkpoint verification failed: " + problem);
                    if (File.Exists(path) && TryRead(path, out ignored, out future, out problem))
                    {
                        try { File.Replace(path + ".tmp", path, path + ".bak"); }
                        catch (PlatformNotSupportedException) { PublishPortable(path); }
                        catch (NotSupportedException) { PublishPortable(path); }
                    }
                    else
                    {
                        // Preserve recovered .bak. Corrupt primary is not promoted to backup.
                        if (File.Exists(path)) File.Delete(path);
                        File.Move(path + ".tmp", path);
                    }
                    if (!TryRead(path, out ignored, out future, out problem) || ignored.revision != data.revision)
                        throw new IOException("Published checkpoint failed readback.");
                    return true;
                }
                catch { data.revision = oldRevision; throw; }
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        private static void PublishPortable(string path)
        {
            // Backup write may be interrupted, but primary remains valid until backup is complete.
            File.Copy(path, path + ".bak", true);
            File.Delete(path);
            File.Move(path + ".tmp", path);
        }

        private static bool TryRead(string path, out CampaignSaveData data, out bool future, out string error)
        {
            data = null; future = false; error = null;
            try
            {
                var envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(path, Encoding.UTF8));
                if (envelope == null) throw new InvalidDataException("Missing envelope.");
                future = envelope.version > CurrentVersion;
                if (envelope.version != CurrentVersion) throw new InvalidDataException("Unsupported checkpoint version: " + envelope.version);
                if (string.IsNullOrEmpty(envelope.payload) || Digest(envelope.payload) != envelope.checksum)
                    throw new InvalidDataException("Checkpoint checksum mismatch.");
                var candidate = JsonUtility.FromJson<CampaignSaveData>(envelope.payload);
                future = candidate != null && candidate.version > CurrentVersion;
                if (!IsValid(candidate)) throw new InvalidDataException("Invalid checkpoint payload/version.");
                data = candidate;
                return true;
            }
            catch (Exception ex) { error = Path.GetFileName(path) + ": " + ex.Message; return false; }
        }

        private static bool IsValid(CampaignSaveData data)
        {
            return data != null && data.version == CurrentVersion && !string.IsNullOrWhiteSpace(data.campaignId)
                && !string.IsNullOrWhiteSpace(data.levelId) && !string.IsNullOrWhiteSpace(data.sandboxId)
                && !float.IsNaN(data.entryHealth) && !float.IsInfinity(data.entryHealth) && data.entryHealth > 0f
                && data.loadout != null && data.loadout.accessoryIds != null && data.flags != null && data.completedObjectives != null;
        }
        private static string Digest(string payload)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "").ToLowerInvariant();
        }
    }
}
