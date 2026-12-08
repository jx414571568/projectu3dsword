using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core.Combat;
using Sword.Core.Skills;

namespace Sword.Core
{
    /// <summary>Legacy scene API plus slot-backed campaign/sandbox orchestration.</summary>
    [DefaultExecutionOrder(-100)]
    public class LevelDirector : MonoBehaviour
    {
        public enum LevelState { Preparing, Playing, Replay, Ended }
        public static LevelDirector Instance { get; private set; }
        public LevelState State { get; private set; }
        public int TotalEnemies { get; private set; }
        public int RemainingEnemies { get; private set; }
        public int Kills { get; private set; }
        [SerializeField] private LevelConfig config;
        [SerializeField] private LevelCatalog catalog;
        [Header("Campaign (optional; legacy scenes remain supported)")]
        [SerializeField] private CampaignGraph campaign;
        [SerializeField] private string saveSlot = "default";
        [SerializeField] private string initialLevelId;
        [SerializeField] private string initialSandboxId;
        [Tooltip("进 Play 是否按存档续局（2026-11-22 用户定稿：默认关——每次全新开局，测试友好；将来主菜单挂「继续」时再开）")]
        [SerializeField] private bool resumeOnLoad = false;
        public LevelConfig Config => config;
        public CampaignGraph Campaign => campaign;
        public bool IsCampaign => campaign != null;
        public bool WasVictorious => legacyWon || (checkpoint != null && checkpoint.campaignComplete);
        public bool CanChangeLoadout => State == LevelState.Preparing && !IsTransitioning && (!IsCampaign || (checkpoint != null && checkpoint.atRest));
        /// <summary>Only checkpoint restore may bypass loadout mutation locks.</summary>
        public bool IsRestoringCheckpoint { get; private set; }
        public bool IsApplyingCampaignLoadout => IsRestoringCheckpoint;
        public bool IsTransitioning { get; private set; }
        public string CurrentLevelId => checkpoint != null ? checkpoint.levelId : "";
        public string CurrentSandboxId => checkpoint != null ? checkpoint.sandboxId : "";
        public string LastCampaignError { get; private set; }
        public IReadOnlyList<CampaignObjectiveRuntime> CurrentObjectives => runner != null ? runner.Objectives : EmptyObjectives;
        private static readonly CampaignObjectiveRuntime[] EmptyObjectives = new CampaignObjectiveRuntime[0];
        private static CampaignGraph pendingGraph;
        private static string pendingSlot;
        private CampaignSaveStore store;
        private CampaignSaveData checkpoint;
        private CampaignLevel currentLevel;
        private CampaignSandbox sandbox;
        private CampaignObjectiveRunner runner;
        private CampaignSandboxBinding sandboxBinding;
        private CampaignStageBinding[] stageBindings = new CampaignStageBinding[0];
        private PlayerController player;
        private PlayerHealth health;
        private float startRealTime;
        private float startGameTime;
        private bool started;
        private bool legacyWon;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Instance = null; pendingGraph = null; pendingSlot = null; }

        private void Awake()
        {
            Instance = this;
            GameplaySnapshotService.Provider = BuildSnapshot;
            State = LevelState.Playing;
        }
        private void OnEnable()
        {
            EventBus.Subscribe<EnemyDied>(OnEnemyDied);
            EventBus.Subscribe<PlayerDied>(OnPlayerDied);
            EventBus.Subscribe<BeginGameplayRequested>(OnBeginGameplayRequested);
            EventBus.Subscribe<ReplayFinished>(OnReplayFinished);
            EventBus.Subscribe<NextLevelRequested>(OnNextLevelRequested);
        }
        private void OnDisable()
        {
            EventBus.Unsubscribe<EnemyDied>(OnEnemyDied);
            EventBus.Unsubscribe<PlayerDied>(OnPlayerDied);
            EventBus.Unsubscribe<BeginGameplayRequested>(OnBeginGameplayRequested);
            EventBus.Unsubscribe<ReplayFinished>(OnReplayFinished);
            EventBus.Unsubscribe<NextLevelRequested>(OnNextLevelRequested);
        }
        private void OnBeginGameplayRequested(BeginGameplayRequested request) => BeginGameplay();
        private void OnReplayFinished(ReplayFinished request) => NotifyReplayFinished();
        private void OnNextLevelRequested(NextLevelRequested request)
        {
            if (HasNextLevel) LoadNextLevel();
        }
        private void OnDestroy()
        {
            if (GameplaySnapshotService.Provider == BuildSnapshot) GameplaySnapshotService.Provider = null;
            runner?.Dispose();
            if (Instance == this) Instance = null;
        }
        private void Start()
        {
            if (started) return;
            started = true;
            if (pendingGraph != null)
            {
                campaign = pendingGraph; saveSlot = pendingSlot;
                pendingGraph = null; pendingSlot = null;
            }
            FindPlayer();
            if (campaign != null) { Bootstrap(campaign, saveSlot, resumeOnLoad); return; }
            ApplyConfig();
            EnemyBase.RebuildRegistry();
            CountEnemies();
            State = LevelState.Preparing;
            TimeSystem.Require.SetForcedFlow(0f);
        }
        private void FindPlayer()
        {
            player = FindObjectOfType<PlayerController>();
            health = player != null ? player.GetComponent<PlayerHealth>() : null;
        }
        public void ConfigureCampaign(CampaignGraph graph, string slot = "default", string initialLevelId = null, string initialSandboxId = null)
        {
            campaign = graph; saveSlot = slot;
            this.initialLevelId = initialLevelId; this.initialSandboxId = initialSandboxId;
        }

        public bool Bootstrap(CampaignGraph graph, string slot = "default", bool resume = true)
        {
            started = true;
            runner?.Dispose(); runner = null;
            campaign = graph; saveSlot = slot; LastCampaignError = null;
            IsTransitioning = false;
            FindPlayer();
            if (campaign == null || player == null || health == null) return Error("Campaign, PlayerController and PlayerHealth are required.");
            var errors = campaign.Validate();
            if (errors.Count != 0) return Error(string.Join("\n", errors));
            if (campaign.assets == null) return Error("Campaign requires a stable CampaignAssetDirectory (empty directory supports fallback equipment).");
            store = new CampaignSaveStore();
            CampaignSaveData loaded;
            string problem;
            var result = store.Load(saveSlot, out loaded, out problem);
            if (result == CampaignSaveLoadResult.Corrupt || result == CampaignSaveLoadResult.UnsupportedVersion) return Error(problem);
            if (loaded != null && loaded.campaignId != campaign.campaignId) return Error("Save slot belongs to another campaign.");
            checkpoint = loaded;
            var entryLevel = campaign.FindLevel(string.IsNullOrEmpty(initialLevelId) ? campaign.entryLevelId : initialLevelId);
            if (entryLevel == null) return Error("Initial level ID not found.");
            var entryBox = entryLevel.FindSandbox(string.IsNullOrEmpty(initialSandboxId) ? entryLevel.entrySandboxId : initialSandboxId);
            if (entryBox == null) return Error("Initial sandbox ID not found.");
            if (checkpoint == null || !resume)
            {
                CampaignLoadoutSnapshot equipment;
                if (!campaign.assets.TryCapture(player.Loadout, out equipment, out problem)) return Error(problem);
                var fresh = new CampaignSaveData { campaignId = campaign.campaignId, levelId = entryLevel.id, sandboxId = entryBox.id,
                    entryHealth = health.Max, loadout = equipment, atRest = true };
                if (checkpoint != null) { fresh.flags = checkpoint.flags; fresh.completedObjectives = checkpoint.completedObjectives; fresh.revision = checkpoint.revision; }
                if (!store.Save(saveSlot, fresh, out problem)) return Error(problem);
                checkpoint = fresh;
            }
            else if (checkpoint.campaignComplete)
            {
                // 战役完成后的存档重进（2026-11-22 修复「重进即定格」bug）：按「重玩」语义从入口重开一局；
                // 保留已存配装与 flags/已完成目标（奖励幂等不重发），atRest=true → 配装界面 → 出击。
                var fresh = new CampaignSaveData { campaignId = campaign.campaignId, levelId = entryLevel.id, sandboxId = entryBox.id,
                    entryHealth = health.Max, loadout = checkpoint.loadout, atRest = true,
                    flags = checkpoint.flags, completedObjectives = checkpoint.completedObjectives, revision = checkpoint.revision };
                if (!store.Save(saveSlot, fresh, out problem)) return Error(problem);
                checkpoint = fresh;
            }
            currentLevel = campaign.FindLevel(checkpoint.levelId);
            sandbox = currentLevel != null ? currentLevel.FindSandbox(checkpoint.sandboxId) : null;
            if (sandbox == null) return Error("Saved level/sandbox ID no longer exists. Restore graph or use another slot.");
            string scenePath = SceneFor(currentLevel, sandbox);
            if (!IsCurrentScene(scenePath)) return LoadScene(scenePath);
            config = currentLevel.config;
            ApplyConfig();
            if (!RestoreEntry()) return false;
            MountSandbox();
            Kills = 0; legacyWon = false;
            runner = new CampaignObjectiveRunner(sandbox, this, HasCampaignFlag, PersistObjective,
                CountObjectiveEnemies, IsProtectedTargetAlive, id => checkpoint.completedObjectives.Contains(ObjectiveKey(id)));
            runner.StagesChanged = ApplyStageBindings;
            ApplyStageBindings();
            EnemyBase.RebuildRegistry();
            CountEnemies();
            State = checkpoint.atRest ? LevelState.Preparing : LevelState.Playing;
            startRealTime = Time.realtimeSinceStartup;
            startGameTime = TimeSystem.Require.GameTime;
            if (State == LevelState.Preparing) TimeSystem.Require.SetForcedFlow(0f);
            else TimeSystem.Require.ClearForcedFlow();
            TimeSystem.Require.SetLoading(false);
            return true;
        }

        private bool RestoreEntry()
        {
            string error;
            IsRestoringCheckpoint = true;
            try
            {
                if (!campaign.assets.TryRestore(player.Loadout, checkpoint.loadout, out error)) return Error(error);
                health.RestoreSnapshot(checkpoint.entryHealth);
                player.enabled = true;
                return true;
            }
            finally { IsRestoringCheckpoint = false; }
        }
        private void MountSandbox()
        {
            sandboxBinding = null;
            foreach (var binding in FindObjectsOfType<CampaignSandboxBinding>(true))
            {
                if (binding.gameObject.scene != gameObject.scene) continue;
                bool active = binding.sandboxId == sandbox.id;
                if (active) sandboxBinding = binding;
                if (binding.contentRoot != null) binding.contentRoot.SetActive(active);
            }
            stageBindings = FindObjectsOfType<CampaignStageBinding>(true);
            var position = sandboxBinding != null && sandboxBinding.spawnOverride != null ? sandboxBinding.spawnOverride.position : sandbox.spawnPoint;
            var rotation = sandboxBinding != null && sandboxBinding.spawnOverride != null ? sandboxBinding.spawnOverride.rotation : Quaternion.Euler(0f, sandbox.spawnYaw, 0f);
            var controller = player.GetComponent<CharacterController>();
            bool wasEnabled = controller != null && controller.enabled;
            if (wasEnabled) controller.enabled = false;
            player.transform.SetPositionAndRotation(position, rotation);
            if (wasEnabled) controller.enabled = true;
            Physics.SyncTransforms();
        }
        private void ApplyStageBindings()
        {
            foreach (var binding in stageBindings)
            {
                if (binding == null || binding.gameObject.scene != gameObject.scene || binding.contentRoot == null) continue;
                bool active = binding.sandboxId == sandbox.id && runner != null && runner.IsStageActive(binding.stageId);
                if (binding.contentRoot.activeSelf != active) binding.contentRoot.SetActive(active);
            }
        }
        private void ApplyConfig()
        {
            if (config == null) return;
            if (player != null)
            {
                var controller = player.GetComponent<CharacterController>();
                bool enabledBefore = controller != null && controller.enabled;
                if (enabledBefore) controller.enabled = false;
                player.transform.SetPositionAndRotation(config.spawnPoint, Quaternion.Euler(0f, config.spawnYaw, 0f));
                if (enabledBefore) controller.enabled = true;
                Physics.SyncTransforms();
            }
            bool gravityOn = config.gravityProfile != null && config.gravityProfile.enabled;
            Physics.gravity = gravityOn ? config.gravityProfile.gravity : new Vector3(0f, -9.81f, 0f);
            if (player != null) player.SetGravity(gravityOn, gravityOn ? config.gravityProfile.gravity : Vector3.zero);
        }

        public void BeginGameplay()
        {
            if (!CanChangeLoadout) return;
            if (IsCampaign)
            {
                CampaignLoadoutSnapshot equipment;
                string problem;
                if (!campaign.assets.TryCapture(player.Loadout, out equipment, out problem)) { Error(problem, false); return; }
                var next = CloneCheckpoint();
                next.loadout = equipment; next.entryHealth = health.Max; next.atRest = false;
                if (!Commit(next)) return;
                health.RestoreSnapshot(health.Max);
            }
            State = LevelState.Playing;
            startRealTime = Time.realtimeSinceStartup;
            startGameTime = TimeSystem.Require.GameTime;
            TimeSystem.Require.ClearForcedFlow();
        }

        public bool HasCampaignFlag(string id) => checkpoint != null && checkpoint.flags.Contains(id);
        public bool SetCampaignFlag(string id, bool value = true)
        {
            if (!IsCampaign || checkpoint == null || string.IsNullOrWhiteSpace(id)) return false;
            if (HasCampaignFlag(id) == value) return true;
            var next = CloneCheckpoint();
            if (value) next.flags.Add(id); else next.flags.Remove(id);
            return Commit(next);
        }
        public bool CanReportObjectiveSignal(string targetId)
        {
            if (State != LevelState.Playing || IsTransitioning || runner == null) return false;
            foreach (var objective in runner.Objectives)
                if (objective.Active && objective.Status == CampaignObjectiveStatus.Running && objective.Definition.targetId == targetId) return true;
            return false;
        }
        public void ReportObjectiveSignal(string targetId, int count = 1)
        { if (State == LevelState.Playing && !IsTransitioning) runner?.Signal(targetId, count); }
        public void ReportProtectionFailed(string targetId)
        { if (State == LevelState.Playing && !IsTransitioning) { runner?.ProtectionFailed(targetId); if (runner != null && runner.Failed) FailRun(); } }

        private string ObjectiveKey(string id) => checkpoint.levelId + "/" + checkpoint.sandboxId + "/" + id;
        private bool PersistObjective(CampaignObjectiveRuntime state)
        {
            bool sideComplete = state.Stage.optional;
            if (sideComplete && state.Stage.objectiveJoin == CampaignJoin.All)
                foreach (var other in runner.Objectives)
                    if (other.Stage == state.Stage && other != state && other.Status != CampaignObjectiveStatus.Complete) sideComplete = false;
            bool durable = sideComplete || state.Definition.persistCompletion;
            bool unlock = !string.IsNullOrWhiteSpace(state.Definition.unlockFlag);
            if (!durable && !unlock) return true;
            var next = CloneCheckpoint();
            string key = ObjectiveKey(state.Definition.id);
            if (durable && !next.completedObjectives.Contains(key)) next.completedObjectives.Add(key);
            if (sideComplete)
                foreach (var other in runner.Objectives)
                    if (other.Stage == state.Stage && other.Status == CampaignObjectiveStatus.Complete)
                    {
                        string completedKey = ObjectiveKey(other.Definition.id);
                        if (!next.completedObjectives.Contains(completedKey)) next.completedObjectives.Add(completedKey);
                    }
            if (unlock && !next.flags.Contains(state.Definition.unlockFlag)) next.flags.Add(state.Definition.unlockFlag);
            return Commit(next);
        }

        public bool TryTakeExit(int index)
        {
            if (!IsCampaign || State != LevelState.Playing || IsTransitioning || runner == null || !runner.Complete || index < 0 || index >= sandbox.exits.Count) return false;
            var exit = sandbox.exits[index];
            if (!CampaignObjectiveRunner.ConditionsMet(exit.conditions, HasCampaignFlag)) return false;
            var targetLevel = string.IsNullOrEmpty(exit.targetLevelId) ? currentLevel : campaign.FindLevel(exit.targetLevelId);
            var targetBox = targetLevel != null ? targetLevel.FindSandbox(exit.targetSandboxId) : null;
            if (targetBox == null) return Error("Exit target missing.", false);
            string scene = SceneFor(targetLevel, targetBox);
            if (string.IsNullOrEmpty(scene)) scene = CurrentScenePath();
            if (!CanLoadScene(scene)) return Error("Scene not in Build Settings: " + scene, false);
            CampaignLoadoutSnapshot equipment;
            string problem;
            if (!campaign.assets.TryCapture(player.Loadout, out equipment, out problem)) return Error(problem, false);
            bool rest = targetLevel.id != currentLevel.id;
            var next = CloneCheckpoint();
            next.levelId = targetLevel.id; next.sandboxId = targetBox.id; next.atRest = rest;
            // 三关硬规则 2：下一箱庭从对应入口满血开始（原实现跨箱庭保留 Current 与设计不符，2026-11-22 修正）
            next.campaignComplete = false; next.entryHealth = health.Max; next.loadout = equipment;
            if (!next.flags.Contains("unlocked:" + targetLevel.id)) next.flags.Add("unlocked:" + targetLevel.id);
            if (!Commit(next)) return false;
            // Reload even within one scene: resets enemies, projectiles, destructibles, script and timers.
            return LoadScene(scene);
        }

        public bool RetryCurrentSandbox()
        {
            if (IsTransitioning) return false;
            if (IsCampaign)
            {
                if (checkpoint == null || currentLevel == null || sandbox == null) return false;
                var next = CloneCheckpoint(); next.campaignComplete = false;
                if (!Commit(next)) return false;
                return LoadScene(SceneFor(currentLevel, sandbox));
            }
            return LoadScene(CurrentScenePath());
        }
        public bool SaveAndExit()
        {
            if (IsTransitioning) return false;
            if (IsCampaign && (checkpoint == null || !Commit(CloneCheckpoint()))) return false;
            runner?.Dispose();
            State = LevelState.Ended;
            if (player != null) player.enabled = false;
            TimeSystem.Require.SetLoading(true);
            return true;
        }

        private void OnEnemyDied(EnemyDied evt)
        {
            if (evt.IsReplay) return; // 回放重演不是新击杀：不得推进计分/清场
            if (State != LevelState.Playing || IsTransitioning) return;
            Kills++;
            if (IsCampaign) return; // Goal evaluator is authoritative; global deaths never complete a campaign.
            RemainingEnemies = Mathf.Max(0, RemainingEnemies - 1);
            if (RemainingEnemies == 0) CompleteLevel();
        }
        private void OnPlayerDied(PlayerDied evt)
        { if (State == LevelState.Playing && !IsTransitioning) FailRun(); }
        private void FailRun()
        {
            runner?.Dispose();
            State = LevelState.Ended;
            if (player != null) player.enabled = false;
            TimeSystem.Require.SetForcedFlow(1f);
        }
        private void CompleteLevel()
        {
            if (State != LevelState.Playing) return;
            legacyWon = true;
            State = LevelState.Replay;
            if (catalog != null && config != null && !IsCampaign)
            {
                int idx = catalog.IndexOf(config);
                if (idx >= 0) LevelFlow.NotifyLevelCompleted(idx);
            }
            float game = TimeSystem.Require.GameTime - startGameTime;
            EventBus.Publish(new LevelComplete(Time.realtimeSinceStartup - startRealTime, game, Kills));
        }
        public void NotifyReplayFinished() { if (State == LevelState.Replay) State = LevelState.Ended; }
        public bool HasNextLevel
        {
            get
            {
                if (IsCampaign) return false; // Graph exits perform progression; no unrelated linear catalog fallback.
                return catalog != null && config != null && catalog.GetNext(config) != null;
            }
        }
        public void LoadNextLevel()
        {
            if (!HasNextLevel) return;
            var next = catalog.GetNext(config);
            LoadScene(!string.IsNullOrEmpty(next.scenePath) ? next.scenePath : next.sceneName);
        }
        private void CountEnemies()
        {
            int count = 0;
            foreach (var enemy in EnemyBase.All) // 含失活：演出期隐藏敌人计入总数
                if (enemy != null && BelongsToSandbox(enemy.transform) && enemy.IsAlive) count++;
            TotalEnemies = count; RemainingEnemies = count;
        }
        private bool BelongsToSandbox(Transform target)
        {
            if (target.gameObject.scene != gameObject.scene) return false;
            return sandboxBinding == null || sandboxBinding.contentRoot == null || target.IsChildOf(sandboxBinding.contentRoot.transform);
        }
        private int CountObjectiveEnemies(CampaignObjectiveRuntime state)
        {
            GameObject root = null;
            foreach (var binding in stageBindings)
                if (binding != null && binding.gameObject.scene == gameObject.scene && binding.sandboxId == sandbox.id && binding.stageId == state.Stage.id && binding.contentRoot != null)
                { root = binding.contentRoot; break; }
            int count = 0;
            foreach (var enemy in EnemyBase.All) // 含失活：街头演出期的隐藏狙击手必须被目标计数（BelongsToSandbox 兜底过滤）
            {
                if (enemy == null || !enemy.IsAlive || !BelongsToSandbox(enemy.transform)) continue;
                if (root != null && !enemy.transform.IsChildOf(root.transform)) continue;
                if (!string.IsNullOrEmpty(state.Definition.targetId))
                {
                    var target = enemy.GetComponentInParent<CampaignObjectiveTarget>();
                    if (target == null || target.targetId != state.Definition.targetId) continue;
                }
                count++;
            }
            return count;
        }
        private bool IsProtectedTargetAlive(string id)
        {
            bool found = false;
            foreach (var target in FindObjectsOfType<CampaignObjectiveTarget>())
                if (target.targetId == id && target.kind == CampaignTargetKind.Protect && BelongsToSandbox(target.transform))
                { found = true; if (!target.IsAlive) return false; }
            return found;
        }

        /// <summary>UI 只读快照（每帧由 UI 拉取，不反向调用）。</summary>
        private GameplaySnapshot BuildSnapshot()
        {
            TimeSystem.TryGet(out TimeSystem time);
            bool hasPlayer = player != null;
            PlayerLoadout loadout = hasPlayer ? player.Loadout : null;
            ResolvedLoadout current = loadout != null ? loadout.Current : null;

            return new GameplaySnapshot(
                valid: true,
                levelState: State.ToString(),
                behavior: hasPlayer ? player.CurrentBehavior.ToString() : "",
                currentLayers: hasPlayer ? player.CurrentLayers : 0,
                maxLayers: hasPlayer ? player.MaxLayers : 0,
                remainingEnemies: RemainingEnemies,
                totalEnemies: TotalEnemies,
                kills: Kills,
                flowRate: time != null ? time.FlowRate : 0f,
                visualFlowRate: time != null ? time.VisualFlowRate : 0f,
                gameTime: time != null ? time.GameTime : 0f,
                hp: health != null ? health.Current : 0f,
                maxHp: health != null ? health.Max : 0f,
                isHitStopped: time != null && time.IsHitStopped,
                isPaused: time != null && time.IsPaused,
                chargeProgress: hasPlayer ? player.ChargeProgress : 0f,
                weaponName: current != null ? current.WeaponName : "",
                accessoryCount: loadout != null ? loadout.Accessories.Count : 0,
                loadoutFallback: current != null && current.IsFallback,
                hasNextLevel: HasNextLevel);
        }

        private void Update()
        {
            if (State == LevelState.Ended)
            {
                IPlayerInput uiInput = player != null ? player.Input : null;
                if (uiInput != null && uiInput.RetryPressed) RetryCurrentSandbox();
                if (uiInput != null && uiInput.NextLevelPressed && HasNextLevel) LoadNextLevel();
            }
        }
        private void LateUpdate()
        {
            if (State == LevelState.Preparing) { TimeSystem.Require.SetForcedFlow(0f); return; }
            if (!IsCampaign || State != LevelState.Playing || IsTransitioning || runner == null) return;
            // Activate newly unlocked stage contents BEFORE evaluating clear-enemy goals.
            ApplyStageBindings();
            runner.Tick(TimeSystem.Require.WorldDelta);
            ApplyStageBindings();
            int alive = 0;
            foreach (var enemy in EnemyBase.All) if (enemy != null && enemy.IsAlive && BelongsToSandbox(enemy.transform)) alive++;
            RemainingEnemies = alive; TotalEnemies = Mathf.Max(TotalEnemies, Kills + alive);
            if (runner.Failed) { FailRun(); return; }
            if (!runner.Complete) return;
            for (int i = 0; i < sandbox.exits.Count; i++)
                if (!sandbox.exits[i].optional && CampaignObjectiveRunner.ConditionsMet(sandbox.exits[i].conditions, HasCampaignFlag))
                { TryTakeExit(i); return; }
            // Optional-only/locked exits are explicit branch choices, not an accidental campaign end.
            if (sandbox.exits.Count > 0) return;
            var next = CloneCheckpoint(); next.campaignComplete = true;
            if (Commit(next)) CompleteLevel();
        }
        private CampaignSaveData CloneCheckpoint() => JsonUtility.FromJson<CampaignSaveData>(JsonUtility.ToJson(checkpoint));
        private bool Commit(CampaignSaveData next)
        {
            string error;
            if (!store.Save(saveSlot, next, out error)) return Error(error, false);
            checkpoint = next; LastCampaignError = null; return true;
        }
        private bool Error(string message, bool fatal = true)
        {
            LastCampaignError = message;
            Debug.LogError("[Campaign] " + message, this);
            if (fatal) { State = LevelState.Ended; if (player != null) player.enabled = false; TimeSystem.Require.SetLoading(true); }
            return false;
        }
        private static string SceneFor(CampaignLevel level, CampaignSandbox box)
        {
            if (!string.IsNullOrEmpty(box.scenePath)) return box.scenePath;
            if (level.config != null)
            {
                if (!string.IsNullOrEmpty(level.config.scenePath)) return level.config.scenePath;
                if (!string.IsNullOrEmpty(level.config.sceneName)) return level.config.sceneName;
            }
            return CurrentScenePath();
        }
        private static string CurrentScenePath()
        { var scene = SceneManager.GetActiveScene(); return !string.IsNullOrEmpty(scene.path) ? scene.path : scene.name; }
        private static bool IsCurrentScene(string scene)
        { var current = SceneManager.GetActiveScene(); return string.IsNullOrEmpty(scene) || scene == current.path || scene == current.name; }
        private static bool CanLoadScene(string scene) => !string.IsNullOrEmpty(scene) && Application.CanStreamedLevelBeLoaded(scene);
        private bool LoadScene(string scene)
        {
            if (string.IsNullOrEmpty(scene)) scene = CurrentScenePath();
            if (!CanLoadScene(scene)) return Error("Scene is not available in Build Settings: " + scene, false);
            IsTransitioning = true;
            runner?.Dispose();
            TimeSystem.Require.SetLoading(true);
            if (IsCampaign) { pendingGraph = campaign; pendingSlot = saveSlot; }
            try { SceneManager.LoadScene(scene); return true; }
            catch (Exception ex)
            {
                pendingGraph = null; pendingSlot = null; IsTransitioning = false;
                TimeSystem.Require.SetLoading(false);
                return Error(ex.Message);
            }
        }
    }
}
