# ART-SPEC CHAR-001 · 凛 RIN（工作名）

> 状态：**draft v0.1 · ⚠风格作废待重写（2026-11-17）** · 类型：3D 角色 · 用途：AI 生成优先，双向（对外 prompt / 对内验收）
> ⚠变更记录：2026-11-17 用户定向——项目美术全面参考 **SUPERHOT**（白环境/红敌人/黑道具的极简三色体系），本规格 §1-§2 的「风格化低模+霓虹」方向与黄绿/护目镜等外观定义**全部作废**，待按 Superhot 体系重写（凛的外观基调建议：黑色身形+青色时停点缀，围巾与电路纹身待重议）。§3-§10 的规格骨架与流程仍然有效。
> 关联：`docs/01-GDD.md` §2 双时间轴 · `docs/02-ARCH.md` §2 皮肤=Presentation · 体系规则见 `docs/art-specs/README.md`

## 0. 元信息与决策记录

| 项 | 值 |
|---|---|
| 编号 | CHAR-001 |
| 工作名 | 凛 RIN（暂名，可改） |
| 定位 | 首个可玩角色（标准流速表：静止 0.00x / 蓄力 0.10x / 移动 1.00x） |
| 决策（2026-11-14） | ① 3D 风格化低模+霓虹发光（否决纯像素/纯 2D）② 女性·利落身形 ③ 规格用途 = 给 AI 生成 |

**为什么是 3D**：场景已定 3D + 关卡相机档案；斩击反弹/流斩/碎裂均为 3D 空间判定；回放需自由运镜。若未来想要像素味，用全屏像素化后处理实现，**不改角色资产类型**。

## 1. 一页 Brief（可直接复制给生成 AI）

### 1.1 概念图主 Prompt（英文 · 首选）

```
Full-body character concept art, front view, standing pose, of a cyberpunk wasteland swordswoman.
A lean, athletic young woman with platinum-silver short hair (sharp chin-length bob, slightly tousled).
She wears an oversized dark charcoal techwear jacket with utility straps, zippers and functional
pockets — a baggy, relaxed silhouette; fitted dark-gray athletic shorts; functional knee-high combat
socks; a long scarlet-red scarf trailing behind her. Glowing cyan circuit-line tattoos run across the
left side of her face and down her neck, emitting soft neon light. She holds a tachi — a slender
single-edged long katana with a pale silver blade and dark cloth-wrapped handle — at her side, blade
pointing down. Style: stylized semi-realistic game character, clean bold silhouette, about 6.5 to 7
heads tall, subtle anime influence with grounded proportions. Color palette: charcoal-black jacket,
dark-gray shorts, scarlet-red scarf, cyan glow accents, warm-tan skin. Background: plain light-gray
studio backdrop, even soft lighting, no scenery. Entire body visible head to feet.
```

Negative（支持负向提示的工具使用）：

```
photorealistic, high heels, heavy armor plates, excessive jewelry, extra limbs, blurry, cluttered
background, multiple characters, cropped body
```

### 1.2 中文对照（中文生成工具 / 人类画师）

赛博废土世界的女性剑客「凛」：利落运动身形的年轻女性，铂银色利落短发（下颌长度碎发 bob）。
身穿**炭黑色宽大机能风外套**（多口袋、拉链、束带，廓形松垮）；深灰色运动短裤；机能风及膝长袜；
一条**绯红色长围巾**在身后拖尾。**左脸至脖颈有荧光青色电路纹身**，发出柔和霓虹光。手持**太刀**
（细长直背单刃、银白刀身、深色缠绳刀柄），垂于体侧、刀尖向下。风格：风格化半写实游戏角色，
剪影干净醒目，约 6.5~7 头身，微动漫感但比例扎实。配色：炭黑外套 / 深灰短裤 / 绯红围巾 /
荧光青点缀 / 暖褐肤色。背景：浅灰摄影棚背景，均匀柔光，无场景。全身完整可见。

### 1.3 3D 生成阶段 Prompt（概念图定稿后转 3D 用）

```
Stylized 3D game character model, A-pose, full body. Character: lean athletic young woman,
platinum-silver short bob hair, oversized charcoal-black techwear jacket with utility straps and
pockets, dark-gray athletic shorts, knee-high combat socks, long scarlet-red scarf, glowing cyan
circuit tattoos on the left side of her face and neck, holding a slender silver-blade tachi katana.
Low-poly clean topology, flat stylized surfaces with hand-painted feel, PBR textures, separate
emission map for the cyan facial tattoos, 2048x2048 texture set.
```

- 生成时随附本规格 §4 作为硬性验收标准。

## 2. 外观锚点清单（逐项写死 · 走样即打回）

| # | 锚点 | 规格要求 | 高风险走样点（Negative 警告） |
|---|---|---|---|
| 1 | 发型 | 铂银色短 bob，下颌长度，微碎发，不遮眼 | 生成长发/双马尾/遮眼刘海；银色变苍老白发 |
| 2 | 上衣 | 炭黑宽大机能外套：多口袋+束带+拉链，下摆过臀 | 变紧身衣；变军装/西装；加铠甲 |
| 3 | 下装 | 深灰运动短裤 + 及膝机能长袜 | 变长裤；变裙子；配高跟鞋 |
| 4 | 面部纹路 | 左脸+脖颈，荧光青电路纹，细线条、非大面积 | 只画脸颊一小点；蔓延全身；变红/紫色 |
| 5 | 围巾 | 绯红长围巾，尾端两片，过腰长度，随移动拖尾 | 变披风；变腰带；短到看不见 |
| 6 | 太刀 | 细长直背单刃，银白刀身，深灰缠绳柄 | 变巨剑/中国剑；刀身过宽；加雕花 |
| 7 | 体型 | 女性·利落精瘦·肩窄腰细·运动感；6.5~7 头身 | 过度性感化；过度写实；Q 版二头身 |
| 8 | 手足 | 平底机能靴；运动手套（默认可选项，二选一均可接受） | 高跟鞋（**绝对禁止**） |

## 3. 色彩板

| 部位 | 色名 | Hex | 用途说明 |
|---|---|---|---|
| 头发 | 铂银灰 | `#D4D9DE` | 俯视角识别主锚点之一 |
| 外套 | 炭黑 | `#1B1E23` | 主体体积色 |
| 外套点缀 | 军灰 | `#3A4048` | 拉链/束带/口袋边 |
| 短裤 | 深灰 | `#2B3036` | 与外套保持明度差 |
| 长袜 | 哑黑 | `#212529` | 腿部 |
| 围巾 | 绯红 | `#C8283C` | **移动方向指示器**，全身唯一暖色大色块 |
| 面部纹路 | 荧光青 | `#4DE8FF` | Emission 发光，唯一冷光锚点 |
| 皮肤 | 暖褐 | `#C9A287` | 避免冷白（与发色混淆） |
| 刀身 | 银白 | `#E8EBEE` | 略亮于发色，刀光特效基底 |
| 刀柄 | 缠绳深灰 | `#33383F` | — |

- 配色逻辑：主体为「炭黑+银灰」，仅两处高饱和——**围巾红（暖）** 与 **纹路青（冷）**，互为补色，构成角色识别性。

## 4. 技术规格（3D 交付硬标准）

| 项 | 规格 | 说明 |
|---|---|---|
| 模型类型 | Skinned Mesh + Humanoid 骨骼 | 自动绑骨/重定向友好 |
| 面数预算 | 身体 ≤ 20,000 tris；太刀 ≤ 3,000 tris | 风格化低模，总预算 23k |
| 贴图 | 1 套 2048×2048：Albedo + Normal + Emission mask | Emission 必须独立通道（见 §5） |
| 材质 | URP Lit，≤ 2 个材质槽（身体、武器） | 导入后零 shader 改造成本 |
| 骨骼 | Mixamo 兼容 22 骨 Humanoid + 围巾骨骼链 3~4 节 + 右手武器挂点 socket | 围巾用骨骼链（可控、回放友好），不用实时布料 |
| 单位与朝向 | 1 unit = 1 m；身高 1.70 m；导入后 root scale = 1；Z+ 朝前 | Tuanjie/Unity 标准约定 |
| 比例 | 约 6.5~7 头身 | 风格化但非 Q 版 |

## 5. 发光与皮肤接口（付费红线相关）

1. **Emission 独立 mask**：面部纹路（及未来刀光气槽）走独立 Emission 贴图通道，强度建议 2~4。验收时必须能**单独关闭纹路发光**且贴图不失真。
2. **皮肤接口**：可商业化外观 = Albedo / Emission / 局部网格替换（发型、围巾造型变体等）。**禁止**任何数值、判定、动画时长差异进入皮肤。
3. **时停配合**：GDD 定稿——静止 0.00x 时世界去饱和/灰化，**玩家与刀光保持全彩高亮**。荧光青纹路是「时停中仍然鲜活」的核心视觉信号，必须可被滤镜系统单独保留。

## 6. 视角可读性约束（本作特色 · 外部最易忽略）

- **俯视角关卡**（相机约 45°~90° 俯视）：
  - 肩部剪影 + 宽大外套轮廓一眼可辨；
  - **围巾 = 移动方向指示器**（拖尾背向运动方向），长度必须过腰；
  - 银发与地面环境需保持色相对比（环境规格另行遵守本条）。
- **平视角关卡**：正面/侧面轮廓清晰，太刀垂持姿态不与围巾剪影互糊。
- **验收方式**：导入后以俯视 45°、俯视 90°、平视三种相机各截图一张核对（见 §8）。

## 7. 推荐生成流水线（AI 生成走法）

```
① 概念图：用 §1.1 prompt 出全身立绘（可多轮挑选）
② 四视图：用选定概念图生成 front / left / back / right 正交视图
③ 人工审核四视图（对照 §2 锚点清单逐项核对）
④ 3D 生成：四视图 → 3D 模型（PBR 开、含独立 emission）
⑤ 绑骨：Mixamo 兼容 22 骨绑定（§4 骨骼规格）
⑥ 导入：按 §8 Checklist 验收
```

- 原则：**每步产物人工审核后再进下一步**；概念图未定稿前不烧 3D 生成额度。

## 8. 导入验收 Checklist（外部 → 项目）

| # | 检查项 | 通过标准 |
|---|---|---|
| 1 | 单位缩放 | root scale = 1，量得身高 ≈ 1.70 m，Z+ 朝前 |
| 2 | Humanoid 映射 | Avatar 配置无红叉，22 骨全映射 |
| 3 | 面数 | ≤ §4 预算 |
| 4 | 材质连线 | URP Lit；Emission mask 正确发光且可单独关闭 |
| 5 | 围巾骨骼链 | 3~4 节可控（拖尾测试） |
| 6 | 视角可读性 | 俯视 45° / 90° / 平视截图三张，对照 §6 通过 |
| 7 | 命名 | `CHAR001_` 前缀，无空格无中文文件名 |
| 8 | 落位 | `Assets/Art/Characters/CHAR-001/`；原始文件入 `Raw/` 子目录 |
| 9 | meta 稳定 | 导入后不再改名（GUID 稳定） |
| 10 | EditMap 登记 | 资产与编辑接口已登记进 `Assets/Data/EditMapCatalog.asset`（编辑地图），未登记视为导入未完成 |

## 9. 动画需求（M1 后期 · 本规格阶段只要求绑骨，不要求动画）

最小集（玩家动画走 **unscaled time**，见 README §3-6）：idle（呼吸+围巾飘）、run、charge（蓄力姿态）、slash（水平出刀）。动画规格后续单独立 `CHAR-001-ANIM.md`（暂定名）。

## 10. 变更记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v0.1 | 2026-11-14 | 初版：三项决策拍板（3D 低模霓虹 / 女性利落 / AI 生成优先），全章建立 |
