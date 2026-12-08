# 框架图与脚本能力创作

## 入口与边界

- `Tools > SWORD > 框架图 > 导航`：统一入口；角色与技能委托原有编辑器，不替换原功能。
- **敌人图**：真正的状态机资产与运行组件，不是仅 Inspector 列表。
- **关卡图（独立）**：直接编辑 `Sword.Core.CampaignGraph`。层级为关卡 → 多箱庭 → 多阶段 → 多目标。画布线表示阶段前置依赖；跨箱庭 / 跨关卡出口在右侧 `exits` 编辑。
- `FrameworkGraphWindow` 提供通用画布基类：拖动、端口连线、点线选择、删除、Undo、平移、缩放。关卡与敌人窗口共用；原技能蓝图和角色编辑器继续独立工作。

## 敌人状态机

1. 新建 `SWORD/AI/敌人状态图` 资产，或在敌人窗口点“新建”。
2. 添加状态、设置入口、从右侧青色输出拖至目标左侧绿色输入；点击连线编辑条件。参数由 `SerializedObject` 编辑并支持 Undo。
3. 行为：Wait 等待、Chase 平面追击（球形避障，不承诺 NavMesh 寻路）、Melee 前摇近战、Shoot 前摇射击、Script 纯脚本。
4. 转换：距离小于等于 / 大于、状态世界秒、HP 比例小于等于、Always、脚本。按 `transitions` 列表顺序首个命中；每步最多转换一次。可在“原始数据 / 转换顺序”调整优先级。
5. 节点能力脚本在 Enter / Tick / Exit 执行；所有状态均可挂多个阶段能力。脚本状态必须至少有一个能力。右侧可创建并绑定项目中现有具体能力子类资产。
6. 敌人对象保留 `EnemyChaser` 或 `EnemyTurret`（生命与受击系统），同物体加 `EnemyGraphAgent`，绑定图。非空启用图时旧行为不再执行；空图 / 禁用组件恢复旧 AI。非法图会报错并停用图执行，不偷偷回退旧 AI。
7. 点击“验证”检查入口、重复 ID、悬空边、脚本与非法数值；点击错误按钮定位节点。更改后重新验证。

图资产是共享只读配置，不复制 / 销毁借用资产。脚本中的每个敌人独立可变状态放 `context.Memory`，不要写共享 ScriptableObject 字段。退出状态清空 Memory。脚本抛异常会报错、释放状态请求并停止该实例；错误应在编辑器修复后重新配置。

```csharp
using UnityEngine;
using Sword.Core.AI;

[CreateAssetMenu(menuName = "SWORD/AI/示例观察能力")]
public sealed class ObservePhase : EnemyNodeScript
{
    public override void Enter(EnemyGraphContext context)
    {
        context.Memory[this] = 0f;
    }
    public override void Tick(EnemyGraphContext context, float worldDelta)
    {
        context.Memory[this] = (float)context.Memory[this] + worldDelta;
    }
}
```

条件脚本继承 `EnemyTransitionScript`，实现 `bool Evaluate(EnemyGraphContext context)`。条件也只在世界推进时评估。

## 时间纪律

敌人图与保留的旧敌人行为读取 `TimeSystem.WorldDelta`，无时钟才回退 scaled `Time.deltaTime`。世界增量为零时，不进入节点、不评估转换、不调用 Tick、不移动、不旋转、不攻击；暂停 / 顿帧也不能偷跑。死亡与禁用属于生命周期清理，可立即调用 Exit 释放资源，而不是继续模拟。子弹仍使用现有 `EnemyBullet` scaled 物理管线。

阶段 `requestWorldFlow/worldFlow/flowPriority` 通过可选的 `EnemyTimeRequestBridge` 获取 `IDisposable` 请求；退出、换图、禁用、立即 / 延迟死亡均释放。该桥是有意保留的整合接点：**当前 TimeSystem 尚无按 owner 仲裁的请求 API，不直接借用单槽 SetForcedFlow/ClearForcedFlow，以免敌人释放请求时清掉回放或其他系统的请求。** 需要整合方实现具体桥并返回独立可释放租约。未装桥时会警告，其他 AI 照常工作；本实现不在敌人脚本内写 `Time.timeScale`。持续 0 流速的阶段不会靠世界计时自行恢复，整合时应由时间服务设真实时长或外部释放。

## 生成器 / Demo 接线 API

```csharp
// body 已有 EnemyChaser 或 EnemyTurret；target 是玩家根节点。
var agent = body.GetComponent<EnemyGraphAgent>();
if (agent == null) agent = body.gameObject.AddComponent<EnemyGraphAgent>();
agent.Configure(enemyGraph, target); // 可选第三参数为具体 EnemyTimeRequestBridge
// state 数据：graph.nodes.Add(new EnemyStateNode { ... });
// graph.entryId = node.id;
// graph.transitions.Add(new EnemyTransition { from = a.id, to = b.id, ... });
```

推荐 Demo：Wait --DistanceLess 12--> Chase --DistanceLess 1.8--> Melee --Elapsed 1.2--> Chase；另一个图 Wait --DistanceLess 16--> Shoot，Shoot 的 range=16，interval=1.7。多阶段可从任意状态通过 HpBelow 跳入新能力状态。程序化构图完成后先调用 `Validate()`，禁止生成悬空入口或边。

## 角色与关卡

角色窗口保留角色目录、三态流速、移速 / 转速、纯表现皮肤槽，新增时间数值验证与图入口。选中玩家根节点可添加 / 定位 `CharacterAbilityHost`；绑定 `CharacterAbilityScript` 资产接收 Attach、Tick(worldDelta, actionDelta)、Detach。世界逻辑只消费 worldDelta，玩家动作可消费 actionDelta（时停世界中玩家仍可行动；暂停 / 顿帧为零）。脚本能力挂玩家根节点，**不是皮肤预制体**，避免表现槽携带战斗数值。

关卡窗口可新建关卡、箱庭、阶段，编辑条件、All / Any 汇合、多目标、脚本目标与出口。Canvas 中删除阶段会移除引用它的前置线。ID 被存档引用，发布后不要任意改名；画布不会偷偷修复 ID。Save 保存资产；验证错误可定位到箱庭或阶段，没有确定节点的错误会 Ping 资产。

## 验证状态与引擎验收

独立测试入口：`Tools > SWORD > 框架图 > 敌人图自测`，或批处理

```text
Unity -batchmode -projectPath <project> -executeMethod Sword.Editor.EnemyGraphSelfTest.RunBatchAndExit -logFile <log>
```

在空白 Edit Mode 场景运行；自测拒绝已有 TimeSystem / Play Mode / 零 timeScale，临时对象在 finally 清理，不生成正式资产、不保存场景。覆盖合法 / 非法图、NaN、入口、端点、脚本缺失、计时 / 距离 / HP 转换、零增量冻结、追击实际位移、循环单步、禁用清理、延迟死亡与所有权回退。日志 pass/fail 才是真实 Unity 自测结果。

交付环境没有 Unity / C# 编译器，因此该 Editor 自测尚未执行；静态检查使用真实 tree-sitter C# 语法树，**不等价于 Unity 编译或玩法验收**。还需在 Unity 验证：

- 两个编辑器节点拖动 / 连线 / 选择线 / 删除 / Undo / 保存重开；按钮错误定位，原角色与技能窗口无回归。
- Demo 中追击、近战扣血、射击（视线遮挡与自体碰撞忽略）、HP 阶段变化与脚本条件。
- 静止时完整时停，移动恢复、蓄力慢速、暂停 / 顿帧零推进；各状态禁用 / 死亡释放能力与时间请求。
- 具体时间桥整合后的多敌人优先级、回放抢占与租约释放；当前未实现的桥不能算已验收能力。
- 多箱庭 / 多目标的关卡数据由关卡执行器消费，存档恢复后依赖与出口不丢失。
