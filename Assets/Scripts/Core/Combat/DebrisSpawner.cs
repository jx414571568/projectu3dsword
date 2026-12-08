using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 碎块生成器：可破坏物与敌人死亡共用；碎块再斩的衍生小块共用。
    /// 碎块为物理体（scaled time）——时停中生成即悬浮，流速恢复瞬间齐爆（零特殊代码）。
    /// 爆发手感（2026-11-17 用户定稿 v2：有重量、有惯性、真被打飞）：
    /// 低阻尼保留动量 → 抛物线飞行 → 落地弹跳滚动；旧版 drag12 急停手感废弃（射程改按初速自由衰减）。
    /// 每实体爆发力度=自身 explosionForce（Inspector 可调）× BurstGain。
    /// 2026-11-21 池化：连锁斩击不再每次生成数百个物理体——固定复用 <see cref="MaxActivePieces"/> 块，
    /// 超限回收最老（回收时结束回放轨道，回放幽灵重演仍按历史轨道完整重现）。
    /// </summary>
    public static class DebrisSpawner
    {
        /// <summary>起始矢量增益：explosionForce 参数 × 此倍率 = 实际初速。</summary>
        public static float BurstGain = 6.5f;
        /// <summary>线性阻尼（1/s）：真实空气阻力级——初速大部分保留，碎块凭惯性飞散。</summary>
        public static float BurstDrag = 1.2f;
        /// <summary>角速度阻尼：防爆转（保留翻滚惯性）。</summary>
        public static float BurstAngularDrag = 2.5f;
        /// <summary>碎块再斩衍生小块的爆发力：比初爆温和，原地散开成小块、不乱飞。</summary>
        public static float SubBurstForce = 2.2f;

        /// <summary>同时存在的碎块上限（池上限）：超限回收最老的一块。</summary>
        public static int MaxActivePieces = 150;
        /// <summary>断面白热时长（游戏时间）：刚炸开整块短暂发白，之后回本色。</summary>
        public static float HeatSeconds = 0.12f;
        /// <summary>白热强度（HDR）：红敌断面接近白，白物断面只轻微提亮（白底可读性靠阴影与描边）。</summary>
        public static float HeatIntensity = 2.2f;

        private static readonly List<DebrisPiece> active = new List<DebrisPiece>(256);
        private static readonly Stack<DebrisPiece> free = new Stack<DebrisPiece>(256);
        private static readonly Dictionary<Material, Material> hotVariants = new Dictionary<Material, Material>();

        /// <summary>当前活跃碎块数（诊断/性能基线用）。</summary>
        public static int ActiveCount => active.Count;
        /// <summary>池中可复用数（诊断用）。</summary>
        public static int FreeCount => free.Count;

        /// <summary>碎块物理材质：落地弹跳+摩擦滚停（静态缓存，全部碎块共用）。</summary>
        private static PhysicMaterial piecePhysMat;

        private static PhysicMaterial GetPhysMat()
        {
            if (piecePhysMat == null)
            {
                piecePhysMat = new PhysicMaterial("DebrisPiece")
                {
                    bounciness = 0.3f,
                    dynamicFriction = 0.55f,
                    staticFriction = 0.6f,
                    bounceCombine = PhysicMaterialCombine.Average,
                    frictionCombine = PhysicMaterialCombine.Average,
                };
            }
            return piecePhysMat;
        }

        /// <summary>取材质本色（碎裂事件 Tint）：表现层据此派生碎屑配色（红敌→红、白物→白）。</summary>
        public static Color SampleTint(Material material, Color fallback)
        {
            if (material != null)
            {
                if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
                if (material.HasProperty("_Color")) return material.GetColor("_Color");
            }
            return fallback;
        }

        public static void SpawnCubeDebris(Bounds b, Vector3 impactPoint, Vector3 impactDir,
            int piecesPerAxis, float explosionForce, float pieceLifetime, Material pieceMaterial,
            int bornSlashId = 0, Vector3 inheritVelocity = default)
        {
            int n = Mathf.Max(1, piecesPerAxis);
            float sx = b.size.x / n;
            float sy = b.size.y / n;
            float sz = b.size.z / n;
            float shrink = 0.85f; // 碎块略小于格距，留出炸开间隙

            // 碎块不挡玩家：CharacterController.Move 不走层碰撞矩阵（实测层矩阵对其无效），
            // 必须逐对 IgnoreCollision（与玩家投射物出膛忽略 owner 碰撞同一模式）。
            // 玩家碰撞体每次爆裂查一次即可（一次碎裂的所有碎块共用）。
            PlayerController pc = Object.FindObjectOfType(typeof(PlayerController)) as PlayerController;
            Collider[] playerCols = pc != null ? pc.GetComponentsInChildren<Collider>() : null;

            Material hotMat = ResolveHotMaterial(pieceMaterial);

            for (int x = 0; x < n; x++)
            for (int y = 0; y < n; y++)
            for (int z = 0; z < n; z++)
            {
                Vector3 center = new Vector3(
                    b.min.x + sx * (x + 0.5f),
                    b.min.y + sy * (y + 0.5f),
                    b.min.z + sz * (z + 0.5f));

                DebrisPiece piece = Take(center, new Vector3(sx, sy, sz) * shrink, pieceMaterial, hotMat);
                if (piece == null) continue;

                if (playerCols != null)
                {
                    Collider pieceCol = piece.Col;
                    if (pieceCol != null)
                        for (int i = 0; i < playerCols.Length; i++)
                            if (playerCols[i] != null)
                                Physics.IgnoreCollision(pieceCol, playerCols[i], true);
                }

                // 爆开速度：从受击点向外 + 顺斩击方向 + 继承父块飞行速度（再斩时）；起始矢量放大（BurstGain）
                Vector3 away = center != impactPoint
                    ? (center - impactPoint).normalized
                    : Random.insideUnitSphere.normalized;
                float burst = explosionForce * BurstGain;
                piece.Launch(away * burst + impactDir * (burst * 0.35f) + inheritVelocity,
                    Random.insideUnitSphere * burst * 0.6f);

                piece.Init(pieceLifetime, bornSlashId, HeatSeconds);
            }
        }

        /// <summary>碎块再斩：把一块碎块再分成 2×2×2 小块（继承部分飞行速度；材质/剩余寿命沿用父块）。</summary>
        public static void ShatterPiece(DebrisPiece parent, Vector3 impactPoint, Vector3 impactDir, int slashId)
        {
            Collider col = parent.GetComponent<Collider>();
            if (col == null) return;
            Rigidbody prb = parent.GetComponent<Rigidbody>();
            Vector3 inherit = prb != null ? prb.velocity * 0.45f : Vector3.zero;
            SpawnCubeDebris(col.bounds, impactPoint, impactDir, 2, SubBurstForce,
                parent.RemainingLifetime, parent.SourceMaterial,
                slashId, inherit);
        }

        /// <summary>回收碎块：结束回放轨道 → 停物理 → 停用入池。任何销毁路径都必须走这里（池化纪律）。</summary>
        public static void Recycle(DebrisPiece piece)
        {
            if (piece == null) return;
            active.Remove(piece);

            // 池化后对象不会变成 null，回放采样器无法自动判定轨道结束——
            // 必须显式 EndTrack，否则回放里已回收的碎块会一直存在。
            Sword.Core.Replay.ReplayRecorder.Instance?.EndTrack(piece.transform);

            Rigidbody rb = piece.Rb;
            if (rb != null)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
            }
            Collider col = piece.Col;
            if (col != null) col.enabled = false;

            piece.gameObject.SetActive(false);
            free.Push(piece);
        }

        private static DebrisPiece Take(Vector3 pos, Vector3 scale, Material sourceMat, Material hotMat)
        {
            Prune();

            // 超限：最老的一块先让位（FIFO）。
            // 用 while 而非 if：上限被调低时 active 可能已在阈值之上，
            // 单次回收后立刻 Add 会净持平、永远降不下来（实测 bug）。
            int cap = Mathf.Max(1, MaxActivePieces);
            while (active.Count >= cap && active.Count > 0) Recycle(active[0]);

            DebrisPiece piece = null;
            while (free.Count > 0)
            {
                DebrisPiece candidate = free.Pop();
                if (candidate != null) { piece = candidate; break; }
            }
            if (piece == null) piece = CreatePiece();

            piece.gameObject.SetActive(true);
            var tr = piece.transform;
            tr.SetParent(null, false);
            tr.SetPositionAndRotation(pos, Random.rotation);
            tr.localScale = scale;

            Collider col = piece.Col;
            if (col != null)
            {
                col.enabled = true;
                col.sharedMaterial = GetPhysMat(); // 落地弹跳 + 摩擦滚停（重量感）
            }

            // 断面白热需要材质开启 _EMISSION；共享一份 hot 变体，逐实例颜色走 MPB。
            piece.SetSourceMaterial(sourceMat);
            if (piece.Rend != null)
                piece.Rend.sharedMaterial = hotMat != null ? hotMat : sourceMat;

            active.Add(piece);
            return piece;
        }

        private static DebrisPiece CreatePiece()
        {
            // 网格/渲染器由表现层工厂创建；BoxCollider(size=1) 由 PrimitiveBody 按基线添加，尺寸随 localScale。
            GameObject go = PrimitiveBody.Create(PrimitiveType.Cube, Vector3.one);
            go.name = "Debris";
            int debrisLayer = ProjectLayers.DebrisLayer;
            if (debrisLayer >= 0) go.layer = debrisLayer;

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.5f;
            rb.useGravity = true; // 重量：重力全程作用（抛物线落地）
            rb.drag = BurstDrag;
            rb.angularDrag = BurstAngularDrag;

            return go.AddComponent<DebrisPiece>();
        }

        private static void Prune()
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (active[i] == null) active.RemoveAt(i);
        }

        private static Material ResolveHotMaterial(Material source)
        {
            if (source == null) return null;
            if (hotVariants.TryGetValue(source, out Material cached) && cached != null) return cached;

            // 材质创建下沉表现层（ShatterVisualServices）：Core 不再直接 new Material，
            // 白热变体的命名/自发光参数由 ShatterVisualFactory 提供。
            Material clone = ShatterVisualServices.GetHotDebrisVariant(source);
            hotVariants[source] = clone;
            return clone;
        }

        /// <summary>清空池静态引用（场景重载/退出 Play 后自愈，防持有已销毁对象）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            active.Clear();
            free.Clear();
            hotVariants.Clear();
            piecePhysMat = null;
        }
    }
}
