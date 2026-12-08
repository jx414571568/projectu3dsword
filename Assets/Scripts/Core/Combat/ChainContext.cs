using System;
using System.Collections.Generic;

namespace Sword.Core.Combat
{
    /// <summary>整刀及衍生链共享预算/深度/互斥。active 防重入；exclusiveGroup 为整条根链的一次性组。</summary>
    public sealed class ChainContext
    {
        private readonly HashSet<string> active = new HashSet<string>();
        private readonly HashSet<string> groups = new HashSet<string>();
        public int Remaining { get; private set; }
        public int Depth { get; private set; }
        public int MaxDepth { get; }
        public ChainContext(int budget = 128, int maxDepth = 8)
        { Remaining = Math.Max(0, budget); MaxDepth = Math.Max(1, maxDepth); }
        public bool TryRun(string key, Action action, string exclusiveGroup = null)
        {
            if (action == null || key == null || Remaining <= 0 || Depth >= MaxDepth || active.Contains(key)
                || (exclusiveGroup != null && groups.Contains(exclusiveGroup))) return false;
            if (exclusiveGroup != null) groups.Add(exclusiveGroup);
            Remaining--; Depth++; active.Add(key);
            try { action(); }
            finally { active.Remove(key); Depth--; }
            return true;
        }
    }
}
