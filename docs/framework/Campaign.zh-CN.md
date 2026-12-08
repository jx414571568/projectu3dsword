# 战役 / 箱庭运行层

## 接线

稳定数据合同见 [CampaignContract.md](CampaignContract.md)。所有公开类型位于 `Sword.Core`，不依赖 Presentation 或 UnityEditor。

1. 创建 `CampaignGraph`，配置不可改名的 campaign/level/sandbox/stage/objective ID。图节点层级是多关→多箱庭→阶段→目标。
2. `graph.assets` 指向 `CampaignAssetDirectory`；为武器、饰品、角色填入不可变稳定 ID 和资产引用。建议生成器写入资产 GUID 字符串。不保存 instanceID，不以显示名寻找资产。空 ID 专门代表默认武器/默认角色。
3. 场景保留现有 PlayerController、PlayerHealth、TimeSystem、LevelDirector。生成器调用 `director.ConfigureCampaign(graph, slot, initialLevelId, initialSandboxId)` 并保存场景；运行时动态创建后可直接 `director.Bootstrap(graph, slot)`。
4. 场景切换目标必须加入 Build Settings。每个目标场景放置导演/玩家；跨场景的一次性 graph/slot 交接会在新导演 Start 消费，同时仍建议每场景序列化接线。没有导演的任意场景不会自行生成游戏世界。
5. 同场景多个箱庭：每个箱庭配置 `CampaignSandboxBinding`，binding 放在 contentRoot 外，根内放敌人/地形/目标。不同箱庭 ID 在同一场景中必须唯一。只有当前 contentRoot 激活。出生点优先 spawnOverride，否则图中的 spawnPoint/spawnYaw。
6. 阶段独立刷怪根使用 `CampaignStageBinding`，同样放在 contentRoot 外。阶段激活后才启用敌人，AND 并行阶段独立清敌；无阶段根则统计当前箱庭。避免把共用地形放在会于阶段结束关闭的根内。
7. 目标标记用 `CampaignObjectiveTarget`：Reach 需要 trigger collider；Interact 由交互输入调用 `Interact()`；Protect 由敌人/脚本调用 `Damage()`。交互可多次计数；到达每个标记只报告一次。目标激活前不会消费报告。需要多个到达次数时放多个相同 targetId 的标记。

## 串并目标与分支

- `prerequisites` 引用同箱庭阶段 ID，All/Any 决定 AND/OR 前置；无前置立即激活。阶段内 `objectiveJoin` 决定目标 AND/OR。
- 清敌按存活 EnemyBase 真实状态计数，不依靠全局死亡事件；阶段激活根先挂载，再评估清敌，避免未启用敌人误判。
- Survive/Protect 使用世界游戏秒，不受菜单真实时间影响。Protect 的对应目标缺失/死亡立即失败。失败进入 Ended，可 R 重试；父 UI 应同时把 `State==Ended && !campaignComplete` 视作失败，不只监听 PlayerDied（保护失败并不伪造玩家死亡）。
- Reach/Interact 接收 targetId 信号；脚本目标是 `CampaignScriptNode` 子类资产，通过 Begin/Tick/End 扩展，自身不要持有执行状态，使用 context.State。
- `conditions` 列表按 AND 检查旗标值；用 expected=false 可建立互斥分支。条件不满足的主阶段不阻止本箱庭完成；依赖未完成前置的已选分支仍阻止完成。图验证拒绝空/重复 ID、错误出口、缺失前置和环。
- `optional=true` 阶段不阻止主线；完整支线阶段立即存档（AND 阶段的部分完成默认不持久化）。`persistCompletion=true` 可显式让单个目标完成也持久化；unlockFlag 达成即写盘。
- 主线完成后自动选择首个条件满足且 optional=false 的出口。optional=true 出口由 UI/脚本 `TryTakeExit(index)` 选择。出口非空但全部被锁时保留 Playing 等待交互，不误当战役结束；没有任何出口才发布最终 LevelComplete。战役内正常推进无需经过旧线性目录。

## 入口快照 / 重试 / 休息

- 首次进入战役和跨关出口：进入 Preparing 休息点，HP 满，允许配装；BeginGameplay 才提交选定配装并开始战斗。
- 同关箱庭切换：保存当前 HP 与配装为新箱庭入口，直接 Playing，不弹配装。切换前必须先成功写盘。
- 死亡或保护失败：不自动重载；R 或 UI 调用 `RetryCurrentSandbox()`。该方法先持久化入口，再走整场景重载。当前箱庭敌人/破坏物/子弹/临时状态/阶段进度全部重建，已完成支线和旗标仍在。
- 退出：`SaveAndExit()` 成功后由调用方加载菜单。继续读同 slot，回到当前箱庭入口，而不是上次站立位置。战斗中的未完成进度、受伤、临时 Buff 均不作为继续点。
- `CanChangeLoadout` 是 UI 与 PlayerLoadout 修改入口的权威门禁。`IsRestoringCheckpoint` 仅用于快照内部恢复绕过门禁。父代理负责 PlayerLoadout 的战斗锁与 UI 接入；本层没有越权修改其文件。
- **旧 LoadoutScreen.Start 即使不可见也会 ApplySelection**：父 UI 必须在 Start/ApplySelection/ApplyAndStart/SelectCharacter 都检查 CanChangeLoadout，不能只修改 Visible。旧 public API / LevelState / config/catalog 序列化字段保留。
- R 已在导演调用重试；ResultScreen 按钮必须调用导演，不得裸 `SceneManager.LoadScene`。

## 存档格式与故障处理

- 每 slot 为独立文件：`persistentDataPath/Campaign/<slot>.json`，只允许 ASCII 字母/数字/下划线/短横线，避免路径穿越。
- v1 校验信封保存 JSON payload 与 SHA-256；版本、campaignId、稳定 ID、入口 HP/装备、flags、completedObjectives、revision 都属于 payload。临时目标状态不写盘。
- 写入 `.tmp`，Flush(true)，读取验证后使用 File.Replace 原子发布，并保留 `.bak`。不支持原子 replace 的平台降级为先复制备份再替换；进程中断仍可恢复之前完整提交，但平台断电耐久性需设备验收。
- 读取优先 primary，再 backup，最后 tmp；primary 为未来格式时拒绝回退和覆盖。损坏且无可恢复副本时拒绝创建新档覆盖，以保留取证。换 slot 或由用户明确备份后移走损坏文件。
- 仅 `.tmp` 可恢复时，下次写入先复制该完整版本至 `.bak`，再复用 staging 文件名，避免恢复之后再次中断丢失唯一提交。
- 恢复 backup 只能保证那个备份提交的数据；磁盘损坏导致最新提交丢失不能保证最近一次旗标仍在。正常死亡/退出/重试不会撤销已提交支线。
- slot 被其他 campaign 占用、目录 ID 缺失、未知版本等错误通过 LastCampaignError 暴露并阻止覆盖。Graph ID 和所有引用 ID 发布后不得随显示名改动；目前没有 v0 迁移，因为这是一套新存档格式。旧 LevelFlow/PlayerPrefs 仅保留旧场景兼容，不参与 slot 战役数据。

## 验证与引擎验收

独立 Editor 自检：`Sword.Editor.CampaignSelfTest.RunBatch()` 或菜单 `SWORD/Tests/Campaign Runtime Self Test`。只写 temporaryCachePath 下唯一测试目录，finally 清理，不修改真实存档、PlayerPrefs、场景。覆盖图环、AND/OR、前置、支线恢复、保护失败、slot 隔离、入口 HP、校验恢复、tmp 恢复、未来版本与路径穿越。

此环境无 Unity/Tuanjie/dotnet/mcs/csc；Editor 自检与 PlayMode **未执行**。已实际执行 tree-sitter：15 个职责范围文件语法无错误，11 项源码/身份断言通过，旧 meta 哈希不变、全工程 meta GUID 无重复。此结果不是类型检查或引擎通过；后续微调后的复核脚本位于 `/opt/data/profiles/nai/cache/scratch/check_campaign.py`，再次执行的审批待处理，未生成最终 JSON 报告。

需在引擎验收：生成第一演示关→出击→部分清敌受伤→退出继续（入口恢复）→完成支线后死亡（支线不撤销）→同关第二箱庭不弹装配→跨关休息满状态→多 slot 隔离→保护失败 UI→跨场景切换→回放/结算/R。并测试关闭 Domain Reload 与 Scene Reload 的生命周期。
