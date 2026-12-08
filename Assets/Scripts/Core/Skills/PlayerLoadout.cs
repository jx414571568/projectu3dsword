using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 配装容器（挂玩家）：武器 + 饰品列表 + 技能图 → 缓存 ResolvedLoadout 与图编译产物。
    /// - 闯关拾取：Equip/Unequip 运行时可用，装备变更即重解析并广播 LoadoutChanged
    /// - 保底：武器引用为空时用代码默认武器（M1 灰盒手感），项目永远可玩
    /// - 武器带技能图时：编译 CompiledGraphAction 列表（触发器→斩击→效果链），PlayerController 图模式消费
    /// - 临时效果：蓄力中/受击触发的 StatModifier 集（Push/Pop/到期自动移除，均触发 Rebuild）
    /// - PlayerController.Awake 自愈挂载本组件（灰盒场景零改动即工作）
    /// </summary>
    public sealed class PlayerLoadout : MonoBehaviour
    {
        [Tooltip("角色（流速表/移速等角色域基础值；空=PlayerController 序列化值兜底=M1 灰盒手感）")]
        [SerializeField] private CharacterConfig character;

        [Tooltip("武器（决定左右键底子；空=代码默认太刀兜底）")]
        [SerializeField] private WeaponConfig weapon;

        [Tooltip("饰品装备槽数")]
        [SerializeField] private int accessorySlots = 4;

        [Tooltip("已装备饰品（顺序=数值结算顺序）")]
        [SerializeField] private List<AccessoryConfig> accessories = new List<AccessoryConfig>();

        public WeaponConfig Weapon => weapon;
        public int AccessorySlots => accessorySlots;
        public AccessoryConfig[] ExportAccessories() => accessories.ToArray();
        /// <summary>恢复装备引用（资源 ID 到引用的映射由存档层负责），一次重建，去重并遵守槽数。</summary>
        public void RestoreEquipment(CharacterConfig restoredCharacter, WeaponConfig restoredWeapon,
            IEnumerable<AccessoryConfig> restoredAccessories, int slots = -1)
        {
            character = restoredCharacter; weapon = restoredWeapon;
            if (slots >= 0) accessorySlots = Mathf.Clamp(slots, 0, 64);
            var restore = restoredAccessories != null ? new List<AccessoryConfig>(restoredAccessories) : null;
            accessories.Clear();
            if (restore != null)
                foreach (var item in restore)
                    if (item != null && !accessories.Contains(item) && accessories.Count < accessorySlots)
                        accessories.Add(item);
            tempSets.Clear();
            RefreshDefaults(); Rebuild();
        }
        /// <summary>
        /// UI/存档提交配装的唯一入口（2026-12-02 阶段1）：角色+武器+饰品一次应用，只重建一次。
        /// 传 null 表示保持当前角色/武器；饰品按传入顺序去重并受槽数限制。
        /// </summary>
        public void ApplyLoadout(CharacterConfig newCharacter, WeaponConfig newWeapon,
            IEnumerable<AccessoryConfig> newAccessories)
        {
            if (newCharacter != null) character = newCharacter;
            if (newWeapon != null) weapon = newWeapon;

            accessories.Clear();
            if (newAccessories != null)
            {
                foreach (var item in newAccessories)
                    if (item != null && !accessories.Contains(item) && accessories.Count < accessorySlots)
                        accessories.Add(item);
            }

            RefreshDefaults();
            Rebuild();
        }

        public void SetAccessorySlots(int slots)
        {
            accessorySlots = Mathf.Clamp(slots, 0, 64);
            if (accessories.Count > accessorySlots)
                accessories.RemoveRange(accessorySlots, accessories.Count - accessorySlots);
            Rebuild();
        }
        public IReadOnlyList<AccessoryConfig> Accessories => accessories;

        /// <summary>当前角色（null=灰盒兜底角色）。</summary>
        public CharacterConfig Character => character;

        /// <summary>最终配装（武器+饰品合并结果）。战斗各系统只读它。</summary>
        public ResolvedLoadout Current
        {
            get
            {
                if (cache == null) Rebuild();
                return cache;
            }
        }

        public bool HasGraph => weapon != null && weapon.graph != null;
        public bool HasLeftTrigger => HasGraph && graphActions.Exists(a => !SkillGraphRuntime.IsRight(a.Trigger.triggerType));
        public bool HasRightTrigger => HasGraph && graphActions.Exists(a => SkillGraphRuntime.IsRight(a.Trigger.triggerType));

        private readonly List<CompiledGraphAction> graphActions = new List<CompiledGraphAction>();
        /// <summary>技能图编译产物（触发器→斩击→效果链）。HasGraph=false 时为空。</summary>
        public IReadOnlyList<CompiledGraphAction> GraphActions => graphActions;

        private ResolvedLoadout cache;
        private PlayerController owner;
        private Dictionary<StatKey, float> playerDefaults;

        // ---- 临时效果（蓄力中/受击） ----
        private sealed class TempSet
        {
            public List<StatModifier> Mods;
            public float Expire = -1f; // 剩余世界秒；-1=手动 Pop
        }
        private readonly List<TempSet> tempSets = new List<TempSet>();

        private void Awake()
        {
            // 独立挂载（未经 PlayerController.Initialize）时也尽量找到宿主
            if (owner == null) owner = GetComponent<PlayerController>();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<PlayerDamaged>(OnPlayerDamaged);
            EventBus.Subscribe<LoadoutApplyRequested>(OnLoadoutApplyRequested);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<PlayerDamaged>(OnPlayerDamaged);
            EventBus.Unsubscribe<LoadoutApplyRequested>(OnLoadoutApplyRequested);
        }

        private void OnLoadoutApplyRequested(LoadoutApplyRequested request)
            => ApplyLoadout(request.Character, request.Weapon, request.Accessories);

        private void Update()
        {
            // 到期临时效果自动移除（受击实验效果）
            bool removed = false;
            float dt = TimeSystem.Require.WorldDelta;
            for (int i = tempSets.Count - 1; i >= 0; i--)
            {
                if (tempSets[i].Expire < 0f) continue;
                tempSets[i].Expire -= dt;
                if (tempSets[i].Expire <= 0f) { tempSets.RemoveAt(i); removed = true; }
            }
            if (removed) Rebuild();
        }

        /// <summary>受击触发的实验效果（图 OnDamaged 触发器携带 StatModifier 集，3 秒）。</summary>
        private void OnPlayerDamaged(PlayerDamaged evt)
        {
            if (!HasGraph || cache == null) return;
            foreach (SkillGraphNode n in weapon.graph.nodes)
            {
                if (n.type != SkillNodeType.Trigger || n.triggerType != SkillTriggerType.OnDamaged) continue;
                if (n.statMods == null || n.statMods.Count == 0) continue;
                PushTempMods(n.statMods, 3f);
            }
        }

        /// <summary>
        /// 由 PlayerController.Awake 调用：绑定宿主并按角色档案（或 Inspector 兜底值）重建角色域基础值。
        /// </summary>
        public void Initialize(PlayerController player)
        {
            owner = player;
            RefreshDefaults();
            Rebuild();
        }

        /// <summary>
        /// 角色域基础值重算：角色档案优先；未设角色回退 PlayerController 序列化值（M1 灰盒兼容）。
        /// </summary>
        private void RefreshDefaults()
        {
            playerDefaults = character != null
                ? character.BuildDefaults()
                : (owner != null ? owner.BuildCharacterDefaults() : null);
        }

        /// <summary>换角色（选择界面调用）：角色域基础值与合并结果即时重建，广播 LoadoutChanged。</summary>
        public void SetCharacter(CharacterConfig newCharacter)
        {
            if (character == newCharacter) return;
            character = newCharacter;
            RefreshDefaults();
            Rebuild();
        }

        /// <summary>重新解析配装并广播变更。</summary>
        public void Rebuild()
        {
            var extra = new List<StatModifier>();
            foreach (TempSet s in tempSets) extra.AddRange(s.Mods);
            cache = LoadoutResolver.Resolve(weapon, accessories, playerDefaults, extra);

            graphActions.Clear();
            if (HasGraph) graphActions.AddRange(SkillGraphRuntime.Compile(cache, weapon.graph));

            EventBus.Publish(new LoadoutChanged(cache.WeaponName, accessories.Count, cache.IsFallback));
        }

        // ---- 临时效果（蓄力中/受击实验） ----

        /// <summary>压入一组临时数值修改（立即生效；duration&gt;0 到期自动移除，否则 PopTempMods 手动移除）。</summary>
        public void PushTempMods(IEnumerable<StatModifier> mods, float duration = 0f)
        {
            PushTempModsTracked(mods, duration);
        }

        // 蓄力与受击效果可能交错压栈。宿主保存此令牌，结束时只移除自己拥有的效果。
        internal object PushTempModsTracked(IEnumerable<StatModifier> mods, float duration = 0f)
        {
            var set = new TempSet { Mods = new List<StatModifier>(mods) };
            if (duration > 0f) set.Expire = duration;
            tempSets.Add(set);
            Rebuild();
            return set;
        }

        internal void RemoveTempMods(object token)
        {
            if (!(token is TempSet set) || !tempSets.Remove(set)) return;
            Rebuild();
        }

        /// <summary>弹出最后一组临时数值修改（保留旧接口的后进先出语义；蓄力内部改用所有权令牌）。</summary>
        public void PopTempMods()
        {
            if (tempSets.Count == 0) return;
            tempSets.RemoveAt(tempSets.Count - 1);
            Rebuild();
        }

        /// <summary>收集图中蓄力中触发器（LeftChargeTick）携带的临时数值集。</summary>
        public List<StatModifier> CollectChargeTickMods()
        {
            return SkillGraphRuntime.CollectChargeTickMods(HasGraph ? weapon.graph : null);
        }

        // ---- 装备操作 ----

        /// <summary>换武器。</summary>
        public void SetWeapon(WeaponConfig newWeapon)
        {
            weapon = newWeapon;
            Rebuild();
        }

        /// <summary>装备一件饰品（成功返回 true；槽满/已装备返回 false）。</summary>
        public bool Equip(AccessoryConfig accessory)
        {
            if (accessory == null || accessories.Contains(accessory)
                || accessories.Count >= accessorySlots) return false;
            accessories.Add(accessory);
            Rebuild();
            return true;
        }

        /// <summary>卸下饰品（按引用；成功返回 true）。</summary>
        public bool Unequip(AccessoryConfig accessory)
        {
            bool removed = accessories.Remove(accessory);
            if (removed) Rebuild();
            return removed;
        }

        /// <summary>清空饰品（回退到纯武器底子）。</summary>
        public void ClearAccessories()
        {
            if (accessories.Count == 0) return;
            accessories.Clear();
            Rebuild();
        }
    }
}
