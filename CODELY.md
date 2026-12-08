# CODELY.md — 项目协作宪法

> 本文件是 Codely CLI 每次会话优先阅读的项目规范。架构、约定、命令发生变更时**必须同步更新本文件**。

## 项目概况

- **开发代号**：SWORD（暂名，可改）
- **类型**：小体量、关卡制动作游戏
- **题材**：双时间轴（时停）；回放；斩击使障碍物碎裂爆开为核心表现效果
- **风格**：极简三色「Superhot 体系」（2026-11-17 定向：白色极简环境 + 红色敌人 + 黑色玩家/道具；碎裂方块爆散与该体系天然自洽——白物碎白块、红人碎红块）。旧方向「赛博废土霓虹×锈蚀」已废弃；时停界膜保留青色六边形网格特效
- **一句话**：掌握双时间之力的剑客——你不动，世界不动；你出刀，快过时间。

## 技术栈

- 引擎：**Tuanjie（团结引擎）`2022.3.62t18`**（LTS，安装于 `C:\Program Files\Tuanjie\Hub\Editor`）
- 语言：C#
- 渲染管线：**URP**（Universal Render Pipeline，已随模板就位；时停表现走 **TimeStopFisheye 全屏 RendererFeature**：中心 80% 原视野原色，边缘 20% 荧光青灰底 + 鱼眼凸变拉伸，注入 BeforeRenderingPostProcessing 让荧光被 Bloom 拾取成辉光；强度由 FlowFilterController 经全局参数 `_TimeStopIntensity` 驱动，美术参数在 `Assets/Art/Materials/TimeStopFisheye.mat`）
- 目标平台：PC 优先
- 视角策略：**3D 场景 + 俯视角**（2026-11-21 用户定稿：删除横板/平视关卡，只保留俯视角规则；不再做重力平台关）
- 项目路径：`D:\CODE\sword`
- Codely Bridge：`cn.tuanjie.codely.bridge 1.0.92` 已加入 Packages

## 核心架构原则（不可违反）

1. **数据驱动**：技能 / 角色 / 关卡全部是数据资产（ScriptableObject），代码只写通用逻辑，不为具体技能写死代码。
2. **三层分离**：数据层（Data）→ 核心逻辑层（Core）→ 表现层（Presentation）。Core 禁止引用 Presentation；Presentation 只能通过事件总线订阅 Core，禁止反向调用。
3. **视角无关**：Core 中的移动 / 判定使用抽象的方向输入，不假设相机角度与世界坐标轴的对应关系（当前只有俯视角；保留抽象是为了不再把相机角度写进 Core）。
4. **双时间轴纪律**（2026-12-01 按实况修正）：真实时间恒流（unscaled），用于输入采样、UI、暂停/载入判定。游戏时间 `WorldDelta = unscaled × FlowRate`，`FlowRate` 由玩家行为状态决定，三档取自角色/饰品配置（`StatKey.IdleFlowRate / ChargingFlowRate / MovingFlowRate / SlashFlowRate`），默认 静止 0.00x / 蓄力 0.10x / 移动 1.00x；有移动意图即按移动档推进（顶墙也算）。**玩家本体的移动、转身、重力、蓄力走 WorldDelta**（输入读取仍为实时）；斩击与流斩的技能过程走 `ActionDelta`；层数回充走游戏时间。一切世界之物走 scaled time（`Time.timeScale = VisualFlowRate`，与 FlowRate 同源但带 0.8s 表现减速斜坡；顿帧/暂停/载入立即定格，不走斜坡）；**但玩法主体（AI 敌人移动、敌我子弹弹道）必须严格跟 `FlowRate`，不许等斜坡**——NavMeshAgent 按 `flow/timeScale` 补偿速度、`WorldDelta=0` 的当帧主动刹车，刚体弹用 `GameplayBody` + `FlowRateChanged` 同帧归零（2026-12-01 用户报「停下后敌人还会动一点」后修正）。回放录制只累计 `ReplayDelta`（平时 = WorldDelta，技能活跃 = ActionDelta，两者不相加），顿帧时三个 delta 同时归零。禁止任何模块绕过 TimeSystem 自行定义时间语义。
5. **付费红线**：付费内容（皮肤）只能是表现层资源，绝不触碰数值与玩法逻辑。
6. **编辑可达性**（2026-11-15 强制）：项目内一切内容（系统、资产、场景对象、文档）必须有**唯一明确**的「编辑位置」（固定资产路径 / 场景内对象 / 文档路径）或「编辑接口」（Inspector 参数、可替换槽位、数据资产字段），并登记进**编辑地图**（登记表 `Assets/Data/EditMapCatalog.asset`；Unity 菜单 `Tools → SWORD 编辑地图` 按模块分类可视化导航、点击直达）。新内容落地未登记 EditMap = 交付未完成；同一对象禁止重复挂载同类型组件（保证编辑位置唯一）。
7. **单一实现栈**（2026-12-01 定向）：实现只保留 `Assets/Scripts`（`Sword.Core` / `Sword.Presentation` / `Sword.Editor`）一套。原并行骨架 `Assets/SwordFramework`（`Sword.Framework.*`）已整体删除，其四层关卡资产、`CompiledLoadout`、`AuthoringCampaignRunner`、独立敌人 AI 图等概念**不得再引入**。战斗判定、时间语义、数据资产、编辑器入口以本文件与 `docs/framework/` 现存文档为唯一依据。

## 目录约定（Assets 下）

```
Assets/
├── Art/               # 美术资源（模型/贴图/动画/特效）
├── Audio/             # 音频
├── Data/              # 数据资产（含 EditMapCatalog.asset 编辑地图登记表：全部内容的编辑位置/接口索引）
│   ├── Weapons/       #   武器资产 WeaponConfig（左右键底子/斩切手感 dashSpeed/顿帧三档/反弹规则/模块槽）
│   ├── Accessories/   #   饰品资产 AccessoryConfig（数值修改器 statMods + 模块绑定 modules）
│   ├── SkillGraphs/   #   技能图 SkillGraph（每把武器一张，节点才是斩击伤害/距离的实际权威来源）
│   ├── Skills/
│   │   └── Modules/   #   斩切模块资产（5 槽位 × Replacer/Addon；槽空=内置默认保底行为）
│   ├── Characters/    #   角色与皮肤配置 CharacterConfig（MoveSpeed/TurnSpeed/三档流速/皮肤）
│   ├── Levels/        #   关卡配置 LevelConfig（含相机档案 CameraProfile、重力档案 GravityProfile）
│   ├── Campaign/      #   战役图 CampaignGraph 与 CampaignAssetDirectory
│   └── VFX/           #   战斗特效参数 VFXConfig（三色板/震屏分级/Bloom/碎块池/时停冲击）
├── Prefabs/
├── Scenes/
│   └── Levels/        # 关卡场景，一关一个场景
├── Plugins/
└── Scripts/
    ├── Core/          # 核心逻辑：TimeSystem / Combat / Skills（武器饰品解析）/ Replay / Level（独立 asmdef：Sword.Core）
    ├── Presentation/   # 表现：碎裂特效、HUD、动画桥接、流速滤镜
    ├── Editor/        # 编辑器扩展：SkillEditorWindow / SkillAssetGenerator / EditMapWindow（Editor-only asmdef）
    └── UI/
```

（目录骨架在 M1 开工时随首批代码落地）

## 命名规范

- 类名 / 方法名：PascalCase；私有字段：camelCase
- 事件：`On` + 名词 + 过去式（`OnSkillCast`、`OnShattered`、`OnFlowRateChanged`）
- 数据资产类以 `Config` 结尾（`SkillConfig`、`ChargeSlashActionConfig`）
- 接口以 `I` 开头（`IDestructible`）

## 常用命令（tuanjie-cli）

- 打开项目：`tuanjie.exe open 'D:\CODE\sword'`
- 环境/编辑器诊断：`tuanjie.exe doctor` / `tuanjie.exe status`
- 编辑器日志检索：`tuanjie.exe logs --grep <关键词>`
- 运行 / 构建 / 测试（batchmode）：`tuanjie.exe run` / `tuanjie.exe build` / `tuanjie.exe test`
- Bridge 包管理：`tuanjie.exe bridge install --project-path 'D:\CODE\sword'`
- ⚠ Hub 服务操作（projects create 等）前需确认 Tuanjie Hub 应用在运行：`tuanjie.exe hub health`（端口 39000；Hub 未运行时需启动 `C:\Program Files\Tuanjie Hub\Tuanjie Hub.exe`）

## AI 协作工具链（OpenCode，2026-11-20 起）

- 会话入口：`AGENTS.md`（每次自动加载）→ 铁律细节在 `docs/engine-pitfalls.zh-CN.md`
- 斜杠命令：`.opencode/commands/` —— /verify 静态验证 · /compile 编译验证 · /review 保守审查 · /acceptance 编辑器验收清单
- MCP：TJGenerators（协议已通，需 /mcps 登录授权）/ AssetStore、codely-aicanvas（当前 403 待服务端/凭据解决），配置在 `.opencode/opencode.json`；扣积分操作先报价确认（行为纪律）
- 版本基线：git 仓库（`.gitattributes` 全文件 `-text` 逐字节保真），取代手工 zip 备份；AI 交付改动前先提交工作树

## 文档地图

| 文档 | 内容 |
|---|---|
| `docs/01-GDD.md` | 游戏设计文档 v1.0（玩法规则、系统规格，机制已定稿） |
| `docs/02-ARCH.md` | 技术架构 v1.0（分层、数据结构、系统设计、风险） |
| `docs/03-ROADMAP.md` | 里程碑路线图与任务清单 |
| `docs/04-AI-Obstacle-Params.md` | AI 与障碍物参数设计（记录稿）：敌人扇形视野/听觉/呼叫/智能避障/类型参数；障碍物六开关（可斩/可炸/可看穿/可穿射/可击退/可穿过）+ 生命值、击退动量与碎裂 |
| `docs/art-specs/README.md` | 美术规格体系（编号规则、状态流转、全局硬约束、规格模板；AI 生成优先、双向用途） |
| `docs/art-specs/CHAR-001.md` | 首个角色规格「凛 RIN」：3D 风格化低模+霓虹 · 生成 prompt + 外观锚点 + 导入验收 checklist |
| `docs/art-specs/VFX-001.md` | 斩击与碎裂特效规格：三色板（白热/红敌/白物）、切割闪光、一分为二（原模型切分 + 断面材质）、验收清单 |
| `docs/art-specs/VFX-002.md` | 时停界膜规格：标准档参数表、进入脉冲、简化档/标准档决策记录、验收清单 |
| `docs/engine-pitfalls.zh-CN.md` | 引擎坑与协作铁律（实战蒸馏；AI/开发者动手前必读） |
| `AGENTS.md` | OpenCode 会话入口（每次自动加载：铁律摘要、验证通道、斜杠命令、MCP） |
