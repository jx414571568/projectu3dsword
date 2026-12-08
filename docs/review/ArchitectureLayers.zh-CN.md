# SWORD 分层架构与协作工作流审查

> 审查日期：2026-12-02　审查基线：工作树（HEAD `9109478` + 未提交改动），团结引擎 2022.3.62t18
> 审查性质：**只读审查，未修改任何代码、资产或场景**。本文是后续重构的依据，不是验收报告。

---

## 0. 一句话结论

**程序集级别的分层成立，职责级别的分层只做到一半。**

- `Sword.Core` 零引用、`Presentation → Core`、`Editor → Core + Presentation` 的单向链是干净的，这是项目最值得保留的资产。
- 但「逻辑层 / UI 层 / 表现层 / 配置层」四层中，**只有三层成为独立程序集，UI 层没有独立**；且逻辑层内部混入渲染、材质、Mesh 与相机/输入代码，表现层存在明文的反向调用与状态写入。
- 扩展性呈「两头强、中间弱」：**新增模块 / 敌人很强**（资产级、零 Core 改动），**新增生命周期钩子 / 新增关卡很弱**（改 8 个文件或改生成器）。
- 协作工作流设计成熟，但**静态验证链已断**（`/verify` 引用的 3 个文件不存在），最近 9 天没有新的编译/自检证据。

综合评分：**3.0 / 5**（可维护、可继续开发；距离「低耦合、强扩展」还差一次结构性收口）。

---

## 1. 审查范围与方法

| 项 | 内容 |
|---|---|
| 代码范围 | `Assets/Scripts/{Core,Presentation,Editor}` 共 124 个 `.cs`；3 个 `.asmdef` |
| 资产范围 | `Assets/Data` 下 30 个 `.asset`；`Assets/Scenes` 5 个场景 |
| 工作流范围 | `AGENTS.md`、`CODELY.md`、`docs/engine-pitfalls.zh-CN.md`、`.opencode/commands/`、`.codely-cli/{skills,extensions}`、MCP 配置 |
| 分工 | 3 个只读子代理分别负责「工作流/技能」「四层边界」「耦合/扩展性」；主代理对关键结论逐条抽查复核 |
| 未做 | 未编译、未进 Editor、未跑 Play Mode（`tuanjie status` 显示编辑器 `unreachable — ready`）；未读二进制场景内部 |

**限制说明（会影响结论边界）**

1. `ProjectSettings/EditorSettings.asset:8` 为 `m_SerializationMode: 2`（Force Binary），场景/Prefab 是二进制，无法用 grep/VFS 做「哪个场景挂了哪个脚本」的静态核对。本文关于 UI 装配关系的结论来自生成器代码，不是场景实测。
2. 工作树有大量未提交内容（`NpcAgent.*.cs` 拆分、`Assets/Data/AI/`、四种敌人 Prefab 等），本次审查覆盖这些文件，但它们尚无提交基线，回滚/对比成本高。

---

## 2. 总评分

| 维度 | 分数 | 一句话依据 |
|---|---:|---|
| 逻辑层（Core） | **3 / 5** | asmdef 零依赖、事件契约规范；但 Core 内 `Shader.Find/new Material/MeshRenderer`、溶解动画、`Camera.main`、直接读 `Input`。 |
| UI 层 | **2 / 5** | 没有 `Assets/Scripts/UI`，4 个 IMGUI 界面与特效/渲染 Feature 共用 `Sword.Presentation`；UI 直接写 Core 配装状态。 |
| 表现层（Presentation） | **3 / 5** | 38 处事件订阅全部成对退订，纪律优秀；但存在反向调用、反向发布 Core 事件。 |
| 配置层（Data） | **3.5 / 5** | 21 个 SO 类 / 30 个资产高对应，生成器齐全；但碎块/溶解手感仍硬编码，`WeaponConfig` 混表现参数。 |
| 扩展性 | **3 / 5** | 模块与敌人是真扩展点；槽位枚举与关卡生成器是硬天花板。 |
| 协作工作流 | **3.5 / 5** | 文档三层 + 验证入口设计好；静态验证断链、场景二进制化削弱可审查性。 |

---

## 3. 协作工作流与已安装技能

### 3.1 文档与命令（健康）

- 三层职责清晰：`AGENTS.md`（会话入口/铁律）→ `CODELY.md`（项目宪法）→ `docs/engine-pitfalls.zh-CN.md`（实战坑），并明确「引擎坑优先于更干净的做法」。
- `.opencode/commands/` 四个命令齐全且不是空壳：`/verify`（静态）、`/compile`（引擎编译）、`/review`（红线审查）、`/acceptance`（人工验收清单）。

### 3.2 技能 / 扩展盘点

| 类别 | 实际存在 | 与项目关系 |
|---|---|---|
| `.codely-cli/skills` | 14 个：unity-testing、unity-ui-toolkit-advanced、unity-navmesh、unity-urp-hdrp、unity-editor-scripting、unity-physics、unity-vfx-graph、unity-game-architecture、uGUI、UI_Toolkit 等 | 主线覆盖精准；`frontend-design`、`algorithmic-art` 与本项目无关 |
| `.codely-cli/extensions` | TJUIBuilder、TJGenerators、ShaderGraphAI、UnityGameDevWorkflow、codely-unity-lsp-server、TMPChineseFont | 与 URP、ShaderGraph、UI、资产生成、中文字体直接咬合 |
| MCP | TJGenerators / AssetStore / codely-aicanvas（仅 URL，无密钥字段） | TJGenerators 需 `/mcps` 授权；另两个当前 403 |

**问题**：`.opencode/skills/unity-game-architecture/SKILL.md` 与 `.codely-cli/skills/unity-game-architecture/SKILL.md` 同名同源双份维护，无同步机制，长期必然漂移。

### 3.3 验证通道（文档引用已于阶段0修复，脚本仍待 Python）

| 入口 | 状态 | 证据 |
|---|---|---|
| Python 静态脚本 | **已全部移除（2026-12-02）** | `tools/` 目录已删除；`/verify` 改为无 Python 的结构自检 |
| `.opencode/commands/verify.md` | 已重写 | 只读检查 Core asmdef、跨层 `using`、`Time.timeScale` 写入点、EditMap 登记，不再依赖脚本 |
| `AGENTS.md`「验证通道」 | 已更新 | 结构自查走 `/verify`，编译/自检走 `/compile` |
| 引擎批处理 | 存在且历史上跑通过 | `Sword.Editor.SkillAssetGenerator.BatchVerify`（`SkillAssetGenerator.cs:230`）+ 8 个 `*SelfTest` |
| 最近证据 | 已补 2026-12-02 冷启动基线 | `reports/2026-12-02-stage0-batchverify.txt`（exit 0、0 条 `error CS`）；此前 `reports/` 停在 2026-11-23 |

### 3.4 其他工程流程风险

1. **场景/Prefab 二进制序列化**：git diff、AI 审查、字段级核对全部失效；本次无法确认 `HUD_Proto`、`ResultScreen` 是否真的挂在场景里（生成器只接线了 `LoadoutScreen`、`MainMenuUI`）。
2. **EditMap 登记缺口**：`Assets/Data/EditMapCatalog.asset` 中检索不到 `Assets/Data/AI`、`NpcArchetype`、`EnemyGraph`、`Boss_Test`。按 `CODELY.md` 原则 6，新增 AI 内容「交付未完成」。（阶段0 已补登 4 条 AI 条目，见 §8。）
3. **未提交工作树**：`NpcAgent` 的拆分文件（7 个）、AI 资产、敌人 Prefab 均为未跟踪文件，无法建立回归基线。

---

## 4. 四层分离审查

### 4.1 逻辑层 Core：程序集干净，职责不纯

**成立的部分**
- `Sword.Core.asmdef` 的 `references` 为空；全量检索 `Sword.Presentation` / `Sword.Editor` / `UnityEditor` 在 Core 内 **0 命中**。
- 全仓只有 `Core/TimeSystem.cs:87,137,161` 写 `Time.timeScale`，表现层没有绕过时间系统改时间缩放。
- `EventBus` 为静态强类型总线，19 个 `readonly struct` 事件，`SubsystemRegistration` 清理静态委托，Domain Reload 关闭时是安全的。

**不成立的部分（与 `CODELY.md` 原则 2/3 冲突）**
1. **渲染/材质代码在 Core**：
   - `Core/Combat/SliceSpawner.cs:157,241-246,369-372`：`AddComponent<MeshRenderer>`、`Shader.Find`、`new Material`、切面材质。
   - `Core/Combat/DebrisSpawner.cs:225`：`new Material(source)` 生成白热材质变体。
   - `Core/Combat/SlicedHalfPiece.cs:27,137`：`Shader.PropertyToID("_Erode")` 与逐帧溶解。
   - `Core/Combat/EnemyBullet.cs:55-57`、`PlayerProjectile.cs:62-64`：弹体自己 `Shader.Find + new Material`。
   - `Core/Combat/CutDissolveStyle.cs:15`：Shader 名与材质模板常驻 Core。
2. **相机/输入在 Core**：`Core/PlayerController.cs:572` `Camera.main`，并用鼠标射线把输入换算成世界方向（俯视/侧视两套）。
3. **视角无关没有真正落地**：`PlayerController` 仍保留 `MovementPlane.SideView` 分支与重力路径，与 `CODELY.md`「只保留俯视角」的定向存在文档-代码漂移。
4. **Core 内做事件观察**：`ReplayRecorder`、`NpcAgent.Senses`、`LevelDirector`、`PlayerController` 等 11 处订阅。这本身是合理解耦，但说明 `EventBus` 不是「Core→表现」的单向通道，而是全局消息网。

**风险**：Core 无法脱离渲染环境做纯逻辑单测；换渲染管线或做离线回放校验时，切割/碎块代码会被一起拖走。

### 4.2 表现层 Presentation：订阅纪律好，反向调用破坏单向

**成立的部分**
- 38 处订阅集中在 12 个文件，全部在 `OnDisable`/`OnDestroy` 成对退订，未发现「只 += 不 -=」。
- 连续值（流速、层数、血量）通过只读属性拉取是合理取舍，不必强行事件化。

**不成立的部分**
1. **表现层写 Core 状态**：`Presentation/LoadoutScreen.cs:224-231` `SetCharacter/SetWeapon/ClearAccessories/Equip`，并在 `:260` 调 `director.BeginGameplay()`。UI 直接拥有配装决策权。
2. **表现层驱动 Core 时钟/状态机**：`Presentation/ReplayDirector.cs:65` `TimeSystem.Instance.SetForcedFlow(1f)`；`:424` `LevelDirector.Instance.NotifyReplayFinished()`。
3. **表现层反向发布 Core 事件**：`ReplayDirector.cs:314-350` 重新 `Publish` 了 `SlashTraced/Shattered/EnemyDied/BulletSlashed/SlashCast`。订阅方无法区分真实战斗与回放，按事件计分/计数的系统会在回放时重复计数。

### 4.3 UI 层：没有独立成层

- `CODELY.md` 约定的 `Assets/Scripts/UI` 在实际磁盘上**不存在**（`Assets/Scripts` 只有 Core/Presentation/Editor）。
- 4 个界面全部在 `Sword.Presentation`，且与 `ShatterVFX`、`SlashTrailRenderer`、`SceneOutlineFeature`、`TimeStopFisheyeFeature` 共用一个 asmdef：
  - `Presentation/HUD_Proto.cs`（IMGUI 调试 HUD，注释自称 M4 换正式 UI）
  - `Presentation/LoadoutScreen.cs`（IMGUI 配装）
  - `Presentation/MainMenuUI.cs`（IMGUI 主菜单）
  - `Presentation/ResultScreen.cs`（IMGUI 结算）
- UI 直接 `FindObjectOfType` 找玩法对象（`HUD_Proto.cs:31-33`），直接读 4 个单例/组件。
- **装配事实**：生成器只给 `LoadoutScreen`（`SkillAssetGenerator.cs:387-391`）和 `MainMenuUI`（`CampaignAssetGenerator.cs:499`）做过接线；`HUD_Proto`、`ResultScreen` 没有任何生成器引用，是否挂在二进制场景里无法静态确认。

**结论**：UI 不是一层，是表现层里的 4 个原型脚本。换 UGUI/UI Toolkit、做无 UI 构建、单独裁剪 UI 都做不到。

### 4.4 配置层：项目里最健康的一层

**成立的部分**
- 21 个 `ScriptableObject` 类 + `Assets/Data` 30 个资产，基本一一对应；`[CreateAssetMenu]` 与 `Editor/*AssetGenerator` 批量生成齐全。
- 武器/饰品/角色/关卡/技能图/战役图/AI 原型/敌人图/VFX 全部数据化。
- `LoadoutResolver` 把武器底子 + 饰品修改器 + 模块绑定合并为唯一真值 `ResolvedLoadout`，战斗系统只读它，这是正确的数据流。

**缺口**
1. **碎块/溶解手感仍硬编码**：`Core/Combat/DebrisSpawner.cs:17-30`、`SliceSpawner.cs:14-28`、`CutDissolveStyle.cs:15-56` 的初速、阻尼、池上限、溶解参数不在任何 SO 里；`VFXConfig.asset` 存在但未接管，形成「双重真相」。
2. **`WeaponConfig` 混表现参数**：`trailColor` / `trailWidth`（`WeaponConfig.cs:48,52`）。经 `SlashTraced` 透传、Core 不消费颜色，属可接受取舍，但应在注释中明确「表现字段，逻辑层不得读取」。
3. **模块资产冗余/缺口**：`Mod_DeflectToProjectile.asset` 与 `Mod_DeflectToProjectileModule.asset` 并存；`ChainBreakWaveModule` 有类无资产。
4. **新增 AI 资产未登记 EditMap**（见 3.4）。

### 4.5 实际依赖方向

```mermaid
graph TD
    ED[Sword.Editor<br/>Editor-only] -->|✔| CORE[Sword.Core<br/>references = 空]
    ED -->|✔| PRES[Sword.Presentation]
    PRES -->|✔ 38 处事件订阅| BUS[EventBus / 19 个 struct]
    CORE -->|✔ 发布| BUS
    PRES -.->|✘ 反向写状态<br/>Equip / SetForcedFlow / NotifyReplayFinished| CORE
    PRES -.->|✘ 回放反向 Publish| BUS
    UI[UI 原型 4 个<br/>未独立 asmdef] -->|✘ 直接读/写| CORE
    CORE -.->|✘ Shader/Material/Mesh/Camera.main| ENGINE[UnityEngine]
    DATA[Assets/Data 30 个 SO] -->|✔| CORE
    DATA -->|✔| PRES
```

ASCII 摘要：

```
Editor ──► Core, Presentation                  （成立）
Presentation ──事件──► Core                     （成立，38 处）
Presentation ──方法/字段──► Core                （违反 CODELY 原则 2）
Core ──零引用──► Presentation                   （成立）
Core ──渲染/相机/输入──► UnityEngine           （职责越界，asmdef 允许）
UI（非独立层）──直读/直写──► Core               （违反四层分离）
Data ──SO──► Core / Presentation                （成立）
```

### 4.6 与 CODELY 核心原则逐条对照

| 原则 | 状态 | 说明 |
|---|---|---|
| 1 数据驱动 | ◐ 部分 | 武器/饰品/敌人/关卡配置化好；碎块手感、关卡场景内容仍在代码/生成器 |
| 2 三层分离 | ◐ 部分 | asmdef 方向成立；Core 职责不纯、Presentation 反向调用、UI 未独立 |
| 3 视角无关 | ✘ 未落地 | `PlayerController.AimDirection` 直接依赖 `Camera.main`；仍保留 SideView 分支 |
| 4 双时间轴纪律 | ✔ 基本成立 | 只有 `TimeSystem` 写 `timeScale`；表现层直接读 `Time.deltaTime` 属隐式契约 |
| 5 付费红线 | ✔ 纪律存在 | 靠 AI 自觉，无配置层门禁 |
| 6 编辑可达性 | ◐ 部分 | EditMap 体系存在，但新增 AI 内容未登记；二进制场景削弱可达性 |
| 7 单一实现栈 | ✔ 成立 | 未发现 `SwordFramework` 残留引用（但 `LoadoutCatalog` 命名与「CompiledLoadout 不得再引入」存在语义混淆） |

---

## 5. 低耦合与扩展性

### 5.1 做得好的（应当保留）

1. **斩击模块链**：`SlashModule` + `ModuleRole` + `ModuleChain<T>` + `ResolvedLoadout`。新增一个模块 = 1 个 SO 子类 + 1 个资产，**零 Core 改动**；`SlashExecutor` 内没有按武器名/技能名特判，命中分发是纯链驱动。
2. **敌人数据化**：`NpcArchetype` + `EnemyGraph` 资产 + 序列化开关（近战/爆炸/散射），新敌人主要是配资产 + Prefab。
3. **事件契约规范**：事件全部 `readonly struct`，注释写明订阅方；订阅成对退订。
4. **时间系统单点**：只有 `TimeSystem` 写 `timeScale`，避免了最危险的多处时间语义。

### 5.2 问题分级

| 级别 | 问题 | 证据 | 影响 |
|---|---|---|---|
| **P0** | `SlashHook` 是 5 项封闭枚举，新增生命周期钩子要改约 8 处 | `Skills/SlashModule.cs:11-32`、`ModuleBinding.cs:22`、`LoadoutResolver.cs:115`、`SkillGraphRuntime.cs:74`、`ResolvedLoadout.cs:47-80`、`SlashExecutor.cs:388-534` | 技能扩展只能停在「已有 5 个槽位」，新时机（如斩击开始瞬间）成本陡增 |
| **P0** | 关卡/场景内容由生成器硬编码，不走数据资产 | `Editor/CampaignAssetGenerator.cs:684-712,829,1424-1429`、`Editor/LevelAssetGenerator.cs:71` | 新增关卡必须改 Editor 代码并重跑，策划无法自助 |
| **P1** | `TimeSystem.Instance` 可空 + 静默回退被复制 30+ 次 | `TimeSystem.cs:9,100`；`LevelDirector.cs:448` `TimeSystem.Instance != null ? WorldDelta : Time.deltaTime`；`SlashExecutor`、`NpcAgent`、`GameplayBody` 等 | 单例缺失时静默换时间语义，顿帧/慢镜莫名失效且不报错 |
| **P1** | 热路径 `FindObjectsOfType` 全场景扫描 | `LevelDirector.cs:388-448`（每帧 LateUpdate 统计存活敌人）、`PlayerHealth.cs:108,115`、`SlashExecutor.cs:208` | 敌人/子弹数量上来后线性劣化 |
| **P1** | 层名/标签字符串硬编码 | `TimeSystem.cs:68,74,77-78`、`SlashExecutor.cs:82-89`、`NpcAgent.Core.cs:26-32`、`EnemyBullet.cs:25`、`PlayerProjectile.cs:29` | `LayerMask.NameToLayer` 返回 -1 不报错，改名即静默失效 |
| **P1** | 表现层反向发布 Core 事件 | `ReplayDirector.cs:314-350` | 回放被当成真实战斗计分/计数 |
| **P1** | UI 直接写 Core 配装状态 | `LoadoutScreen.cs:224-231` | UI 拥有业务决策权，新增视图要重写驱动逻辑 |
| **P1** | `NpcAgent.Senses` 订阅在 OnEnable、退订在 OnDestroy | `NpcAgent.Senses.cs:239-269` | 禁用未销毁的敌人仍接收噪声/呼叫（代码注释已解释：partial 类的 OnDisable 被图逻辑占用） |
| **P2** | `StatKey` / `SkillTriggerType` 封闭枚举，多处 switch 同步 | `StatModifier.cs:10-33`、`SkillGraphRuntime.cs:9-18,120-135` | 新数值/触发方式要改 3~4 处 |
| **P2** | 编辑器双写路径（生成器 vs EditorWindow） | `CharacterAssetGenerator.cs:101-106` vs `CharacterEditorWindow.cs:92-118`；`CampaignAssetGenerator` vs `NpcAgentEditor` | 后写覆盖先写，资产状态不可预测 |
| **P2** | 视觉魔法数字散落 | `DebrisSpawner.cs:17-30`、`SliceSpawner.cs:14-28`、`NpcAgent.Simple.cs:34-40` | 调手感要改代码重编译 |
| **P2** | 事件总线无归属/过滤 | `EventBus.cs:21-42` | 多沙盒/回放同场景时无法隔离 |

### 5.3 新增内容成本

| 内容 | 成本 | 评价 |
|---|---|---|
| 新斩击模块（已有槽位） | 1 个 SO 子类 + 1 个资产 + 挂载，**零 Core 改动** | 真扩展点 |
| 新技能（新生命周期时机） | 约 8 个文件 + 编辑器端口 | 当前架构天花板 |
| 新敌人类型 | 1~2 个资产 + 1 个 Prefab，**零脚本** | 好；新行为原语约 3 文件 |
| 新关卡 | 要么改 `CampaignAssetGenerator`（违反数据驱动），要么手工搭场景并保证 `StageBinding_*` 命名匹配 | 最弱环节 |
| 新数值维度 / 新触发方式 | 枚举 + switch + 编辑器 + 消费点，3~5 处 | 中等 |

### 5.4 扩展性判断

- **内容扩展（模块、敌人、武器）**：符合「低耦合、强扩展」，是项目最大优势。
- **系统扩展（新钩子、新触发、新关卡流程）**：不符合，属于「封闭枚举 + 生成器硬编码」型架构。
- **表现替换（换 UI/换渲染）**：当前成本高，因为 UI 与特效同 asmdef、Core 内含渲染代码。

---

## 6. 整改路线图（不含代码改动）

> 原则：先建立可验证基线，再做低风险收口，最后做结构改造。任何阶段都不要同时改序列化字段/程序集名/`.meta`。

### 阶段 0：恢复可验证性（当天可做）

1. 提交当前工作树，形成审查基线（`NpcAgent` 拆分、AI 资产、敌人 Prefab）。
2. 修复静态验证链：`tools/` 旧脚本已删除，将 `.opencode/commands/verify.md` 与 `AGENTS.md` 改为无 Python 的结构自检（已执行）。
3. 跑一次 `Sword.Editor.SkillAssetGenerator.BatchVerify`，日志落 `reports/2026-12-02-baseline.txt`；判据：退出码 0 且无 `error CS`。
4. 把 `Assets/Data/AI/`、`Boss_TestArchetype`、`Boss_TestGraph`、四种敌人 Prefab 登记进 `EditMapCatalog.asset`。
5. 在 `AGENTS.md` 记录 MCP 最后一次实测日期与 `/mcps` 状态，避免「配置已就位」被误读为「可用」。

**验收**：`/verify` 能跑通；`reports/` 有 12-02 的新日志；EditMap 能导航到 AI 资产。

### 阶段 1：低风险收口（已执行，见 §9）

1. **层名集中化**：新建 `ProjectLayers` 常量/资产，替换 8 个文件中的字符串；启动自检 `NameToLayer == -1` 时报错。
2. **热路径注册表**：`EnemyBase` 维护静态存活集合（OnEnable 增 / OnDisable 删），替换 `LevelDirector` 每帧 `FindObjectsOfType` 与 `PlayerHealth` 濒死清场扫描。
3. **UI 命令化**：`PlayerLoadout.ApplyLoadout(selection)` 单一入口；`LoadoutScreen` 只提交选择，不再逐个 `Equip/ClearAccessories`。
4. **回放事件隔离**：给回放发布的事件加 `IsReplay` 标志，或走独立 `ReplayEventBus`；确保计分/统计订阅方不被回放污染。
5. **NpcAgent 退订**：把图退出逻辑抽成具名方法，让 `OnDisable` 同时承担退订；或在感知处理器内用 `isActiveAndEnabled` 守卫。

**验收**：Play Mode 下击杀 50 敌人无逐帧 GC 峰值上升；回放击杀不重复计数；禁用敌人不再接警。

### 阶段 2：结构改造（按需排期）

1. **UI 独立**：新建 `Assets/Scripts/UI/Sword.UI.asmdef`（references = `Sword.Core`），迁出 4 个 IMGUI 类；正式 UI 落地时再决定 UGUI 或 UI Toolkit。
2. **表现代码下沉**：把 `SliceSpawner` / `DebrisSpawner` / `SlicedHalfPiece` / 弹体外观生成中的 `Shader.Find/new Material/MeshRenderer` 移到 Presentation；Core 只发布「切开了/碎了」的数据（mesh、断面、命中信息），由表现层建对象。
3. **关卡数据化**：把 `CampaignAssetGenerator` 中的场景名、槽位 id、波次配置搬进 `LevelConfig` 内的 `StageBinding` 列表资产；生成器只负责「从资产搭场景」。
4. **钩子开放**：把 `SlashHook` 从枚举改为「钩子描述资产 + 注册表」，新增时机从 8 文件降为 1 文件；先改 `SlashModule` / `ModuleBinding` / `LoadoutResolver` 三处验证可行性。
5. **配置补全**：`VFXConfig` 接管碎块/溶解手感；消除 `Mod_DeflectToProjectile*` 重复资产；给 `ChainBreakWaveModule` 建资产或删类。

**验收**：新增一个「斩击开始」模块只改 1~2 个文件；新增关卡不改 Editor 代码；关闭 UI asmdef 仍可编译运行无 UI 构建。

---

## 7. 结论回答

**「是否做到逻辑层、UI 层、表现层、配置层独立分离？」**

- 逻辑层 / 表现层 / 配置层：**在程序集级别做到了**（Core 零引用、Presentation 单向依赖、Data 为 SO 资产），但职责级别没有完全做到。
- UI 层：**没有做到**，没有独立目录与程序集，4 个界面混在表现层。
- 表现层：**订阅方向做到了，反向调用没有做到**。
- 配置层：**覆盖率高，但存在「有资产未接线」和「有手感未进资产」两类缺口**。

**「是否符合低耦合、扩展性强的项目构成？」**

- 对「加技能模块、加敌人、加武器」：**符合**，是资产级扩展。
- 对「加生命周期钩子、加关卡、换 UI/渲染」：**不符合**，需要改多处代码。
- 总体属于「**内容数据化良好、系统边界待收口**」的中期架构，不是烂架构，但也还称不上强扩展架构。

---

## 8. 阶段 0 执行记录（2026-12-02）

| 项 | 结果 |
|---|---|
| 基线提交 | `ca031e5`「基线快照：NpcAgent 单组件重构与六型敌人内容（阶段0审查前）」（73 文件；仅游戏代码/资产/文档/记忆，不含 `.codely-cli` 工具扩展与截图清理） |
| 静态验证引用 | 已修 `AGENTS.md`、`.opencode/commands/verify.md`、`compile.md`、`acceptance.md`；移除对已删除脚本/`FRAMEWORK_README` 的引用 |
| 静态验证 | **Python 依赖已移除（2026-12-02）**：`tools/` 三个脚本删除，`/verify` 改为无 Python 的只读结构自检 |
| EditMap 登记 | 已在「敌人 · Enemy」模块新增 4 条：NpcAgent、NpcAgentEditor、Boss_TestArchetype、Boss_TestGraph（assetRef 全部非空）；六型敌怪模板原本已登记在「战役系统」模块 |
| 编译 | `unity_editor.refresh`：**0 error / 0 warning**（`outcome=succeeded`） |
| 自检 | Skill 21、Level 10、Character 7、Campaign 93，全部 PASS；日志 `reports/2026-12-02-stage0-baseline.txt` |
| 完整 BatchVerify | **已完成**（2026-12-02 00:57，编辑器关闭后冷启动）：exit 0、日志 0 条 `error CS`、自检 21/10/7/93 全 PASS；日志 `reports/2026-12-02-stage0-batchverify.txt` |

阶段 0 剩余项：无（Python 依赖已移除，结构自查改走无脚本的 `/verify`）。

---

## 9. 阶段 1 执行记录（2026-12-02）

| 项 | 落地内容 | 验收 |
|---|---|---|
| 1 敌人存活注册表 | `EnemyBase` 新增静态 `All`（含失活/已死），`Awake` 增量登记、`OnDestroy` 移除；`LevelDirector` 在进入关卡时 `RebuildRegistry()`，三处 `FindObjectsOfType<EnemyBase>(true)` 改为遍历注册表；`PlayerHealth` 濒死清场改读注册表 | 阶段1自检覆盖登记/失活保留/重建去重/销毁移除 |
| 2 层名集中化 | 新增 `Core/ProjectLayers.cs`：5 个层名常量 + `MaskOf` + `BeforeSceneLoad` 缺失层报错；替换 TimeSystem、SlashExecutor、NpcAgent.Core、EnemyBullet、PlayerProjectile、DebrisSpawner、SliceSpawner、AirborneGroundMarker、ChargeAimLine 的字面量；生成器常量指向 `ProjectLayers.ShootThrough` | 全仓无 `NameToLayer("字面量")` 残留 |
| 3 NpcAgent 生命周期 | `NpcAgent.Graph.OnDisable` 在退出图状态后调用 `UnsubscribeSenses()`；`OnDestroy` 改为 `protected override` 并调用 `base.OnDestroy()`（同时移出注册表） | 自检验证 OnEnable 订阅、OnDisable 退订、重新启用不重复、销毁干净 |
| 4 UI 配装命令化 | `PlayerLoadout.ApplyLoadout(character, weapon, accessories)` 单入口、单次重建；`LoadoutScreen` 不再逐个 `SetCharacter/SetWeapon/ClearAccessories/Equip`，只提交选择 | 自检验证去重、顺序、空值保持当前值、整体替换 |
| 5 回放事件隔离 | `SlashTraced/Shattered/SlashCast/ChargeCompleted/CutSeam/EnemyDied/BulletSlashed` 增加 `IsReplay`（默认 false）；`ReplayDirector` 重演时置 true；`LevelDirector`、`ReplayRecorder`、`NpcAgent` 听觉忽略回放事件；表现层照常播放 | 自检验证 `EnemyDied(IsReplay=true)` 不改计分/剩余数，真实击杀正常 |

**验证结果**：BatchVerify exit 0、0 条 `error CS`、0 条 `warning CS`；技能 21 / 关卡 10 / 角色 7 / 战役 93 / **阶段1 18** 全 PASS。日志 `reports/2026-12-02-stage1-final.txt`。

**设计口径**
- 注册表与 `FindObjectsOfType<EnemyBase>(true)` 语义对齐：失活、已死但未销毁的敌人仍在 `All` 中；场景加载时由 LevelDirector 重建，之后靠生命周期增量维护。
- `ProjectLayers` 缺失层只报错不抛异常，保持游戏可启动；碰撞/斩击/子弹穿射的缺失会以明确错误暴露。
- `ApplyLoadout` 传 `null` 角色/武器表示保持当前值；饰品总是整体替换（与旧 `ClearAccessories + Equip` 行为一致），只重建一次。
- `IsReplay` 是事件字段而不是全局开关：玩法系统必须显式忽略，表现系统无需改动。

**未验证**：Play Mode 下 50 敌人场景的实际帧耗对比；UI 配装界面的目视回归；回放中计分/成长的端到端表现（自检只验证事件层）。

---

## 10. 阶段 2 执行记录（2026-12-02，进行中）

| 项 | 状态 | 落地内容 | 验证 |
|---|---|---|---|
| 2-1 UI 独立 | **完成** | 新建 `Assets/Scripts/UI/Sword.UI.asmdef`（只引用 `Sword.Core`）；4 个 IMGUI 类及 `.meta` 迁出 Presentation，命名空间改 `Sword.UI`；`ReplayDirector` 不再直接调用 `ResultScreen`，改发 `ReplayFinished` 事件由 UI 订阅；Editor asmdef 增加 `Sword.UI` 引用 | 编译 0 error/0 warning；五套自检 21/10/7/93/18 全 PASS |
| 2-5 配置补全 | **完成** | `VFXConfig` 新增碎块爆发（增益/阻尼/角阻尼/子块力/白热强度）与切半飞行（阻尼/前向/时长/速度/重力/翻滚）参数；`ShatterVFX.Awake` 反向写入 Core 静态字段；删除重复的 `Mod_DeflectToProjectileModule.asset`；`SkillAssetGenerator` 补齐 `Mod_ChainBreakWave.asset` | 同上；VFXConfig 资产已回填默认值 |
| 2-3 关卡数据化 | **完成** | ① `CampaignEncounterProfile` 承载 26 敌；② 第一关与测试关几何/障碍固化为 `Assets/Prefabs/Levels/Campaign_{Arena,Test}_Layout.prefab`，生成器优先实例化；③ 两者登记 EditMap。**残余**：新增关卡仍需复制/编辑布局 Prefab + 档案 | 改敌坐标/墙坐标重建即生效并可恢复；两关重建无重复（26/4 敌，2/6 与 1/4 几何）；五套自检全 PASS |
| 2-4 SlashHook 注册表 | **完成（兼容层）** | 新增 `SlashHookRegistry`/`SlashHookInfo` + `SlashHookTable` 资产（5 条稳定 ID）；`ModuleBinding.hookId` 优先、旧资产回落枚举；`LoadoutResolver`/`SkillGraph`/`SkillGraphRuntime`/`SlashModule`/两个编辑器窗口改读注册表 | 编译 0/0；自检 27 条（含 hookId 兼容、端口、基类映射）；`SlashHookRegistry.asset` 5 条 |
| 2-2 表现代码下沉 | **第一切面完成** | 新增 `ShatterVisualServices`（Core 契约）+ `ShatterVisualFactory`（Presentation 实现）；碎块白热变体、子弹/投射物/切面材质创建移出 Core；`ShatterVFX.Awake` 注册 | Play Mode 材质工厂已注册；死亡切半生成 2 个 `SlicedHalfPiece`；编译 0/0。**残余**：Core 仍直接 `MeshRenderer/CreatePrimitive` 建对象 |

> 阶段 2 已完成：UI 独立、配置补全、两关内容/布局数据化、SlashHook 注册表（兼容层）、材质创建下沉。剩余可做的是 2-2 的“对象创建”下沉（MeshRenderer/CreatePrimitive）与新增关卡的编辑器工作流；都不影响当前运行。

---

## 11. 阶段 3 执行记录（2026-12-02，完成）

| 项 | 状态 | 落地 | 验证 |
|---|---|---|---|
| 3-1/3-2 架构门禁 | **完成** | `FrameworkGuardSelfTest`：Core asmdef 空引用、UI 只依赖 Core、Core 无 Presentation/UI/UnityEditor、timeScale 单点、EditMap 标题/assetRef/关键资产登记；并入 BatchVerify | 门禁 7/0；故意清理了 2 条 assetRef 为空的旧 EditMap 条目 |
| 3-3 配置校验 | **完成** | `ConfigValidator`：配装/角色目录、模块 hookId 与槽位类型、关卡场景/相机/重力、所有 CampaignGraph.Validate、关键资产 | 当前项目 0 问题（PASS） |
| 3-4 新建关卡向导 | **完成（代码）** | `NewLevelWizard`：创建 LevelConfig + EncounterProfile + 布局 Prefab 副本 + LevelCatalog + EditMap，不创建 .unity 场景 | 编译 0/0；未实际点向导生成新关卡 |
| 3-5 Core 输入/视角抽象 | **完成** | `IPlayerInput` + `IAimProjector`；PlayerController 去掉 `Input`/`Camera.main`；Presentation `UnityPlayerInput`/`CameraAimProjector` + `PlayerInputBootstrap` 场景后注入；LevelDirector/StreetAmbushIntro 的 R/N/E 也走接口 | 假输入 Play Mode 实测移动 6.85u、FakeAim 生效；自检全 PASS |
| 3-6 服务收口 | **完成** | `TimeSystem.Require`/`TryGet`；30+ 处 `Instance != null ? ... : Time.deltaTime` 改为 Require；缺时钟启动期明确报错 | 全量自检 PASS；运行场景无回归 |
| 3-7 反向调用事件化 | **完成** | `BeginGameplayRequested`/`ReplayFinished`/`MovementPlaneRequested`/`ForcedFlowRequested`/`NextLevelRequested`/`LoadoutApplyRequested`；LevelDirector/TimeSystem/PlayerController/PlayerLoadout 订阅，表现/UI 只发请求 | 编译 0/0；自检 PASS |
| 3-8 表现时钟 | **完成** | `TimeSystem.UnscaledDelta/VisualDelta` + `PresentationClock`；14 个表现文件的 `Time.deltaTime/unscaledDeltaTime` 统一替换 | 编译 0/0；自检 PASS |
| 3-9 UI 只读快照 | **完成** | `GameplaySnapshot` + `GameplaySnapshotService`；LevelDirector 构建，HUD/结算只读快照，不再直接读单例 | Play Mode 快照有效（3/3 层、4 敌、樱花刀、2 HP）；自检 PASS |
| 3-10 UI 请求事件 | **完成** | 配装/下一关/开始游戏改为事件请求；LoadoutScreen 不再直接写 PlayerLoadout | 编译 0/0；自检 PASS |

全量自检：技能 21 / 关卡 10 / 角色 7 / 战役 93 / 阶段1 27 / 架构门禁 7，全部 PASS；编译 0 error / 0 warning。

**阶段 3 残余**：`MovementPlane.SideView` 枚举分支仍保留（当前无场景使用）；`NewLevelWizard` 代码完成但未实际点击生成新关卡；`TimeSystem.Require` 缺时钟时返回 null + LogError（调用方会得到明确 NRE，而不是静默回退）；架构门禁只强制关键资产登记，不做全量 EditMap 扫描。

---

## 附录 A：关键证据索引

| 主题 | 文件 |
|---|---|
| 程序集边界 | `Assets/Scripts/Core/Sword.Core.asmdef`、`Presentation/Sword.Presentation.asmdef`、`Editor/Sword.Editor.asmdef` |
| 事件总线 | `Assets/Scripts/Core/EventBus.cs` |
| 时间系统 | `Assets/Scripts/Core/TimeSystem.cs:87,100,137,161` |
| Core 渲染越界 | `Core/Combat/SliceSpawner.cs:157,241-246,369-372`、`DebrisSpawner.cs:225`、`SlicedHalfPiece.cs:27`、`EnemyBullet.cs:55-57`、`PlayerProjectile.cs:62-64`、`CutDissolveStyle.cs:15` |
| Core 相机/输入 | `Core/PlayerController.cs:572`（另 `:116-134,241,429-440`） |
| 表现层反向调用 | `Presentation/LoadoutScreen.cs:224-231,260`、`ReplayDirector.cs:65,424` |
| 回放反向发布 | `Presentation/ReplayDirector.cs:314-350` |
| UI 位置 | `Presentation/{HUD_Proto,LoadoutScreen,MainMenuUI,ResultScreen}.cs` |
| 配置缺口 | `Core/Combat/DebrisSpawner.cs:17-30`、`SliceSpawner.cs:14-28`、`CutDissolveStyle.cs:15-56`、`Skills/WeaponConfig.cs:48,52` |
| 封闭钩子 | `Core/Skills/SlashModule.cs:11-32`、`ModuleBinding.cs:22`、`LoadoutResolver.cs:115`、`SkillGraphRuntime.cs:74` |
| 关卡硬编码 | `Editor/CampaignAssetGenerator.cs:684-712,829,1424-1429` |
| 热路径扫描 | `Core/Level/LevelDirector.cs:388-448`、`Core/PlayerHealth.cs:108,115` |
| 层名硬编码 | `Core/TimeSystem.cs:68,74,77-78`、`Core/Combat/SlashExecutor.cs:82-89`、`NpcAgent.Core.cs:26-32`、`EnemyBullet.cs:25` |
| 订阅生命周期 | `Core/Combat/NpcAgent.Senses.cs:239-269` |
| 验证断链 | `.opencode/commands/verify.md`、`tools/`（仅 3 个文件）、`AGENTS.md` |
| 二进制序列化 | `ProjectSettings/EditorSettings.asset:8` |
| EditMap 未登记 | `Assets/Data/EditMapCatalog.asset` 中无 `Assets/Data/AI` / `NpcArchetype` / `EnemyGraph` |

## 附录 B：分工与复核说明

- **子代理 1**：工作流/技能/MCP/验证通道盘点（31 次工具调用）。
- **子代理 2**：四层边界、事件总线、配置层、UI 层、时间语义审查（27 次工具调用）。
- **子代理 3**：单例、隐式查找、硬编码、具体内容特判、跨层直连、扩展点、订阅泄漏（28 次工具调用）。
- **主代理复核**：逐条抽查了 asmdef、`EventBus`、`TimeSystem`、`LevelDirector`、`SlashModule`、`LoadoutScreen`、`ReplayDirector`、`NpcAgent.Senses`、`CampaignAssetGenerator`、`EditorSettings`、`tools/`、`EditMapCatalog`，并纠正/限定了「场景装配无法静态确认」「HUD_Proto 可能未接线」等边界。

**本次审查没有验证的事项**：编译是否通过、Play Mode 行为、场景内组件装配、二进制资产内容、MCP 实际可用性。上述结论均为源码/文档级证据，需在阶段 0 的基线跑通后才能升级为「已验证」。
