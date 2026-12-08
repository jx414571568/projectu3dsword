# 04 · AI 与障碍物参数设计（记录稿）

> 状态：**仅记录，未实现、未定稿**（2026-11-26）。本文只固化需求与参数草案，不构成开发承诺；数值全部为占位默认值，供讨论时直接改。
> 归属：参数进数据层（ScriptableObject），判定在 Core，表现层只订阅事件；不得把感知/障碍语义写进表现层。

## 0. 一句话

敌人靠「看（扇形视野）／听（听觉半径）／叫（呼叫同伴）」感知玩家，按类型走不同的行为与攻击；障碍物不再是一个笼统的「墙」，而是**六个互相独立的能力开关**。

## 1. 设计原则

1. **感知与障碍解耦**：视野、射击、移动、击退、斩击、爆炸是六条独立通道。现状是单一 `obstacleMask` 一刀切（见 §3.6），必须拆开，否则「烟雾挡视野但能穿」「铁丝网挡人不挡弹」都无法表达。
2. **一切参数进资产**：敌人类型、障碍物类型都是数据资产；场景实例只做少量覆盖，不写死行为。
3. **感知走游戏时间**：时停中敌人凝固、不扫描、不听不看；感知节流也按游戏时间计。
4. **可读性优先**：扇形视野 + 明确听觉半径 + 呼叫提示，让玩家能复盘「我为什么被发现」。隐藏规则（无提示的真实视野、无上限呼叫链）一律不做。
5. **能看见 ≠ 能打到**：视觉、听觉只产出「目标位置/警觉度」，不直接产出伤害；攻击仍由行为图状态执行。

## 2. 敌人 AI

### 2.1 感知三通道

#### 2.1.1 视觉（扇形）

| 参数 | 含义 | 占位默认 | 备注 |
|---|---|---|---|
| `visionRange` | 视野距离（米，水平面） | 8 | 俯视项目只在 XZ 平面判角 |
| `visionAngle` | 视野总角度（°） | 90 | 半角 45°；狙击手可收窄到 30° |
| `eyeHeight` | 视点高度（米） | 0.9 | 遮挡射线起点；俯视下影响不大但要统一 |
| `detectTime` | 连续看见多久才锁定（秒，游戏时间） | 0.2 | 0 = 瞬间发现；给玩家 0.2s 反应窗 |
| `loseSightGrace` | 失去视线后保持警觉的宽限（秒） | 2.0 | 超时回 Investigate/Patrol |
| `nearSenseRadius` | 近身全向感知半径（米，360°） | 1.5 | 背后贴脸也会被发现；可设 0 关闭 |
| `visionOcclusion` | 是否被障碍遮挡 | 是 | 只对 `可看穿 = false` 的障碍做遮挡判定 |
| `senseInterval` | 感知扫描节流（秒，游戏时间） | 0.1 | 避免每帧全量扇扫/射线 |

- **判定顺序**：先扇形角度过滤（便宜）→ 再对候选做遮挡射线（贵）→ 累计 `detectTime` 才升级为 Alert。
- **状态输出**：`Unaware`（未察觉）→ `Suspicious`（看见但未锁定/听到动静）→ `Alert`（锁定）。视觉是唯一能直接升到 `Alert` 的通道。
- **与行为图的接口**：建议给 `EnemyGraph` 增加条件 `SeesTarget` / `LostTarget`（或经 `EnemyNodeScript` 桥接），行为图据此在 Patrol / Investigate / Combat 间转换；现有条件只有 Always / DistanceLess / DistanceGreater / Elapsed / HpBelow / Script。

#### 2.1.2 听觉

| 参数 | 含义 | 占位默认 | 备注 |
|---|---|---|---|
| `hearingRadius` | 听觉半径（米） | 6 | 与视野相互独立 |
| `hearingSensitivity` | 可听见的响度阈值（0~1） | 0.3 | 只处理 `loudness ≥ 阈值` 的声音 |
| `soundAttenuation` | 声音穿墙衰减（可选，按障碍配置） | 不做（穿墙不衰减） | 首版建议简化：声音无视墙体，避免玩家读不懂 |

- **声音事件**（由表现/玩法层发布，Core 消费）：

| 来源 | `loudness` | 说明 |
|---|---|---|
| 玩家脚步 | 0.3（每 0.4s 一次） | 时停中玩家静止 → 不产生脚步 → 天然静音 |
| 玩家斩击 | 1.0 | 挥空也算 |
| 子弹撞击/跳弹 | 0.5 | 可引导敌人看向弹着点 |
| 爆炸 | 1.0 | 半径可额外放大 |
| 敌人呼叫 | 1.0（仅同类可听） | 见 §2.1.3 |

- **听觉只给位置，不给身份与朝向**：听到声音的敌人前往**声源点**（Investigate），不会直接进入 Alert 并获得玩家实时位置。
- 时停（0.00x）中不产生、不处理声音事件——与「你不动，世界不动」自洽。

#### 2.1.3 呼叫（呼叫同伴）

| 参数 | 含义 | 占位默认 | 备注 |
|---|---|---|---|
| `canBeCalled` | 能否被呼叫（按敌人类型） | true | 狙击手/精英/Boss 建议 false |
| `callRadius` | 呼叫半径（米） | 10 | 只通知半径内、且 `canBeCalled = true` 的同类 |
| `callCooldown` | 同一敌人的呼叫冷却（秒） | 3 | 防刷屏 |
| `callChainDepth` | 呼叫传播深度 | 1 | 只有直接听到呼叫的可再呼一次；防全图雪崩 |
| `callPayload` | 呼叫内容 | 目标最后已知位置 + 威胁等级 | **不共享实时位置** |

- 呼叫是**一次事件**，不是每帧广播；被呼叫者进入 `Investigate`（前往最后已知位置），不会瞬间获得玩家坐标。
- 呼叫是否有音画提示（敌人喊声/图标）：表现层订阅事件，建议有，保证可读性。

### 2.2 类型化行为

- **行为模式 = 状态图**：沿用现有 `EnemyGraph`（Wait / Chase / Melee / Shoot / Script 五种动作 + 条件转换），类型差异 = 默认状态图 + 参数，不新写一套 AI 代码。
- 通用状态集（记录，不强制）：`Idle/Patrol` → `Investigate` → `Combat`（追击/保持距离）→ `Attack` → `Reposition`（换位/找掩体）→ `Flee`（可选）。
- **类型参数表**（示例，数值未定）：

| 类型 | HP | 移速 | 视野 距/角 | 听觉 | 可被呼叫 | 攻击方式 | 行为要点 |
|---|---|---|---|---|---|---|---|
| 近战兵 | 2 | 3.6 | 8 / 90° | 6 | ✔ | 近战 | 直线逼近，贴身后摇 |
| 枪手 | 2 | 3.0 | 10 / 90° | 6 | ✔ | 单发弹 | 保持 5~7m，被逼近换位 |
| 狙击手 | 1 | 2.0 | 18 / 30° | 4 | ✘ | 蓄力狙击（预警线） | 超远距离，近身即撤 |
| 重装 | 6 | 2.2 | 7 / 120° | 5 | ✔ | 近战横扫 | 抗击退，慢速压迫 |
| 无人机 | 1 | 4.5 | 12 / 120° | 8 | ✔ | 点射 | 悬浮，可越过矮障碍（待定） |

- **HP**：沿用 `EnemyBase.maxHp`（当前默认 2）；类型表只决定资产值。
- **攻击参数**：现有 `EnemyStateNode` 已有 `damage / range / windup / interval / projectileSpeed / projectileLifetime / requireLineOfSight`，可直接作为攻击配置复用；新增攻击方式（蓄力狙击、自爆、散射）时先加字段，再加动作分支。
- **攻击方式枚举（待定范围）**：`Melee` / `Shoot`（直线弹）/ `Burst`（连发）/ `Snipe`（蓄力 + 预警线）/ `Explode`（自爆）/ 其他后置。

### 2.3 智能避障

| 参数 | 含义 | 占位默认 |
|---|---|---|
| `bodyRadius` | 碰撞半径 | 0.4 |
| `avoidanceProbeDistance` | 前向探测距离 | 0.6 |
| `repathInterval` | 重新寻路间隔（秒） | 0.3 |
| `stuckTimeout` | 卡住判定时间（秒） | 0.8 |
| `stuckRecovery` | 卡住后的脱困方式 | 侧移/重置路径（待定） |
| `arriveRadius` | 到达判定半径 | 0.5 |
| `separationRadius` | 同伴分离半径（防叠在一起） | 0.6 |

- **行为规则**：
  1. 路径只算到「最后已知位置」，不追实时坐标；
  2. 到达后原地做扇形搜索，搜到 → Combat，超时 → 回 Patrol；
  3. 被不可穿过的障碍挡住 → 绕行；绕行超过 `stuckTimeout` → 触发脱困，禁止原地抖动。
- **方案选型（待定，记录候选）**：
  - A. **NavMesh**（推荐）：静态烘焙 + `NavMeshObstacle` 支持可推动/可破坏障碍；需引入 `com.unity.ai.navigation`。
  - B. 网格/流场 A*：可控性强、成本高，适合大量同图敌人。
  - C. 现状「直移 + `OverlapSphere` 探测」：仅灰盒可用，无法绕复杂障碍。
- 障碍参与导航的规则：只有 `阻挡移动 = true` 的障碍才进导航障碍/不可走区域；`可穿过 = true`（如烟雾）不参与。

## 3. 障碍物

### 3.1 六个独立开关（核心）

> 读法：每个开关独立生效，互不推导。「能看穿」不代表「能穿射」，「能穿射」不代表「能走过」。

| 开关 | 语义 | 默认 | 影响的系统 | 典型例子 |
|---|---|---|---|---|
| `可被斩击` slasheable | 斩击线是否命中并结算伤害 | true | SlashExecutor 命中分发 | 玻璃、木箱；钢板可设 false |
| `可被炸碎` explodable | 爆炸伤害是否结算，HP 归零时炸成多块 | true | 爆炸伤害源 + 碎裂 | 木箱、砖墙；铁丝网 false |
| `可看穿` blocksVision=false | 是否阻挡**敌人视野**（以及后续玩家视线） | false（不挡） | 视觉遮挡射线 | 烟雾 true；玻璃 false |
| `可透过射击` blocksShots=false | 子弹/投射物是否穿过 | false（可穿过） | 子弹碰撞/伤害判定 | 铁丝网、烟雾、半人高桌子 |
| `可被击退` knockbackable | 只能由**子弹与爆炸**推动；斩击不推 | true | 击退冲量结算 | 木箱 true；砖墙/钢板 false |
| `可被穿过` blocksMovement=false | 是否阻挡移动与导航 | false（不挡） | 角色移动 / NavMesh | 烟雾 true；砖墙 false |

- **必须拆开的原因**：现状 `EnemyGraphAgent.obstacleMask` 同时用于视线遮挡（`ClearSight`）和移动阻挡（`Blocked`），`EnemyBullet` 撞到任何碰撞体一律消散——三件事绑死在一条通道上。
- **落地建议**：物理层可保留粗分类 layer（Obstacle / Smoke / ProjectilePassable…），但语义判定以障碍物组件上的查询接口为准（见 §3.5），避免 layer 组合爆炸。

### 3.2 组合矩阵（示例，数值未定）

| 障碍 | 可被斩击 | 可被炸碎 | 阻挡视野 | 阻挡射击 | 可被击退 | 阻挡移动 |
|---|---|---|---|---|---|---|
| 砖墙 | ✔ | ✔ | ✔ | ✔ | ✘ | ✔ |
| 木箱 | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| 铁丝网 | ✔（一斩即断） | ✘ | ✘ | ✘ | ✘ | ✔ |
| 半人高桌子 | ✔ | ✔ | ✘ | ✘ | ✔ | ✔ |
| 烟雾 | ✘ | ✘ | ✔ | ✘ | ✘ | ✘ |
| 玻璃 | ✔ | ✔ | ✘ | ✔ | ✘ | ✔ |
| 钢板 | ✘ | ✘（或极低） | ✔ | ✔ | ✘ | ✔ |

> 「半人高桌子」是否同时挡移动（挡住角色但不挡射击/视线）：按低掩体处理，挡移动 = ✔；若要做「可翻越」另设字段（待定）。

### 3.3 生命值与伤害

| 参数 | 含义 | 占位默认 |
|---|---|---|
| `maxDurability` | 耐久（沿用 `Destructible` 命名） | 1 |
| `slashMultiplier` | 斩击伤害系数 | 1.0 |
| `bulletMultiplier` | 子弹伤害系数 | 0.5 |
| `explosionMultiplier` | 爆炸伤害系数 | 1.5 |
| `oneHitTypes` | 一击必碎来源（可选） | 空（如铁丝网填 Slash） |
| `indestructible` | 完全不可破坏（如纯装饰钢板） | false |

- **判定**：伤害 × 对应系数 ≥ 剩余耐久 → 归零 → 按**死亡原因**选择碎裂表现；未归零 → 记录裂纹等级/火花事件（表现后置）。
- **死亡原因枚举** `DeathCause`：`Slash` / `Explosion` / `Bullet`（子弹通常打不碎，但保留枚举）。该枚举同时驱动碎裂表现与击飞动量（§3.4）。
- 斩击致死 = 现有 `SliceSpawner` 一分为二；爆炸致死 = 多块爆散（现有 `DebrisSpawner` 方块碎块可先作灰盒，块数可配）。

### 3.4 击飞动量

| 参数 | 含义 | 占位默认 |
|---|---|---|
| `mass` | 质量（影响推动难度） | 1 |
| `knockbackResistance` | 击退抗性（0~1，1 = 完全不动） | 0 |
| `impulsePerDamage` | 每点伤害对应的冲量 | 0.5 |
| `maxImpulse` | 冲量上限 | 8 |
| `radialImpulse` | 爆炸径向冲量 | 6 |
| `explosionRadius/falloff` | 爆炸半径与衰减 | 待定 |

- **规则**：冲量 = `damage × impulsePerDamage × 伤害类型系数 ÷ mass × (1 - resistance)`，并钳制到 `maxImpulse`；只有子弹与爆炸产生击退，**斩击不推**（刀是切不是打）。
- **「不同死亡方式影响击飞动量」**落实为按 `DeathCause` 取碎块初速表：

| 死亡原因 | 碎块形态 | 初速方向 |
|---|---|---|
| 斩击 | 沿切面一分为二 | 沿切面法线向两侧推开 |
| 爆炸 | 多块 | 以爆心为原点径向散开，带衰减 |
| 子弹 | 通常不致死 | 若致死：小碎块 + 沿弹道方向 |

### 3.5 碎裂与表现参数

| 参数 | 含义 | 现有对应 |
|---|---|---|
| `piecesPerAxis` / `fragmentCount` | 碎块数量（每轴块数或爆炸块数） | `Destructible.piecesPerAxis` |
| `explosionForce` | 碎块爆散力度 | `Destructible.explosionForce` |
| `pieceLifetime` | 碎块存留（游戏时间，时停不衰减） | `Destructible.pieceLifetime` |
| `pieceMaterial` | 碎块材质（三色体系：白物碎白块） | `Destructible.pieceMaterial` |

- 时停中碎块天然悬浮、流速恢复瞬间齐爆——沿用现有双时间轴机制，零特殊代码。
- 表现参数只被表现层消费，Core 只发布 `Shattered` 事件（含来源枚举 `Slash/Explosion`）。

### 3.6 与现有实现的差距（落地清单）

| 现状 | 目标 | 位置 |
|---|---|---|
| `Destructible` 只有耐久 + 碎裂参数 | 增加六开关、伤害系数、击退参数 | `Assets/Data/` 新增 `ObstacleConfig` + 组件 `ObstacleBody` |
| `EnemyGraphAgent.obstacleMask` 同时管视线与移动 | 拆成 `visionMask` / `moveMask` + 组件查询 | `EnemyGraphAgent.ClearSight / Blocked` |
| 只有「射线是否被挡」判定 | 扇形视野 + 锁定时间 + 宽限 | 新增 Core `VisionSensor` |
| 无听觉、无呼叫 | 声音事件 + 呼叫事件与传播 | 新增 Core `HearingSensor` / `CallSystem` |
| 无导航，直移 + `OverlapSphere` | NavMesh（或网格 A*）绕障 | AI 移动层 |
| `EnemyBullet` 撞任何碰撞体即消散 | 按「可透过射击」决定穿过/结算 | `EnemyBullet.OnCollisionEnter` |
| 无爆炸伤害系统 | 爆炸源 + 半径衰减 + 破坏结算 | 新增 Core `ExplosionSource` |
| 行为图无「看见/听到/被呼叫」条件 | 新增条件或经 `EnemyNodeScript` 桥接 | `EnemyGraph.EnemyCondition` |

## 4. 数据资产草案

```
EnemyConfig (ScriptableObject)
 ├─ maxHp / moveSpeed / bodyRadius
 ├─ vision  : range / angle / eyeHeight / detectTime / loseSightGrace / nearSenseRadius / senseInterval
 ├─ hearing : radius / sensitivity
 ├─ call    : canBeCalled / radius / cooldown / chainDepth
 ├─ behavior: EnemyGraph（已有资产）
 ├─ attack  : type / damage / range / windup / interval / projectileSpeed / projectileLifetime / requireLineOfSight
 └─ avoid   : repathInterval / stuckTimeout / separationRadius

ObstacleConfig (ScriptableObject)
 ├─ maxDurability / indestructible
 ├─ flags  : slasheable / explodable / blocksVision / blocksShots / knockbackable / blocksMovement
 │           （对外读作：可被斩击 / 可被炸碎 / 可看穿 / 可透过射击 / 可被击退 / 可被穿过）
 ├─ damage : slashMultiplier / bulletMultiplier / explosionMultiplier / oneHitTypes
 ├─ knockback: mass / resistance / impulsePerDamage / maxImpulse / radialImpulse
 └─ shatter: piecesPerAxis(or fragmentCount) / explosionForce / pieceLifetime / pieceMaterial
```

- 命名遵循项目规范：资产类以 `Config` 结尾；事件以 `On` + 名词 + 过去式。
- 敌人类型资产建议放 `Assets/Data/Enemies/`，障碍物类型放 `Assets/Data/Obstacles/`；场景实例只覆盖必要字段。

## 5. 待确认问题（不阻塞记录）

1. 视野是否需要竖直角度？（3D 场景 + 俯视，存在高差与矮掩体，可能只需要「低掩体不挡视线」规则）
2. 听觉是否被墙体衰减？首版建议「不衰减」，可读性优先。
3. 「可看穿」是否也影响玩家侧视线？（玩家目前没有视野系统，可能仅服务敌人）
4. 半人高桌子：挡移动但不挡射击/视野，是否引入「低掩体/可翻越」字段？
5. 被呼叫后共享「最后已知位置」还是「实时位置」？建议前者。
6. 爆炸源由谁提供：玩家技能 / 敌人自爆 / 场景油桶？三种是否需要不同参数？
7. 被击退的障碍是否成为「移动掩体」（推箱子撞人）？还是击退仅表现为位移不产生伤害？
8. NavMesh 引入（`com.unity.ai.navigation`）与现有直移 AI 的迁移范围与时间点。
9. 不同类型的敌人是否需要「共享感知」（一个看见，全队知道）？还是仅通过呼叫逐级传播？

## 6. 编辑可达性（落地时补）

- 敌人类型资产：`Assets/Data/Enemies/*.asset`（`EnemyConfig`）
- 障碍物类型资产：`Assets/Data/Obstacles/*.asset`（`ObstacleConfig`）
- 场景对象：`ObstacleBody` / 感知组件 Inspector 参数
- 上述资产、组件与本文件落地后登记 `Assets/Data/EditMapCatalog.asset`（`Tools → SWORD 编辑地图`），未登记视为未交付。
