# 时间、玩家与动态斩击迁移

## 范围与调用链

本次仅改 TimeSystem、PlayerController、SlashExecutor、SlashContext、PlayerLoadout，新增 Timing、Combat/Chain*、独立 Editor 测试。原脚本 `.meta` 不变。先检查了输入→蓄力→技能图选择/配装解析→ExecuteSlash→五槽模块→BounceRule→敌人/障碍伤害与事件→回放/表现消费者；普通 PlayerProjectile 未改，仍由 Rigidbody 和 Time.deltaTime 驱动。

## 三时钟和优先级

- TimeSystem 执行顺序 -1000，PlayerController -900，SlashExecutor -800。帧首直接读取本帧移动/按键意图，而非等待上帧行为回报；静止能立即起步，顶墙同样按意图推进世界。
- 行为优先级：暂停/加载/Preparing（及顿帧全部冻结） > SetForcedFlow 可配置覆盖 > 技能 > 受控移动 > 蓄力 > 移动 > 静止。
- 固定基础档（默认值）：静止 0、蓄力 0.1、移动 1、受控移动 1。**2026-12-01 按代码更正**：三档实际取值来自 `CharacterConfig` 的 `idleFlowRate / chargingFlowRate / movingFlowRate`（经 `StatKey` 进入 `PlayerController.SampleTimeIntent`，再由 `TimeSystem.SetBehaviorFlow` 采纳），角色与饰品可覆盖；`CharacterSystemSelfTest` 已断言 0.05/1.50 能覆盖默认。技能突进取 `SlashFlowRate`，流斩沿用蓄力档（`slash.IsFlowSliding ? chargingFlow : SlashFlowRate`）。
- public `WorldDelta` = 本帧 unscaled × 仲裁流速；`ActionDelta` = 非暂停/顿帧的 unscaled；`ReplayDelta` 平时 WorldDelta，技能活跃改为 ActionDelta，**不相加**。释放出刀当帧由 NotifyActionStarted 切换；顿帧请求立即把三者归零。顿帧尾帧整帧零，下一帧恢复。
- 对接回放：录制器应在这些 Update 之后（建议 LateUpdate）只累计 ReplayDelta。同步事件发生在当前累计时刻；不要再额外叠加 Time.deltaTime/unscaledDeltaTime。命中帧在请求顿帧前已经发生的微小动作不单独记部分帧，采用整帧零的离散约定。
- public `SetPaused(bool)`、`SetLoading(bool)` 由 UI/关卡加载层调用。SetForcedFlow(0) 仅覆盖世界，不等价暂停动作时钟；加载必须用 SetLoading，Preparing 已内置检测。
- Unity 的 Time.deltaTime 在帧开始采样，Update 中修改 timeScale 不会重写本帧引擎 delta。玩家显式 WorldDelta 消除了停止起步滞后一帧；未迁移的普通 scaled 物理/脚本仍有 Unity 自身一帧采样边界，需引擎验收。

## 手感/进度语义（有意变化）

旧玩家移动、转向、重力、蓄力均为 unscaled；现在除斩击/流斩技能过程以外全部 WorldDelta，临时配装效果寿命也改世界秒，层数回复仍为世界秒。静止转向、空中无意图下落也冻结，这是“玩家除技能过程均走世界时间”的直接结果。

蓄力仍 `Clamp01(chargeTimer / ChargeFullTime)`，距离仍沿原曲线 EvaluateDistance；**ChargeFullTime 数值现在解释为世界秒**，没有偷偷乘 0.1 补偿旧手感。原默认 0.15 在 0.1 流速下约需 1.5 真实秒（旧版 0.15 真实秒）。WeaponConfig/ResolvedAction 中旧“真实秒”提示未越界修改，以本说明为迁移准则。

移动+蓄力不锁移动：以世界时间移动，额外乘 chargeMoveMultiplier（默认 0.5）；常态速度 8 时蓄力移动为 0.4 世界单位/真实秒。移动/重力保留原长帧步长上限 0.05。

## 动态刀头与兼容

保留公开 ExecuteSlash、IsDashing、IsFlowSliding、FlowSlideRemaining、CancelFlowSlide。新增 AdvanceAction(float)、ActiveContext、CanChain、CancelAction。

ExecuteSlash 只创建上下文/动作，不预伤害、不预计算整条折线。每动作帧只查询速度×ActionDelta 的可达段；先把玩家放到命中点，再执行实际伤害、原五槽模块和表现。旧 DeferImpact delegate 保留，但此刻已经到达，故立即执行。反弹规则仍调用原 BounceRule，保留其段起点语义。顿帧发生后丢弃本帧剩余推进预算；下一帧重新查询世界，连锁击碎后墙可改变本刀后段。取消/卸载不补发未来伤害。

旧 dashSpeed=0 的瞬移也改为动态快速动作，instantFallbackSpeed 默认 120，不再一次预结算。Physics.RaycastAll/SphereCastAll 每步分配数组，当前优先正确性，不声称零 GC。多 Replacer 的旧顺序调用约定保留；冲突控制可在新模块通过 TryChain 的互斥组显式声明。

## 动作缓冲/取消

PlayerController 单槽 LatestActionBuffer 保存最近一次有效左/右输入，默认 actionBufferWindow=0.25 真实输入秒；新有效输入覆盖旧值，无效/耗层不足输入不覆盖。窗口包含顿帧实际时长，故长顿帧可导致过期。松开状态会被记录，消费已松开的输入作为轻击，而不凭空累积蓄力。消费时再次检查层数/图 Action 实际耗层；不允许负层数虚发。

SlashExecutor allowDashChain、allowSlideChain 可分别配置；突进默认已走距离/初始距离≥0.8 允许衔接，滑行默认允许，或动作结束后消费尚有效的输入。无无限队列。Escape/CancelCurrentAction 同时取消蓄力和当前动作/缓冲；CancelBufferedAction 仅清缓冲。受控移动入口 SetControlledMovement(velocity,duration)，duration 为世界秒。

## 饰品连锁实际入口

SlashContext.Chain / TryChain 为每刀共享 ChainContext，默认 128 次调用、最大深度 8、同 key 重入抑制、整根链 exclusiveGroup 一次性互斥。五个旧模块槽的每次执行均计入根预算，未修改旧 SlashModule 签名。

新增 ChainBreakWaveModule（DestructibleHitModule）：挂到饰品或图 destructible Addon 槽；击破后对范围内其他障碍立即受击，逐目标 TryChain 计预算/互斥。独立 Editor 测试真实把该模块接入解析后的 DestructibleHit.Addons，断言后墙破坏和刀头继续。工程资产接线由调用方选择，不擅自改第一关资源。普通弹反生成 PlayerProjectile 仍走 scaled，不因为处于 ChainContext 就自动升级为动作时钟。

## 存档装备 API

PlayerLoadout 新增 `Weapon`、`ExportAccessories()`（副本）、`RestoreEquipment(CharacterConfig, WeaponConfig, IEnumerable<AccessoryConfig>, int slots=-1)` 和 `SetAccessorySlots(int)`；原 Character/Accessories/AccessorySlots/SetCharacter/SetWeapon/Equip/Unequip/ClearAccessories 仍有效。RestoreEquipment 去重、过滤空值、按槽限制，清临时效果并一次重建；序列化资源 ID 到资源引用映射由存档子系统负责。不要保存 ResolvedLoadout 或运行时兜底武器实例。

## 已执行检查与未执行项目

已在隔离 scratch venv 使用 tree-sitter C# 解析十个相关脚本：0 语法错误；旧序列化字段通过语法树名称/类型保留检查，原五份 meta 字节保持，新脚本 GUID 唯一。Python 算法模型穷举 256 组仲裁，并检查动态命中/连锁后段/缓冲边界；这不是 C# 执行或 Unity 物理验证。

验证脚本：`/opt/data/profiles/nai/cache/scratch/verify_timecombat.py`。

本机没有 Unity/Tuanjie、dotnet/csc/mcs，**没有声称引擎编译或 Editor 测试通过**。需在 Tuanjie 1.11.1 / 2022.3.62t18：

1. 空编辑场景运行菜单 `SWORD/自检/时间与动态斩击`（或 executeMethod Sword.Editor.TimeCombatSelfTest.Run）；测试 finally 清对象/新增碎块并恢复 Random.state。
2. 第一关验证静止启动、顶墙、移动蓄力、蓄力实际满条时间、重力冻结、受控移动优先级。
3. 低帧率验证实时墙查询/连锁破墙后续刀段/子弹宽容/反弹和流斩、顿帧尾帧、连续换装与取消。
4. 回放验证零顿帧时间增量、世界停技能走、出刀当帧和结束帧时钟，不双加；验证 UI 暂停/加载显式使用新入口。
5. Domain Reload/Scene Reload 关闭组合、重复 TimeSystem、场景卸载时同步事件与模块链生命周期需单独验收。
