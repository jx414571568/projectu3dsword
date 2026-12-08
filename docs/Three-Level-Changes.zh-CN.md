# 三关灰盒增量｜改动说明

**应用到现有 sword-framework 工程根目录的同名相对路径**，亦可覆盖上一版离线原型包。先使用工程副本并备份同名文件。回退时恢复被替换的 Runtime、测试与文档，删除本包新增路径，不动旧关卡或旧档。

## 打开方式

团结 **1.11.1 / 2022.3.62t18**：打开 `Assets/Scenes/Levels/ThreeLevelSample.unity` 点 Play。无需运行 Demo 迁移或改 Build Settings；完整试玩建议备份并移开样例旧档，见 [试玩入口](Three-Level-Play.zh-CN.md)。

## 变更范围

- 新增独立样例场景和 `.meta`；`ThreeLevelSample.cs` 组装标准 Authoring 战役、目标、技能、敌人，以及独立布局/奖励记录。
- 新增 Bootstrap 的 `SampleCampaign`、`SampleCombat`、`SampleIntro`、`SampleFeedback` 四个模块，接入流程与存档、同刀破障、街头演出及占位反馈。更新两份既有 Runtime 源码 `FrameworkDemoBootstrap.cs` 与 `AuthoringCampaignRunner.cs`，后者增加可选阶段提交闸门和进度读取。旧场景、旧 `.meta`、项目设置保持原样。
- 包含上一版 `ArenaCombatSlice`、离线原型测试、更新的解释器测试、验证日志和 `SHA256SUMS.txt`。原型不是新 Runtime 的调用路径。不附第三方引用 DLL、编译缓存或可执行构建。

此包是待团结试玩的灰盒候选。参阅 [统一需求](Three-Level-Requirements.zh-CN.md) 和 [完成情况与试玩清单](Three-Level-Status.zh-CN.md)。
