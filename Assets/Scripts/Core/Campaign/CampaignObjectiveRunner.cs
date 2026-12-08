using System;
using System.Collections.Generic;

namespace Sword.Core
{
    public sealed class CampaignObjectiveRuntime
    {
        public CampaignStage Stage { get; internal set; }
        public CampaignObjective Definition { get; internal set; }
        public CampaignObjectiveStatus Status { get; internal set; }
        public bool Active { get; internal set; }
        public float Elapsed { get; internal set; }
        public int Progress { get; internal set; }
        internal CampaignObjectiveContext Context;
        internal bool ScriptBegun;
    }

    /// <summary>Deterministic objective evaluator; world queries and durable writes are supplied by the director.</summary>
    public sealed class CampaignObjectiveRunner : IDisposable
    {
        private readonly CampaignSandbox sandbox;
        private readonly LevelDirector director;
        private readonly Func<string, bool> flag;
        private readonly Func<CampaignObjectiveRuntime, bool> persist;
        private readonly Func<CampaignObjectiveRuntime, int> enemies;
        private readonly Func<string, bool> protectedAlive;
        private readonly List<CampaignObjectiveRuntime> objectives = new List<CampaignObjectiveRuntime>();
        private readonly HashSet<string> completedStages = new HashSet<string>();
        public IReadOnlyList<CampaignObjectiveRuntime> Objectives => objectives;
        public bool Failed { get; private set; }
        public bool Complete { get; private set; }
        public Action StagesChanged { get; set; }
        public bool IsStageActive(string id) => objectives.Exists(x => x.Stage.id == id && x.Active);
        public bool IsStageComplete(string id) => completedStages.Contains(id);

        public CampaignObjectiveRunner(CampaignSandbox sandbox, LevelDirector director, Func<string, bool> flag,
            Func<CampaignObjectiveRuntime, bool> persist, Func<CampaignObjectiveRuntime, int> enemies,
            Func<string, bool> protectedAlive, Func<string, bool> previouslyCompleted)
        {
            this.sandbox = sandbox; this.director = director; this.flag = flag;
            this.persist = persist; this.enemies = enemies; this.protectedAlive = protectedAlive;
            foreach (var stage in sandbox.stages)
                foreach (var definition in stage.objectives)
                    objectives.Add(new CampaignObjectiveRuntime { Stage = stage, Definition = definition,
                        Status = previouslyCompleted(definition.id) ? CampaignObjectiveStatus.Complete : CampaignObjectiveStatus.Running });
            ResolveStages();
        }

        public static bool ConditionsMet(List<CampaignCondition> conditions, Func<string, bool> flag)
        {
            if (conditions == null) return false;
            foreach (var condition in conditions)
                if (condition == null || flag(condition.flag) != condition.expected) return false;
            return true;
        }

        public void Tick(float gameDeltaTime)
        {
            if (Failed) return;
            ResolveStages();
            StagesChanged?.Invoke();
            float dt = float.IsNaN(gameDeltaTime) || float.IsInfinity(gameDeltaTime) ? 0f : Math.Max(0f, gameDeltaTime);
            foreach (var state in objectives)
            {
                if (!state.Active || state.Status != CampaignObjectiveStatus.Running) continue;
                state.Elapsed += dt;
                bool done = false;
                switch (state.Definition.kind)
                {
                    case CampaignObjectiveKind.ClearEnemies:
                        done = enemies(state) == 0;
                        break;
                    case CampaignObjectiveKind.Survive:
                        done = state.Elapsed >= state.Definition.seconds;
                        break;
                    case CampaignObjectiveKind.Protect:
                        if (!protectedAlive(state.Definition.targetId)) { Fail(state); return; }
                        done = state.Elapsed >= state.Definition.seconds;
                        break;
                    case CampaignObjectiveKind.Reach:
                    case CampaignObjectiveKind.Interact:
                        done = state.Progress >= state.Definition.count;
                        break;
                    case CampaignObjectiveKind.Script:
                        if (state.Definition.script == null) { Fail(state); return; }
                        try
                        {
                            if (!state.ScriptBegun)
                            {
                                state.Context = new CampaignObjectiveContext(director, state.Definition);
                                state.ScriptBegun = true;
                                state.Definition.script.Begin(state.Context);
                            }
                            var status = state.Definition.script.Tick(state.Context, dt);
                            if (status == CampaignObjectiveStatus.Failed) { Fail(state); return; }
                            done = status == CampaignObjectiveStatus.Complete;
                        }
                        catch (Exception ex)
                        {
                            UnityEngine.Debug.LogException(ex);
                            Fail(state); return;
                        }
                        break;
                }
                if (done && persist(state))
                {
                    state.Status = CampaignObjectiveStatus.Complete;
                    EndScript(state, true);
                }
            }
            ResolveStages();
        }

        public void Signal(string targetId, int count = 1)
        {
            if (Failed || count <= 0 || string.IsNullOrEmpty(targetId)) return;
            foreach (var state in objectives)
                if (state.Active && state.Status == CampaignObjectiveStatus.Running && state.Definition.targetId == targetId)
                    state.Progress = (int)Math.Min(int.MaxValue, (long)state.Progress + count);
        }

        public void ProtectionFailed(string targetId)
        {
            foreach (var state in objectives)
                if (state.Active && state.Status == CampaignObjectiveStatus.Running && state.Definition.kind == CampaignObjectiveKind.Protect && state.Definition.targetId == targetId)
                { Fail(state); return; }
        }

        private void Fail(CampaignObjectiveRuntime state)
        {
            state.Status = CampaignObjectiveStatus.Failed;
            EndScript(state, false);
            bool stageFailed = state.Stage.objectiveJoin == CampaignJoin.All;
            if (!stageFailed)
            {
                stageFailed = true;
                foreach (var other in objectives)
                    if (other.Stage == state.Stage && other.Status != CampaignObjectiveStatus.Failed) stageFailed = false;
            }
            // Optional failed branches do not terminate the mandatory route.
            Failed = stageFailed && !state.Stage.optional;
        }

        private void ResolveStages()
        {
            // Fixed point allows persisted prerequisites to unlock dependents on resume.
            bool changed;
            do
            {
                changed = false;
                foreach (var stage in sandbox.stages)
                {
                    if (completedStages.Contains(stage.id)) continue;
                    bool available = ConditionsMet(stage.conditions, flag);
                    if (stage.prerequisites.Count > 0)
                    {
                        bool result = stage.prerequisiteJoin == CampaignJoin.All;
                        foreach (var id in stage.prerequisites)
                            result = stage.prerequisiteJoin == CampaignJoin.All ? result && completedStages.Contains(id) : result || completedStages.Contains(id);
                        available &= result;
                    }
                    bool done = stage.objectiveJoin == CampaignJoin.All;
                    foreach (var state in objectives)
                    {
                        if (state.Stage != stage) continue;
                        state.Active = available;
                        done = stage.objectiveJoin == CampaignJoin.All ? done && state.Status == CampaignObjectiveStatus.Complete : done || state.Status == CampaignObjectiveStatus.Complete;
                    }
                    if (!available || !done) continue;
                    completedStages.Add(stage.id); changed = true;
                    foreach (var state in objectives)
                        if (state.Stage == stage) { state.Active = false; EndScript(state, state.Status == CampaignObjectiveStatus.Complete); }
                }
            } while (changed);
            Complete = true;
            foreach (var stage in sandbox.stages)
            {
                // Conditional branches not selected do not block, but unmet prerequisites do.
                if (!stage.optional && ConditionsMet(stage.conditions, flag) && !completedStages.Contains(stage.id)) Complete = false;
            }
        }

        private static void EndScript(CampaignObjectiveRuntime state, bool success)
        {
            if (!state.ScriptBegun) return;
            state.ScriptBegun = false;
            try { state.Definition.script.End(state.Context, success); }
            catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }
        public void Dispose() { foreach (var state in objectives) EndScript(state, false); }
    }
}
