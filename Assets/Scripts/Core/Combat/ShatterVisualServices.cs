using System;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 碎裂表现服务（Core 纯静态契约，2026-12-02 阶段 2-2）：
    /// 把「材质 / shader 的创建」从 Core 下沉到表现层——Core 只声明委托与带兜底的取值方法，
    /// 实现由 <c>Sword.Presentation.ShatterVisualFactory</c> 在进 Play 前注册（Core 不引用 Presentation）。
    /// 未注册时保持旧行为（直接 <c>new Material(...)</c> / <c>Shader.Find(...)</c>），且任何 null / 空 shader
    /// 都只返回 null、不抛异常。
    /// </summary>
    public static class ShatterVisualServices
    {
        /// <summary>碎块白热变体：由源材质派生一份开启 _EMISSION 的共享变体（同源材质复用）。</summary>
        public static Func<Material, Material> HotDebrisVariant;

        /// <summary>无光照材质：按「主 shader 名 → 兜底 shader 名」创建（HDR 颜色由调用方设置）。</summary>
        public static Func<string, string, Material> UnlitMaterial;

        /// <summary>切面材质：模板非空时克隆模板（保留 shader 与美术底子），否则按 shader 名兜底。</summary>
        public static Func<Material, Material> CutFaceMaterial;

        /// <summary>
        /// 可视基础体：为一个已创建的 GameObject 挂上渲染外壳（MeshFilter + MeshRenderer 或 Primitive 网格）。
        /// 只负责渲染组件，不得添加或修改 Collider / Rigidbody（物理归 Core 决定）。
        /// </summary>
        public static Action<GameObject, PrimitiveType> AttachPrimitiveVisual;

        /// <summary>切片网格可视：为子物体挂 MeshFilter + MeshRenderer 并设置 sharedMesh（渲染组件归表现层）。</summary>
        public static Func<GameObject, Mesh, MeshRenderer> AttachMeshVisual;

        /// <summary>
        /// 基础可视体（2B2）：创建只含网格与渲染器的物体并设置 localScale，**不含任何 Collider**。
        /// 碰撞体由 Core 的 PrimitiveBody 按基线显式添加，保证与旧 CreatePrimitive 路径逐项一致。
        /// </summary>
        public static Func<PrimitiveType, Vector3, GameObject> CreateBody;

        /// <summary>给可视体设置共享材质（工厂未注册时调用方回退到 GetComponent&lt;Renderer&gt;）。</summary>
        public static Action<GameObject, Material> AssignBodyMaterial;

        /// <summary>基础可视体：工厂未注册时返回 null，调用方须回退到 GameObject.CreatePrimitive。</summary>
        public static GameObject TryCreateBody(PrimitiveType type, Vector3 scale)
        {
            return CreateBody == null ? null : CreateBody(type, scale);
        }

        /// <summary>设置可视体材质：返回 false 表示工厂未注册、未处理。</summary>
        public static bool TryAssignBodyMaterial(GameObject go, Material material)
        {
            if (go == null || AssignBodyMaterial == null) return false;
            AssignBodyMaterial(go, material);
            return true;
        }

        /// <summary>
        /// 把可视外壳挂到物体上。返回 false 表示工厂未注册、未处理，调用方须保留自身的兜底路径。
        /// </summary>
        public static bool TryAttachPrimitiveVisual(GameObject go, PrimitiveType type)
        {
            if (go == null || AttachPrimitiveVisual == null) return false;
            AttachPrimitiveVisual(go, type);
            return true;
        }

        /// <summary>切片网格可视：工厂未注册时返回 null（调用方回退到自建 MeshRenderer）。</summary>
        public static MeshRenderer TryAttachMeshVisual(GameObject child, Mesh mesh)
        {
            if (child == null || AttachMeshVisual == null) return null;
            return AttachMeshVisual(child, mesh);
        }

        /// <summary>
        /// 碎块白热变体：工厂非空走工厂；否则等价于旧的 <c>new Material(source)</c>。
        /// </summary>
        public static Material GetHotDebrisVariant(Material source)
        {
            if (HotDebrisVariant != null) return HotDebrisVariant(source);
            if (source == null) return null;
            return new Material(source);
        }

        /// <summary>
        /// 无光照材质：工厂非空走工厂；否则按旧的 <c>Shader.Find(primary)</c> → <c>Shader.Find(fallback)</c> → <c>new Material</c>。
        /// 两个 shader 都找不到时返回 null（旧实现会构造空 shader 材质并报错）。
        /// </summary>
        public static Material GetUnlitMaterial(string primary, string fallback)
        {
            if (UnlitMaterial != null) return UnlitMaterial(primary, fallback);

            Shader shader = FindShader(primary);
            if (shader == null) shader = FindShader(fallback);
            return shader != null ? new Material(shader) : null;
        }

        /// <summary>
        /// 切面材质：工厂非空走工厂；否则 template 非空克隆模板，否则退回 <see cref="GetUnlitMaterial"/>。
        /// </summary>
        public static Material GetCutFaceMaterial(Material template, string primary, string fallback)
        {
            if (CutFaceMaterial != null) return CutFaceMaterial(template);
            if (template != null) return new Material(template);
            return GetUnlitMaterial(primary, fallback);
        }

        private static Shader FindShader(string shaderName)
        {
            return string.IsNullOrEmpty(shaderName) ? null : Shader.Find(shaderName);
        }
    }
}
