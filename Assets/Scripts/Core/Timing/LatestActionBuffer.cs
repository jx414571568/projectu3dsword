namespace Sword.Core.Timing
{
    /// <summary>单槽，最新有效输入覆盖；窗口是真实输入秒，非蓄力秒。消费后由宿主 Clear。</summary>
    public sealed class LatestActionBuffer
    {
        private int action = -1;
        private float expires;
        private bool released;
        public void Store(int value, float now, float window)
        {
            if (value < 0 || value > 1 || window <= 0f || float.IsNaN(now) || float.IsNaN(window)
                || float.IsInfinity(now) || float.IsInfinity(window)) return;
            action = value; expires = now + window; released = false;
        }
        public void MarkReleased() => released = true;
        public bool TryPeek(float now, out int value, out bool wasReleased)
        {
            if (now > expires) Clear();
            value = action; wasReleased = released;
            return action >= 0;
        }
        public void Clear() { action = -1; released = false; }
    }
}
