using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 基础体创建（2B2，2026-12-08）：把「网格 + 渲染器」的创建下沉到表现层工厂
    /// （<see cref="ShatterVisualServices.CreateBody"/>），Core 只决定碰撞体与刚体。
    /// 工厂未注册时回退到旧的 <c>GameObject.CreatePrimitive</c>，行为与旧实现一致。
    ///
    /// 碰撞体必须与旧路径逐项一致（依据 docs/review/S3-CollisionBaseline.zh-CN.md）：
    /// - Sphere：<c>SphereCollider.radius = 0.5</c>。非均匀缩放下按**最大轴**换算半径，
    ///   因此敌弹 localScale(0.18,0.18,0.5) 的碰撞球直径是 0.5，不是 0.18。改这里会直接改动命中手感。
    /// - Cube：<c>BoxCollider.size = 1</c>，碰撞盒严格随各轴缩放。
    /// </summary>
    public static class PrimitiveBody
    {
        /// <summary>CreatePrimitive(Sphere) 的默认球半径，迁移时必须保持。</summary>
        public const float PrimitiveSphereRadius = 0.5f;

        /// <summary>
        /// 创建一个带网格、渲染器与等价碰撞体的基础体。
        /// 表现层工厂负责网格与渲染器；碰撞体始终由这里添加，避免两个来源。
        /// </summary>
        public static GameObject Create(PrimitiveType type, Vector3 scale)
        {
            GameObject go = ShatterVisualServices.TryCreateBody(type, scale);
            if (go != null)
            {
                AddBaselineCollider(go, type);
                return go;
            }

            // 工厂未注册（如纯逻辑单测）：保持旧行为
            go = GameObject.CreatePrimitive(type);
            go.transform.localScale = scale;
            return go;
        }

        private static void AddBaselineCollider(GameObject go, PrimitiveType type)
        {
            if (type == PrimitiveType.Sphere)
            {
                SphereCollider sphere = go.AddComponent<SphereCollider>();
                sphere.radius = PrimitiveSphereRadius;
                return;
            }

            if (type == PrimitiveType.Cube)
            {
                BoxCollider box = go.AddComponent<BoxCollider>();
                box.size = Vector3.one;
                return;
            }

            // 其它形状当前未被使用，保底给一个与 CreatePrimitive 同尺寸的碰撞体
            BoxCollider fallback = go.AddComponent<BoxCollider>();
            fallback.size = Vector3.one;
        }
    }
}
