using UnityEngine;

namespace Sword.Core
{
    /// <summary>Place this component outside contentRoot, so inactive sandboxes remain discoverable.</summary>
    public sealed class CampaignSandboxBinding : MonoBehaviour
    {
        public string sandboxId;
        public GameObject contentRoot;
        public Transform spawnOverride;
    }
}
