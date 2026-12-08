# ReplayDirector 拆分评估（S2-2）

> 日期：2026-12-08　范围：`Assets/Scripts/Presentation/ReplayDirector.cs`（429 行）
> 性质：**只读评估，未修改代码**。结论是「是否值得拆分」与「怎样拆最安全」，不是实施记录。

## 1. 结论

**不建议现在拆分。** 理由：

1. 它是回放正确性的核心。拆分会把「时间轴、实体重演、事件发布、收尾」之间的状态共享切开，风险主要落在时序上，而不是代码行数。
2. 对外依赖很窄。只有 `CombatFeedbackFx`、`ImpactFlashRenderer` 读取静态 `IsReplaying`；`LevelDirector` 通过 `ReplayFinished` 事件收尾，不直接调用它。也就是说，**内部重构不会影响外部**，但也没有迫切的外部收益。
3. 当前问题更多是「文件里职责杂」，而不是「职责互相缠绕导致改不动」。拆分的收益不足以覆盖回归成本。

若日后要拆，建议只做**第一步**（见第 5 节），并以录屏和自检双重验证。

## 2. 职责清单（按行号，已核实）

| 职责 | 位置 | 说明 |
|---|---|---|
| 入口与流程控制 | 54–95、373–429 | `OnLevelComplete` 触发、`ReplayFlow` 协程、`FinishReplay` 收尾 |
| 世界准备 | 120–154 | `PrepareWorld`：展开波次容器、隐藏短命实体、停用玩家/敌人逻辑 |
| 幽灵构建 | 155–227 | `BuildGhosts`：为短命实体生成网格快照替身 |
| 实体轨道驱动 | 228–271 | `DriveActors` / `SampleTrack`：按录制位姿插值 |
| 事件时间映射 | 272–299 | `MapEvents`：把录制时间映射到回放时间轴 |
| 蓄力光环驱动 | 301–316 | `DriveChargeAura`：回放中按录制窗口驱动 |
| 事件发布 | 318–362 | `FireEvents`：按时间推进发布 `isReplay: true` 事件 |
| 隐藏工具 | 364–371 | `HideAll<T>`：`FindObjectsOfType` 全量扫描（含失活） |

## 3. 外部依赖（已核实）

- **被读取**：`ReplayDirector.IsReplaying`（静态）被 `CombatFeedbackFx`（221、286 行）与 `ImpactFlashRenderer`（82 行）读取，用于降低回放期间的特效强度。
- **被引用注释**：`CameraRig`、`ChargeAura`、`ResultScreen` 在注释中提及 ReplayDirector，无代码依赖。
- **Core 侧**：`ReplayRecorder.Instance`、`LevelDirector`（通过事件）、`TimeSystem`（通过 `ForcedFlowRequested` 事件）。
- **Publish 的事件**：`SlashTraced`、`Shattered`、`EnemyDied`、`BulletSlashed`、`SlashCast`、`ChargeCompleted`、`CutSeam`，均带 `isReplay: true`。订阅方须忽略回放事件，这一约定已由 `IsReplay` 字段承载（见 `EventBus.cs`）。

## 4. 风险

1. **时序耦合**。`MapEvents` 依赖 `builder`（`ReplayBuilder`）的映射结果，`FireEvents` 依赖 `MapEvents` 先执行，`ReplayFlow` 依赖 `PrepareWorld` 之后才能 `MapEvents`。拆分后这个顺序必须显式保证。
2. **共享可变状态**。`dstTime`、`playing`、`nextSlash…nextSeam` 等游标被多个职责读写。拆到不同类里会引入引用传递或字段暴露，容易出现「只推进了一半游标」的错误。
3. **静态状态 `IsReplaying`**。它由 `Update`/`ReplayFlow` 写入，`OnDisable` 清零。拆分后必须保证仍只由一处写入，否则特效降级会错乱。
4. **顿帧烧录约定**。第 297–298 行注释说明顿帧不重放，依赖录制期的静止段。这是隐性约定，拆分时容易被「顺手补上」而造成双重冻结。
5. **回归面大**。回放涉及碎裂、刀光、子弹、蓄力、死亡、切半、相机，唯一可靠的验证是编辑器内录屏对比，编译和自检只能覆盖结构。

## 5. 若要拆，建议的第一步（低风险）

只拆出**纯函数、无共享状态**的部分，不动游标与事件顺序：

- `SampleTrack`（静态插值）→ 可直接移入 `ReplayData` 或独立静态类，签名不变。
- `HideAll<T>`（工具）→ 保留为 `ReplayDirector` 私有，或移到通用工具类，行为不变。

这两项不涉及时序，回归面最小。之后再评估是否拆 `FireEvents`（事件发布器），届时需要录屏验证时间线。

**不建议**在同一轮里拆 `ReplayFlow` 与 `FireEvents`，因为两者共享游标与 `dstTime`。

## 6. 验收建议（若实施）

- BatchVerify 退出码 0、`error CS` 为 0、全部自检 PASS（尤其是 `StageOneSelfTest` 中关于 `IsReplay` 的断言）。
- 编辑器内通关一次，比对拆分前后的回放：碎裂位置偏差 ≤ 0.6u（沿用既有基线）、顿帧次数一致、结算正常弹出。
- 无录屏运行做数值验证；录屏仅用于视觉确认（录屏会拉低采样帧率，见 `engine-rules.md` §8）。

## 7. 结论汇总

| 项 | 判断 |
|---|---|
| 是否拆分 | **暂缓**，不在本轮实施 |
| 可安全先做的 | `SampleTrack` 与 `HideAll` 的搬迁（纯函数/工具） |
| 不应同轮做的 | `ReplayFlow` 与 `FireEvents` 的拆分（共享游标与时序） |
| 外部影响 | 无代码依赖变化（只需保持 `IsReplaying` 的写入点唯一） |
