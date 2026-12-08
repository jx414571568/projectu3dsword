# 02-ARCH · 技术架构文档（v1.0 · 对应 GDD 定稿）

> 架构铁律见 `CODELY.md`。本文档说明每个系统的具体设计。

## 1. 分层总览

```
┌─ 表现层 Presentation：渲染 / 动画 / 特效 / 音效 / UI（可整体替换）
│    ↑ 只通过 EventBus 订阅
├─ 核心逻辑层 Core：双时间轴 / 斩击几何 / 碎裂判定 / 回放 / 技能执行 / 关卡（视角无关）
│    ↑ 只读取数据
└─ 数据层 Data：SkillConfig / CharacterConfig / LevelConfig（纯 ScriptableObject 资产）
```

- Core 使用独立 Assembly（asmdef：`Sword.Core`），**禁止引用** Presentation、UnityEngine.UI、渲染相关命名空间。
- 目的：换视角、换渲染管线、升级碎裂表现时，核心逻辑零改动。

## 2. 技能系统（M2 落地：武器 / 饰品 / 斩切模块）

技能来源两个：**武器**（决定左右键的底子与斩切手感）与**饰品**（追加效果 / 改数值 / 改变武器的使用方式）。两者都是数据资产，运行时由 `LoadoutResolver` 合并成唯一真值 `ResolvedLoadout`，战斗系统只读它。

```
WeaponConfig（武器资产）
 ├─ leftAction / rightAction : SlashActionConfig   左右键底子（类型/伤害/距离曲线/蓄力/耗层）
 ├─ 斩切手感：dashSpeed（突进速度，0=瞬移）/ slashFlowRate（推进期间流速档）
 ├─ 顿帧三档：hitStopOnHit / OnKill / OnBreak（真实时间冻结秒数）
 ├─ 反弹规则：bounceAngle=45° / bounceFactor=0.8 / maxBounces=8
 ├─ 层数资源：maxLayers / layerRegenInterval
 ├─ trailColor（HDR 刀光颜色）
 └─ modules：武器自带模块槽绑定

AccessoryConfig（饰品资产）
 ├─ statMods : StatModifier[]     数值修改（Override / Add / Multiply，按装备顺序结算）
 └─ modules : ModuleBinding[]    模块绑定（槽位 + Replacer/Addon + 模块资产）

LoadoutResolver.Resolve(weapon, accessories, playerDefaults)
 └─► ResolvedLoadout（缓存于 PlayerLoadout）
      ├─ Left / Right : ResolvedAction（底子最终数值；同键同改）
      ├─ Get(StatKey)（武器域+角色域全部数值）
      └─ 5 × ModuleChain<T>（Replacers / Addons）
```

### 2.1 斩切模块化（槽位 + 保底）

一次斩击的生命周期拆成 5 个槽位（`SlashHook`），每个槽位两种绑定语义：

| 槽位 | 默认保底（槽空时的内置行为） |
|---|---|
| OnBulletHit | 斩碎子弹并穿透继续（不耗距离）；**宽容判定**：刀线从子弹旁擦过 bulletHitTolerance（SlashExecutor 可调，默认 0.35u）内仍算斩中——受击框大于视觉，只放大斩击命中不放大子弹物理碰撞 |
| OnEnemyHit | 结算伤害；未死→命中顿帧、击杀→击杀顿帧；穿透继续 |
| OnDestructibleHit | 结算伤害；击破→破墙顿帧+穿透；未破→入射角规则 |
| OnSolidHit | 入射角规则（&lt;阈值反弹 / 阈值~90°流斩 / 其余停止） |
| OnSlashEnd | 无（终点槽保底为空） |

- **Replacer**：非空时整体替换默认保底（如"斩碎子弹后反弹"替换"穿透"）
- **Addon**：永远在保底/替换之后追加（如"斩碎子弹化投射物"、"终点环形斩"）
- **子弹反弹双模式**（模块二选一或组合，蓝图拖装即选）：
  - **弹反**（BulletDeflectModule，Replacer）：敌弹不碎，沿刀线弹回并归属玩家方——保持原生子弹效果（伤害/外观/速度），命中敌人造成原生伤害，对玩家穿透无害（deflectSpeed=0 用原生速度）
  - **切碎发射自己的子弹**（DeflectToProjectileModule，Addon）：斩碎敌弹 + 发射玩家投射物（樱花刀自带此初始能力）
- 模块通过 `SlashContext` 的请求接口改写流程：`RequestBounce / RequestFlowSlide / RequestHitStop / StopSlash / DeferImpact`
- 槽位类型不匹配的绑定被 Resolver 静默过滤（容错）；模块资产存 `Assets/Data/Skills/Modules/`（⚠ 一个模块类一个文件——Unity MonoScript 映射要求类名=文件名）
- **武器自带初始能力**：WeaponConfig.modules 与饰品模块同规则（如樱花刀自带「斩碎子弹化樱花弹」）——武器=底子+专属初始能力，饰品=追加/替换
- **三层模块化全景**：行为（Action：左右键 actionType+参数，数据级）→ 逻辑（5 槽位模块，本节）→ 表现（刀光颜色/宽度/寿命/辉光，WeaponConfig 表现字段经 SlashTraced 事件携带、表现层消费）
- **保底哲学**：任何槽位空缺都不会"缺功能"——默认保底= GDD 定稿行为；武器/场景缺省时还有代码级默认武器（`WeaponConfig.CreateRuntimeDefault`，M1 灰盒手感），项目永远可玩

### 2.2 执行管线

```
蓄力（走 WorldDelta 的世界秒）→ ExecuteSlash(origin, dir, distance, loadout)
  → 只创建上下文/动作，**不预伤害、不预计算整条折线**（2026-12-01 按代码更正）
  → 沿动作过程逐段推进刀头（每段 = 速度 × ActionDelta），逐段查询并结算
  → 命中分发到对应槽位链（Replacer → 默认保底 → Addon）
  → 终点槽 OnSlashEnd（环形斩等）
  → SlashTraced 事件（刀光轨迹 + 武器刀光色）
  → 玩家沿刀线路径推进：dashSpeed>0 按真实时间 dash（镜头跟拍），=0 走高速动作（instantFallbackSpeed，不再一次瞬移）
```

- **dash 推进（2026-12-01 按代码更正）**：判定**不是**一次性完成，而是随刀头逐步查询——打破前墙会让同刀余程重新查询世界（连锁破墙）。玩家位移与刀头同步推进；期间行为=Slashing，流速=武器 slashFlowRate；顿帧/流斩起点前暂停推进
- **顿帧（打击感）**：`TimeSystem.RequestHitStop(duration, priority)`——真实时间冻结（timeScale 强制 0），三档优先级 Hit<Kill=Break；玩家输入/推进/流斩/运镜全部定格，同一帧多请求取更高优先级、同级取更长时间
- **回放规则（2026-12-01 按代码更正）**：顿帧**不重放**——它在录制期就是一段真实静止段，已经"烧"进位置轨道里；重放里再触发一次会造成双重冻结。回放只重发表现事件（刀光/碎裂/死亡），不重算战斗。运镜为正常跟随，无环绕。

### 2.3 数值键（StatKey）

斩击域（伤害/距离/蓄力/层数/突进/流速档/滑行）、顿帧域（三档秒数）、反弹域（角度/衰减/次数）、角色域（移速/转向/流速表）。武器域基础值来自 `WeaponConfig.GetBaseStat`；角色域基础值来自 PlayerController 序列化默认值（M3 CharacterConfig 落地后迁移）；饰品 `StatModifier` 按装备顺序叠加（Override/Add/Multiply）。左右键底子同键同改。

### 2.4 编辑器（SkillEditorWindow）

菜单 `Tools → SWORD 技能编辑器`：武器/饰品页签（资产列表 + 新建 + 结构化参数 + 模块槽绑定——下拉按槽位创建模块资产）+ 配装预览页签（武器+勾选饰品 → LoadoutResolver 真值表：最终数值带增减箭头、五槽模块链可视化、一键应用到场景 Player）。示例资产与 EditMap 登记一键生成：`Tools → SWORD 技能资产`。

## 3. 双时间轴管理器（TimeSystem · 本作心脏）

### 3.1 结构

- 全局单例 `TimeSystem`（Core 层），维护两个时钟：
  - `RealTime`：真实时间，恒速。
  - `GameTime`：`gameTime += realDelta × FlowRate`。
- `FlowRate` 每帧由玩家当前行为状态决定，从 `CharacterConfig.TimeFlowProfile` 读取：

| 行为状态 | 标准角色 FlowRate |
|---|---|
| Idle（静止，含转向） | 0.00 |
| Charging（蓄力中） | 0.10 |
| Moving（移动中） | 1.00 |

### 3.2 引擎落地

- `Time.timeScale = VisualFlowRate`（2026-12-01 按代码更正）：它与玩法 `FlowRate` 同源，但带 0.8s 表现减速斜坡；顿帧/暂停/载入走 `FreezeNow()` 立即定格，不走斜坡。敌人、物理、动画、粒子等世界之物跟随它。
- **玩家本体的移动、转身、重力、蓄力走 `WorldDelta`（= unscaled × FlowRate），时停中凝固**（2026-12-01 按代码更正；旧文本写的「unscaled 驱动」是早期设计）。输入读取、相机、UI 走 unscaled；斩击/流斩的**动作过程**走 `ActionDelta`；回放录制只累计 `ReplayDelta`。
- 斩击层数充能：`GameTime`/`WorldDelta` 累计器按游戏时间回层（当前档位数值见 `Standard-Level-Arena`，本节 0.5s 为旧基线）。
- **碎块悬浮齐爆零特殊代码**：0.00x 下物理引擎不步进，飞行碎块天然冻结；流速恢复瞬间齐爆。
- ⚠ 技术注意：`timeScale = 0` 时 FixedUpdate 停止、scaled 粒子/音频冻结——这正是要的效果，但 UI 与音频闷化必须走 unscaled 通道，由表现层订阅 `OnFlowRateChanged` 处理。

## 4. 斩击几何模块（Combat · Core 纯数学，可单元测试）

### 4.1 出刀

- 瞬时扫掠判定（射线，可反弹链）。判定与结算在出刀瞬间一次性完成。
- 距离 = 蓄力值（武器 `SlashActionConfig.chargeCurve`：轻点 450 → 满蓄 0.15s 达 800，曲线可调参）。
- 出刀不推进 GameTime（消耗游戏时间 0）。
- 玩家位移表现由武器 `dashSpeed` 决定：0=瞬移（刀快过时间的极限）；>0=沿刀线路径以真实时间突进（镜头跟拍），行为=Slashing、流速=武器 slashFlowRate。

### 4.2 命中判定（定稿）

- **入射角** = 斩击线与目标表面**法线**的夹角（光学定义，已定稿）。
- `< 45°` → **反弹**：出射向量 = 镜面反射（`Vector3.Reflect`）；剩余距离 × 0.8；从新方向继续扫掠（连锁，直到距离耗尽或离开可反弹面）。参数（阈值/衰减/次数上限）武器可配，饰品可改。
- `45°~90°` → **流斩**：沿表面切线方向生成滑行路径，逐段消耗剩余距离。
- 全部为 Core 纯几何计算（`BounceRule`），不依赖场景与渲染，**可写编辑器内单元测试**验证反射数学（`Tools → SWORD 技能系统自检` 已覆盖）。
- 命中后的行为走 §2.1 模块槽：默认保底即上述规则；饰品模块可替换（如砍碎子弹/墙壁也触发反弹）或追加（终点环形斩、斩碎子弹化投射物）。

### 4.3 流斩状态机（定稿）

```
流斩中（持续消耗剩余距离）
 ├─ 玩家按左键 → 开新刀：消耗 1 层，当前剩余距离作废，立即进入新斩击
 ├─ 路径被内凹角阻断（死角） → 自动停止
 └─ 剩余距离耗尽 → 自然停止
```

## 5. 回放系统（输入重演 + 剪辑管线 · 定稿）

### 5.1 记录（InputRecorder）

录制序列：`(realTimestamp, behaviorState, input)` —— 行为状态（静止/蓄力/移动）+ 该帧输入（按键、转向、移动向量、出刀事件）。

### 5.2 剪辑（ReplayBuilder）

**2026-12-01 按代码更正**：录制时钟不是原始真实时间，而是 `ReplayDelta` 的累计值（平时 = `WorldDelta`，斩击动作活跃时 = `ActionDelta`，两者不相加）。因此「静止段」与「蓄力段」的压缩是**时间轴本身产生的**，不需要事后剪：

```
静止段（FlowRate=0）→ 时钟不前进，不产生采样
蓄力段（0.1x）      → 按 0.1x 累计，等价 10 倍速
移动段（1.0x）      → 原速
出刀（ActionDelta）  → 按真实时间完整记录
```

当前 `ReplayRecorder` 固定 `UsesResolvedClock = true`，`ReplayBuilder.Build` 走单段 1x 早退分支（`ReplayBuilder.cs:33-36`）；基于行为码的跳剪/倍速分支（`ReplayBuilder.cs:40-53`）**目前是死代码**，`BehaviorTimes` 录了但未被消费。若以后要恢复分段变速，改的是这一处开关，不是重写录制。

### 5.3 触发与重演（ReplayPlayer）

- 触发：Core 发布 `LevelComplete` → 状态切 `Replay` → 自动播放。**只有通关（全灭）触发**；失败只进 `Ended`，`R` 是重试不是回放；当前没有手动回放入口。
- **长命/短命两种载体（2026-12-01 按代码更正）**：不是"不再使用幽灵"。Start 时已存在的玩家/敌人/可破坏物用**真实实例**重演（死亡实体保留实例不销毁，窗口内激活 + 轨道插值，逻辑停用）；碎块/子弹/切半等短命物体走 `RegisterDynamic(ghostReplay:true)`，用**纯视觉幽灵**重演、绝不参与物理。
- **时间轴**：回放播放时钟用 `Time.unscaledDeltaTime` 累加，再映射回录制轴（`ReplayDelta` 轴）；位姿按样本时间戳二分插值。斩击推进窗口由 `SlashExecutor` 发布 `SlashDashWindow` 权威事件。
- **冲击延迟到达（2026-11-15）**：命中演出（碎裂/死亡事件/顿帧/终点槽）由 SlashExecutor 推迟到刀头路过命中点时触发——直播与回放中特效都与角色同步到达；游戏结算（伤害/穿透/反弹几何）仍即刻完成。回放实测同步误差 ≈0.5u。
- **位姿采样（2026-11-15）**：按帧采样 + 每样本显式时间戳（≥1/60s 一次），重演按时间戳二分插值（旧 30Hz 节拍器在长帧内补发样本会导致轨道时间轴漂移，已废弃）。
- **顿帧烧录**：击杀/破墙顿帧以「录制期内真实的静止段」原样保留在位置轨道中（不重触发——重触发会双重冻结）。回放全程常速（无时停滤镜/慢镜重放）。
- **镜头走正式跟随**：回放与战斗共用 CameraRig 正常跟随运镜（锁旋转+受限缓动+边界钳制），无环绕。

### 5.4 ⚠ 风险：物理确定性

引擎物理非确定性可能导致重演漂移（同输入不同结果）。缓解方案（M3 时选型）：
- 首选：物理实体按 30Hz 关键帧录制 + 输入重演插值混合（表现几乎无差，成本中）；
- 备选：固定步长确定性物理（成本高，不推荐首版）。

## 6. 碎裂系统

- 首版方案：**预切割**——可破坏物拆成碎块组模型；斩击致死时整体碎块化 + 径向爆开力 + 霓虹余烬粒子 + 音效。
- 接口：`IDestructible { float Durability; void Shatter(Vector3 impactPoint, Vector3 direction); }`
- 表现层 `ShatterVFX` 订阅 `OnShattered`；碎块进对象池，N 秒后淡出回收。
- 后期升级：运行时 Voronoi 网格切割（接口不变替换实现）。

## 7. 关卡与视角档案

```
LevelConfig
 ├─ SceneReference        场景引用（scenePath 字符串——SceneAsset 是编辑器类型，运行时按路径加载）
 ├─ CameraProfile         相机档案：TopDown(俯视) / SideView(平视侧视) + offset/FOV/正交
 ├─ GravityProfile        重力档案：开关 + 方向与强度
 └─ SpawnPoint            出生点（+朝向）
```

📐 每关固定一种相机档案，不做运行时无缝视角切换。
📐 Core 不读 CameraProfile——它只认「抽象移动指令」（MovementPlane：TopDown/SideView）；由 Presentation（CameraProfileApplier）根据档案把玩家输入映射成对应平面/立面的方向指令。

**2026-11-17 落地现状（M4）**：数据资产 `Assets/Data/Levels/`（档案×4 + 关卡配置×2 + LevelCatalog）；
每关场景 LevelDirector 持 config+catalog（LevelAssetGenerator 接线）；场景从母版复制法生成（Demo_Level02 由
Demo_Level01 复制重建——平视平台布局，母版永不打开）；重力关玩家走 CC 重力积分（真实时间——玩家免于世界时间，
时停中下落照常；防穿透三保险：帧长钳制/终端速度/≤0.5u 子步+越界自救）；推进进度 LevelFlow 持久化
（PlayerPrefs SWORD.Level.Progress，通关解锁下一关）；两场景已注册 Build Settings。

## 8. 事件总线

- 轻量静态 `EventBus`：`Publish<T>(T evt)` / `Subscribe<T>(Action<T>)`（Core 层定义）。
- 关键事件：`OnFlowRateChanged` / `OnSlashLayerRegen` / `OnSkillResolved` / `OnShattered` / `OnLevelComplete`。
- 规则：Core 只发布；Presentation 只订阅；禁止 Presentation 持有 Core 的可写引用。

## 9. 编辑器工具（EditMapWindow + SkillBlueprintWindow + SkillEditorWindow + CharacterEditorWindow）

- **SkillBlueprintWindow**（`Tools → SWORD 武器蓝图编辑器`，2026-11-15 落地）——节点画布式可视化编辑：
  - 左列 5 个斩切槽位节点（含默认保底说明与 Replacer/Addon 计数，兼容槽位拖放时高亮）
  - 模块节点：拖到槽位绑定/换槽（类型校验，不匹配拒绝）、同槽纵向排序=执行链序、R/A 一键切换 Replacer/Addon、× 删除
  - Replacer 实线（青）/ Addon 虚线（橙）贝塞尔连线；双击节点 ping 资产
  - 右侧参数 Inspector：选中模块直接改资产参数；未选中时编辑目标（武器/饰品）本体参数
  - 顶部：编辑目标切换（武器/饰品）、＋新建模块（按槽位类型下拉）、配装应用（武器+勾选饰品 → 场景 Player + PlayerPrefs 持久化）
  - 画布：滚轮缩放（鼠标中心）、右键/Ctrl+左键平移、网格背景；节点位置按「目标+模块」存 EditorPrefs
- SkillEditorWindow（`Tools → SWORD 技能编辑器`）：列表+Inspector 式编辑（武器/饰品/配装预览三页签），适合快速调参；蓝图编辑器适合组装模块链
- **开局配装**（2026-11-15 落地）：场景载入 → LevelDirector.Preparing（世界冻结，时停主题一致）→ LoadoutScreen（武器列表+饰品勾选，槽位上限来自 PlayerLoadout）→ 出击 = 应用配装 + PlayerPrefs 持久化（SWORD.Loadout.Weapon/Accessories）+ BeginGameplay（计时从出击起算）。R 重载自动预选上次配装。可选内容索引 = `Assets/Data/LoadoutCatalog.asset`（生成器扫描 Weapons/Accessories 文件夹自动填充）
- **CharacterEditorWindow**（`Tools → SWORD 角色编辑器`，2026-11-17 落地）：左侧角色列表 + 右侧流速表/
  角色域参数/皮肤槽编辑（保存即资产 CharacterConfig）；流速表差异 = 角色灵魂，数据驱动零代码调角色
- 本质是对数据资产的编辑 UI，保存即资产，运行时直接读取 → **零代码调整技能与角色手感**。

### 9.1 EditMapWindow · 编辑地图（已落地 · 配套全项目强制规则）

- 菜单 `Tools → SWORD 编辑地图`；登记表 = `Assets/Data/EditMapCatalog.asset`（ScriptableObject，Inspector 直接增改，无需写代码）。
- 按模块分类（双时间轴 / 战斗斩击 / 玩家 / 敌人 / 碎裂特效 / 关卡相机 / 回放 / UI / 框架 / 美术文档）列出全部已登记内容；每条目 = 名称 + 说明 + 编辑接口提示 + 一键定位：
  - **Asset** → Project 窗口 ping 高亮（材质、贴图、脚本、数据资产…）；
  - **SceneObject** → 自动打开所属场景并选中对象（组件 Inspector 参数即编辑接口）；
  - **Document** → 系统默认程序打开对应文档。
- **强制规则（CODELY.md 核心架构原则 6「编辑可达性」）**：一切新内容（系统 / 资产 / 场景对象 / 文档）落地时必须同步登记 EditMap，未登记 = 交付未完成。

## 10. 待回填项

- Tuanjie 具体版本号、渲染管线选型、构建命令 → 建项目时确定后回填 `CODELY.md`。
