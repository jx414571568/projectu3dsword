using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core
{
    public enum CampaignJoin { All, Any }
    public enum CampaignObjectiveKind { ClearEnemies, Survive, Reach, Protect, Interact, Script }
    public enum CampaignObjectiveStatus { Running, Complete, Failed }

    [Serializable]
    public sealed class CampaignCondition
    {
        public string flag;
        public bool expected = true;
    }

    [Serializable]
    public sealed class CampaignObjective
    {
        public string id;
        public string displayName;
        public CampaignObjectiveKind kind;
        public string targetId;
        [Min(1)] public int count = 1;
        [Min(0f)] public float seconds = 1f;
        public bool persistCompletion;
        public string unlockFlag;
        public CampaignScriptNode script;
    }

    [Serializable]
    public sealed class CampaignStage
    {
        public string id;
        public string displayName;
        public Vector2 editorPosition;
        public bool optional;
        public List<string> prerequisites = new List<string>();
        public CampaignJoin prerequisiteJoin = CampaignJoin.All;
        public List<CampaignCondition> conditions = new List<CampaignCondition>();
        public CampaignJoin objectiveJoin = CampaignJoin.All;
        public List<CampaignObjective> objectives = new List<CampaignObjective>();
    }

    [Serializable]
    public sealed class CampaignExit
    {
        public string targetLevelId;
        public string targetSandboxId;
        public List<CampaignCondition> conditions = new List<CampaignCondition>();
        public bool optional;
    }

    [Serializable]
    public sealed class CampaignSandbox
    {
        public string id;
        public string displayName;
        public string scenePath;
        public Vector3 spawnPoint = new Vector3(0f, 1f, -6f);
        public float spawnYaw;
        public List<CampaignStage> stages = new List<CampaignStage>();
        public List<CampaignExit> exits = new List<CampaignExit>();
        public CampaignStage FindStage(string stageId) => stages.Find(x => x != null && x.id == stageId);
    }

    [Serializable]
    public sealed class CampaignLevel
    {
        public string id;
        public string displayName;
        public LevelConfig config;
        public string entrySandboxId;
        public List<CampaignSandbox> sandboxes = new List<CampaignSandbox>();
        public CampaignSandbox FindSandbox(string sandboxId) => sandboxes.Find(x => x != null && x.id == sandboxId);
    }

    [CreateAssetMenu(fileName = "CampaignGraph", menuName = "SWORD/Campaign Graph", order = 15)]
    public sealed class CampaignGraph : ScriptableObject
    {
        public string campaignId = "campaign";
        public string entryLevelId;
        public List<CampaignLevel> levels = new List<CampaignLevel>();
        public CampaignAssetDirectory assets;
        public CampaignLevel FindLevel(string levelId) => levels.Find(x => x != null && x.id == levelId);

        /// <summary>Pure authoring validation; never repairs IDs because saves refer to them.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(campaignId)) errors.Add("campaignId is required.");
            if (levels == null) { errors.Add("levels is null."); return errors; }
            var levelIds = new HashSet<string>();
            foreach (var level in levels)
            {
                if (level == null) { errors.Add("Null level."); continue; }
                CheckId(level.id, levelIds, "level", errors);
                if (level.sandboxes == null) { errors.Add(level.id + ": null sandboxes."); continue; }
                var sandboxIds = new HashSet<string>();
                foreach (var box in level.sandboxes)
                {
                    if (box == null) { errors.Add(level.id + ": null sandbox."); continue; }
                    CheckId(box.id, sandboxIds, level.id + "/sandbox", errors);
                    if (box.stages == null || box.exits == null) { errors.Add(box.id + ": null stages/exits."); continue; }
                    var stageIds = new HashSet<string>();
                    var objectiveIds = new HashSet<string>();
                    foreach (var stage in box.stages)
                    {
                        if (stage == null) { errors.Add(box.id + ": null stage."); continue; }
                        CheckId(stage.id, stageIds, box.id + "/stage", errors);
                        if (stage.objectives == null || stage.prerequisites == null || stage.conditions == null)
                        { errors.Add(stage.id + ": null collections."); continue; }
                        if (stage.objectives.Count == 0) errors.Add(stage.id + ": no objectives.");
                        CheckConditions(stage.conditions, errors);
                        foreach (var objective in stage.objectives)
                        {
                            if (objective == null) { errors.Add(stage.id + ": null objective."); continue; }
                            CheckId(objective.id, objectiveIds, box.id + "/objective", errors);
                            if (objective.count < 1 || objective.seconds < 0f || float.IsNaN(objective.seconds) || float.IsInfinity(objective.seconds))
                                errors.Add(objective.id + ": invalid count/duration.");
                            if (objective.kind == CampaignObjectiveKind.Script && objective.script == null)
                                errors.Add(objective.id + ": missing script asset.");
                            if ((objective.kind == CampaignObjectiveKind.Protect || objective.kind == CampaignObjectiveKind.Reach || objective.kind == CampaignObjectiveKind.Interact)
                                && string.IsNullOrWhiteSpace(objective.targetId)) errors.Add(objective.id + ": targetId is required.");
                        }
                    }
                    foreach (var stage in box.stages)
                    {
                        if (stage == null || stage.prerequisites == null) continue;
                        foreach (string prerequisite in stage.prerequisites)
                            if (!stageIds.Contains(prerequisite)) errors.Add(stage.id + ": missing prerequisite " + prerequisite);
                        if (HasCycle(box, stage, new HashSet<string>(), new HashSet<string>())) errors.Add(stage.id + ": prerequisite cycle.");
                    }
                    foreach (var exit in box.exits)
                    {
                        if (exit == null) { errors.Add(box.id + ": null exit."); continue; }
                        CheckConditions(exit.conditions, errors);
                        var destination = string.IsNullOrEmpty(exit.targetLevelId) ? level : FindLevel(exit.targetLevelId);
                        if (destination == null || destination.sandboxes == null || destination.FindSandbox(exit.targetSandboxId) == null)
                            errors.Add(box.id + ": unresolved exit " + exit.targetLevelId + "/" + exit.targetSandboxId);
                    }
                }
                if (!sandboxIds.Contains(level.entrySandboxId ?? "")) errors.Add(level.id + ": missing entry sandbox.");
            }
            if (!levelIds.Contains(entryLevelId ?? "")) errors.Add("Missing entry level.");
            if (assets != null) errors.AddRange(assets.Validate());
            return errors;
        }

        private static void CheckId(string id, HashSet<string> ids, string context, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(id) || id.IndexOf('/') >= 0 || !ids.Add(id)) errors.Add(context + ": empty/duplicate ID or ID contains '/': " + id);
        }
        private static void CheckConditions(List<CampaignCondition> conditions, List<string> errors)
        {
            if (conditions == null) { errors.Add("Null condition list."); return; }
            foreach (var condition in conditions)
                if (condition == null || string.IsNullOrWhiteSpace(condition.flag)) errors.Add("Condition requires flag ID.");
        }
        private static bool HasCycle(CampaignSandbox box, CampaignStage stage, HashSet<string> path, HashSet<string> visited)
        {
            if (path.Contains(stage.id)) return true;
            if (!visited.Add(stage.id)) return false;
            path.Add(stage.id);
            if (stage.prerequisites != null)
                foreach (var id in stage.prerequisites)
                {
                    var prior = box.FindStage(id);
                    if (prior != null && HasCycle(box, prior, path, visited)) return true;
                }
            path.Remove(stage.id);
            return false;
        }
    }

    public sealed class CampaignObjectiveContext
    {
        public LevelDirector Director { get; }
        public CampaignObjective Definition { get; }
        public Dictionary<string, object> State { get; } = new Dictionary<string, object>();
        public CampaignObjectiveContext(LevelDirector director, CampaignObjective definition) { Director = director; Definition = definition; }
    }

    /// <summary>Keep mutable execution state in context.State, not in the shared asset.</summary>
    public abstract class CampaignScriptNode : ScriptableObject
    {
        public virtual void Begin(CampaignObjectiveContext context) { }
        public abstract CampaignObjectiveStatus Tick(CampaignObjectiveContext context, float gameDeltaTime);
        public virtual void End(CampaignObjectiveContext context, bool completed) { }
    }
}
