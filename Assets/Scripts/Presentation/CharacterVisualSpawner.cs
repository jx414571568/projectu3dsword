using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;

namespace Sword.Presentation
{
    /// <summary>
    /// 角色皮肤桥接（M5 皮肤系统最小实装）：玩家启动时读取 PlayerLoadout 当前角色的
    /// visualPrefab（皮肤槽 = 纯表现，付费红线：皮肤绝不携带数值），非空则实例化进
    /// Visual 容器并隐藏场景占位胶囊；空 = 占位照常（M1 灰盒兼容）。
    /// 角色运行时切换（SetCharacter → LoadoutChanged）且引用变化时自动重生成；
    /// 武器/饰品变化不触发重建（皮肤与配装解耦）。
    /// </summary>
    public sealed class CharacterVisualSpawner : MonoBehaviour
    {
        [Tooltip("占位视觉容器名（玩家子物体；皮肤实例挂它下面）")]
        [SerializeField] private string visualContainerName = "Visual";

        private PlayerLoadout loadout;
        private CharacterConfig lastCharacter;
        private GameObject currentSkin;

        private void OnEnable()
        {
            EventBus.Subscribe<LoadoutChanged>(OnLoadoutChanged);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<LoadoutChanged>(OnLoadoutChanged);
        }

        private void Start()
        {
            AlignPlaceholdersToController();
            loadout = GetComponent<PlayerLoadout>();
            if (loadout == null)
            {
                UnityEngine.Debug.LogWarning("[CharacterVisualSpawner] 玩家缺少 PlayerLoadout，皮肤系统不生效（占位照常）");
                enabled = false;
                return;
            }
            Regenerate();
        }

        /// <summary>
        /// 占位视觉贴地（2026-11-26 用户反馈：黑色胶囊底离地 0.10）。
        /// 按 CharacterController 世界底面把占位子物体整体下移——碰撞盒与判定高度
        ///（PlayerController.aimHeight 等）完全不动，只有视觉落地。覆盖所有场景，
        /// 不需要逐场景手改；皮肤实例走 AlignSkinToController 的同一口径。
        /// </summary>
        private void AlignPlaceholdersToController()
        {
            var container = transform.Find(visualContainerName);
            var cc = GetComponent<CharacterController>();
            if (container == null || cc == null) return;

            bool first = true;
            Bounds b = default;
            foreach (var r in container.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (first) { b = r.bounds; first = false; }
                else b.Encapsulate(r.bounds);
            }
            if (first) return;

            float offset = cc.bounds.min.y - b.min.y;
            if (Mathf.Abs(offset) < 0.001f) return;
            foreach (Transform child in container) child.position += Vector3.up * offset;
        }

        /// <summary>皮肤重生成：换 CharacterConfig 引用时调用；LoadoutChanged 只在角色引用变化时触发。</summary>
        private void OnLoadoutChanged(LoadoutChanged evt)
        {
            if (loadout != null && loadout.Character != lastCharacter) Regenerate();
        }

        private void Regenerate()
        {
            lastCharacter = loadout.Character;
            var cfg = lastCharacter;
            var container = transform.Find(visualContainerName);
            if (container == null) return;

            if (currentSkin != null) Destroy(currentSkin);
            currentSkin = null;

            // 皮肤槽为空 = 场景现有占位视觉（灰盒兼容），且要把占位恢复显示
            SetPlaceholdersActive(cfg == null || cfg.visualPrefab == null);
            if (cfg == null || cfg.visualPrefab == null) return;

            var skin = Instantiate(cfg.visualPrefab, container);
            skin.name = cfg.visualPrefab.name;
            skin.transform.localPosition = Vector3.zero;
            skin.transform.localRotation = Quaternion.identity;
            skin.transform.localScale = Vector3.one;
            AlignSkinToController(skin);
            // 玩家走真实时间（架构原则4）：时停中皮肤 idle 照常微动——玩家是时间的主宰，不是雕像
            foreach (var anim in skin.GetComponentsInChildren<Animator>(true))
            {
                anim.updateMode = AnimatorUpdateMode.UnscaledTime;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 编辑器后台/被遮挡时 idle 也不停
                // 皮肤是纯表现，位移一律由 PlayerController 决定：root motion 会把动画位移
                // 累加到这个子物体上，视觉逐渐偏离真实坐标（2026-12-10 实测 Yuka 默认开启）。
                anim.applyRootMotion = false;
            }
            currentSkin = skin;
            SetPlaceholdersActive(false);
        }

        /// <summary>模型原点各异（脚底/中心/任意偏移），统一按「皮肤包围盒底 = 角色碰撞盒底」贴地。</summary>
        private void AlignSkinToController(GameObject skin)
        {
            var cc = GetComponent<CharacterController>();
            if (cc == null) return;
            Bounds b = default; bool first = true;
            foreach (var r in skin.GetComponentsInChildren<Renderer>())
            { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            if (first) return;
            var p = skin.transform.position;
            p.y += cc.bounds.min.y - b.min.y;
            skin.transform.position = p;
        }

        /// <summary>占位子物体整体显隐（皮肤与占位互斥）。</summary>
        private void SetPlaceholdersActive(bool active)
        {
            var container = transform.Find(visualContainerName);
            if (container == null) return;
            foreach (Transform child in container)
                if (currentSkin == null || child != currentSkin.transform)
                    child.gameObject.SetActive(active);
        }
    }
}
