# 三关样例｜试玩入口

在团结中打开 `Assets/Scenes/Levels/ThreeLevelSample.unity` 并点击 Play。无需生成资产或添加 Build Settings；如需独立构建，请把该场景加入自己的构建配置。两个旧 Demo 场景不需要迁移。

- **截流**：用 WASD 越过路面标线；演出期间可按 E 跳过。瞄准，用鼠标左键按下再释放斩击。清掉射手后，自行走进出口圈，场内已发射的红弹仍有效。卸货口进入青色圈即可直接切到「试刃」，不打开配装界面。
- **试刃**：齐线斩穿门禁面板并清敌可获得长刃；认证走廊实际进入青色圈解锁遗物。奖励不自动装备。维护舱是唯一配装点，短刃与空遗物均允许出发。
- **穿火**：在散热机房存活六个**世界秒**，停步不累计。清完核心交汇厅的敌人后出现最终结算；不再打开配装点。

Esc 暂停。死亡可重试当前入口；重新进入场景继续最近保存的箱庭入口，不恢复战斗中途状态。配装出发总是进入「穿火」首箱庭并使用刚选的配装，而不是目的地旧档。样例存档位于 `Application.persistentDataPath/sword-campaigns/id-p12-campaign/`；如需从序章开始验证全流程，先退出场景并备份或移走该目录，不动 Demo 存档。

`ThreeLevelSample.cs` 在运行时建立标准 Authoring 图与单独的布局、奖励配置。场景 YAML 只引用已有 Bootstrap 并打开样例开关。Bootstrap 的 sample foreground/background 开关可分别隐藏纯装饰，不改平面阻挡或触发区域。`Sample Player Max Health` 可设为 1–3，默认 2。可将第一大厅的面板替换为固定掩体或移动其后敌人的刷新点，验证破障与清敌彼此独立。

Bootstrap Inspector 可分别开关 `Sample Effects` 和 `Sample Audio`。`Sample Sound Overrides` 中输入事件 ID（如 `projectile-blocked`、`cover-break` 或 `near-hit-burst`），填 AudioClip，即可替掉该事件的合成占位音。不配置仍可用默认反馈；改音效不改游戏判定。

## 核验边界

- 离线：真实 C# 战役解释器（POCO 配置投影）及 Domain 测试；旧输入和 Input System 分支可在 Unity 2021.3.33 引用程序集下编译。这不是团结 1.11.1 / 2022.3.62t18 的导入或 PlayMode 结果。
- 目标编辑器验收：新档走通全部六间箱庭，验证街道两种 1 HP 无伤解；在各目标临界步验证同帧致死不发奖；让奖励目录不可写并恢复，确认失败不推进、单次重试成功；保留目的地旧档验证新出发与继续不同；分别关闭装饰层、重复旧 Demo，确认隔离。
