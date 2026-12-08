# AGENTS.md — OpenCode 会话入口

> 本文件每次会话自动加载。**项目宪法是 `CODELY.md`**（架构、目录、命名、文档地图）；**引擎实战铁律在 `docs/engine-pitfalls.zh-CN.md`**（每条都付过学费，2026-11-14~11-19 实测）。两者冲突时以 CODELY.md 为准，但引擎坑条目绝对优先于任何「看起来更干净」的做法。

## 项目一句话

SWORD：团结引擎（Tuanjie `2022.3.62t18` / URP）关卡制动作游戏。双时间轴（玩家静止=世界凝固）+ 通关回放 + 斩击碎裂爆散。Superhot 三色：白环境 / 红敌人 / 黑玩家。项目路径 `D:\CODE\sword`。

## 每次动手前的铁律（细节与指纹见 docs/engine-pitfalls.zh-CN.md）

1. **`.meta` 逐字节保真**：约 135 个 meta 的 Base64 加密 GUID 是团结引擎特性，不是损坏——绝不「修复/规范化」；不因整理目录重建 `.meta`；序列化字段/组件改名 = 专门迁移任务，不是重构。
2. **外部 AI 交付的文件必须 touch mtime**（`.cs` 和 `.meta` 都要），否则 AssetDatabase 增量扫描静默跳过（症状：CS0103 partial 成员找不到、日志零出现）。
3. **batchmode 前先清滞留编辑器进程**：`Get-Process | Where-Object { $_.Name -ceq "Tuanjie" }` 再 Stop-Process——必须 `-ceq`（`-eq` 大小写不敏感会误杀小写 tuanjie.exe hub CLI）；批处理运行期间不改任何 `.cs`。
4. **双时间轴纪律**（2026-12-01 按代码更正）：scaled/unscaled 时间语义只归 TimeSystem；任何写 timeScale 的路径必须保证有恢复方。**玩家本体的移动、转向、重力、蓄力走 `WorldDelta`（= unscaled × FlowRate），不是 unscaled**；斩击/流斩的**动作过程**才走 `ActionDelta`（真实时间）；输入采样、UI、暂停/载入判定走 unscaled；回放录制只累计 `ReplayDelta`。世界之物走 scaled（`timeScale = VisualFlowRate`，带 0.8s 表现斜坡，顿帧/暂停立即定格）。细节见 `CODELY.md` 第 4 条。
5. **新内容必须登记 EditMap**（`Assets/Data/EditMapCatalog.asset`；Unity 菜单 Tools → SWORD 编辑地图）。未登记 = 交付未完成。
6. **付费红线**：AssetStore / 平台模型库任何扣积分的操作，先呈现价格等用户确认；**历史「已购/重试免费」记录不可信**，重试下载前必须再确认扣费风险。
7. **测试副作用会真实写资产/场景**：自动化测试用临时资产或测后完整还原；验证前先查资产实际内容；用户正在 Play 时（isPlaying）自动化测试停手。
8. **改了 `.cs` 必须让编辑器重编译再验证**（无焦点不自动刷新，跑旧代码出诡异结果）。

## 验证通道

- **静态验证**：无 Python 依赖（原 `tools/*.py` 已于 2026-12-02 删除）。结构自查走 `/verify`（只读检查：Core asmdef 引用为空、Core 无跨层引用、`Time.timeScale` 只在 TimeSystem、新增资产已登记 EditMap）；编译与自检走 `/compile` 的 `BatchVerify`。
- **引擎编译/自检**（batchmode，2026-11-22 实测直连可用）：
  ```powershell
  $p = Start-Process -FilePath 'C:\Program Files\Tuanjie\Hub\Editor\2022.3.62t18\Editor\Tuanjie.exe' `
    -ArgumentList '-batchmode','-quit','-projectPath','D:\CODE\sword','-executeMethod','Sword.Editor.SkillAssetGenerator.BatchVerify','-logFile','D:\CODE\sword\reports\<日期>.txt' -PassThru -Wait
  $p.ExitCode   # 0 = 过；日志再 grep 无 "error CS" 才算全过
  ```
  ⚠tuanjie.exe CLI（Cowork hub）已拒绝在 Codely 会话外运行（exit 7）——统一走上面的直连编辑器；GUI 子系统 exe 用 `&` 调用不阻塞，必须 `Start-Process -Wait`。
- **Domain 纯 C#** 可用 dotnet 直接编译验证。
- **Play Mode 手感/观感验收只能由用户在编辑器里执行**；用户回传 Console 完整日志（不要只截图末行）。三关手工清单在 `docs/Three-Level-Play.zh-CN.md`，框架回归清单在 `docs/framework/ReviewRegression.zh-CN.md`。

## 斜杠命令（.opencode/commands/）

`/verify` 静态验证套件 · `/compile` 编译验证 · `/review` 保守审查 · `/acceptance` 生成编辑器验收清单

## MCP 服务器（.opencode/opencode.json）

- **TJGenerators**（AI 资产生成）：协议已通，**需登录授权**——在 OpenCode 界面运行 `/mcps`，选择 TJGenerators 完成授权后即可用。
- **AssetStore**（资产商店）/ **codely-aicanvas**（AI 画布）：当前 403（本版客户端 SSE 传输被拒或需 Codely 凭据，待解决；配置已就位，服务可达后自动生效）。
- ⚠扣积分操作一律先报价等用户确认（行为纪律，见 docs/engine-pitfalls.zh-CN.md §6——配置层门禁本版不支持，以纪律为准）。

## 记忆延续

`.codely-cli/memory.md` 是 2026-11-14 起的完整实战历史（Codely CLI 时期累积）。**新踩的坑必须补录进去**；通用性强的教训同步蒸馏进 `docs/engine-pitfalls.zh-CN.md`。
