# 环境恢复、验证与验收

## 一、本次实际验证范围

交付前的历史静态检查产物已在 2026-12-02 清理中移除；当前验证通道为：

- 结构自检：`/verify`（只读检查 Core asmdef 引用、跨层 `using`、`Time.timeScale` 写入点、EditMap 登记）。
- 编译 + 自检：`/compile` → `Sword.Editor.SkillAssetGenerator.BatchVerify`（2026-12-02 冷启动 exit 0，0 条 `error CS`，自检 21/10/7/93）。
- 历史 Python 检查的口径（原 ZIP 哈希基线、Tree-sitter 语法、算法模型复算）不再执行。
- 非标准 GUID、本地包缺失仍属已知导入风险；BatchVerify 返回 0 不表示这些风险已解除。
- 静态扫描不会把所有无法在本地映射的 GUID 判成缺失：内置与包资源尚未展开。原资产 `.meta` 原样保留不等于引用已确认有效。

## 二、恢复环境

1. 保留原包，在工作副本打开前备份。安装团结 1.11.1 / 2022.3.62t18。
2. 与原项目持有者确认非标准 `.meta` 的来源，获取可信原件或确认该版本的兼容性。不要自行猜测恢复算法、重新生成 GUID 或强行接线。
3. 从可信来源恢复 `.codely-cli/extensions/TJGenerators/Packages/cn.tuanjie.ai.generators`。确需去除开发依赖时另做独立变更并记录影响；源码中没查到直接 API 使用，不代表删除已被验证安全。
4. 允许 Package Manager 访问团结 registry，检查恢复后的 manifest/lock 和包许可证。不手工只改 lock 的 depth 字段。
5. 在导入日志检查编译错误、Missing Script、URP RendererFeature 与场景/Prefab/ScriptableObject 引用。高画质含时停效果，低画质配置不同，需明确其预期而非盲目统一。

## 三、编辑器验证（未执行）

以下命令仅作后续可执行指引，路径自行设置；没有声称已运行：

```bash
"$TUANJIE_EDITOR" -batchmode -nographics -quit \
  -projectPath "$PROJECT" -logFile "$LOGDIR/import.log"

# 新增自检入口，依赖工程成功导入；失败会抛出异常。
"$TUANJIE_EDITOR" -batchmode -nographics -quit \
  -projectPath "$PROJECT" \
  -executeMethod Sword.Editor.CoreLifecycleSelfTest.RunBatch \
  -logFile "$LOGDIR/core-lifecycle.log"
```

新增菜单：`Tools/SWORD/Core 生命周期自检（静态）`。其断言需要真实编辑器执行；“静态”指不进入 Play Mode，不代表这里已执行。

既有 `SkillSystemSelfTest.RunBatch`、`CharacterSystemSelfTest.RunBatch`、`LevelSystemSelfTest.RunBatch` 返回 bool；直接 `executeMethod` 调用不能据此假定失败退出码协议已建立。需要专门批处理包装消费返回值并 `EditorApplication.Exit(0/1)`，同时审核日志。不要把零退出码单独当作所有断言通过。

**注意：`Sword.Editor.SkillAssetGenerator.BatchVerify` 会先生成/刷新/接线并保存，不是只读校验；仅在可丢弃副本运行，运行后保留差异。** 当前没有新增 NUnit/UnityTest 测试程序集；不要把 `-runTests` 空跑当成通过。

## 四、手工验收清单（全部待执行）

### 编辑工具
- 新增模块后关闭窗口、重开工程，检查绑定保留；字段修改/删除以及绑定可 Undo。
- 蓝图点 × 删除节点没有集合修改异常，相关边清理正确；同节点对的 bullet/enemy/destructible/solid/end 多边只删选中一条。
- 节点/边增删可 Undo；不宣称所有字段编辑、拖拽或 JSON 导入已支持完整 Undo。
- 多个 additive 场景有未保存内容时定位未打开的目标，保存/放弃/取消行为正确；目标已打开则不关闭其他场景。
- PlayerPrefs 原来无关卡进度键或已有进度时跑关卡自检，均恢复原存在性与值。

### 战斗、生命周期与回放
- 两关各走配装→出击→普通/蓄力/反弹/流斩→通关→回放→结算；失败重试、R 跳过、下一关均验证。
- 蓄力 A 与受击 B 交错，释放/切无图武器/禁用玩家仅撤销 A，B 继续按其生命周期生效。
- 连续进出 Play、关闭 Domain Reload、重新启用组件分别验证。**同时关闭 Scene Reload 的事件重订阅组合未保证支持。**
- 时停中卸载有效 TimeSystem 恢复全局时钟；重复实例销毁不解冻有效实例。
- 正交、透视、竖屏、侧视相机逐项观察；刀光颜色、宽度、揭示/定版及地痕外观不回归。
- 回放空数据、全静止、极短实体、最后一击、跳过分别测试；顿帧剪辑保护/世界隔离仍有已记录风险，不属于已实现承诺。

### 资源、性能与构建
- Profiler 验证固定点数刀光揭示减少分配；点数变化仍分配，不能称零 GC。
- Memory Profiler 检查重复碎裂、地痕淘汰和场景重载后 Material/VolumeProfile/Bloom/RT 不累积；重建 RendererFeature 与变分辨率检查画面。
- 开发构建确认 Shader 剥离、包解析、输入、音频与全部质量档；当前无任何构建/真机性能数据。

## 五、后续优先级

- P0：恢复可信 `.meta` 与缺失本地包，完成目标编辑器导入编译。
- P1：执行新增自测、上述主流程回归；对照 patch 审核修复。
- P2：单独治理 Start 订阅/OnDisable 退订后的再启用、回放世界隔离、默认武器实例所有权与图临时效果数值传递。
- P3：有 Profiler 基线后再决定池化、录制压缩或输入/执行器进一步拆分，避免无实测的大规模架构替换。
