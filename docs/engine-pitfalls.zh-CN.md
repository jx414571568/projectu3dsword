# 引擎坑与协作铁律（实战蒸馏）

> 来源：`.codely-cli/memory.md` 2026-11-14 ~ 11-19 的 24 条实测记录，每条都付过学费。完整历史（含修复实录细节）去 memory.md 查原文。**新踩的坑必须补录**：通用教训进本文档，过程细节进 memory.md。

## 1. `.meta` / GUID 铁律

- **Base64 加密 GUID 不是损坏**：2026-11-14 起本项目所有引擎生成的 meta，guid 字段是 56 字符 Base64 串（磁盘加密、引擎内解密，团结 2022.3.62t18 特性）。铁律：不修复、不重写、不「规范化」；hash/diff 工具收集 GUID 时正则须兼容非 hex；外部 AI 交接包常把此格式误报为「非标准 GUID 需修复」——告知它保持原样。
- 永不因「整理目录」重建 `.meta`；资产/场景内引用是常规 32 位 hex，两者并存是正常状态。
- 序列化字段 / 程序集 / 组件名变更 = 专门迁移任务（需场景重存或自愈逻辑），不属顺手重构。
- ⚠改名字段后 Unity 反序列化不跑字段初始化器：旧场景载入得到类型默认值（0）而非代码初始值——新字段要么进场景保存一次、要么运行时自愈。
- **外部 AI zip 增量实装后必须 touch mtime**（`.cs` 和 `.meta` 都要，`$f.LastWriteTime = Get-Date`）：AssetDatabase 按 mtime 增量扫描，「旧」文件静默跳过（不导入不编译不报错）。症状：CS0103 partial 成员不存在、新文件名在日志零出现。编译报「新增符号不存在」时第一步查 mtime 而不是怀疑代码。

## 2. batchmode / 进程纪律

- `tuanjie.exe run --execute-method` 的 CLI 包装返回后，真编辑器进程 `Tuanjie.exe` 可能滞留（日志指纹：`abort_threads: Failed aborting`）。滞留锁项目 → 后续 batchmode 全部 exit 21（"another Tuanjie instance is running"）。
- **跑批处理前查残留并强杀**：`Get-Process | Where-Object { $_.Name -ceq "Tuanjie" } | Stop-Process -Force`。**必须 `-ceq`**：`Get-Process -Name "Tuanjie"` 和 `-eq` 都大小写不敏感，会误杀小写 `tuanjie.exe`（Tuanjie Cowork hub CLI，用户常驻）。误杀会自愈但仍应避免。
- `tuanjie.exe status` 不可作为编辑器健康依据（进程僵死时可能显示 ready）。
- 批处理运行期间不改项目 `.cs`（导入/编译可能读到中间态）；修错重跑为增量，很快。
- **`run` 无法跨帧 PlayMode**（CLI 返回即退）——PlayMode 冒烟必须走编辑器 Bridge 通道：`tuanjie.exe open` → Bridge 工具 exec_editor_script / exec_runtime_script。
- 改完 `.cs` 后编辑器后台无焦点不自动编译：必须触发 refresh（Bridge 工具或重开编辑器），否则跑旧代码出诡异结果。
- 编辑器脚本里 `new GameObject/Instantiate` 落「活动场景」——跨场景构建必须 `SceneManager.SetActiveScene(目标)` + finally 恢复，否则污染用户正开着的场景。
- PowerShell 大文件下载一律 `curl.exe --retry 3`（PS Invoke-WebRequest 大文件会 0 字节卡死，小文件正常）。
- **batchmode 直连编辑器**（2026-11-22 起）：Cowork 的 `tuanjie.exe` CLI 拒绝在 Codely 会话外运行（exit 7 提示 driven by a codely session）——改用 `Start-Process '<Editor目录>\Tuanjie.exe' -ArgumentList '-batchmode','-quit','-projectPath',...,'-executeMethod',...,'-logFile',... -PassThru -Wait`；GUI 子系统 exe 用 `&` 调用**不阻塞**，必须 `-Wait`。
- gitignore 匹配 SQLite WAL 文件：`*.db.*` 匹配不到 `*.db-shm` / `*.db-wal`（连字符不是点号），且 WAL 文件被持有进程锁定（Permission denied 拖垮 `git add`）——实时索引目录整个忽略（`.codely-cli/UnityInsight/`）。
- PowerShell 5.1 控制台 GBK 读 UTF-8 日志乱码：判读用 `Get-Content -Encoding UTF8` + 数字/结构模式匹配，不靠肉眼读中文。

## 3. 引擎 API 坑（Tuanjie 2022.3.62t18 实测）

- **同一 GameObject 第二次 `AddComponent<LineRenderer>()` 返回 null**（泛型重载；Awake / 运行期均复现）→ 同类型组件挂独立子物体，懒创建 EnsureChild 模式。
- **`CharacterController.Move` 完全不走 Physics 层碰撞矩阵**：`Physics.IgnoreLayerCollision` 后 CC 仍被挡死 → 对 CC 的「某层不挡我」必须逐对 `Physics.IgnoreCollision(障碍 col, 玩家每个 Collider, true)`。
- **transform.position 赋值后必须 `Physics.SyncTransforms()`**：CC 内部胶囊持旧位置，下一帧 Move 把玩家拉回旧位（「瞬移被吞」+漂移上天的根源）。新建 collider 后 raycast 前同理（autoSyncTransforms 默认关）。
- 脚本环境里 `GameObject.GetComponentsInChildren<T>()` 泛型解析异常（CS1955）→ 一律走 `.transform.GetComponentsInChildren<T>()`。
- 反射读 LayerMask 字段：`(int)boxed` 会 InvalidCastException → `v is LayerMask lm ? lm.value` 判型。
- `PlayerSettings.activeInputHandler` 公开属性不存在 → `SerializedObject(...LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]).FindProperty("activeInputHandler")`，intValue 0=旧/1=新/2=Both。
- `AssetDatabase.ImportPackage` 返回 void 非 bool（try-catch 捕失败）；`PrefabUtility.SaveAsPrefabAsset` 传 InstantiatePrefab 实例 → 自动产出 Prefab Variant。
- rig 改人形：枚举成员是 `ModelImporterAnimationType.Human`（非 Humanoid）；`new AnimatorController()` 的 layers 为空数组，必须 `AddLayer` 后才能 `layers[0]`；`AnimatorStateInfo` 无 normalizedSpeed。
- `PlayModeStateChange` 只有四个值（无 ExitedPlayMode）→ batchmode 冒烟脚本用「轮询 isPlaying 回落」代替事件；跨 domain reload 状态用 `SessionState` 而非 static 字段。
- **MonoBehaviour 一类一文件**（类名=文件名）：一个 cs 放两个 MonoBehaviour 类 → "No script asset" 警告、模块资产脚本引用断裂。
- `RequireComponent` 删除顺序：先删被依赖组件被**静默**拒绝（无异常无警告）→ 删主组件后二次补删，并显式验证残留组件列表，不可信单遍循环。
- `Resources.FindObjectsOfTypeAll` 只返回已加载内存对象：未被引用的资产域重载后不在内存 → 测试一律 `AssetDatabase.LoadAssetAtPath` 显式加载。
- `Application.logMessageReceived` 订阅需 `Application.LogCallback` 类型（System.Action 不兼容，CS0029）。
- **`Application.CanStreamedLevelBeLoaded` 同会话假阴性**（2026-11-22 实测）：编辑器里刚把新场景写入 `EditorBuildSettings.scenes` 后立即查询返回 false（流送缓存未刷新，退出重进才真；资产本身已持久化）——静态自检断言改用 `EditorBuildSettings.scenes.Any(s => s.path == p && s.enabled)`。
- 编辑器失焦时长帧：unscaledDeltaTime 可达 1.787s → **任何 unscaled 驱动的位移都要帧长钳制 + 终端速度 + 小子步**（否则单步穿地板实测 y=-114670）。
- **`Physics.Raycast` 从碰撞体内部出发不产生命中**（2026-11-30 实测：胶囊体内 0 hits，体外 0.6 后方 1 hit）。后果：玩家贴身时刀线原点落在目标体内 → 刀穿过去打到后墙、按入射角回弹、目标零伤害（用户报「距离太近有概率直接回弹不击杀」）。修法（`SlashExecutor.FindNextHit`）：第一次查询把起点沿刀向后退一个身位（≈ CC 半径+0.06）从体外汇入；回退段内的命中只有「原点本来就在它体内」（`col.ClosestPoint(origin)` ≈ origin）才收，其余（身后墙/道具）忽略；距离减去回退量并 clamp≥0，point/normal 改到刀线上。测贴身命中要用**静态目标**（箱子），移动敌人会因走位/刀线高度擦边造成假阴性。

## 4. URP / 渲染坑

- **MSAA 相机严禁 `cmd.Blit` 双拷贝**（src→tempRT→src）：普通 Sample() 读 MSAA 颜色目标在 D3D 未定义行为，静默丢掉场景物体层（画面只剩地面、零报错），且像素对比假阳性（两状态都是空地面 Δ=0.00）。正确：`Blitter.BlitCameraTexture(cmd, src, temp, material, 0)`，shader 绑 `_BlitTexture + sampler_BlitTexture + _BlitScaleBias`，vert 里 `uv=uv*_BlitScaleBias.xy+_BlitScaleBias.zw`；临时 RT 用 `RenderingUtils.ReAllocateIfNeeded`。
- **自定义全屏 shader 的材质参数必须声明进 cbuffer `UnityPerMaterial`**：裸 HLSL 走 legacy $Globals 绑定，Tuanjie Blit 路径不填充（材质值正确但画面不消费，调参全无效、无报错）。
- 全屏 pass vert 的 texcoord **必须**套官方 Blit.hlsl 的 `1.0-uv.y` 翻转（UNITY_UV_STARTS_AT_TOP），无翻转版画面上下颠倒。
- Tuanjie 的 ScriptableRendererFeature 释放接口是 `protected virtual Dispose(bool)`（非官方 2022.3 的 public Dispose()）。
- URP 无 `scriptableRendererData/scriptableRendererFeatures` 公开属性 → 挂 RendererFeature 只能 SerializedObject 写 `m_RendererFeatures + m_RendererFeatureMap`（ulong[] 长度对齐、值填 0）。
- 裸 HLSL 块里 Unity 内置变量（如 `_ScreenParams`）必须显式声明。
- Standard → URP Lit 材质转换配方：`_MainTex→_BaseMap`、`_Color→_BaseColor`、`_Glossiness→_Smoothness`；`_Mode` 1=Cutout(`_AlphaClip=1`+queue2450)、3=Transparent(`_Surface=1`+blend5/10+`_ZWrite=0`+queue3000)；双面 → `_Cull=0`；emission → `_EmissionColor`+`_EMISSION`+清 `EmissiveIsBlack`。不转换的 Standard 材质在 URP 下呈洋红。
- 相机：新建场景 GO 默认 identity 朝向 → 黑屏/动作出框，rotation 必须显式管理；`Camera.main` 依赖 MainCamera tag（漏打 tag = 瞄准永远 fallback）。
- 时停特效调参先禁用 `FlowFilterController`（每帧覆盖 `_TimeStopIntensity`，调试值秒被写回）。
- **渲染数据正常但画面不可见 → 第一步二分**：临时禁用 RendererFeature 看画面是否恢复。VLM 说「画面无玩家」而运行时数据 visible=true 时相信像素：先抓静态图亲眼看。
- `unity_screenshot capture_asset` 在 URP 项目渲染黑屏 → 模型预览用「临时 InstantiatePrefab 进场景 + SceneView.lastActiveSceneView.LookAt + RepaintAll() + capture_scene_view，验完 DestroyImmediate」。
- **`_CameraDepthTexture` 只包含 URP 内置 shader 的物体**（2026-11-30 三向 A/B 实测：URP Lit 在、`Sword/CuttablePanel` 与自绘溶解 shader 都不在；给自绘 shader 补标准 `DepthOnly` pass 也无效，最小探针 shader 同样不在）。管线配置是 MSAA=1 / copyDepthMode=AfterOpaques / priming=Disabled，理论上「拷贝后应全覆盖」，实测不然——**以 A/B 实测为准，不要按管线理论推断**。后果：全屏深度描边 SceneOutline 永远覆盖不到自绘 shader 物体（含可斩构件），需要描边就在 shader 内自带壳描边。
- **同一 shader 里第二个 `LightMode="UniversalForward"` 的 pass 不会被 URP 绘制**（2026-11-30 实测），改用 `"SRPDefaultUnlit"` 才会画。壳描边做法：沿物体中心方向外扩（`normalize(pOS - _OutlineCenter) * _OutlineWidth`）+ `Cull Front` + `ZTest LEqual`，颜色随溶解一起 `clip`；壳画在物体**外侧**（背景一侧），深色关卡必须用浅线（0.86 级），宽度是物体空间米（18m 视距 0.035m ≈ 2px）。


## 5. 双时间轴 / 验证方法论

- 时停会让弹道/动画验证**假阴性**（静止=0.00x，弹反后弹冻结悬停）→ 验证世界之物用 `TimeSystem.SetForcedFlow(1)` 临时通道 + 测完 Clear（实例方法非静态，FindObjectOfType 拿；forcedFlow 优先于行为上报，测完必须清）。
- **任何写 timeScale 的代码路径必须保证有恢复方**：顿帧/回放/演出把玩家禁用时，TimeSystem 必须自治——TimeSystem.Update 每帧集中维护（优先级：顿帧 > forcedFlow > FlowRate），其他模块只记录不直写。
- 数值验证（弹道/位姿/失步）**必须无录屏跑**：8fps 采集把帧拉到 125ms，帧内顺序差放大成 24u 假失步；视觉验证另用 30fps 录屏（伪影 ~2u 可接受）。
- **VLM 对慢放视频的运动方向判读不可靠**（曾两轮结论相反）；方向争议用像素互相关或遥测数据仲裁。VLM 对俯角绕轴旋转不敏感会误报「相机没转」——用 yaw 序列数据判定。
- 帧级真相必须**组件内遥测字段**（public float Telemetry 记录 pre-clamp 值）：Task.Delay 续体可能在「玩家 Update 后、相机 LateUpdate 前」读数 → 测出超边界假象。
- 自动化杀敌脚本：杀敌前重载场景 + 敌人周围 8 方向找「与敌人之间射线无遮挡」的贴近位（3.5u）再短距斩（6u）；死锁判定只在目标阶段开始后才生效（否则把正常时停误判死锁，浪费三轮定位的教训）。
- **幂等检查必须验证内容有效性**：`LoadAssetAtPath != null` 会静默跳过空壳资产（0 layers controller 落盘后永远空播）——幂等条件要查 `layers.Length>0` 这类实质语义。
- **测试副作用会真实写资产/图**：蓝图自动化测试曾累积 4 个垃圾模块资产 + 1 个悬空节点；测试要么用临时资产、要么测后完整还原（连节点带边）；发现手段=库存 count + 逐条 dump。
- 用户在场时自动化 Play 测试与其抢输入/抢场景（杀敌 5/8 波动）→ 跑前查 isPlaying，用户开着 Play 就停手。
- 测悬停目标瞄准碰撞体中心（别 +0.9 越过小碰撞体顶）；俯视关 aim.y=0 压平、侧视关仰射会被平台底挡 → 先上平台。
- `unity_editor.refresh` / `exec_editor_script` 验证前确认编辑器真的在跑新程序集（Bridge 断连时 status 报 No instance；`tuanjie.exe open` 后台 + 轮询 status 到 ready，1-2 分钟自动恢复）。

## 6. 资产 / 采购纪律（涉及扣费，红线级）

- **免费包可直接领**；平台模型库下载扣积分（20~150/个）**必须先呈现价格等用户确认**，不可自动下载。
- ⚠**任何历史「已购/重试免费」记录不可信**：曾查无服务端购买记录，重试「已购」模型重复扣费 150。铁律：重试下载前必须向用户确认扣费风险。
- Asset Store 购买接口分钟级限流：并行领 6 包触发 TOO_MANY_REQUESTS → 等几分钟逐个重试；领取前先 `as_purchase_preview` 查状态（already_owned 会明确返回）。
- Asset Store 下载缓存：`C:\Users\admin\AppData\Roaming\Tuanjie\Asset Store-5.x\<publisher>\<category>\assetstore_package_<id>.unitypackage`；`AssetDatabase.ImportPackage(path,false)` 静默导入（分钟级/数百 MB）。
- 导入包会自动 merge UPM 依赖；**InputSystem 弹「enable backends? RESTART」警告框 → 点 No**，然后 SerializedObject 手动 `activeInputHandler=2 (Both)`（防旧输入被切，项目旧代码全靠 GetAxis）。
- 删除被引用资产先删引用方再删本体（顺序反了只出 Variant parent missing 警告，无实害）。
- 第三方包自带的运行时全家桶是坑：Robot Kyle prefab 内嵌 ThirdPersonController+StarterAssetsInputs（抢输入锁鼠标）→ 纯视觉变体剥离全部运行时脚本，组件删完显式验证残留。
- 已知服务端故障史：模型库 download 曾 TOS 403 InvalidAccessKeyId（服务端 AK 失效，非客户端问题）；每会话最多重试一次，失败即换道。

## 7. 动手前快速核对清单

- [ ] 改了 `.cs` → 编辑器已重编译再验证（跑旧代码=诡异假象）
- [ ] 外部包/外部 AI 交付 → touch mtime（.cs 和 .meta）
- [ ] `.meta` 不重写；Base64 GUID 不「修」；GUID 正则兼容非 hex
- [ ] 新内容 → EditMap 登记；同对象不重复挂同类型组件
- [ ] 写 timeScale → 有恢复方；新效果有明确所有者/到期策略
- [ ] 新订阅 OnEnable/OnDisable 成对；新 Material/SO/RTHandle 同时确定释放入口
- [ ] 新武器走配置与槽位模块，不在 SlashExecutor 堆武器名分支
- [ ] 测试 → 临时资产 or 完整还原；查资产实际内容再断言
- [ ] 编辑器进程清理 → `-ceq "Tuanjie"`；batchmode 期间不改 .cs
- [ ] 付费/扣积分操作 → 先报价等确认
