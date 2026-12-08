# Core 代码审查与保守优化

## 范围与结论

本次仅修改 `Assets/Scripts/Core` 中非 `Replay/` 的 5 个既有 C# 文件；另新增独立 Editor 自测及其 `.meta`。没有修改现有 Editor 文件、Replay、Presentation、场景、Prefab、数据资产、程序集定义、Packages 或任何既有 `.meta`。不调整类名、序列化字段、输入方式和战斗数值。

版本依据为 `ProjectSettings/ProjectVersion.txt`：Tuanjie 1.11.1 / Unity 2022.3.62t18。此次环境没有 Unity/Tuanjie、dotnet、mcs、csc；下述结果是源码审查和语法树检查，**不是编译、Play Mode 或运行测试通过**。

## 实际架构与调用链

- `Sword.Core.asmdef` 是 Core 的独立程序集，无显式其他程序集引用；包括 Combat、Skills、Level、Characters 和 Replay。保持原程序集边界。
- `PlayerController.Awake` 获取 CharacterController、SlashExecutor，查找或动态补挂 PlayerLoadout，然后 `Initialize(this)`，填满初始层数。PlayerLoadout 用 CharacterConfig 或玩家序列化兜底值建立角色域参数；武器、饰品合并交给 LoadoutResolver。
- `PlayerController.Update` 读旧 Input API，分派移动、蓄力、释放、朝向与行为流速。俯视/侧视由 MovementPlane 切换；瞄准仍直接读 `Camera.main`。因此现状并非“完全与相机/输入解耦”，本次不做架构迁移。
- `TimeSystem.Update` 累计 scaled GameTime，用真实时间递减顿帧并统一写 `Time.timeScale`；优先级为顿帧 > forcedFlow > 行为流速。LevelDirector 开局强制 0，出击解除，死亡强制 1；Presentation 的 ReplayDirector 也直接调用强制流速接口。
- 普通配装：LoadoutResolver 将武器底子、按装备顺序的饰品、临时 Action 修改合并成 ResolvedLoadout。图配装：SkillGraphRuntime 将 Trigger→Action→Effect 编译成 CompiledGraphAction，每个 Action 持有专属五槽链；释放时选择触发器并交给 SlashExecutor。
- `SlashExecutor.ExecuteSlash` 当场计算射线/反弹/流斩路径并结算伤害；EnemyBase/Destructible 的 deferred 路径先让碰撞失效，再由 pendingImpacts 在 dash 刀头到达时触发视觉死亡、碎裂、顿帧；dashSpeed=0 时立即触发。模块链为 Replacer 替换默认、Addon 总追加。BounceRule 是默认与模块共用的表面规则。
- `SlashTraced`、`Shattered` 等是同步 EventBus 事件，Presentation 和 ReplayRecorder 订阅。readonly struct 并不代表其引用字段不可变：SlashTraced.Points 是可复用 List；现有 SlashTrailRenderer 和录制器在回调内复制数据。同步、主线程、回调内复制/消费是现有契约。
- Core 自己也订阅事件（PlayerController、PlayerLoadout、LevelDirector、ReplayRecorder）；Presentation 并非“只订阅”，还直接读玩家状态并调用出击、相机平面、配装和回放控制接口。文档应以这些真实依赖为准，而非把设计原则当成已经实现的隔离。

审查阅读覆盖重点四类、Skills 全部配置/解析/图编译/模块实现，以及直接链路的 SlashContext、BounceRule、EnemyBase、Destructible、EnemyBullet、PlayerProjectile、DebrisPiece、LevelDirector、ReplayRecorder、ReplayDirector、SlashTrailRenderer、FlowFilterController 和既有 SkillSystemSelfTest；另检索整个 Scripts 的相关调用点。

## 精确修改清单

| 文件 | 修改与依据 | 保持不变 |
|---|---|---|
| `Assets/Scripts/Core/EventBus.cs` | 新增私有 `ResetHandlers`，在 SubsystemRegistration 清空静态委托；防止关闭 Domain Reload 后跨 Play 会话留下订阅 | Subscribe/Unsubscribe/Publish 签名、重复订阅、多播顺序、发布时委托快照、异常传播；普通场景切换不清空 |
| `Assets/Scripts/Core/TimeSystem.cs` | OnDestroy 仅在当前实例确为 Instance 时清空单例并恢复 timeScale=1；避免时停场景销毁后全局时钟遗留为 0 | Update 仲裁、计时、流速事件和顿帧请求规则；重复实例销毁不能解除有效实例的冻结 |
| `Assets/Scripts/Core/PlayerController.cs` | 保存蓄力效果令牌及其所属 PlayerLoadout；EndChargeEffects 按令牌移除，不依赖释放时 GraphMode；新增 CancelCharge 收拢顿帧释放、无匹配动作及 OnDisable 清理 | 正常出刀选择、耗层、距离、移动/重力、输入、配装序列化字段 |
| `Assets/Scripts/Core/Skills/PlayerLoadout.cs` | 新增 internal PushTempModsTracked/RemoveTempMods，以 TempSet 对象身份作为不透明令牌；既有 public Push 包装 tracked 方法，public Pop 仍是 LIFO；收集蓄力修改委托给已有 SkillGraphRuntime.CollectChargeTickMods | 所有既有 public 接口、过期时间、顺序、Rebuild 发布规则；没有重写图或数值算法 |
| `Assets/Scripts/Core/Combat/SlashExecutor.cs` | 两处揭示帧发布改用现有 PublishSlash(revealBuf, false)，统一刀光参数出口 | 传入的同一 List、Final=false、颜色、线宽、寿命以及所有判定/队列/移动/窗口逻辑 |
| `Assets/Scripts/Editor/CoreLifecycleSelfTest.cs`（新增） | 独立菜单自测，无 NUnit 依赖；使用反射覆盖私有生命周期/组装路径，避免放大运行时公开接口 | 不修改已有自测或 Editor 程序集 |
| `Assets/Scripts/Editor/CoreLifecycleSelfTest.cs.meta`（新增） | 固定新脚本 GUID `65cea30453684a0793ffadb3a3aa3464` | 所有既有 GUID |
| `docs/review/CoreReview.zh-CN.md`（新增） | 本文 | 不代替既有设计文档 |

### 为什么临时效果要按所有权移除

原实现：开始蓄力压入 A；蓄力期间受击又压入有期限的 B；释放执行 Pop，移除的是 B，A 可能永久遗留。若蓄力中换成无图武器，原 EndChargeEffects 因 GraphMode=false 甚至不清理。玩家死亡/进入回放只禁用 PlayerController，原 OnDisable 也不取消蓄力。

现在：A 的令牌只指向 A；B 仍按自身期限移除。清理先清空玩家持有的令牌，再调用 Rebuild，重复清理无效且不弹错组。正常无交错路径仍压入/移除相同一组；只有上述中断/交错场景改变行为（缺陷修复）。没有调整实验效果当前能影响哪些参数。

## 验证证据与边界

本次实际执行结果：

1. 命令发现 `Unity`、`UnityEditor`、`tuanjie`、`dotnet`、`mcs`、`csc` 均不在 PATH。未运行 Unity、自测菜单、C# 编译或游戏。
2. `python -m pip` 缺少 pip，改用已有 `pip3` 成功把 `tree-sitter 0.26.1`、`tree-sitter-c-sharp 0.23.5` 安装到 profile scratch，不改项目依赖。
3. Tree-sitter 解析 **39 个非 Replay Core C# 文件 + 1 个新增自测文件，共 40 个语法树，错误列表为空**。此检查只发现语法 ERROR/MISSING，不验证 Unity API、访问性、程序集绑定、运行语义。
4. 对修改前保存的五份源码做 AST 字段比较：五个文件所有 `[SerializeField]` 字段完整文本和顺序一致。
5. SHA-256 比对 **49 个原有 Core `.meta`，变化为 0**。新增自测有独立新 GUID。
6. 对 SlashExecutor 做严格源码断言：当前文本恰等于原文本的两处重复发布表达式替换；其余字节不变。收集逻辑也确认改为调用已有同语义公共实现。
7. 新增 Editor 自测有真实断言，但**尚未在引擎执行**：覆盖事件回调内退订快照、重复订阅/逐次退订；蓄力 A + 受击 B 交错，切出图模式后禁用清理 A；重复清理幂等；旧 Pop 仍清理 B。自测不运行 TimeSystem.Update 或真实输入。

### 引擎侧复验步骤（待执行）

1. 在项目目标团结版本导入，先处理 Packages 中可能缺失的本地依赖；`cn.tuanjie.ai.generators` 指向 `file:../.codely-cli/extensions/TJGenerators/Packages/cn.tuanjie.ai.generators`，本次未删除/替换。
2. 执行菜单 `Tools/SWORD/Core 生命周期自检（静态）`，以及既有技能/角色/关卡自检。批处理入口为 `Sword.Editor.CoreLifecycleSelfTest.RunBatch`；失败断言抛异常，观察日志/退出码。
3. 默认 Domain Reload 开启/关闭分别连续进出 Play 两次，检查无重复订阅。**若同时关闭 Scene Reload，现存对象未必重新 OnEnable，静态事件重置后需专门确认重新订阅；本次不声称支持这一组合。**
4. 默认武器轻击/满蓄/流斩取消、图武器左右触发与层数门、环斩、碎弹反弹等做原行为回归；对比刀光渐进/定版及回放最终一击。
5. 蓄力→受击→释放，以及蓄力→切无图武器→禁用/再启用，确认只撤销蓄力效果、受击效果继续至到期，不耗取消层数。
6. 在 idle=0 或顿帧期间卸载 TimeSystem，确认 timeScale 回到 1；同场景放置重复 TimeSystem，销毁重复者不应恢复有效时钟。存在多个并行 additive 时钟不在单例设计支持范围。

## 有依据但暂不修改的风险

- PlayerController.Update 最后直接访问 TimeSystem.Instance，缺失时钟会空引用；这属于场景必需依赖，需先建立统一引导/验证约束，而不是到处静默跳过。没有加 RequireComponent，避免玩家上自动新增全局系统。
- 顿帧分支虽然阻止输入/普通移动，重力 ApplyGravity 仍会执行；与类注释“全部定格”存在偏差。修复会直接改变侧视手感，留引擎验收后决定。
- LevelDirector 订阅在 Start、退订在 OnDisable，重新启用不会重订阅；ReplayRecorder 同类问题交由 Replay 负责人。没有顺手扩展关卡状态机改动。
- 临时修改的实现与注释不完全一致：Resolve 的通用 stats 循环未应用 extraMods；ResolveAction 未处理 LayerCost；SkillGraphRuntime.Compile 再解析动作时未携带 extraMods。因此图模式的一些实验修改可能并未作用到实际图动作。本次只修所有权，不改变这些数值/消耗语义。
- PlayerLoadout 无武器时每次 Resolve 都会 CreateInstance 默认武器，旧实例没有明确销毁所有权；ResolvedLoadout 可能被正在执行的 SlashExecutor 持有，不能简单在 Rebuild 时 Destroy 旧 Weapon。建议后续单独设计缓存及释放策略。
- SlashExecutor.OnDisable 仅冲刷 pendingImpacts，不清理 dash/slide/协程窗口状态；冲刷可能同步发布通关/碎裂事件。中断后的窗口关闭、重入和回放控制器只停玩家不停止执行器，需要联合 Play Mode 测试，未擅改事件时序。
- FirePendingImpacts 捕获并吞掉所有异常，可能掩盖非销毁异常；HitStopTriggered 由 SlashContext 在请求后发布，即使 TimeSystem 因优先级拒绝或不存在也会发布，事件说明与实际“受理”有偏差。涉及 Replay 输入，本次保留。
- EventBus 不隔离订阅异常、不线程安全，且允许重复订阅，这是当前契约，不改成去重、逐个 try/catch 或异步分发。

## 后续开发约束

新增斩切效果继续使用对应槽位的 ScriptableObject 模块与 SlashContext；不要在 SlashExecutor 中按具体武器写分支。新增事件订阅优先成对放在 OnEnable/OnDisable。新增临时效果如与蓄力交错，不依赖栈顶代表所有权；保留旧公共 LIFO API 只为兼容。修改序列化字段前先做资产迁移评估，当前审查不做重命名/程序集迁移。
