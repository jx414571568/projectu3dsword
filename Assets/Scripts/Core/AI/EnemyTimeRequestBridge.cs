using System;
using Sword.Core.Combat;
using UnityEngine;

namespace Sword.Core.AI
{
    /// <summary>Integration seam: a project adapter must acquire/release an owner-scoped TimeSystem request.
    /// Never write Time.timeScale here. Missing adapters are reported, not silently emulated.
    /// 注（2026-12-01）：宿主由已删除的 EnemyGraphAgent 改为 NpcAgent；当前工程内仍无适配器实现，
    /// 因此节点的 requestWorldFlow 只会告警、不生效。</summary>
    public abstract class EnemyTimeRequestBridge : MonoBehaviour
    {
        public abstract IDisposable RequestWorldFlow(NpcAgent owner, float flow, int priority);
    }
}
