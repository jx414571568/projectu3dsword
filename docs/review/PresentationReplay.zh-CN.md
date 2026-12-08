# 表现层与回放维护说明（中文）

## 适用范围与验证边界

目标编辑器：团结 1.11.1 / `2022.3.62t18`，URP。本文按当前源码描述实际实现，不把设计注释当成已实现能力。本次仅修改 `Assets/Scripts/Presentation/**`、`Assets/Scripts/Core/Replay/**` 及本文；未改场景、预制体、资源、`.meta`、asmdef、序列化字段、组件类名或 public 声明。

本环境没有 Unity、dotnet、mcs、csc；**未编译、未运行 Unity、未验证画面或构建**。下面静态检查和 Python 模型不代表 C# 编译或编辑器测试通过。

## 1. 实际结构与职责

### 核心依赖（只读审查）

- `Core/EventBus.cs`：静态、同步、按结构体类型分发；订阅者异常会传播，不隔离监听者。`SlashTraced.Points` 是可复用的 `List<Vector3>` 引用，而非不可变快照。
- `TimeSystem`：集中写 `Time.timeScale`，顿帧优先于强制流速，再优先于玩家行为流速。世界逻辑走 scaled；玩家/输入、回放时钟、UI 走 unscaled。（**2026-12-01 更正：本条为当时快照，现已失效**——玩家本体的移动/转向/重力/蓄力改走 `WorldDelta`，只有斩击动作过程走 `ActionDelta`，回放录制累计 `ReplayDelta`；见 `CODELY.md` 第 4 条。）
- `LevelDirector`：Preparing → Playing → Replay → Ended；全灭发布 `LevelComplete`，回放重发的 `EnemyDied` 在非 Playing 状态不再计分。开始游戏、回放结束、重载/下一关由它统筹。
- `PlayerController` / `SlashExecutor`：行为码为 Idle=0、Moving=1、Charging=2、FlowSlide=3、Slashing=4；轨迹有揭示帧和定版帧；斩击窗口事件补充行为轮询。伤害判定可先于视觉冲击，视觉事件延迟到刀头到达。
- `EnemyBase` / `Destructible`：死亡时结束录制轨道并隐藏原实例供重演；短命的碎块、敌弹、玩家投射物注册幽灵轨道。`DebrisPiece.Init` 同时是生命周期入口和录制注册入口，不是纯计时工具。
- `CameraProfile`：档案决定俯视/侧视、相机偏移、正交/透视。表现程序集依赖 Core 和渲染程序集；Core 不依赖 Presentation。

注意：`CODELY.md` 写有“Presentation 只订阅、禁止反向调用”的理想约束，但当前工程已存在受控命令桥：配装界面调用 `PlayerLoadout` 和 `BeginGameplay`，相机应用器调用 `SetMovementPlane`，回放导演调用强制流速/结算通知。本文保留这些已有行为，未引入跨层反向程序集依赖，也未假装工程是纯单向事件架构。

### 表现组件

| 入口 | 实际工作 / 编辑位置 |
|---|---|
| `CharacterVisualSpawner` | 读当前角色 `visualPrefab`，在玩家 `Visual` 容器实例化并按包围盒贴合 CC 底部；皮肤 Animator 强制 UnscaledTime。角色引用变更才重建。 |
| `CameraProfileApplier` / `CameraRig` | Start 应用关卡相机档案，映射玩家移动平面；LateUpdate 固定旋转、平滑跟随、硬边界及 unscaled 震屏。编辑关卡 cameraProfile 和相机 Inspector。 |
| `SlashTrailRenderer` | 订阅所有轨迹帧，双层独立子物体 LineRenderer；揭示时保持，定版后按真实时间消失；颜色、宽度、寿命优先使用事件参数。 |
| `GroundScarRenderer` | 仅定版轨迹投影到地面；最多 16 条，scaled 衰减；侧视关不生成。参数在组件 Inspector。 |
| `ShatterVFX` | 碎裂、命中、斩弹、枪口等事件创建粒子/冲击波并震屏；粒子、冲击波按 scaled 时间。 |
| `FlowFilterController` | 运行时创建全局 Volume/Bloom；用 unscaled 时间平滑全局 `_TimeStopIntensity`、更新 `_TimeStopRealTime`。 |
| `TimeStopFisheyeFeature` | Game 相机在后处理前以 Blitter 走相机颜色 → 临时 RT → 写回；材质槽与 RendererFeature 在 URP Renderer 资产，效果参数在 TimeStopFisheye 材质。 |
| `SfxPlayer` | Inspector `sounds` 映射事件到 AudioClip；空音频静音；当前代码选择首个有 clip 的同类条目，定版轨迹才发出刀音效。 |
| `HUD_Proto` / `LoadoutScreen` / `ResultScreen` | OnGUI 原型 UI；配装目录驱动选择、预览与 PlayerPrefs 持久化，结算读 LevelComplete。未改为新 UI 框架。 |

### 录制、剪辑、播放

1. `ReplayRecorder.Start` 找到玩家并开始录制，注册当时场内玩家、敌人、可破坏物；动态短命实体生成时自注册。位姿 Update 按帧采样，满足 `MinSampleInterval=1/60` 才采一次，不补发长帧样本。旧 `SampleRate=30` 常量仍保留用于兼容，实际不控制采样。
2. `ReplayData.ActorTrack` 的 Times / Positions / Rotations 一一对应，持有 Source、尺寸、材质及生灭窗口；事件、行为都用录制真实时间。轨迹只在 Final 时复制保存。
3. `LevelComplete` 后录制器协程下一帧停录，以接住同步嵌套事件链中的最后一击碎裂。`ReplayDirector` 在通关停留后使用同一个 Data 构建，不复制整场录制。
4. `ReplayBuilder.Build` 将 Idle 删除、Charging 压为十倍速、其它行为原速；会原地钳制 ActorTrack.EndTime 到录制总长。保留段按源时间、目标时间递增。
5. 导演隐藏动态真实物体、禁用玩家/敌人逻辑；长命轨道驱动原实例，短命轨道用无物理基础几何幽灵。姿态按显式时间戳二分插值，镜头仍跟随玩家本体。
6. 刀光、碎裂、死亡、斩弹映射到目标轴后重发原 Core 事件。Flows / HitStops 有录制数据，但当前导演**不重放流速或重新请求顿帧**；因此不能只凭旧注释宣称 Kill/Break 顿帧已实现独立剪辑保护。
7. 播完或 R 跳过：收回已死原实例、销毁幽灵、恢复玩家逻辑、发布常速滤镜事件、通知关卡与结算。强制流速 1 保持到场景重载，是现有结算行为；不是恢复战斗状态的通用“退出回放”API。

## 2. 本次保守修改及依据

| 文件 | 问题与调整 |
|---|---|
| `Presentation/SlashTrailRenderer.cs` | 揭示事件每帧 ToArray 分配；改为点数一致时复用精确长度缓冲并 CopyTo，仍同步复制、不持有发布者列表，保留批量 SetPositions（点数变动仍分配，未声称零分配）。去掉重复宽度赋值。明确两条线的运行时材质所有权，自愈重建和销毁时释放；使用已独占的 sharedMaterial 避免隐式克隆。 |
| `Presentation/GroundScarRenderer.cs` | 原来刀痕到期/超过上限/宿主销毁只销毁 GameObject，未显式销毁 new Material。提取统一 ReleaseScar，覆盖到期、淘汰、宿主销毁以及外部删掉刀痕对象的清理分支。 |
| `Presentation/ShatterVFX.cs` | 冲击波 `.material` 生成的独立材质在内层动画组件 OnDestroy 释放，不释放共享静态模板。 |
| `Presentation/FlowFilterController.cs` | 显式释放本组件创建的 Volume、运行时 VolumeProfile 及 Bloom override；不销毁项目共享资产，不改强度/颜色逻辑。 |
| `Presentation/TimeStopFisheyeFeature.cs` | Create 重建 Pass 前先 Release 旧临时 RTHandle，避免只在最终 Dispose 才释放最新 Pass。未替换 Blitter 或 MSAA 路径。 |
| `Presentation/CameraRig.cs` | 正交相机错误地使用透视 FOV 算半高；改用 orthographicSize，竖屏半宽使用实际 aspect。常见横屏透视结果不变；保留原至少 1 世界单位半径约束，仍非任意视锥下不出画的数学保证。 |
| `Core/Replay/ReplayBuilder.cs` | 两个映射方法原每次线扫所有保留段，播放每帧与批量事件映射都会调用；改为二分查询，保留段尾、静止空隙吸附、越界和空表返回语义。 |
| `Core/Replay/ReplayRecorder.cs` | 去掉 Start 尾部重复开录赋值，修正“30Hz”陈旧注释；未调整采样时机/生命周期。 |

## 3. 后续扩展路径

- **增加特效/音效**：优先订阅现有结构体事件，OnEnable/OnDisable 成对管理订阅；若需录制新事件，应同步增加 ReplayData 记录、Recorder 监听、Director 时间映射/重发，确保重发不会重新造成伤害/计分/录制。不要在表现层再做一次伤害结算。
- **新动态实体**：生成时完成外观/尺寸设置后 `RegisterDynamic`；死亡/隐藏前 `EndTrack`；需要销毁原实例的设 `ghostReplay:true`。当前幽灵只重建 Capsule/Cube/Sphere 与单材质，复杂模型需设计专门视觉替身，不能误认为已经支持 Animator/子骨骼录制。
- **新行为/剪辑规则**：同时检查 PlayerController.Behavior、Recorder 窗口码、Builder.RateOf；保留段必须单调，Rate 为正。公开 Segments 为兼容保留，但不要外部无序插入；二分查询以 Build 产出的有序段为约束。
- **新皮肤**：只填角色资产 visualPrefab，保持纯表现资源，检查根节点、模型包围盒、Animator UnscaledTime 与胶囊贴地效果。运行时只替换同一角色资产的 prefab 字段目前不会自动检测重建，需要明确刷新机制再扩展。
- **新关卡/相机**：通过关卡 cameraProfile 选择 TopDown/SideView 并设置投影参数；验证移动瞄准平面与跟随平面一致，不在 Core 读相机对象来决定移动。
- **运行时资源**：new Material / CreateInstance / RTHandle 分配必须有明确所有者和销毁入口；不得 Destroy 从场景资产或录制轨道借来的共享材质。不要为了“去重”把不同生命周期材质混为一个可变静态实例。

## 4. 已识别但未扩大修改的风险

- 生命周期：Recorder 在 Start 订阅、OnDisable 退订；重新启用不会再次 Start。Director OnDisable 不停止自身协程/不还原播放世界。当前流程以场景重载结束，若要做启停组件、回放面板关闭或同场景二次回放，须先补明确定义和测试，不能仅修一个布尔值。
- 精度：注册到首样本前死亡的实体可能无样本；通关停录不强制采最后姿态。样本位置、行为轮询、事件位于不同 Update/协程时机，不能据现有代码保证最后一击或极短 dash 每次无偏差。
- 顿帧：Recorder 保存 HitStops 但 Builder 未消费；行为轮询可能覆盖窗口事件，仍需实测短 dash 与顿帧是否被错误剪掉。未擅自改变剪辑规则以“实现”注释承诺。
- 回放复用真实 GameObject，只停止部分逻辑；原碰撞体/CC、其它组件 OnEnable、未停止的斩击或皮肤动画仍可能参与。现有重演并非完全隔离的“沙盒”。R 跳过时存活实体停在当前回放位置，源码并未统一跳到通关终点。
- `ShatterVFX` 用 DebrisPiece 给粒子物体计时，会连带注册 Cube 幽灵轨道；可能产生额外幽灵/不准确外观。改计时组件涉及既有回放可见性，本次仅记录，须先在编辑器确认再替换。
- 全局 Shader 参数/静态材质按单主相机、单场景设计；多相机、叠加加载、关闭 Domain Reload 需要独立资源/状态治理。Shader.Find 在构建剥离下可能返回 null，须验证 Always Included/材质引用，未臆测构建可用。
- 每轨道三组 List、逐帧行为采样无时长上限；全场动态碎块可产生大量内存，尚无真机 Profiler 数据，不引入未经验证的池化或压缩。
- OnGUI UI 仍有逐帧字符串/LINQ 分配；配装偏好用资产 name 而非稳定 ID；空饰品选择与首次偏好回退的语义需要产品确认。未为优化而更换持久化格式。

## 5. 实际检查证据

- 修改前在工程外 scratch 建立限定目录基线，共 **34 个文件**；修改后脚本按 SHA-256 比较：**8 个 C# 文件变化**，全部 `.meta` 和 asmdef 保持不变。public 声明、类型名、`[SerializeField]` 行与基线一致；花括号文本计数平衡。这是轻量文本检查，非 C# 语法/语义验证。
- `ReplayBuilder` 新旧算法以固定随机种子的 Python 模型对照：**250 组有序段表、499400 次结果比较**通过；覆盖空表、段内、段端、静止空隙、负查询与超尾查询。模型比较不执行 C#，不等于 Unity 浮点运行验证。
- 相机公式 Python 检查覆盖正交尺寸、竖屏宽度、横屏透视结果保持；非画面测试。
- 检查脚本：工程外 `/opt/data/profiles/nai/cache/scratch/verify_presentation_replay.py`；工程无 `.git`，因此没有伪造 git diff 或编译日志。

## 6. 必须在编辑器验证（尚未执行）

1. 用指定团结版本导入，确认 Core/Presentation 无编译错误、原组件/Inspector 引用和资源 GUID 完整；检查 URP 包版本与 Blitter 路径。
2. 跑 Preparing → 出击 → 通关停留 → 回放 → 结算、失败重试、R 跳过、下一关。覆盖空录制/全静止/最后一击瞬杀，检查结算只出现一次、死亡实体无残留、音效无重复。
3. 横屏透视、竖屏透视、正交、侧视分别连斩/瞬移/流斩，确认相机硬边界变化符合预期；极窄视口和正交极小 size 特别检查原 1 单位下限。
4. 刀光短线/多反弹/环形/连续揭示/取消；核对武器色、宽、寿命、尾迹消失与地痕上限 16；Profiler 检查固定点数揭示不再分配 ToArray，点数变化仍有预期分配。
5. Memory Profiler 多次碎裂、超过 16 条地痕、等待到期、重载场景，观察 Material / VolumeProfile / Bloom / RenderTexture 不持续累积。Inspector 重建 RendererFeature、改变分辨率，确认 RTHandle 释放与画面正常。
6. 时停/蓄力/移动/顿帧时比较刀光真实时间与余烬/冲击波/地痕游戏时间；回放特效与刀头同步、短命实体外观、最后一击是否完整；重点排查上述粒子 Cube 幽灵风险。
7. 禁用/重新启用表现组件、卸载场景、关闭 Domain Reload 后重复 Play；区分已修复资源释放与尚未支持的生命周期场景。检查不会误销毁共享资源或残留全局滤镜。
8. 打包目标 PC 开发构建，检查 Shader 剥离、MSAA/后处理/Bloom、颜色、音效槽与 PlayerPrefs。没有实际构建结果前，不宣称这些项通过。
