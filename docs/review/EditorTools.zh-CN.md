# Editor 工具保守修复说明

## 范围与兼容性

本次仅修改以下现有脚本，另新增本文档；不修改 Core、Presentation、CoreLifecycleSelfTest 或任何 `.meta`：

- `Assets/Scripts/Editor/SkillEditorWindow.cs`
- `Assets/Scripts/Editor/SkillBlueprintWindow.cs`
- `Assets/Scripts/Editor/EditMapWindow.cs`
- `Assets/Scripts/Editor/LevelSystemSelfTest.cs`

保留现有类名、字段声明及 public/internal/protected 方法声明。蓝图的 `NearestEdge`、`DeleteEdge` 是私有实现，改用 `SkillGraphEdge` 引用以区分同节点不同端口的边；没有修改资产数据结构或 GUID。

## 已实施修复

### 技能编辑器：模块绑定持久化与 Undo

- `GenericMenu` 选项回调不再仅修改已经结束的 `OnGUI` 局部 `dirty`；在回调内对 owner 先 `Undo.RecordObject`，再添加绑定，随后 `SetDirty`、`SaveAssetIfDirty` 并重绘。
- 回调在 owner 已销毁时退出，避免继续操作失效目标。
- 槽位、角色、模块引用的直接修改，以及删除绑定，均在变更之前记录 owner 的 Undo。
- 模块绑定的同步保存改为仅保存 owner，避免该路径调用全局 `SaveAssets`。

### 武器蓝图：安全删除与精确边定位

- 节点标题删除按钮只记录待删除 GUID，待 `foreach (graph.nodes)` 完成后删除，避免枚举时修改集合。
- `NearestEdge` 返回实际命中的 `SkillGraphEdge` 对象；右键调用点和 `DeleteEdge` 参数同步更新。删除只调用 `graph.edges.Remove(edge)`，不再按 `fromGuid|toGuid` 批量删除不同端口连线。
- 节点增加、节点及关联边删除、边增加、边删除，均在修改 graph 前记录 Undo。
- 删除节点时清理指向该节点的拖拽/待连接状态，避免后续绘制访问已删除节点。

### 编辑地图：多场景修改保护

- 目标场景已加载时，仅将其设为活动场景，再按原有层级路径查找对象；不以 Single 方式重开，保留其他已加载场景及其未保存修改。
- 目标场景未加载时，先调用 `SaveCurrentModifiedScenesIfUserWantsTo()`；返回 false 立即退出，之后才 `OpenScene(..., Single)`。保护范围不再局限于活动场景。
- 保存对话框遵循 Unity 标准语义：用户选择“不保存”仍可继续切换，取消则不切换。

### 关卡自检：恢复测试环境

- 进度测试先记录 `PlayerPrefs.HasKey` 和原整数值，在 `try/finally` 中执行测试；finally 按原存在性恢复原值或删除测试新增的 key，然后保存。
- `SerializedRef` 在 target 为空或属性名为空时返回 null；已有属性缺失返回 null 的逻辑保留。
- 更正注释：`RunBatch()` 的 bool 返回值不会自动设置 Unity 批处理进程退出码，调用方必须显式调用 `EditorApplication.Exit` 等退出逻辑。

## 实际验证证据与边界

本环境未找到 Unity 或 dotnet 可执行文件。**尚未运行编辑器自测（包括 `LevelSystemSelfTest.RunBatch`）、未运行 Unity 编译、未验证 GUI、Undo 或场景切换的引擎行为。** 下述结果仅是静态检查，不等价于编译或运行通过。

已实际执行：

- 使用 tree-sitter C# 解析这四个修改后的文件：全部无 `ERROR` 或缺失语法节点。
- 使用语法树与修改前快照比较：四个文件的字段声明、类/结构/枚举名称及有方法体的 public/internal/protected 方法声明均未变化。
- 对 Editor 修改前快照中的 195 个 `.meta` 逐一比较 SHA-256：未变化（其中 194 个来自原 ZIP，另 1 个为本次新增 Core 自测的 `.meta`）。
- 定向源代码断言通过：异步菜单回调内 Undo→添加→SetDirty→SaveAssetIfDirty 顺序；蓝图边对象返回/传递/单对象删除；节点和边增删前 Undo；节点枚举后删除；Single 打开前保存取消门禁；PlayerPrefs 存在性恢复及 SerializedRef 空目标门禁。

静态证据保存在工程外 scratch：`/opt/data/profiles/nai/cache/scratch/editor-fix-baseline/verification.json`；修改前四文件快照与 `.meta` 基线亦位于该目录。不向工程新增验证依赖。

## 明确未覆盖的风险

- JSON 导入仍为 `FromJsonOverwrite` 直接覆盖：未增加完整 schema/类型/空列表/悬空边验证、事务回滚或全面 Undo。导入前应备份图资产；异常或不可信 JSON 不应直接导入正式资产。
- 未为蓝图所有参数 UI、拖动、展开状态或应用配装流程全面补齐 Undo，也未接入统一 Undo/Redo 自动保存机制；撤销后重新打开工程的持久化行为需人工验收。
- 新建模块资产与添加绑定/节点不是完整的可撤销资产创建事务；撤销绑定/节点后可能保留未引用的模块资产，本次没有自动删除它们。
- 连线命中仍沿用原来的采样距离算法；密集重叠曲线、曲线绘制与命中采样不完全一致时，可能不易点中。此次仅修复误删同节点间其他端口边，不重写几何逻辑。
- 未全面防御损坏资产中的 null 绑定、null 节点、null 边或 null 集合；原有非法数据仍可能触发异常。
- 关卡进度测试仍受已有进度影响，尚未增强为从隔离零进度开始的完整语义测试；finally 无法保证在进程强制终止或 PlayerPrefs 存储本身失败时恢复。
- 文档打开路径约束、地图登记数据完整性、批处理统一退出包装器均未在此范围内重写。

## Unity 内待执行验收

1. 使用项目记录的编辑器版本打开工程，确认四个脚本编译且 Console 无新增错误。
2. 在武器和饰品页通过菜单创建模块绑定，关闭窗口并重载资产确认保存；修改槽位/角色/引用、删除绑定，分别检查 Undo/Redo。
3. 在蓝图中用标题 × 和 Delete 删除节点，确认无集合修改异常；建立相同起终节点、不同输出端口的两条边，删除其中一条确认另一条保留，再测试节点/边增删 Undo/Redo。
4. Additive 打开多个场景并分别制造未保存修改。定位已加载目标时确认仅切换活动场景；定位未加载目标时分别测试保存、不保存、取消，确认取消不会关闭任何场景。
5. 在进度 key 原本不存在、原本存在两种状态下运行 `LevelSystemSelfTest.RunBatch`，检查 key 存在性和值恢复；缺失 director 的场景应报告失败而不是由 `SerializedObject(null)` 抛错。
6. 如接入 CI，使用独立调用方显式将 bool 映射为进程退出码，实际验证失败分支返回非零；不要将直接 `-executeMethod ...RunBatch` 的返回值当成退出码保证。
