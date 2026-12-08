# 美术规格体系（art-specs）

> 每份规格 = 一份**双向合同**：对外，它是可直接复制给生成 AI / 外包的需求 brief；对内，它是外部资产进入项目的验收清单。
> 现行优先级：**AI 生成优先**（2026-11-14 拍板）——每份规格的 §1 必须是可直接使用的 prompt。

## 1. 编号与落位

| 类别 | 前缀 | 规格文件示例 | 项目资产目录 |
|---|---|---|---|
| 角色 | `CHAR-` | `docs/art-specs/CHAR-001.md` | `Assets/Art/Characters/CHAR-001/` |
| 环境 | `ENV-` | `docs/art-specs/ENV-001.md` | `Assets/Art/Environments/ENV-001/` |
| 道具 | `PROP-` | `docs/art-specs/PROP-001.md` | `Assets/Art/Props/PROP-001/` |
| 特效 | `VFX-` | `docs/art-specs/VFX-001.md` | `Assets/Art/VFX/VFX-001/` |
| 界面 | `UI-` | `docs/art-specs/UI-001.md` | `Assets/Art/UI/UI-001/` |
| 渲染 | `RENDER-` | `docs/art-specs/RENDER-001.md` | `Assets/Art/Shaders/`（试验期材质 `Assets/Art/Materials/`） |

- 编号三位数递增，**永不复用**（废弃编号保留并在索引标记 `deprecated`）。
- 项目资产文件名使用去连字符前缀：`CHAR001_Body.fbx`、`CHAR001_Albedo.png`；无空格、无中文。

## 2. 状态流转

```
draft（撰写中）
 → brief-ready（§1 prompt 可用，可出给外部）
 → generated（生成产物已返回，待导入）
 → imported（已落位项目目录）
 → accepted（验收 checklist 全过）
```

状态更新须同时更新：本文件 §5 索引、规格文件头部状态行。

## 3. 全局硬约束（每份规格自动继承，不得逐份重新发明）

1. **引擎/管线**：Tuanjie 2022.3 + URP；单位 1 unit = 1 m；材质 URP Lit。
2. **付费红线**：皮肤/外观只允许是 Presentation 层资源（贴图、材质、网格），绝不携带数值或逻辑字段。一切可商业化外观差异必须在规格中声明**皮肤接口**（角色类）。
3. **视角可读性**：游戏同时存在俯视角与平视角关卡，任何角色/道具必须在**两种相机角度**下验收可读性。
4. **时停表现**：需要发光的部位必须走**独立 Emission 通道**（mask 分离），保证滤镜去饱和时可保留高亮、且可被皮肤系统整体替换。
5. **分层纪律**：美术资产只进 Presentation；数值（伤害、判定）一律在 Data 层 ScriptableObject，不写入美术资产。
6. **双时间轴**：玩家角色动画走 **unscaled time**（真实时间恒流）；世界物（敌人、碎块）动画走 **scaled time**。动画类需求必须声明归属时间轴。
7. **编辑可达性**（2026-11-15 强制）：资产**落位的同时**必须登记进编辑地图（登记表 `Assets/Data/EditMapCatalog.asset`；Unity 菜单 `Tools → SWORD 编辑地图` 按模块分类可视化导航、点击直达）。资产落地而未登记 EditMap 的，视为导入未完成（验收 Checklist 固定末项，见 §4）。

## 4. 规格模板章节（新建规格时复制此骨架）

```
# ART-SPEC <编号> · <名称>
> 状态、类型、用途
## 0. 元信息与决策记录
## 1. 一页 Brief（可直接复制给生成 AI）
   1.1 英文主 prompt（首选）
   1.2 中文对照（中文工具 / 人类画师）
   1.3 3D 生成阶段 prompt（概念图定稿后用）
## 2. 外观锚点清单（逐项写死 + 走样警告）
## 3. 色彩板（hex 表）
## 4. 技术规格（面数/贴图/骨骼/单位/材质）
## 5. 发光与皮肤接口
## 6. 视角可读性约束
## 7. 推荐生成流水线
## 8. 导入验收 Checklist
## 9. 动画需求（角色类适用）
## 10. 变更记录
```

- 非角色类资产可省略 §5/§9；**§8 验收清单任何资产不得省略，且固定最后一项 = 已在编辑地图（`Assets/Data/EditMapCatalog.asset`）登记**。

## 5. 索引

| 编号 | 名称 | 类型 | 状态 |
|---|---|---|---|
| CHAR-001 | 凛 RIN（工作名） | 3D 角色 | draft |
| VFX-001 | 斩击与碎裂 | 特效（程序化） | imported |
| VFX-002 | 时停界膜 | 特效（全屏后处理） | imported |
| RENDER-001 | darklight 角色渲染（硬光影 · 二分 · 色阶分离） | 渲染规格（试验） | draft |
