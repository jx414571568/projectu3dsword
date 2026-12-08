using System;
using UnityEditor;
using UnityEngine;
using Sword.Core;
using Sword.Core.AI;
using Sword.Core.Combat;

namespace Sword.Editor
{
    /// <summary>
    /// 敌人行为图运行时自测（2026-12-01 改写）：宿主由已删除的 EnemyGraphAgent 换成 NpcAgent 的 Graph 模式。
    /// 只跑运行时逻辑：不生成资产、不修改/保存场景。
    /// 覆盖面：图校验、入口进入与计时、零增量冻结、Elapsed/HpBelow/Script 条件转换、
    /// 每步最多一次转换、转换目标缺失的忽略、节点能力 Enter/Tick/Exit、禁用退出、死亡后不再进入。
    /// 说明：距离类条件与 Melee/Shoot 动作需要真实玩家（NpcAgent 的 Player 由主文件从 PlayerController 缓存，
    /// 自测无法安全注入），因此不在此断言，留待场景内手测。
    /// </summary>
    public static class EnemyGraphSelfTest
    {
        /// <summary>自测专用节点能力：只数 Enter/Tick/Exit 次数，不依赖玩家与世界状态。</summary>
        private sealed class CountingAbility : EnemyNodeScript
        {
            public int enters, ticks, exits;
            public override void Enter(EnemyGraphContext context) { enters++; }
            public override void Tick(EnemyGraphContext context, float worldDelta) { ticks++; }
            public override void Exit(EnemyGraphContext context) { exits++; }
        }

        [MenuItem("Tools/SWORD/框架图/敌人图自测")]
        public static void RunMenu() { RunBatch(); }
        public static void RunBatchAndExit() { EditorApplication.Exit(RunBatch() ? 0 : 1); }

        public static bool RunBatch()
        {
            int pass = 0, fail = 0;
            void Check(bool ok, string label)
            {
                if (ok) pass++; else { fail++; Debug.LogError("[EnemyGraph self-test] " + label); }
            }
            EnemyGraph graph = null;
            EnemyElapsedCondition scriptedCondition = null;
            CountingAbility counting = null;
            GameObject enemy = null;
            try
            {
                if (Application.isPlaying || TimeSystem.Instance != null || Time.timeScale <= 0)
                    throw new InvalidOperationException("Edit Mode 运行：需要无活动 TimeSystem 且 timeScale > 0。");

                // ---- 1. 资产校验（EnemyGraph 本身未改动，回归保护） ----
                graph = ScriptableObject.CreateInstance<EnemyGraph>();
                var wait = new EnemyStateNode { title = "Wait", action = EnemyAction.Wait };
                var phase = new EnemyStateNode { title = "Phase", action = EnemyAction.Wait };
                graph.nodes.Add(wait); graph.nodes.Add(phase);
                graph.entryId = wait.id;
                Check(graph.Validate().Count == 0, "合法图通过校验");

                graph.entryId = "missing";
                Check(graph.Validate().Exists(x => x.message.Contains("入口")), "缺失入口被发现");
                graph.entryId = wait.id;

                var bad = new EnemyTransition { from = "missing", to = phase.id, condition = EnemyCondition.Script };
                graph.transitions.Add(bad);
                Check(graph.Validate().Count >= 2, "坏端点与缺脚本同时被发现");
                graph.transitions.Remove(bad);

                wait.interval = float.NaN;
                Check(graph.Validate().Count > 0, "NaN 间隔被拒绝");
                wait.interval = 1f;

                // ---- 2. 运行时：NpcAgent 图模式 ----
                enemy = new GameObject("NpcAgent graph self-test temporary") { hideFlags = HideFlags.HideAndDontSave };
                var npc = enemy.AddComponent<NpcAgent>();
                // Edit Mode 下非 ExecuteAlways 脚本不会自动跑 Awake（Hp 需要初始化）
                npc.SendMessage("Awake", SendMessageOptions.RequireReceiver);
                var so = new SerializedObject(npc);
                so.FindProperty("mode").enumValueIndex = (int)NpcAgent.BrainMode.Graph;
                so.FindProperty("graph").objectReferenceValue = graph;
                so.ApplyModifiedPropertiesWithoutUndo();

                npc.TickGraphWorld(0f);
                Check(npc.GraphStateId == null && Mathf.Approximately(npc.GraphStateElapsed, 0f), "零增量不进入图");

                graph.transitions.Clear();
                npc.TickGraphWorld(0.25f);
                Check(npc.GraphStateId == wait.id && Mathf.Approximately(npc.GraphStateElapsed, 0.25f), "进入入口状态并累计时间");

                npc.TickGraphWorld(0f);
                Check(Mathf.Approximately(npc.GraphStateElapsed, 0.25f), "零增量冻结状态计时");

                // ---- 3. Elapsed 条件转换 ----
                graph.transitions.Add(new EnemyTransition
                { from = wait.id, to = phase.id, condition = EnemyCondition.Elapsed, threshold = 0.5f });
                npc.TickGraphWorld(0.25f);
                Check(npc.GraphStateId == phase.id && Mathf.Approximately(npc.GraphStateElapsed, 0f), "计时条件转换并重置状态计时");

                // ---- 4. HpBelow 条件转换（maxHp=2 → 半血 0.5 ≤ 0.6） ----
                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition
                { from = phase.id, to = wait.id, condition = EnemyCondition.HpBelow, threshold = 0.6f });
                npc.ApplyHit(1f, Vector3.zero, Vector3.forward);
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == wait.id, "血量条件转换");

                // ---- 5. 每步最多一次转换（双向 Always 环不会一帧跑完） ----
                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition { from = wait.id, to = phase.id, condition = EnemyCondition.Always });
                graph.transitions.Add(new EnemyTransition { from = phase.id, to = wait.id, condition = EnemyCondition.Always });
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == phase.id, "每步最多一次转换（去程）");
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == wait.id, "每步最多一次转换（回程）");

                // ---- 6. 转换目标不存在：忽略并保持当前状态 ----
                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition { from = wait.id, to = "missing-node", condition = EnemyCondition.Always });
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == wait.id, "转换目标不存在时忽略该转换");

                // ---- 7. Script 条件（EnemyElapsedCondition 读 context.Elapsed） ----
                scriptedCondition = ScriptableObject.CreateInstance<EnemyElapsedCondition>();
                scriptedCondition.seconds = 0.1f;
                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition
                { from = wait.id, to = phase.id, condition = EnemyCondition.Script, script = scriptedCondition });
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == phase.id, "脚本条件转换");

                // ---- 8. 节点能力 Enter / Tick / Exit 生命周期 ----
                counting = ScriptableObject.CreateInstance<CountingAbility>();
                wait.abilities.Add(counting);
                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition { from = phase.id, to = wait.id, condition = EnemyCondition.Always });
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == wait.id && counting.enters == 1, "进入状态调用能力 Enter");

                npc.TickGraphWorld(0.1f);
                Check(counting.ticks >= 1, "每帧调用能力 Tick");

                int ticksBefore = counting.ticks;
                npc.TickGraphWorld(0f);
                Check(counting.ticks == ticksBefore, "零增量不驱动能力");

                graph.transitions.Clear();
                graph.transitions.Add(new EnemyTransition { from = wait.id, to = phase.id, condition = EnemyCondition.Always });
                npc.TickGraphWorld(0.1f);
                Check(counting.exits == 1, "离开状态调用能力 Exit");

                // ---- 9. 禁用退出状态 ----
                npc.SendMessage("OnDisable", SendMessageOptions.DontRequireReceiver);
                Check(npc.GraphStateId == null, "禁用即退出状态");

                // ---- 10. 死亡后不再进入图 ----
                npc.ApplyHitDeferred(999f, Vector3.zero, Vector3.forward);
                Check(!npc.IsAlive, "延迟死亡生效");
                npc.TickGraphWorld(0.1f);
                Check(npc.GraphStateId == null, "死亡后不进入图");
            }
            catch (Exception exception) { fail++; Debug.LogException(exception); }
            finally
            {
                if (enemy != null) UnityEngine.Object.DestroyImmediate(enemy);
                if (graph != null) UnityEngine.Object.DestroyImmediate(graph);
                if (scriptedCondition != null) UnityEngine.Object.DestroyImmediate(scriptedCondition);
                if (counting != null) UnityEngine.Object.DestroyImmediate(counting);
            }
            Debug.Log($"[EnemyGraph self-test] pass={pass}, fail={fail}");
            return fail == 0;
        }
    }
}
