using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 切开表现生成器（2026-11-21）：把目标原模型沿切割平面一分为二，两半各自保留
    /// 原网格形状/UV/法线/材质（含全屏描边），并向切面两侧推开——取代原先的 27 块方块爆散。
    /// 切面法线取「世界 up × 刀向」：水平且垂直于刀向，因此两半是向左右分开而不是顺刀飞走。
    /// 若网格不可读/切分失败，返回 false，由调用方决定兜底。
    /// </summary>
    public static class SliceSpawner
    {
        public static float LinearDrag = 0.9f;
        public static float AngularDrag = 2.2f;
        /// <summary>斜向矢量：每片飞出方向 = 左右 + 该比例的前向（0.9 ≈ 42°）。</summary>
        public static float DiagonalForward = 0.9f;
        /// <summary>击飞窗口时长（真实秒）：切开后先播完这段位移/翻滚，再交回时停。
        /// 2026-11-26 用户定稿：0.35 → 0.6s（0.35s 太短，减速收尾在实时游玩里读不出来）。</summary>
        public static float FlightSeconds = 0.6f;
        /// <summary>击飞速度倍率：物理推力是按 0.1x 慢镜调的，换算成 0.35s 真实位移要压一档。</summary>
        public static float FlightSpeedScale = 0.32f;
        /// <summary>击飞窗口内的重力（比真实重力轻，保住"被撞飞"的上抛弧线）。</summary>
        public static float FlightGravity = 5f;
        /// <summary>出生瞬间的翻滚角（绕刀线法线 = 玩家左右轴，两半同向）——像被撞了一下向前翻。</summary>
        public static float SpinRollAngle = 26f;
        /// <summary>翻滚角速度（绕刀线法线，两半同向）；斩击慢镜下会继续转一点。</summary>
        public static float SpinRate = 11f;

        private struct Part
        {
            public Mesh Mesh;
            public Material[] Materials;
            public string Name;
        }

        public static bool SpawnHalves(GameObject source, Vector3 impactPoint, Vector3 impactDir,
            float force, float lifetime, int bornSlashId = 0, Color slashColor = default)
        {
            if (source == null) return false;

            var renderers = new List<Renderer>();
            foreach (Renderer r in source.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) renderers.Add(r);
            if (renderers.Count == 0) return false;

            // 整体世界包围盒（切割平面过中心，两半体积大致相当）
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Count; i++) bounds.Encapsulate(renderers[i].bounds);

            Vector3 normal = Vector3.Cross(Vector3.up, impactDir);
            if (normal.sqrMagnitude < 0.0001f) normal = Vector3.Cross(Vector3.forward, impactDir);
            if (normal.sqrMagnitude < 0.0001f) normal = Vector3.right;
            normal.Normalize();

            Vector3 origin = bounds.center;
            var plane = new Plane(normal, origin);

            var positive = new List<Part>();
            var negative = new List<Part>();
            var baked = new List<Mesh>();

            foreach (Renderer r in renderers)
            {
                Mesh mesh = MeshSlicer.GetSliceableMesh(r, out Transform meshTransform, out bool temporary);
                if (mesh == null) continue;
                if (temporary) baked.Add(mesh);

                if (!MeshSlicer.Slice(mesh, meshTransform, plane, origin, out Mesh pos, out Mesh neg))
                    continue;

                Material[] mats = r.sharedMaterials;
                if (pos != null) positive.Add(new Part { Mesh = pos, Materials = mats, Name = r.name });
                if (neg != null) negative.Add(new Part { Mesh = neg, Materials = mats, Name = r.name });
            }

            foreach (Mesh m in baked) Object.Destroy(m);

            if (positive.Count == 0 && negative.Count == 0) return false;

            // 切开瞬间的白热接缝（表现层画）：沿切口平面铺一张发光薄片，读得出「这一刀切在哪」
            Vector3 cutDir = impactDir.sqrMagnitude > 0.0001f ? impactDir.normalized : Vector3.forward;
            float seamLength = Mathf.Abs(Vector3.Dot(bounds.size, cutDir));
            Color seamTint = DebrisSpawner.SampleTint(renderers[0].sharedMaterial, new Color(0.92f, 0.92f, 0.93f));
            EventBus.Publish(new CutSeam(origin, normal, cutDir,
                Mathf.Max(0.2f, seamLength), Mathf.Max(0.2f, bounds.size.y), seamTint));

            Collider colA = null, colB = null;
            // 玩家突破动量：以玩家为原点，向刀线左右两侧推开，并顺着玩家前进方向带一段速度。
            Vector3 forward = impactDir.sqrMagnitude > 0.0001f ? impactDir.normalized : Vector3.forward;
            // ⚠ 2026-11-26 用户实测 bug：切开后左右半身互换位置。
            //   MeshSlicer 的 positive = 平面 +N 侧（dot > 0），半体必须沿自己那一侧飞出；
            //   之前 positive 传 -1 → 两半交叉换位。正半体 = +N，负半体 = -N。
            if (positive.Count > 0)
                colA = BuildHalf(source.name + "_HalfA", origin, positive, 1f, normal, forward, force, lifetime, bornSlashId, slashColor);
            if (negative.Count > 0)
                colB = BuildHalf(source.name + "_HalfB", origin, negative, -1f, normal, forward, force, lifetime, bornSlashId, slashColor);

            // 两半初始位置只相差一个薄层，物理解算会把它们顶住——
            // 逐对忽略彼此碰撞，让"向两边推开"真正发生。
            if (colA != null && colB != null) Physics.IgnoreCollision(colA, colB, true);

            return true;
        }

        private static Collider BuildHalf(string name, Vector3 origin, List<Part> parts, float pushSign,
            Vector3 normal, Vector3 forward, float force, float lifetime, int bornSlashId, Color slashColor)
        {
            GameObject root = new GameObject(name);
            int debrisLayer = ProjectLayers.DebrisLayer;
            if (debrisLayer >= 0) root.layer = debrisLayer;
            root.transform.SetPositionAndRotation(origin, Quaternion.identity);

            Bounds localBounds = new Bounds();
            bool hasBounds = false;
            var meshes = new Mesh[parts.Count];
            var ownedMaterials = new List<Material>(parts.Count);

            // 先合并局部包围盒：断面溶解材质要用它算「沿切面法线的跨度」（_CutPlaneSpan）
            for (int i = 0; i < parts.Count; i++)
            {
                meshes[i] = parts[i].Mesh;
                Bounds mb = parts[i].Mesh.bounds;
                if (!hasBounds) { localBounds = mb; hasBounds = true; }
                else localBounds.Encapsulate(mb);
            }
            if (!hasBounds) localBounds = new Bounds(Vector3.zero, Vector3.one * 0.5f);

            // 切面法线转到半体根局部空间：根会绕刀面法线滚转一个出生角，mesh 顶点是
            // 「世界 − origin」但由根变换解释，法线必须同步反旋（否则溶解起点方向偏）
            Quaternion spin = Quaternion.AngleAxis(SpinRollAngle, normal);
            Vector3 localNormal = Quaternion.Inverse(spin) * normal;
            float cutSpan = Mathf.Max(0.05f,
                Mathf.Abs(Vector3.Dot(localBounds.center, localNormal))
                + Mathf.Abs(Vector3.Dot(localBounds.extents, localNormal)));

            // 数字网格参考尺度：取最大两维的平均（与切面厚度无关）
            Vector3 halfSize = localBounds.size;
            float maxDim = Mathf.Max(halfSize.x, Mathf.Max(halfSize.y, halfSize.z));
            float minDim = Mathf.Min(halfSize.x, Mathf.Min(halfSize.y, halfSize.z));
            float midDim = halfSize.x + halfSize.y + halfSize.z - maxDim - minDim;
            float voxScale = Mathf.Max(0.05f, (maxDim + midDim) * 0.5f);

            for (int i = 0; i < parts.Count; i++)
            {
                Part part = parts[i];

                GameObject child = new GameObject(part.Name + "_Half");
                if (debrisLayer >= 0) child.layer = debrisLayer;
                child.transform.SetParent(root.transform, false);
                child.transform.localPosition = Vector3.zero;
                child.transform.localRotation = Quaternion.identity;
                child.transform.localScale = Vector3.one;

                // 渲染外壳经工厂创建（B1）；未注册时回退到原生 AddComponent，行为与原来一致。
                MeshRenderer mr = ShatterVisualServices.TryAttachMeshVisual(child, part.Mesh);
                if (mr == null)
                {
                    var mf = child.AddComponent<MeshFilter>();
                    mf.sharedMesh = part.Mesh;
                    mr = child.AddComponent<MeshRenderer>();
                }

                // submesh 0 = 原表面，submesh 1 = 双面断面；两者都换成本次的「数字溶解」材质
                // （继承目标本色/自发光/贴图，溶解从切面向整体推进，边缘取刀光色）。
                Material surface = part.Materials != null && part.Materials.Length > 0
                    ? part.Materials[0] : null;
                Material surfMat = CreateDissolveMaterial(surface, part.Name + "_Surface",
                    false, slashColor, localNormal, cutSpan, voxScale, part.Mesh.bounds.center);
                if (surfMat == null) surfMat = surface; // shader 缺失：退回原材质保底
                else ownedMaterials.Add(surfMat);

                Material capMat = null;
                if (part.Mesh.subMeshCount > 1)
                {
                    capMat = CreateDissolveMaterial(surface, part.Name + "_CutFace",
                        true, slashColor, localNormal, cutSpan, voxScale, part.Mesh.bounds.center);
                    if (capMat == null) capMat = CreateCapMaterial(surface, part.Name); // 旧断面兜底
                    if (capMat != null) ownedMaterials.Add(capMat);
                }
                mr.sharedMaterials = capMat != null ? new[] { surfMat, capMat } : new[] { surfMat };
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            // 沿切面法线各让开一段距离：两半刚出生就「已经分开」，时停冻结时也读得出被切开。
            // 时停下世界是冻住的（静止 0.00x），初始分离量就是玩家看到的全部——必须够大。
            float halfSpan = Mathf.Abs(Vector3.Dot(localBounds.extents, normal));
            float offset = Mathf.Clamp(halfSpan * 1.9f + 0.16f, 0.36f, 0.8f);

            // 以玩家为中心决定左右：两半必须各走各的一侧。
            // ⚠ 2026-11-21 实测 bug：曾经用「物体中心 - 玩家」投影到法线来定 side，
            //   两半共用同一个值——玩家只要稍微偏一点，两半就朝同一侧飞，看起来完全没分开。
            //   分边只能由刀面本身决定（pushSign），玩家位置只影响"推离player"的语义，不影响左右。
            float side = pushSign;
            // 斜向矢量：每片都沿「左右 + 前向」的对角线飞出去（不是纯侧移）
            Vector3 partDir = (normal * side + forward * DiagonalForward).normalized;

            root.transform.position = origin + partDir * offset + Vector3.up * 0.03f;
            // 顺着玩家前进方向滚翻（绕左右轴，两半同向）：不是左右各倒一边的外倒，
            // 而是「被撞了一下、顺着冲势翻过去」。
            root.transform.rotation = Quaternion.AngleAxis(SpinRollAngle, normal);

            var box = root.AddComponent<BoxCollider>();
            box.center = localBounds.center;
            box.size = Vector3.Max(localBounds.size, Vector3.one * 0.05f);
            box.sharedMaterial = SharedPhysMat;

            var rb = root.AddComponent<Rigidbody>();
            rb.mass = Mathf.Max(0.4f, localBounds.size.x * localBounds.size.y * localBounds.size.z * 8f);
            rb.drag = LinearDrag;
            rb.angularDrag = AngularDrag;
            rb.useGravity = true;

            // 不挡玩家（CharacterController.Move 不吃层矩阵，必须逐对忽略）
            PlayerController pc = Object.FindObjectOfType(typeof(PlayerController)) as PlayerController;
            if (pc != null)
                foreach (Collider playerCol in pc.GetComponentsInChildren<Collider>())
                    if (playerCol != null) Physics.IgnoreCollision(box, playerCol, true);

            // 突破动量：沿斜向（左右 + 前向对角线）飞出去 + 上抛
            Vector3 push = partDir * force + forward * (force * 0.15f) + Vector3.up * 0.9f;

            float extent = localBounds.size.magnitude;
            var piece = root.AddComponent<SlicedHalfPiece>();
            piece.Init(lifetime, extent, bornSlashId, localBounds.size,
                meshes, ownedMaterials.ToArray(), slashColor);

            // 击飞窗口（真实时间 0.35s）：切开后先按冲击矢量飞出去并衰减，再把剩余动量交还物理。
            // 不这么做的话，静止时世界是 0.00x，刚切出的两半会当场定格——看不到"被击飞"的过程。
            piece.BeginFlight(push * FlightSpeedScale, normal, SpinRate, FlightSeconds, FlightGravity);
            return box;
        }

        /// <summary>
        /// 斩切面数字溶解材质（2026-11-29）：底色/自发光/贴图继承目标，溶解从切面向整体推进，
        /// 边缘与前沿取刀光色；断面（cutFace）走无光照内芯，表面沿用源材质的 Lit/Unlit 着色模式。
        /// shader 缺失（未导入）时返回 null，由调用方退回旧材质，绝不出现洋红。
        /// </summary>
        private static Material CreateDissolveMaterial(Material source, string name, bool cutFace,
            Color slashColor, Vector3 cutNormalLocal, float cutSpan, float voxScale, Vector3 outlineCenter)
        {
            // 材质创建下沉表现层（ShatterVisualServices）：模板克隆 / 溶解 shader 查找 / 无光照兜底
            // 全在工厂里（Core 不再直接 Shader.Find / new Material）。
            Material m = ShatterVisualServices.GetCutFaceMaterial(
                CutDissolveStyle.Template, "Universal Render Pipeline/Unlit", "Sprites/Default");
            if (m == null) return null;
            m.name = name;

            Color tint = new Color(0.9f, 0.9f, 0.9f, 1f);
            Color emission = Color.black;
            bool lit = false;
            Texture tex = null;
            Vector2 texScale = Vector2.one;
            Vector2 texOffset = Vector2.zero;

            if (source != null)
            {
                if (source.HasProperty("_BaseColor")) tint = source.GetColor("_BaseColor");
                else if (source.HasProperty("_Color")) tint = source.GetColor("_Color");
                else if (source.HasProperty("_BaseCol")) tint = source.GetColor("_BaseCol"); // 自绘 shader（CuttablePanel 等）

                // 再斩时源材质就是本 shader：着色模式必须沿用（否则白色物体再斩一次会变平涂）
                bool own = source.shader != null && source.shader.name == CutDissolveStyle.ShaderName;
                lit = own ? source.GetFloat("_LightingMode") < 0.5f : IsLitShader(source.shader);

                if (source.HasProperty("_EmissionColor") && (own || source.IsKeywordEnabled("_EMISSION")))
                    emission = source.GetColor("_EmissionColor");

                if (source.HasProperty("_BaseMap"))
                {
                    tex = source.GetTexture("_BaseMap");
                    texScale = source.GetTextureScale("_BaseMap");
                    texOffset = source.GetTextureOffset("_BaseMap");
                }
                else if (source.HasProperty("_MainTex"))
                {
                    tex = source.GetTexture("_MainTex");
                    texScale = source.GetTextureScale("_MainTex");
                    texOffset = source.GetTextureOffset("_MainTex");
                }
            }

            // 断面继承本色（2026-11-30 用户口径：以原生色底为主，CutFaceTint 默认 1 = 不压暗）；表面原样继承
            float capK = Mathf.Clamp(CutDissolveStyle.CutFaceTint, 0.3f, 1.2f);
            m.SetColor("_BaseColor", cutFace
                ? new Color(tint.r * capK, tint.g * capK, tint.b * capK, 1f)
                : tint);
            m.SetColor("_EmissionColor", emission);
            m.SetTexture("_BaseMap", tex != null ? tex : Texture2D.whiteTexture);
            m.SetTextureScale("_BaseMap", texScale);
            m.SetTextureOffset("_BaseMap", texOffset);

            // 数字/数据的强调色：默认取自目标自身（2026-11-30 用户口径「基于原生色底」——
            // 固定青白会把近黑构件的断面整体染青）。有 _EdgeCol 的自绘 shader 用其边缘色（构件=品红）。
            Color accent;
            if (CutDissolveStyle.AccentFromObject && source != null)
            {
                accent = source.HasProperty("_EdgeCol") ? source.GetColor("_EdgeCol") : tint;
                float lum = 0.299f * accent.r + 0.587f * accent.g + 0.114f * accent.b;
                if (lum < 0.35f)
                {
                    // 暗/高饱和目标（红敌、近黑构件）：同色系提亮后再向白热芯混 —— 红底上的红字读不出来，
                    // 白热强调色才符合「敌人红 + 白热芯」的既有语汇。
                    Color hot = new Color(accent.r * 2.4f + 0.06f, accent.g * 2.4f + 0.06f, accent.b * 2.4f + 0.06f, 1f);
                    accent = Color.Lerp(hot, new Color(1.7f, 1.66f, 1.62f, 1f), 0.55f);
                }
                else
                {
                    accent = new Color(accent.r * 1.5f + 0.06f, accent.g * 1.5f + 0.06f, accent.b * 1.5f + 0.06f, 1f);
                }
            }
            else accent = CutDissolveStyle.DataColor;
            m.SetColor("_DataColor", accent);

            // 刀光色略压一档（与地面刀痕同样 *0.75 的 Bloom 收敛口径）；拿不到刀光色时用兜底色
            Color glow = slashColor == default(Color) ? CutDissolveStyle.DefaultSlashColor : slashColor;
            m.SetColor("_SlashColor", new Color(glow.r * 0.8f, glow.g * 0.8f, glow.b * 0.8f, 1f));

            m.SetVector("_CutPlaneNormal", cutNormalLocal);
            m.SetFloat("_CutPlaneSpan", cutSpan);
            m.SetFloat("_VoxScale", Mathf.Max(0.05f, voxScale));

            // 壳描边：颜色沿用全屏描边规则（亮物体深线 / 暗物体浅线）
            m.SetFloat("_OutlineOn", CutDissolveStyle.OutlineOn ? 1f : 0f);
            m.SetFloat("_OutlineWidth", Mathf.Max(0f, CutDissolveStyle.OutlineWidth));
            m.SetVector("_OutlineCenter", outlineCenter);
            // 壳描边画在物体外侧（背景一侧）：深色关卡必须用浅线，深线在深底上等于没有。亮底关卡要深线就改 VFXConfig.cutOutlineLight。
            m.SetColor("_OutlineColor", CutDissolveStyle.OutlineLight);
            m.SetFloat("_IsCutFace", cutFace ? 1f : 0f);
            m.SetFloat("_LightingMode", lit ? 0f : 1f);
            m.SetFloat("_Erode", 0f);
            m.SetFloat("_Cells", CutDissolveStyle.Cells);
            m.SetFloat("_Jitter", CutDissolveStyle.Jitter);
            m.SetFloat("_GlyphStrength", CutDissolveStyle.GlyphStrength);
            m.SetFloat("_GlyphDrift", CutDissolveStyle.GlyphDrift);
            m.SetFloat("_GlowStrength", CutDissolveStyle.GlowStrength);
            m.SetFloat("_DataStrength", CutDissolveStyle.DataStrength);
            m.SetFloat("_Softness", Mathf.Clamp(CutDissolveStyle.Softness, 0.01f, 0.6f));
            m.SetFloat("_ScanSpeed", Mathf.Max(0f, CutDissolveStyle.ScanSpeed));
            m.SetFloat("_DataCells", Mathf.Clamp(CutDissolveStyle.DataCells, 1f, 16f));
            m.SetFloat("_DataDensity", Mathf.Clamp01(CutDissolveStyle.DataDensity));
            m.SetFloat("_GlitchSplit", Mathf.Clamp(CutDissolveStyle.GlitchSplit, 0f, 0.2f));
            m.SetFloat("_ErrorChance", Mathf.Clamp(CutDissolveStyle.ErrorChance, 0f, 0.5f));
            m.SetFloat("_Seed", Random.value * 100f);
            // 模板可能被美术调试过：调试开关绝不能泄漏到实际半体
            if (m.HasProperty("_DebugGlyph")) m.SetFloat("_DebugGlyph", 0f);
            return m;
        }

        /// <summary>源材质是否走光照（Universal Lit / Standard…）；Unlit 与自绘 shader 走平涂。</summary>
        private static bool IsLitShader(Shader shader)
        {
            if (shader == null) return false;
            string n = shader.name;
            if (n.IndexOf("Unlit", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return n.IndexOf("Lit", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n == "Standard";
        }

        /// <summary>
        /// 断面材质：双面 Unlit、比表面略暗（新鲜断面是"内芯"，不是发光的白板）。
        /// 2026-11-21 实测：原色 ×1.25 会让白色物件切面变成一整块过曝白板——
        /// 和环境同亮度时完全读不出"切开了"，反而像模型破面。
        /// </summary>
        private static Material CreateCapMaterial(Material source, string name)
        {
            // 材质创建下沉表现层（ShatterVisualServices）：shader 查找/兜底在工厂里。
            Material m = ShatterVisualServices.GetUnlitMaterial(
                "Universal Render Pipeline/Unlit", "Sprites/Default");
            if (m == null) return null;
            m.name = name + "_CutFace";
            Color tint = new Color(0.9f, 0.9f, 0.9f, 1f);
            if (source != null)
            {
                if (source.HasProperty("_BaseColor")) tint = source.GetColor("_BaseColor");
                else if (source.HasProperty("_Color")) tint = source.GetColor("_Color");
            }
            // 略暗中性灰：与受光表面拉开明度差，切口在白色环境里也读得出来（不加暖色，避免整刀发黄）
            Color inner = new Color(tint.r * 0.62f, tint.g * 0.62f, tint.b * 0.63f, 1f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", inner);
            if (m.HasProperty("_Color")) m.SetColor("_Color", inner);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            return m;
        }

        private static PhysicMaterial sharedPhysMat;

        private static PhysicMaterial SharedPhysMat
        {
            get
            {
                if (sharedPhysMat == null)
                {
                    sharedPhysMat = new PhysicMaterial("SlicedHalf")
                    {
                        bounciness = 0.15f,
                        dynamicFriction = 0.7f,
                        staticFriction = 0.75f,
                        bounceCombine = PhysicMaterialCombine.Average,
                        frictionCombine = PhysicMaterialCombine.Average,
                    };
                }
                return sharedPhysMat;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => sharedPhysMat = null;
    }
}
