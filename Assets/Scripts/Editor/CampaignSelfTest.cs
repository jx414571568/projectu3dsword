using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Sword.Core;

namespace Sword.Editor
{
    /// <summary>Independent EditMode checks; does not touch user slots, scenes or PlayerPrefs.</summary>
    public static class CampaignSelfTest
    {
        [MenuItem("SWORD/Tests/Campaign Runtime Self Test")]
        public static void RunMenu() { if (!RunBatch()) throw new Exception("Campaign self-test failed."); }

        public static bool RunBatch()
        {
            int passed = 0, failed = 0;
            Action<bool, string> check = (ok, name) =>
            {
                if (ok) passed++;
                else { failed++; Debug.LogError("[Campaign self-test] " + name); }
            };
            string directory = Path.Combine(Application.temporaryCachePath, "SwordCampaignTest-" + Guid.NewGuid().ToString("N"));
            CampaignGraph graph = ScriptableObject.CreateInstance<CampaignGraph>();
            CampaignAssetDirectory assets = ScriptableObject.CreateInstance<CampaignAssetDirectory>();
            CampaignObjectiveRunner runner = null;
            try
            {
                graph.campaignId = "self-test"; graph.entryLevelId = "level"; graph.assets = assets;
                var level = new CampaignLevel { id = "level", entrySandboxId = "box" };
                var box = new CampaignSandbox { id = "box" };
                graph.levels.Add(level); level.sandboxes.Add(box);
                var first = new CampaignStage { id = "first", objectives = new List<CampaignObjective> {
                    new CampaignObjective { id = "survive", kind = CampaignObjectiveKind.Survive, seconds = 2f },
                    new CampaignObjective { id = "interact", kind = CampaignObjectiveKind.Interact, targetId = "switch", count = 2 } } };
                var second = new CampaignStage { id = "second", prerequisites = new List<string> { "first" },
                    objectiveJoin = CampaignJoin.Any, objectives = new List<CampaignObjective> {
                        new CampaignObjective { id = "clear", kind = CampaignObjectiveKind.ClearEnemies },
                        new CampaignObjective { id = "reach", kind = CampaignObjectiveKind.Reach, targetId = "exit" } } };
                box.stages.Add(first); box.stages.Add(second);
                check(graph.Validate().Count == 0, "valid graph");
                first.prerequisites.Add("second");
                check(graph.Validate().Count > 0, "cycle rejected");
                first.prerequisites.Clear();
                int enemies = 2;
                var flags = new HashSet<string>();
                runner = new CampaignObjectiveRunner(box, null, id => flags.Contains(id), state => true,
                    state => enemies, id => true, id => false);
                check(runner.IsStageActive("first") && !runner.IsStageActive("second"), "prerequisite blocks stage");
                runner.Signal("switch"); runner.Tick(1f);
                check(!runner.IsStageComplete("first"), "AND requires both objectives");
                runner.Signal("switch"); runner.Tick(1f);
                check(runner.IsStageComplete("first") && runner.IsStageActive("second"), "serial unlock");
                runner.Signal("exit"); runner.Tick(0f);
                check(runner.Complete, "OR reach bypasses remaining enemies");
                runner.Dispose();
                bool committed = false;
                var side = new CampaignStage { id = "side", optional = true, objectives = new List<CampaignObjective> {
                    new CampaignObjective { id = "side-done", kind = CampaignObjectiveKind.Interact, targetId = "side" } } };
                var main = new CampaignStage { id = "main", objectives = new List<CampaignObjective> {
                    new CampaignObjective { id = "main-wait", kind = CampaignObjectiveKind.Survive, seconds = 100f } } };
                var sideBox = new CampaignSandbox { id = "sidebox", stages = new List<CampaignStage> { side, main } };
                runner = new CampaignObjectiveRunner(sideBox, null, id => false, state => { committed = true; return true; }, state => 0, id => true, id => id == "side-done");
                check(runner.IsStageComplete("side") && !runner.Complete, "durable side restored without restoring partial main");
                runner.Tick(1f);
                check(!committed && !runner.Complete, "main remains incomplete");
                runner.Dispose();
                var protectBox = new CampaignSandbox { id = "protect", stages = new List<CampaignStage> {
                    new CampaignStage { id = "protect-stage", objectives = new List<CampaignObjective> {
                        new CampaignObjective { id = "protect-target", kind = CampaignObjectiveKind.Protect, targetId = "npc", seconds = 10f } } } } };
                runner = new CampaignObjectiveRunner(protectBox, null, id => false, state => true, state => 0, id => false, id => false);
                runner.Tick(0f); check(runner.Failed, "missing/dead protect target fails");
                runner.Dispose(); runner = null;
                var gatedBox = new CampaignSandbox { id = "gated", stages = new List<CampaignStage> {
                    new CampaignStage { id = "gated-stage", objectives = new List<CampaignObjective> {
                        new CampaignObjective { id = "gated-goal", kind = CampaignObjectiveKind.Survive, seconds = 0f } } } } };
                bool allowCommit = false;
                runner = new CampaignObjectiveRunner(gatedBox, null, id => false, state => allowCommit, state => 0, id => true, id => false);
                runner.Tick(1f); check(!runner.Complete, "failed durable commit blocks objective completion");
                allowCommit = true; runner.Tick(0f); check(runner.Complete, "commit retry completes objective");
                runner.Dispose(); runner = null;

                var store = new CampaignSaveStore(directory);
                var data = new CampaignSaveData { campaignId = "test", levelId = "l1", sandboxId = "b1", entryHealth = 73f };
                CampaignSaveData loaded;
                string error;
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Missing, "fresh slot missing");
                check(store.Save("a", data, out error), "first commit: " + error);
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Loaded && loaded.entryHealth == 73f, "roundtrip entry health");
                data.flags.Add("side-complete"); data.sandboxId = "b2";
                check(store.Save("a", data, out error), "second atomic commit: " + error);
                check(store.Load("b", out loaded, out error) == CampaignSaveLoadResult.Missing, "independent slots");
                string path = store.GetSlotPath("a");
                File.WriteAllText(path, "{interrupted");
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Recovered && loaded.sandboxId == "b1", "corrupt primary recovers backup");
                check(store.Save("a", data, out error), "repair from recovered commit");
                File.Copy(path, path + ".tmp", true); File.Delete(path); File.Delete(path + ".bak");
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Recovered && loaded.flags.Contains("side-complete"), "interrupted initial publication recovers tmp");
                long stagingRevision = data.revision;
                byte[] stagingBytes = File.ReadAllBytes(path + ".tmp");
                File.WriteAllText(path, "{broken primary");
                File.WriteAllText(path + ".bak", "{broken backup");
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Recovered && loaded.revision == stagingRevision,
                    "valid staging recovers despite existing corrupt primary and backup");
                data.sandboxId = "b3";
                check(store.Save("a", data, out error), "publish after staging recovery: " + error);
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Loaded && loaded.sandboxId == "b3" && loaded.revision > stagingRevision,
                    "new checkpoint supersedes recovered staging");
                check(System.Linq.Enumerable.SequenceEqual(stagingBytes, File.ReadAllBytes(path + ".bak")), "old staging bytes preserved as backup");
                File.WriteAllText(path, "{interrupted again");
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.Recovered && loaded.sandboxId == "b2" && loaded.revision == stagingRevision,
                    "second interruption can still recover the prior staging commit");
                File.WriteAllText(path, "{\"version\":999,\"payload\":\"\",\"checksum\":\"\"}");
                check(store.Load("a", out loaded, out error) == CampaignSaveLoadResult.UnsupportedVersion, "future version protected");
                check(!store.Save("a", data, out error), "future version not overwritten");
                bool invalidSlot = false;
                try { store.GetSlotPath("../escape"); } catch (ArgumentException) { invalidSlot = true; }
                check(invalidSlot, "slot traversal rejected");
            }
            catch (Exception ex) { failed++; Debug.LogException(ex); }
            finally
            {
                runner?.Dispose();
                UnityEngine.Object.DestroyImmediate(graph);
                UnityEngine.Object.DestroyImmediate(assets);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            Debug.Log("[Campaign self-test] passed=" + passed + " failed=" + failed);
            return failed == 0;
        }
    }
}
