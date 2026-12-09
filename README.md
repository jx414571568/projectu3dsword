# SWORD

小体量关卡制动作游戏：**双时间轴（时停）+ 回放 + 斩击碎裂**。
风格为白色极简环境、红色敌人、黑色玩家的三色体系。

## 环境

| 项 | 版本 |
|---|---|
| 引擎 | 团结引擎 **2022.3.62t18**（编辑器 1.11.1） |
| 渲染管线 | URP |
| 目标平台 | PC |

请用匹配版本的团结引擎打开，不要用普通 Unity 直接升级打开。

## 打开工程

1. 用团结 Hub 打开本目录。
2. 首次导入较慢（Library 未包含在仓库里，需重新生成）。
3. 若编辑器提示两条包解析失败，见下一节。

### 关于缺失的两个本地包

`Packages/manifest.json` 里有两项指向本地工具目录：

```
cn.tuanjie.ai.generators        → file:../.codely-cli/extensions/TJGenerators/...
cn.tuanjie.shadergraph-mcptools → file:../.codely-cli/extensions/ShaderGraphAI/...
```

它们属于** Codely 编辑器扩展自带的辅助工具**（AI 资产生成、ShaderGraph 编辑），不属于游戏运行依赖，`Assets/Scripts` 与所有 asmdef 都没有引用它们。

仓库按 `.gitignore` 排除了 `.codely-cli/`，因此新克隆的工程里这两个路径不存在。两种处理方式：

- **不需要这两个工具**：从 `Packages/manifest.json` 删除这两行，然后让编辑器重新解析包。
- **需要**：在本地安装对应 Codely 扩展，使上述路径存在，再打开工程。

## 代码结构

```
Assets/Scripts/
├── Core/           Sword.Core（references 为空：状态、时间、战斗、配装、回放）
├── Presentation/   Sword.Presentation（相机、特效、回放导演、输入适配）
├── UI/             Sword.UI（只引用 Core，IMGUI 原型界面）
└── Editor/         Sword.Editor（Editor-only：生成器、窗口、自检）
```

依赖方向：`Editor → Presentation / UI → Core`，Core 不得反向引用。

## 时间语义（改动前必读）

- 只有 `TimeSystem` 写 `Time.timeScale`。
- 玩家移动/转身/重力/蓄力走 `WorldDelta`；斩击与流斩走 `ActionDelta`；回放录制走 `ReplayDelta`。
- 玩法主体（敌人移动、子弹弹道）严格跟 `FlowRate`，不等 0.8s 表现斜坡。
- 回放产生的事件带 `IsReplay` 标记，玩法系统必须忽略。

## 验证

- 结构自查：`.opencode/commands/verify.md`（只读，无额外依赖）
- 编译与自检：编辑器内运行六套自检，或在关闭编辑器后跑批处理
  ```
  Tuanjie.exe -batchmode -nographics -quit -projectPath <本目录> \
    -executeMethod Sword.Editor.SkillAssetGenerator.BatchVerify -logFile <日志>
  ```
  通过判据：退出码 0、日志无 `error CS`、自检全部 PASS。

## 看板

Sprint 看板在 `docs/sprint/board.html`，数据在 `docs/sprint/data.json`。

- 在线地址：<https://jx414571568.github.io/projectu3dsword/>
- 页面右上角「编辑模式」可直接添加任务 / Bug / 待决策事项，保存时通过 GitHub API 提交 `data.json`。
- 需要一次性配置 GitHub 令牌（fine-grained，仅本仓库 `Contents: Read and write`），令牌只保存在本机浏览器。

## 文档

| 文档 | 内容 |
|---|---|
| `CODELY.md` | 项目宪法：架构原则、目录约定、命名规范 |
| `docs/01-GDD.md` | 游戏设计文档 |
| `docs/02-ARCH.md` | 技术架构 |
| `docs/03-ROADMAP.md` | 里程碑路线图 |
| `docs/engine-pitfalls.zh-CN.md` | 引擎坑与协作铁律（动手前必读） |
| `docs/review/` | 架构审查与专项评估 |
| `docs/art-specs/` | 美术规格 |
