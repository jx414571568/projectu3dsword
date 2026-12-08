# Sword 工程审查与后续开发入口

## 交付定位

这是基于收到的 `sword.zip` 制作的**保守重构审查版**，不是已通过团结编辑器验收的可发布版本。没有迁移框架、重命名组件/序列化字段、移动现有脚本或改动原有资源与 `.meta`。既有 `docs/01-GDD.md`、`docs/02-ARCH.md`、`docs/03-ROADMAP.md` 保留；其中历史验收描述不代表此次重新验证。

本次重点是：蓄力临时效果所有权、生命周期清理、重复逻辑收拢、运行时材质/渲染资源释放、回放时间查询、正交/竖屏相机计算以及编辑工具的数据安全。没有实测 Profiler 数据，不宣称帧率提高或所有缺陷已解决。

## 先处理两个导入风险

1. **源包已有非标准 GUID。** 原始 `.meta` 中有 135 处 `guid:` 不是通常的 32 位十六进制（为 56 字符字符串）。这并非本次重构引入。本次逐字节保留原 `.meta`，不猜测编码、不批量重建 GUID。请从原项目取得可信 `.meta`，或在匹配团结版本的隔离副本中确认它们是否可导入；资产引用多为常规 32 位 GUID，因此不能仅凭文件存在认定引用完整。
2. **源包缺少本地生成器。** `Packages/manifest.json` 引用 `cn.tuanjie.ai.generators` 的 `file:../.codely-cli/extensions/TJGenerators/Packages/cn.tuanjie.ai.generators`，交付目录没有对应 `package.json`。优先通过可信团结/Codely 安装流程补回；若确定只是开发辅助，再单独决定移除并用编辑器重建 lock。本次没有删除、伪造或替换这个包。

目标环境来自 `ProjectSettings/ProjectVersion.txt`：**团结 1.11.1 / 2022.3.62t18**。URP、Input System、Burst 含团结分支版本，不应直接切换到普通 Unity 或顺手升级依赖。`editorcoroutines` 的 manifest 与 lock 还存在版本/依赖深度漂移，应在恢复包后由匹配编辑器重新解析。

## 文档导航

- [Core 审查与扩展](CoreReview.zh-CN.md)：玩家、时间、战斗、配装/技能图、临时效果及未解决风险。
- [表现与回放](PresentationReplay.zh-CN.md)：组件职责、事件快照、录制/剪辑/重演、资源所有权。
- [编辑工具维护](EditorTools.zh-CN.md)：模块持久化、蓝图删改、场景切换保护、自检副作用。
- [环境恢复与验收](Validation.zh-CN.md)：可重跑的静态检查、编辑器验收和限制。
- [分层架构与协作工作流审查](ArchitectureLayers.zh-CN.md)（2026-12-02）：逻辑/UI/表现/配置四层分离实测、耦合与扩展性分级、验证通道断链与整改路线。
- ~~`changes.patch`~~：历史审查差异已在交付清理中移除；当前以 git 历史与工程内文件为准。

## 实际模块边界

- `Assets/Scripts/Core`：独立 Core 程序集，包含 Combat、Skills、Characters、Level、Replay；负责状态、伤害、规则与录制数据。
- `Assets/Scripts/Presentation`：依赖 Core/渲染程序集，负责 UI、音画、相机和回放导演。它不仅订阅事件，也调用少量 Core 命令；不是完全单向事件架构。
- `Assets/Scripts/Editor`：数据生成、配置编辑、蓝图、定位地图与手工自检。部分生成入口会写资产/保存场景，不等于只读验证。
- `Assets/Data`：关卡、角色、武器、饰品、技能图和模块等配置资产。
- `Assets/Scenes/Levels`：两个演示场景，Build Settings 均已登记。资源引用是否由编辑器正确解析仍待验证。

## 后续开发约束

- 新武器优先使用配置与现有槽位模块，不在 `SlashExecutor` 堆叠武器名分支。
- 事件目前同步、主线程分发，订阅异常会传播。含 List 的事件不是不可变快照；监听者需同步消费或复制。
- 新临时效果必须有清晰所有者/到期策略；不可假定栈顶就是自己创建的效果。
- 新建 Material、ScriptableObject、RTHandle 前同时确定释放入口，借用资产不能当成自有对象销毁。
- 新订阅优先 `OnEnable`/`OnDisable` 成对；当前部分旧组件再启用行为仍有风险，见分模块文档。
- 序列化字段/程序集/组件名变更应另做迁移，不以“整理目录”为由重建 `.meta`。

## 尚未完成的验收

本环境没有团结/Unity、dotnet、mcs、csc。已提供语法和模型检查，但**没有 C# 编译、编辑器导入、Editor 自检、Play Mode、打包或性能实测结果**。导入风险解除前，不建议把本版直接覆盖唯一原工程；请先备份并用副本验收。
