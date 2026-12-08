using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 冲刺残影（2026-11-26 手感升级）：突进 / 流斩期间在身后留下一串墨色残像。
    ///
    /// 做法：按 Visual 渲染包围盒取一个胶囊近似体（占位胶囊和真实皮肤都能覆盖），
    /// 每 interval 秒留一具半透明墨色残影，lifetime 内淡出。对象池 12 具，零运行时分配。
    ///
    /// 为什么是墨色不是白色：环境是白底，白色残影在白墙上读不出来；墨色残影
    /// 与玩家剪影同一语汇，速度感靠「一串渐隐的黑影」表达。
    /// 时间语义：真实时间（unscaled）——顿帧时残影仍在淡出，不会僵在屏幕上。
    /// </summary>
    public class DashAfterimage : MonoBehaviour
    {
        [Header("引用（空=自动找）")]
        [SerializeField] private PlayerController player;
        [SerializeField] private string visualContainerName = "Visual";

        [Header("节奏")]
        [Tooltip("残影间隔（秒，真实时间）")]
        [SerializeField] private float interval = 0.045f;
        [Tooltip("两次残影之间的最小位移（世界单位）：按位移补插，短促突进也能拉出一串残影")]
        [SerializeField] private float spawnDistance = 0.55f;
        [Tooltip("单具残影存留时间（秒）")]
        [SerializeField] private float lifetime = 0.22f;
        [SerializeField] private int poolSize = 12;

        [Header("外观")]
        [Tooltip("残影色（浅灰白：本作关卡地面是深色 Cyber 材质，墨色残影读不出来）")]
        [SerializeField] private Color ghostColor = new Color(0.82f, 0.82f, 0.88f, 0.38f);

        private sealed class Ghost
        {
            public Transform Tr;
            public MeshRenderer Rend;
            public MaterialPropertyBlock Mpb;
            public float Timer;
            public bool Active;
        }

        private Ghost[] pool;
        private Transform container;
        private Material ghostMaterial;
        private float spawnTimer;
        private bool wasSkillActive;
        private bool boundsDirty = true;

        private Vector3 boundsLocalCenter;
        private Vector3 boundsSize;
        private Vector3 lastSpawnPos;
        private Vector3 spawnCenterNow;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private void Awake()
        {
            container = new GameObject("Afterimages").transform;
            ghostMaterial = BuildGhostMaterial();
            pool = new Ghost[Mathf.Max(1, poolSize)];
        }

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (player != null) EventBus.Subscribe<LoadoutChanged>(OnLoadoutChanged);
            RebuildPool();
            CaptureBounds();
        }

        private void OnDestroy()
        {
            if (player != null) EventBus.Unsubscribe<LoadoutChanged>(OnLoadoutChanged);
            if (container != null) Destroy(container.gameObject);
            if (ghostMaterial != null) Destroy(ghostMaterial);
        }

        private void OnLoadoutChanged(LoadoutChanged evt) => boundsDirty = true;

        private void Update()
        {
            float dt = Mathf.Clamp(PresentationClock.Unscaled, 0f, 0.1f);
            if (dt <= 0f) return;

            TickGhosts(dt);

            bool skillActive = player != null && player.IsSkillActive;

            if (!skillActive)
            {
                wasSkillActive = false;
                spawnTimer = 0f;
                return;
            }

            if (boundsDirty) CaptureBounds();

            // 残影位置必须每帧按当前位姿重算（存的是局部中心，不能存世界快照）
            spawnCenterNow = transform.TransformPoint(boundsLocalCenter);

            // 突进开始的第一帧立刻留一具
            if (!wasSkillActive)
            {
                wasSkillActive = true;
                spawnTimer = interval;
                lastSpawnPos = spawnCenterNow;
            }

            spawnTimer += dt;
            float moved = Vector3.Distance(spawnCenterNow, lastSpawnPos);
            // 位移驱动（短促突进也能拉出一串）+ 时间兜底（原地流斩时仍有节拍）
            bool due = moved >= spawnDistance || spawnTimer >= interval * 3f;
            if (due && (moved >= 0.12f || spawnTimer >= interval * 3f))
            {
                spawnTimer = 0f;
                lastSpawnPos = spawnCenterNow;
                SpawnGhost();
            }
        }

        private void TickGhosts(float dt)
        {
            if (pool == null) return;
            for (int i = 0; i < pool.Length; i++)
            {
                Ghost g = pool[i];
                if (g == null || !g.Active) continue;
                g.Timer += dt;
                float k = Mathf.Clamp01(g.Timer / Mathf.Max(0.01f, lifetime));
                float a = ghostColor.a * (1f - k) * (1f - k);
                Color c = ghostColor;
                c.a = a;
                g.Mpb.SetColor(BaseColorId, c);
                g.Rend.SetPropertyBlock(g.Mpb);
                if (k >= 1f)
                {
                    g.Active = false;
                    g.Tr.gameObject.SetActive(false);
                }
            }
        }

        private void SpawnGhost()
        {
            Ghost g = TakeGhost();
            if (g == null) return;

            float diameter = Mathf.Max(0.2f, Mathf.Max(boundsSize.x, boundsSize.z));
            float height = Mathf.Max(0.2f, boundsSize.y);
            g.Tr.position = spawnCenterNow;
            g.Tr.rotation = transform.rotation;
            g.Tr.localScale = new Vector3(diameter, height * 0.5f, diameter);

            g.Timer = 0f;
            g.Active = true;
            Color c = ghostColor;
            g.Mpb.SetColor(BaseColorId, c);
            g.Rend.SetPropertyBlock(g.Mpb);
            g.Tr.gameObject.SetActive(true);
        }

        private Ghost TakeGhost()
        {
            Ghost oldest = null;
            for (int i = 0; i < pool.Length; i++)
            {
                if (!pool[i].Active) return pool[i];
                if (oldest == null || pool[i].Timer > oldest.Timer) oldest = pool[i];
            }
            return oldest; // 池满：抢最老的一具，保持连续性
        }

        /// <summary>
        /// 残影近似体：优先用 CharacterController（就是角色真实体积），
        /// 拿整个 Visual 包围盒会把剑和飘带也算进去——残影会变成一坨异常宽的「破布」。
        /// </summary>
        private void CaptureBounds()
        {
            boundsDirty = false;
            CharacterController cc = GetComponent<CharacterController>();
            if (cc != null)
            {
                boundsLocalCenter = cc.center;
                Vector3 s = transform.lossyScale;
                boundsSize = new Vector3(cc.radius * 2f * Mathf.Abs(s.x),
                    cc.height * Mathf.Abs(s.y),
                    cc.radius * 2f * Mathf.Abs(s.z));
                return;
            }

            Transform visual = transform.Find(visualContainerName);
            if (visual == null) visual = transform;

            bool first = true;
            Bounds b = default;
            foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                if (first) { b = r.bounds; first = false; }
                else b.Encapsulate(r.bounds);
            }
            if (first)
            {
                boundsLocalCenter = Vector3.zero;
                boundsSize = new Vector3(0.9f, 1.8f, 0.9f);
                return;
            }
            boundsLocalCenter = transform.InverseTransformPoint(b.center);
            boundsSize = b.size;
        }

        private void RebuildPool()
        {
            var mesh = CapsuleMesh;
            for (int i = 0; i < pool.Length; i++)
            {
                GameObject go = new GameObject("Afterimage");
                go.transform.SetParent(container, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer rend = go.AddComponent<MeshRenderer>();
                rend.sharedMaterial = ghostMaterial;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                go.SetActive(false);
                pool[i] = new Ghost
                {
                    Tr = go.transform,
                    Rend = rend,
                    Mpb = new MaterialPropertyBlock(),
                    Active = false,
                };
            }
        }

        private static Mesh capsuleMesh;
        private static Mesh CapsuleMesh
        {
            get
            {
                if (capsuleMesh != null) return capsuleMesh;
                GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsuleMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
                return capsuleMesh;
            }
        }

        private static Material BuildGhostMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "AfterimageMat" };
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 10;
            return m;
        }
    }
}
