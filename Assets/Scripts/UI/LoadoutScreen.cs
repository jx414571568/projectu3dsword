using System.Collections.Generic;
using UnityEngine;
using Sword.Core;
using Sword.Core.Skills;

namespace Sword.UI
{
    /// <summary>
    /// 开局配装界面（OnGUI 原型级，风格对齐 ResultScreen）：
    /// 场景载入 → LevelDirector 进入 Preparing（世界冻结）→ 本界面显示：
    /// 左侧武器列表 / 右侧饰品勾选（槽位上限来自 PlayerLoadout）/ 底部「出 击」。
    /// 出击 = 应用配装到 PlayerLoadout + PlayerPrefs 持久化（下次开局自动预选）+ BeginGameplay。
    /// 持久化键：SWORD.Loadout.Weapon / SWORD.Loadout.Accessories（分号分隔的资产名）。
    /// </summary>
    public class LoadoutScreen : MonoBehaviour
    {
        [Tooltip("配装目录（可选武器/饰品索引；空则界面只显示出击按钮）")]
        [SerializeField] private LoadoutCatalog catalog;

        [Tooltip("角色目录（可选角色索引；空则界面不显示角色栏）")]
        [SerializeField] private CharacterCatalog characterCatalog;

        public WeaponConfig SelectedWeapon => selectedWeapon;
        public IReadOnlyList<AccessoryConfig> SelectedAccessories => selected;
        public CharacterConfig SelectedCharacter => selectedCharacter;

        private LevelDirector director;
        private PlayerLoadout loadout;
        private WeaponConfig selectedWeapon;
        private CharacterConfig selectedCharacter;
        private readonly List<AccessoryConfig> selected = new List<AccessoryConfig>();

        private GUIStyle huge, mid, small, box;

        private void Start()
        {
            director = LevelDirector.Instance;
            var player = (PlayerController)FindObjectOfType(typeof(PlayerController));
            loadout = player != null ? player.Loadout : null;

            // 箱庭重试/续档配装由关卡恢复，禁止旧 PlayerPrefs 预选覆盖。
            if (director != null && !director.CanChangeLoadout) return;

            // 预选角色：持久化的上次选择 → 没有则用 PlayerLoadout 当前角色 → 再退到目录第一个
            if (loadout != null && characterCatalog != null && characterCatalog.characters.Count > 0)
            {
                CharacterConfig saved = characterCatalog.Find(PlayerPrefs.GetString(PrefCharacter, ""));
                selectedCharacter = saved != null ? saved : loadout.Character;
                if (selectedCharacter == null) selectedCharacter = characterCatalog.characters[0];
            }

            // 预选：持久化的上次选择 → 没有则用 PlayerLoadout 当前装备 → 再退到目录第一个
            if (loadout != null && catalog != null)
            {
                string savedWeapon = PlayerPrefs.GetString(PrefWeapon, "");
                WeaponConfig w = catalog.FindWeapon(savedWeapon);
                selectedWeapon = w != null ? w : loadout.Current.Weapon;
                if (selectedWeapon == null && catalog.weapons.Count > 0)
                    selectedWeapon = catalog.weapons[0];

                string savedAcc = PlayerPrefs.GetString(PrefAccessories, "");
                if (!string.IsNullOrEmpty(savedAcc))
                {
                    foreach (string name in savedAcc.Split(';'))
                    {
                        AccessoryConfig a = catalog.FindAccessory(name);
                        if (a != null && !selected.Contains(a)) selected.Add(a);
                    }
                }
                else
                {
                    // 首次：沿用场景中已装备的饰品
                    foreach (AccessoryConfig a in loadout.Accessories)
                        if (a != null && catalog.accessories.Contains(a) && !selected.Contains(a))
                            selected.Add(a);
                }
                // 槽位上限裁剪
                while (selected.Count > loadout.AccessorySlots) selected.RemoveAt(selected.Count - 1);
            }

            // 预览即生效：让玩家在冻结世界里看到（HUD 此时不显示）
            ApplySelection(save: false);
        }

        private const string PrefWeapon = "SWORD.Loadout.Weapon";
        private const string PrefAccessories = "SWORD.Loadout.Accessories";
        private const string PrefCharacter = "SWORD.Character";

        private bool Visible => director != null && director.CanChangeLoadout
            && director.State == LevelDirector.LevelState.Preparing;

        private void OnGUI()
        {
            if (!Visible) return;
            InitStyles();

            // 全屏暗色底
            GUI.color = new Color(0f, 0.02f, 0.05f, 0.88f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUI.color = new Color(0.35f, 1f, 1f);
            GUI.Label(CenterRect(0f, -0.42f, 900, 70), "装 配", huge);
            GUI.color = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(CenterRect(0f, -0.335f, 900, 26), "选择角色、武器与饰品 —— 世界已为你冻结", small);
            GUI.color = Color.white;

            if (catalog == null || loadout == null)
            {
                GUI.Label(CenterRect(0f, 0f, 700, 40), "未找到 LoadoutCatalog / PlayerLoadout（直接出击）", mid);
                if (GUI.Button(CenterRect(0f, 0.22f, 300, 64), "出 击"))
                    ApplyAndStart();
                return;
            }

            // ---- 顶：角色栏（流速表差异化 = 角色灵魂） ----
            if (characterCatalog != null)
            {
                int n = characterCatalog.characters.Count;
                const float cardW = 250f, cardH = 56f, gap = 18f;
                float rowW = n * cardW + Mathf.Max(0, n - 1) * gap;
                for (int i = 0; i < n; i++)
                {
                    CharacterConfig c = characterCatalog.characters[i];
                    if (c == null) continue;
                    float cx = Screen.width * 0.5f - rowW * 0.5f + i * (cardW + gap);
                    float cy = Screen.height * 0.5f + Screen.height * -0.245f - cardH * 0.5f;
                    Rect r = new Rect(cx, cy, cardW, cardH);
                    bool on = selectedCharacter == c;
                    GUI.color = on ? new Color(0.35f, 1f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.10f);
                    GUI.Box(r, GUIContent.none);
                    GUI.color = on ? new Color(0.4f, 1f, 1f) : Color.white;
                    GUI.Label(new Rect(r.x + 14, r.y + 6, r.width - 28, 24), c.displayName, mid);
                    GUI.color = on ? new Color(0.55f, 1f, 1f, 0.8f) : new Color(1f, 1f, 1f, 0.45f);
                    GUI.Label(new Rect(r.x + 14, r.y + 30, r.width - 28, 20),
                        $"静 {c.idleFlowRate:0.00}x｜蓄 {c.chargingFlowRate:0.00}x｜移 {c.movingFlowRate:0.00}x｜速 {c.moveSpeed:0.#}", small);
                    GUI.color = Color.white;
                    if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
                    {
                        selectedCharacter = c;
                        ApplySelection(save: false); // 冻结世界里即时预览角色域数值
                        Event.current.Use();
                    }
                }
            }

            // ---- 左：武器列表 ----
            float listW = 460, listH = Screen.height * 0.42f;
            Rect leftRect = CenterRect(-0.22f, 0.03f, listW, listH);
            GUI.Box(leftRect, "武 器", box);
            Rect inner = new Rect(leftRect.x + 8, leftRect.y + 34, listW - 16, listH - 44);
            for (int i = 0; i < catalog.weapons.Count; i++)
            {
                WeaponConfig w = catalog.weapons[i];
                if (w == null) continue;
                Rect r = new Rect(inner.x, inner.y + i * 78, inner.width, 72);
                bool on = selectedWeapon == w;
                GUI.color = on ? new Color(0.35f, 1f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.12f);
                GUI.Box(r, GUIContent.none);
                GUI.color = on ? new Color(0.4f, 1f, 1f) : Color.white;
                GUI.Label(new Rect(r.x + 12, r.y + 6, r.width - 24, 26), w.displayName, mid);
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
                GUI.Label(new Rect(r.x + 12, r.y + 36, r.width - 24, 32),
                    $"伤害 {w.leftAction.damage:0.#} ｜ 距离 {w.leftAction.minDistance:0}~{w.leftAction.maxDistance:0} ｜ 突进 {w.dashSpeed:0}", small);
                GUI.color = Color.white;
                if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
                {
                    selectedWeapon = w;
                    ApplySelection(save: false); // 冻结世界里即时预览
                    Event.current.Use();
                }
            }

            // ---- 右：饰品勾选 ----
            float accW = 460, accH = Screen.height * 0.42f;
            Rect rightRect = CenterRect(0.22f, 0.03f, accW, accH);
            GUI.Box(rightRect, $"饰 品   （{selected.Count} / {loadout.AccessorySlots}）", box);
            Rect accInner = new Rect(rightRect.x + 8, rightRect.y + 34, accW - 16, accH - 44);
            for (int i = 0; i < catalog.accessories.Count; i++)
            {
                AccessoryConfig a = catalog.accessories[i];
                if (a == null) continue;
                Rect r = new Rect(accInner.x, accInner.y + i * 78, accInner.width, 72);
                bool on = selected.Contains(a);
                bool full = !on && selected.Count >= loadout.AccessorySlots;

                GUI.color = on ? new Color(1f, 0.65f, 0.3f, 0.9f)
                    : (full ? new Color(1f, 1f, 1f, 0.05f) : new Color(1f, 1f, 1f, 0.12f));
                GUI.Box(r, GUIContent.none);
                GUI.color = on ? new Color(1f, 0.75f, 0.4f) : (full ? new Color(1f, 1f, 1f, 0.3f) : Color.white);
                GUI.Label(new Rect(r.x + 34, r.y + 6, r.width - 46, 26), a.displayName, mid);
                GUI.Label(new Rect(r.x + 34, r.y + 36, r.width - 46, 32), a.description, small);
                // 勾选框
                GUI.Toggle(new Rect(r.x + 8, r.y + 26, 22, 22), on, GUIContent.none);
                GUI.color = Color.white;

                if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition) && !full)
                {
                    if (on) selected.Remove(a);
                    else selected.Add(a);
                    ApplySelection(save: false);
                    Event.current.Use();
                }
            }

            // ---- 底：出击 ----
            GUI.color = new Color(0.35f, 1f, 1f);
            if (GUI.Button(CenterRect(0f, 0.36f, 320, 68), "出  击", huge))
                ApplyAndStart();
            GUI.color = Color.white;
        }

        private void InitStyles()
        {
            if (huge != null) return;
            huge = new GUIStyle(GUI.skin.label) { fontSize = 50, alignment = TextAnchor.MiddleCenter };
            mid = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleLeft };
            small = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleLeft };
            box = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.UpperCenter };
        }

        /// <summary>应用当前选择到 PlayerLoadout（save=true 时写 PlayerPrefs）。</summary>
        private void ApplySelection(bool save)
        {
            if (loadout == null || (director != null && !director.CanChangeLoadout)) return;
            EventBus.Publish(new LoadoutApplyRequested(selectedCharacter, selectedWeapon, selected));

            if (save)
            {
                if (selectedCharacter != null)
                    PlayerPrefs.SetString(PrefCharacter, selectedCharacter.name);
                if (selectedWeapon != null)
                    PlayerPrefs.SetString(PrefWeapon, selectedWeapon.name);
                var names = new List<string>();
                for (int i = 0; i < selected.Count; i++)
                    if (selected[i] != null) names.Add(selected[i].name);
                PlayerPrefs.SetString(PrefAccessories, string.Join(";", names));
                PlayerPrefs.Save();
            }
        }

        /// <summary>程序化选角色（自动化验证/外部调用）。</summary>
        public void SelectCharacter(CharacterConfig c)
        {
            if (c == null) return;
            selectedCharacter = c;
            ApplySelection(save: false);
        }

        /// <summary>出击：应用 + 持久化 + 开始战斗（公开供自动化验证调用）。</summary>
        public void ApplyAndStart()
        {
            if (director != null && !director.CanChangeLoadout) return;
            ApplySelection(save: true);
            EventBus.Publish(new BeginGameplayRequested()); // 由 LevelDirector 决定是否接受
        }

        private static Rect CenterRect(float xAnchor, float yAnchor, float w, float h)
        {
            return new Rect(Screen.width * 0.5f + Screen.width * xAnchor - w * 0.5f,
                Screen.height * 0.5f + Screen.height * yAnchor - h * 0.5f, w, h);
        }
    }
}
