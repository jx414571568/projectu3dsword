using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Presentation
{
    /// <summary>
    /// 碎裂表现工厂（表现层实现，2026-12-02 阶段 2-2）：
    /// 把原先内联在 Core（DebrisSpawner / EnemyBullet / PlayerProjectile / SliceSpawner）里的
    /// <c>Shader.Find</c> 与 <c>new Material</c> 原样搬到这里，通过 <see cref="ShatterVisualServices"/>
    /// 的静态委托注册给 Core。视觉参数与旧实现逐项一致（白热变体的命名与 _EMISSION、无光照 shader 兜底、
    /// 切面模板克隆）；进 Play 前注册（ShatterVFX.Awake，另有 BeforeSceneLoad 兜底）。
    /// </summary>
    public static class ShatterVisualFactory
    {
        /// <summary>把三个材质工厂挂到 Core 的静态契约上（幂等）。</summary>
        public static void Register()
        {
            ShatterVisualServices.HotDebrisVariant = CreateHotDebrisVariant;
            ShatterVisualServices.UnlitMaterial = CreateUnlitMaterial;
            ShatterVisualServices.CutFaceMaterial = CreateCutFaceMaterial;
            ShatterVisualServices.AttachMeshVisual = AttachMeshVisual;
            ShatterVisualServices.CreateBody = CreateBody;
            ShatterVisualServices.AssignBodyMaterial = AssignBodyMaterial;
        }

        private static Mesh sphereMesh;
        private static Mesh cubeMesh;

        /// <summary>
        /// 基础可视体（2B2）：只创建网格与渲染器，不含 Collider（碰撞体由 Core 的 PrimitiveBody 添加）。
        /// 阴影设置与 CreatePrimitive 默认值一致（投射 + 接收）。
        /// </summary>
        private static GameObject CreateBody(PrimitiveType type, Vector3 scale)
        {
            var go = new GameObject(type + "Body");
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetPrimitiveMesh(type);
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            go.transform.localScale = scale;
            return go;
        }

        private static void AssignBodyMaterial(GameObject go, Material material)
        {
            if (go == null) return;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = material;
        }

        /// <summary>取内置基础网格（与 CreatePrimitive 使用的是同一份共享网格）。</summary>
        private static Mesh GetPrimitiveMesh(PrimitiveType type)
        {
            if (type == PrimitiveType.Cube)
            {
                if (cubeMesh == null)
                    cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                return cubeMesh;
            }

            if (sphereMesh == null)
                sphereMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            return sphereMesh;
        }

        /// <summary>
        /// 切片网格可视（B1）：为切片子物体挂 MeshFilter + MeshRenderer，设置网格与阴影。
        /// 只负责渲染组件；材质由调用方按切面规则逐项赋值（保持原行为）。
        /// </summary>
        private static MeshRenderer AttachMeshVisual(GameObject child, Mesh mesh)
        {
            var mf = child.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = child.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            return mr;
        }

        /// <summary>不依赖场景组件的注册兜底：任何 Play 会话在首个场景加载前就绪。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoRegister() => Register();

        /// <summary>
        /// 碎块白热变体：克隆源材质并开启自发光（_EMISSION + 实时 GI），
        /// 逐实例颜色仍由 DebrisPiece 的 MaterialPropertyBlock 驱动。
        /// </summary>
        private static Material CreateHotDebrisVariant(Material source)
        {
            if (source == null) return null;

            var clone = new Material(source)
            {
                name = source.name + "_DebrisHot",
            };
            if (clone.HasProperty("_EmissionColor"))
            {
                clone.EnableKeyword("_EMISSION");
                clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            return clone;
        }

        /// <summary>无光照材质：Universal 粒子 Unlit → Sprites/Default 兜底（两者都缺失时返回 null）。</summary>
        private static Material CreateUnlitMaterial(string primary, string fallback)
        {
            Shader shader = string.IsNullOrEmpty(primary) ? null : Shader.Find(primary);
            if (shader == null && !string.IsNullOrEmpty(fallback)) shader = Shader.Find(fallback);
            return shader != null ? new Material(shader) : null;
        }

        /// <summary>
        /// 切面材质：优先克隆 <see cref="CutDissolveStyle.Template"/>（保留美术参数底子）；
        /// 模板缺失时按 shader 名查找溶解 shader，再缺则退回无光照材质（绝不出现洋红）。
        /// </summary>
        private static Material CreateCutFaceMaterial(Material template)
        {
            Shader shader = template != null ? template.shader : null;
            if (shader == null || shader.name != CutDissolveStyle.ShaderName)
                shader = Shader.Find(CutDissolveStyle.ShaderName);
            if (shader == null)
                return CreateUnlitMaterial("Universal Render Pipeline/Unlit", "Sprites/Default");

            return template != null && template.shader == shader
                ? new Material(template)
                : new Material(shader);
        }
    }
}
