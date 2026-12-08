#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Sword.Core.Combat;
using Sword.Core.Skills;
using Sword.Core.Timing;

namespace Sword.Editor
{
    /// <summary>独立菜单测试，无 NUnit/asmdef 依赖。须在空的编辑场景中运行。</summary>
    public static class TimeCombatSelfTest
    {
        [MenuItem("SWORD/自检/时间与动态斩击")]
        public static void Run()
        {
            if (Application.isPlaying || Sword.Core.TimeSystem.Instance != null || Sword.Core.LevelDirector.Instance != null)
                throw new InvalidOperationException("请在空编辑场景执行，避免触碰运行中的全局时钟。");
            var existingDebris = new HashSet<DebrisPiece>(UnityEngine.Object.FindObjectsOfType<DebrisPiece>());
            var randomState = UnityEngine.Random.state;
            var owned = new List<UnityEngine.Object>();
            try
            {
                Check(TimePolicy.Behavior(false, 0f, false, true, 0.1f, true, 1f, 0f) == 0.1f, "charge config passes through");
                Check(TimePolicy.Behavior(false, 0f, false, true, 0.2f, true, 1f, 0f) == 0.2f, "charge config wins moving");
                Check(TimePolicy.Behavior(false, 0f, true, true, 0.1f, true, 1f, 0f) == 1f, "controlled wins charge");
                Check(TimePolicy.Behavior(true, 0f, true, true, 0.1f, true, 1f, 0f) == 0f, "skill wins controlled");
                Check(TimePolicy.Resolve(true, false, 1f, 1f) == 0f, "pause wins forced");
                Check(TimePolicy.Resolve(false, true, 1f, 1f) == 0f, "hitstop wins forced");
                Check(TimePolicy.Replay(0.01f, 0.1f, true, false) == 0.1f, "replay chooses action not sum");
                Check(TimePolicy.Replay(0.01f, 0.1f, true, true) == 0f, "frozen replay");
                var buffer = new LatestActionBuffer();
                buffer.Store(0, 0f, 0.25f); buffer.Store(1, 0.1f, 0.25f); buffer.MarkReleased();
                Check(buffer.TryPeek(0.2f, out int value, out bool released) && value == 1 && released, "latest wins");
                Check(!buffer.TryPeek(0.36f, out value, out released), "expiry");
                buffer.Store(0, 1f, 0.2f); buffer.Clear();
                Check(!buffer.TryPeek(1f, out value, out released), "cancel");
                var chain = new ChainContext(3);
                Check(chain.TryRun("a", () => Check(!chain.TryRun("a", () => {}), "reentry"), "exclusive"), "root chain");
                Check(!chain.TryRun("b", () => {}, "exclusive"), "mutual exclusion");
                chain.TryRun("b", () => {}); chain.TryRun("c", () => {});
                Check(!chain.TryRun("d", () => {}) && chain.Depth == 0, "budget");

                var go = new GameObject("TimeCombatSelfTest_Player"); owned.Add(go);
                var slash = go.AddComponent<SlashExecutor>();
                // EditMode 不依赖 MonoBehaviour Awake 自动执行。
                typeof(SlashExecutor).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).Invoke(slash, null);
                var weapon = ScriptableObject.CreateInstance<WeaponConfig>(); owned.Add(weapon);
                var loadout = LoadoutResolver.Resolve(weapon, new List<AccessoryConfig>());
                var wave = ScriptableObject.CreateInstance<ChainBreakWaveModule>(); owned.Add(wave);
                wave.radius = 4f; wave.damageMultiplier = 10f;
                loadout.DestructibleHit.Addons.Add(wave); // 实际接入技能链，不仅测试孤立 helper
                var first = Wall("first", 2f, owned);
                var later = Wall("later", 4f, owned);
                Physics.SyncTransforms();
                slash.ExecuteSlash(Vector3.zero, Vector3.right, 8f, loadout, slash, 100f);
                Check(!first.IsDestroyed && !later.IsDestroyed, "no eager damage");
                slash.AdvanceAction(0.0001f);
                Check(!first.IsDestroyed && !later.IsDestroyed, "short action cannot hit far target");
                // 足够长的真实动作步才命中第一面墙；连锁波立即破坏后墙，后段重查可继续。
                slash.AdvanceAction(10f);
                Check(first.IsDestroyed && later.IsDestroyed, "live hit + chain break");
                Check(slash.ActiveContext.Chain.Remaining < 128, "skill chain shared budget consumed");
                Check(slash.ActiveContext.Cursor.x > 4f, "late segment sees broken wall");
                slash.CancelAction();
                Check(!slash.IsDashing && !slash.IsFlowSliding, "cancel action");
                Debug.Log("[TimeCombatSelfTest] buffer/chain/live slash checks passed");
            }
            finally
            {
                for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) UnityEngine.Object.DestroyImmediate(owned[i]);
                foreach (var debris in UnityEngine.Object.FindObjectsOfType<DebrisPiece>())
                    if (!existingDebris.Contains(debris)) UnityEngine.Object.DestroyImmediate(debris.gameObject);
                UnityEngine.Random.state = randomState;
            }
        }
        private static Destructible Wall(string label, float x, List<UnityEngine.Object> owned)
        {
            var go = new GameObject("TimeCombatSelfTest_" + label); owned.Add(go);
            go.transform.position = new Vector3(x, 0f, 0f);
            go.AddComponent<BoxCollider>();
            var target = go.AddComponent<Destructible>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(Destructible).GetField("piecesPerAxis", flags).SetValue(target, 1);
            typeof(Destructible).GetMethod("Awake", flags).Invoke(target, null);
            return target;
        }
        private static void Check(bool condition, string label)
        { if (!condition) throw new InvalidOperationException("TimeCombatSelfTest: " + label); }
    }
}
#endif
