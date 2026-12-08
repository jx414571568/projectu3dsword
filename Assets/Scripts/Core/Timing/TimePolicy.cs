namespace Sword.Core.Timing
{
    /// <summary>独立纯仲裁，顿帧与暂停都覆盖强制流速，技能高于受控移动。</summary>
    public static class TimePolicy
    {
        // 蓄力/移动/静止流速由角色配置传入（数据驱动）；受控位移为世界推进恒取 1。
        public static float Behavior(bool skill, float skillFlow, bool controlled, bool charging, float chargingFlow,
            bool moving, float movingFlow, float idleFlow)
            => skill ? skillFlow : controlled ? 1f : charging ? chargingFlow : moving ? movingFlow : idleFlow;
        public static float Resolve(bool paused, bool hitStopped, float? forced, float behavior)
            => paused || hitStopped ? 0f : forced ?? behavior;
        public static float Replay(float worldDelta, float actionDelta, bool skillActive, bool frozen)
            => frozen ? 0f : skillActive ? actionDelta : worldDelta;
    }
}
