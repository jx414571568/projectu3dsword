using UnityEngine;

namespace Sword.Core
{
    /// <summary>Keep this component outside contentRoot. The director owns content activation.</summary>
    public sealed class CampaignStageBinding : MonoBehaviour
    {
        public string sandboxId;
        public string stageId;
        public GameObject contentRoot;
    }
}
