# 新输入路径：离线 API 编译验证

## 结论与边界

已从 Unity 官方 `com.unity.inputsystem@1.14.2` **未经修改的真实 C# 源码**编译出 `Unity.InputSystem.dll`（`netstandard2.1`），再通过本工程 `tools/compile_framework.py --input-system-references ...` 启用 `SWORD_INPUT_SYSTEM`。本次源码快照的 Runtime、Editor、DemoEditor 三次构建均为 **0 warning / 0 error**；Domain、Authoring 作为依赖一并构建。

这只是使用真实 Unity 参考程序集的 **API 辅助编译**，不是团结编辑器验收。工程锁定的是 `com.unity.inputsystem@1.14.4-t1`，本次官方 `1.14.2` 仅为近似版本；未修改 manifest 或 Assets 源码，也未将自编译 DLL 放入 Assets。其他代理仍在修改源码，合并后应重跑下述命令。

## 来源与完整性

- 官方 registry：<https://packages.unity.com/com.unity.inputsystem>，读取 `versions["1.14.2"].dist`。
- 官方 tarball：<https://download.packages.unity.com/com.unity.inputsystem/-/com.unity.inputsystem-1.14.2.tgz>。
- 使用已有下载文件：`/opt/data/profiles/nai/cache/scratch/inputsystem-reference/inputsystem-1.14.2.tgz`。
- 下载文件 SHA-1：`be6c4fd0abf5b9b45f956b97294032a67f3c2f4d`，已与官方 registry 的 `dist.shasum` 实际比对一致。
- 下载文件 SHA-256：`875008478396009708fdcd333d8b3108097a575652e36e9f3ecde66e0af21f26`。
- 包内 `package.json` 声明源码仓库：`https://github.com/Unity-Technologies/InputSystem.git`，revision `027f642a18cfac51abd465bf1e4b777316db0696`。
- 解包后 `InputSystem` 下全部 405 个 `.cs` 均逐文件与 tgz 原文比较一致。没有手写 stub、没有补写 API，也没有修改包源码。

## asmdef、平台及预处理选择

构建脚本、项目与日志均只写入独占目录：

```text
/opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/
```

读取 `InputSystem/Unity.InputSystem.asmdef`，采用其程序集名称与 `allowUnsafeCode=true`；平台为非 Editor 的 Linux standalone，Unity API 条件按 2022.3 设置。依据嵌套 asmdef 的归属排除 `Plugins/InputForUI` 独立程序集，不编译 Samples、Tests、DocCodeSamples。

共选入 284 个原始源文件。排除 `Editor` 子目录中的编辑器实现，但保留原包中位于该目录、实际不受 `UNITY_EDITOR` 保护且不依赖 UnityEditor 的纯计算辅助类 `SampleFrequencyCalculator.cs`：`InputActionAsset.cs` 有无条件的 `using UnityEngine.InputSystem.Editor;`，简单删除所有 Editor 目录会导致 CS0234。保留该原始类即可让其命名空间真实存在，无需伪造类型或修改 using。其他不在 Editor 目录的编辑器文件由源码自身的 `#if UNITY_EDITOR` 排除。

主要常量：

- `UNITY_2022_3` 与 2019.1 至 2022.3 对应的已列明 `*_OR_NEWER` 条件；完整列表保存于 `selection.json`。
- `UNITY_STANDALONE`、`UNITY_STANDALONE_LINUX`、`ENABLE_INPUT_SYSTEM`、`ENABLE_VR`。
- asmdef 对应版本条件：`HAS_SET_LOCAL_POSITION_AND_ROTATION`、`UNITY_INPUT_SYSTEM_PROJECT_WIDE_ACTIONS`、`UNITY_INPUT_SYSTEM_INPUT_ACTIONS_EDITOR_AUTO_SAVE_ON_FOCUS_LOST`。
- 已提供模块的条件：`UNITY_INPUT_SYSTEM_ENABLE_VR`、`UNITY_INPUT_SYSTEM_ENABLE_XR`、`UNITY_INPUT_SYSTEM_ENABLE_PHYSICS`、`UNITY_INPUT_SYSTEM_ENABLE_PHYSICS2D`、`UNITY_INPUT_SYSTEM_ENABLE_ANALYTICS`。

**未启用** `UNITY_EDITOR`、`UNITY_INCLUDE_TESTS` 或 Unity 6000 专属条件；**未启用** `UNITY_INPUT_SYSTEM_ENABLE_UI`，因为所给参考程序集没有真实 uGUI 程序集。asmdef 中的 `Unity.ugui` 依赖因此未重建，包的 uGUI 集成分支未验证。工程的新输入适配路径使用的核心 Input System API 可以由此真实程序集验证，但不能据此声称完整 Input System 所有插件均已构建。

## 可复现命令

以下路径均为本次环境绝对路径；`build_inputsystem.py` 位于独占 scratch，包含源文件选择、完整预处理常量与真实 UnityEngine 引用生成逻辑。

```bash
python /opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/build_inputsystem.py
```

脚本实际执行的构建命令（设置 `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`，`DOTNET_CLI_HOME` 位于自身 scratch）：

```bash
/opt/data/profiles/nai/cache/scratch/dotnet/dotnet build \
  /opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/Unity.InputSystem.csproj \
  --nologo -c Release
```

最终目标为 `netstandard2.1`。包源码构建结果：**6 warning / 0 error**，均为原始包中的 CS0169 未使用私有字段警告，没有隐藏或修复这些警告。之前的 net8.0 探索产物不用于最终验证。

最终 DLL：

```text
/opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/bin/Release/netstandard2.1/Unity.InputSystem.dll
SHA-256: e911cfe760d47a4ef49fe4b36fbd2c6a27b7200b86bf6a25eb1fd9a8ce911592
```

从工程根目录执行（历史记录：`tools/compile_framework.py` 已随 2026-12-01 删除 SwordFramework 一并移除，以下命令仅作当时复现记录）：

```bash
python tools/compile_framework.py \
  --input-system-references /opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/bin/Release/netstandard2.1 \
  --dotnet /opt/data/profiles/nai/cache/scratch/dotnet/dotnet \
  --references /opt/data/profiles/nai/cache/scratch/unity-reference/package/lib/netstandard2.0 \
  --editor-references /opt/data/profiles/nai/cache/scratch/unity-reference/sdk-package/lib \
  --work /opt/data/profiles/nai/cache/scratch/inputsystem-source-validation/framework-new-input
```

实测退出码为 0，Runtime、Editor、DemoEditor 均为 0 warning / 0 error。工程编译器本身以 net8.0 为辅助宿主，不意味着工程已通过 Unity 编译。

审计产物：

- `inputsystem-build.log`：最终 netstandard2.1 原包源码编译完整输出。
- `framework-new-input/compile.log`：工程新路径三次构建完整输出。
- `selection.json`：源文件选择、排除列表、完整常量与原 asmdef。
- `registry-1.14.2.json`：官方 registry 的该版本元数据。
- `source-sha256.json`、`provenance.json`：源码 hash 与实际来源校验结果。

## 仍需团结编辑器验收

1. 使用工程真实 `1.14.4-t1` 包完成 Unity/团结导入、asmdef 编译、场景和资源导入。
2. 在目标平台验证 Active Input Handling 的旧输入、新输入、Both 配置与实际定义条件。
3. Play Mode 验证设备、按键、失焦、输入事件时序和组件生命周期；本次没有运行 Unity 原生输入后端。
4. 若后续使用 uGUI 输入模块、InputForUI 或 Input System 自带编辑器 UI，必须另行验证这些分支；本次没有其完整参考依赖。
5. 最终合并后重跑 API 编译，并以目标编辑器构建/运行作为最终验收，而非以上离线 DLL。
