using UnityEngine;

namespace Sword.Core
{
    public enum CampaignTargetKind { Reach, Interact, Protect }

    public sealed class CampaignObjectiveTarget : MonoBehaviour
    {
        public string targetId;
        public CampaignTargetKind kind;
        [Min(0f)] public float health = 100f;
        private bool reported;
        public bool IsAlive => health > 0f;

        public void Interact()
        {
            if (kind == CampaignTargetKind.Interact) Report();
        }
        public void Report()
        {
            if ((reported && kind != CampaignTargetKind.Interact) || LevelDirector.Instance == null || !LevelDirector.Instance.CanReportObjectiveSignal(targetId)) return;
            reported = true;
            LevelDirector.Instance.ReportObjectiveSignal(targetId);
        }
        public void Damage(float amount)
        {
            if (kind != CampaignTargetKind.Protect || amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount) || !IsAlive) return;
            if (LevelDirector.Instance == null || !LevelDirector.Instance.CanReportObjectiveSignal(targetId)) return;
            health = Mathf.Max(0f, health - amount);
            if (!IsAlive) LevelDirector.Instance.ReportProtectionFailed(targetId);
        }
        private void OnTriggerEnter(Collider other)
        {
            if (kind == CampaignTargetKind.Reach && other.GetComponentInParent<PlayerController>() != null) Report();
        }
    }
}
