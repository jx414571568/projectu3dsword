# S3 前置：子弹与碎块碰撞基线

> 日期：2026-12-08　引擎：团结 2022.3.62t18 / URP
> 用途：2B2「子弹/碎块 CreatePrimitive 外壳下沉」的**验收基线**。迁移前后必须逐项一致。
> 测量方式：在编辑器内用与 Core 完全相同的 `GameObject.CreatePrimitive` + `localScale` 路径复现，读 `Collider.bounds.size`（未经游戏逻辑，纯几何）。

## 1. 实测几何（关键）

| 实体 | Primitive | localScale | Collider | 实测 bounds.size |
|---|---|---|---|---|
| EnemyBullet | Sphere | (0.18, 0.18, 0.5) | SphereCollider | **(0.5000, 0.5000, 0.5000)** |
| PlayerProjectile | Sphere | (0.16, 0.16, 0.45) | SphereCollider | **(0.4500, 0.4500, 0.4500)** |
| Debris | Cube | (sx, sy, sz) × 0.85 | BoxCollider | 与 localScale 相等（示例 0.425³） |

**这是本次基线最重要的发现**：`SphereCollider` 在非均匀缩放下按**最大轴**换算半径。

- 敌弹视觉宽 0.18，碰撞球直径却是 **0.5**，约为外观的 2.8 倍。
- 玩家投射物视觉宽 0.16，碰撞球直径 **0.45**，同理。
- 两颗弹体都"看着细、实际撞得宽"，这是当前命中手感的来源之一。

## 2. 迁移红线（2B2 必须保持）

若把 `CreatePrimitive` 换成"自建空物体 + 手动挂碰撞体"，下列任一项变化都会改变玩法：

1. **碰撞体世界尺寸**必须保持：敌弹 0.5³、投射物 0.45³、碎块 = localScale。
   - 若改用显式 `SphereCollider.radius`，需在**本地单位**下配置，再乘以缩放；不能直接按视觉尺寸 0.18 设半径。
2. **层**必须保持：敌弹 `Projectile`、玩家投射物 `PlayerProjectile`、碎块 `Debris`（见 `ProjectLayers`）。
3. **刚体参数**必须保持：
   - 敌弹 / 投射物：`useGravity=false`，`collisionDetectionMode=ContinuousDynamic`，velocity 由代码每帧按 FlowRate 重设。
   - 碎块：`mass=0.5`，`useGravity=true`，`drag=1.2`（`BurstDrag`），`angularDrag=2.5`（`BurstAngularDrag`）。
   - Unity 默认值参考：mass=1、drag=0、angularDrag=0.05、useGravity=true（仅作对照）。
4. **玩家投射物的 owner 忽略碰撞**必须在创建后立即生效（`Physics.IgnoreCollision` 遍历 owner 全部 Collider）。
5. **命中语义**保持：弹体 `OnCollisionEnter` 命中即 `Despawn()`（消散），可斩路径先 `PrepareSlashDestroy` 关碰撞体。
6. 对象名保持 `EnemyBullet` / `PlayerProjectile` / `Debris`（回放与调试按名识别）。

## 3. 迁移验收方法

迁移后重跑同一测量脚本，逐项比对：

```
敌弹      bounds.size == (0.5, 0.5, 0.5)     容差 1e-4
投射物    bounds.size == (0.45, 0.45, 0.45)  容差 1e-4
碎块      bounds.size == localScale          容差 1e-4
layer     三者与上文一致
rigidbody 参数与上文一致
```

再加一次 Play Mode 冒烟：敌弹命中玩家掉血、玩家投射物命中敌人掉血、碎块落地弹跳不穿过地面。

## 4. 现状与结论

- 基线已记录，**2B2 尚未开始**（S3 暂缓）。
- 迁移属于改变碰撞装配顺序的改动，必须先有本基线与冒烟结论，才可动手。
- 当前 `Core/ShatterVisualServices` 只覆盖材质与网格渲染（见 `ShatterVisualFactory`），尚未覆盖对象/碰撞体创建，因此 2B2 需要新增工厂契约。
