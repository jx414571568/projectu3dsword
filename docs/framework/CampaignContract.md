# Campaign runtime contract (stable, Sword.Core)

Owner: Core/Level/**, Core/Campaign/**, Core/PlayerHealth.cs. Do not modify existing GUIDs.

## Authoring API (CampaignGraph.cs)
- `CampaignGraph : ScriptableObject`: `campaignId`, `entryLevelId`, `List<CampaignLevel> levels`, `CampaignAssetDirectory assets`; `FindLevel(string)`, `Validate()` => List<string>.
- `CampaignLevel`: `id`, `displayName`, `LevelConfig config`, `entrySandboxId`, `List<CampaignSandbox> sandboxes`.
- `CampaignSandbox`: `id`, `displayName`, `scenePath` (empty => level.config scene / current scene), `spawnPoint`, `spawnYaw`, `List<CampaignStage> stages`, `List<CampaignExit> exits`.
- `CampaignStage`: `id`, `displayName`, `Vector2 editorPosition`, `bool optional`, `List<string> prerequisites` (stage IDs), `CampaignJoin prerequisiteJoin`, `List<CampaignCondition> conditions`, `CampaignJoin objectiveJoin`, `List<CampaignObjective> objectives`.
- `CampaignJoin { All, Any }`.
- `CampaignObjective`: `id`, `displayName`, `CampaignObjectiveKind kind`, `string targetId`, `int count=1`, `float seconds=1`, `bool persistCompletion`, `string unlockFlag`, `CampaignScriptNode script`.
- `CampaignObjectiveKind { ClearEnemies, Survive, Reach, Protect, Interact, Script }`.
- `CampaignCondition`: `string flag`, `bool expected=true` (conditions in a list are AND).
- `CampaignExit`: `targetLevelId` (empty=current level), `targetSandboxId`, `List<CampaignCondition> conditions`, `bool optional` (manual exit only; automatic progression selects first eligible nonoptional exit).
- `CampaignScriptNode : ScriptableObject`: virtual `Begin(CampaignObjectiveContext)`, abstract `Tick(CampaignObjectiveContext,float)` => `CampaignObjectiveStatus { Running, Complete, Failed }`, virtual `End(CampaignObjectiveContext,bool)`. No mutable per-player state on shared ScriptableObject; use context `State` dictionary.
- `CampaignObjectiveContext`: `LevelDirector Director`, `CampaignObjective Definition`, `Dictionary<string,object> State`; extension scripts call `Director.SetCampaignFlag(id)` / `ReportObjectiveSignal(targetId)`.
- `CampaignAssetDirectory : ScriptableObject`: lists `weapons`, `accessories`, `characters` of `CampaignWeaponEntry` / `CampaignAccessoryEntry` / `CampaignCharacterEntry`, each `{ string id; <asset-type> asset; }`. IDs are authored immutable stable IDs (recommended asset GUID strings), never Unity instance IDs or names. Directory lives in graph.assets.

## Generator / scene mounting
- `LevelDirector.ConfigureCampaign(CampaignGraph graph, string slot="default", string initialLevelId=null, string initialSandboxId=null)` before Start; serialized fields `campaign`, `saveSlot`, `initialLevelId`, `initialSandboxId` equivalent. Graph mode is opt-in; old config/catalog/public API preserved.
- `LevelDirector.Bootstrap(CampaignGraph graph, string slot="default", bool resume=true)` starts/restarts graph runtime after scene/player creation. Returns bool. `resume=false` starts graph entry without erasing durable flags.
- Each participating scene must have a configured LevelDirector with the same graph and slot, player, TimeSystem. Add scenes to Build Settings. Scene reload is the authoritative clean reset; configure director in generated scene assets, not only in transient code.
- `CampaignSandboxBinding : MonoBehaviour`: public `sandboxId`, `GameObject contentRoot`, `Transform spawnOverride`; only current binding content is active. Enemy counts scoped to its root.
- `CampaignObjectiveTarget : MonoBehaviour`: public `targetId`, `CampaignTargetKind kind { Reach, Interact, Protect }`, `float health=100`; `Interact()`, `Damage(float)`, `Report()`; reach trigger recognizes PlayerController parent. Protect objective target IDs must bind to live targets.
- `CampaignStageBinding : MonoBehaviour`: `sandboxId`, `stageId`, `GameObject contentRoot`; enables stage-specific content only while stage is active. Keep binding component outside contentRoot.

## UI / lifecycle
- Compatibility: `State`, enum `{ Preparing, Playing, Replay, Ended }`, `Config`, `TotalEnemies`, `RemainingEnemies`, `Kills`, `BeginGameplay`, `NotifyReplayFinished`, `HasNextLevel`, `LoadNextLevel` retained.
- New `CanChangeLoadout` is true **only Preparing at a between-level rest**. `IsRestoringCheckpoint` is true only while director restores saved equipment (PlayerLoadout lock must permit this). `WasVictorious` distinguishes Ended victory/failure including Protect failure. Graph retry / same-level sandbox transitions do NOT enter Preparing. Parent must gate LoadoutScreen.Start preselection and ApplySelection too: old Start mutates equipment even if UI is invisible.
- `IsCampaign`, `CurrentLevelId`, `CurrentSandboxId`, `Campaign`, `LastCampaignError`, `IsTransitioning`, `CurrentObjectives` readable.
- `RetryCurrentSandbox()` authoritative retry; `SaveAndExit()` flushes entry checkpoint and leaves Playing (caller chooses menu scene); `TryTakeExit(int index)` validates branch, completes/enters target; `SetCampaignFlag(string,bool=true)` immediate durable write; `HasCampaignFlag(string)`.
- `ReportObjectiveSignal(string,int=1)` for Reach/Interact/Script signals. `ReportProtectionFailed(string)` fails Protect immediately. `CurrentObjectives` is runtime states for UI.
- Checkpoint stores slot version, graph ID, current level/sandbox, entry health, stable loadout IDs. Partial objective/enemy/world state is deliberately not stored. Retry / app resume recreate scene world at current sandbox entry. Durable optional objective completions and flags never roll back. First sandbox of another level enters rest/full health; same-level transition carries current health and equipment.
- State change save failure blocks transitions (LastCampaignError); do not display success without checking return/error. R routes RetryCurrentSandbox. ResultScreen retry must call same API, never SceneManager.LoadScene itself.

## Save layout
`Application.persistentDataPath/Campaign/<slot>.json` plus `.bak` / `.tmp`; slot restricted to ASCII letters/digits/_/-. Independent slots; checksummed versioned envelope, primary→backup recovery, interrupted tmp recovery only if neither primary nor backup validates. Unknown future versions are rejected, never silently overwritten. Legacy linear LevelFlow remains separate compatibility only.
