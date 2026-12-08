using System;
using System.Collections.Generic;
using UnityEngine;
using Sword.Core.Skills;

namespace Sword.Core
{
    /// <summary>
    /// UI 只读快照（2026-12-02 阶段 3-9）：HUD/结算不再直接读 TimeSystem/PlayerController/LevelDirector 单例。
    /// 由 LevelDirector 每帧构建；UI 只读字段，不持有玩法对象。
    /// </summary>
    public readonly struct GameplaySnapshot
    {
        public readonly bool Valid;
        public readonly string LevelState;
        public readonly string Behavior;
        public readonly int CurrentLayers;
        public readonly int MaxLayers;
        public readonly int RemainingEnemies;
        public readonly int TotalEnemies;
        public readonly int Kills;
        public readonly float FlowRate;
        public readonly float VisualFlowRate;
        public readonly float GameTime;
        public readonly float Hp;
        public readonly float MaxHp;
        public readonly bool IsHitStopped;
        public readonly bool IsPaused;
        public readonly float ChargeProgress;
        public readonly string WeaponName;
        public readonly int AccessoryCount;
        public readonly bool LoadoutFallback;
        public readonly bool HasNextLevel;

        public GameplaySnapshot(bool valid, string levelState, string behavior,
            int currentLayers, int maxLayers, int remainingEnemies, int totalEnemies, int kills,
            float flowRate, float visualFlowRate, float gameTime, float hp, float maxHp,
            bool isHitStopped, bool isPaused, float chargeProgress, string weaponName, int accessoryCount,
            bool loadoutFallback, bool hasNextLevel)
        {
            Valid = valid;
            LevelState = levelState;
            Behavior = behavior;
            CurrentLayers = currentLayers;
            MaxLayers = maxLayers;
            RemainingEnemies = remainingEnemies;
            TotalEnemies = totalEnemies;
            Kills = kills;
            FlowRate = flowRate;
            VisualFlowRate = visualFlowRate;
            GameTime = gameTime;
            Hp = hp;
            MaxHp = maxHp;
            IsHitStopped = isHitStopped;
            IsPaused = isPaused;
            ChargeProgress = chargeProgress;
            WeaponName = weaponName;
            AccessoryCount = accessoryCount;
            LoadoutFallback = loadoutFallback;
            HasNextLevel = hasNextLevel;
        }
    }

    /// <summary>快照提供者：由 LevelDirector 注册；UI 只读，不反向调用。</summary>
    public static class GameplaySnapshotService
    {
        public static Func<GameplaySnapshot> Provider;

        public static bool TryGet(out GameplaySnapshot snapshot)
        {
            if (Provider == null) { snapshot = default; return false; }
            snapshot = Provider();
            return snapshot.Valid;
        }
    }

    /// <summary>UI 请求应用配装（由 PlayerLoadout 消费，UI 不直接写 Core 状态）。</summary>
    public readonly struct LoadoutApplyRequested
    {
        public readonly CharacterConfig Character;
        public readonly WeaponConfig Weapon;
        public readonly IReadOnlyList<AccessoryConfig> Accessories;

        public LoadoutApplyRequested(CharacterConfig character, WeaponConfig weapon,
            IReadOnlyList<AccessoryConfig> accessories)
        {
            Character = character;
            Weapon = weapon;
            Accessories = accessories;
        }
    }

    /// <summary>UI 请求进入下一关（由 LevelDirector 决定是否接受）。</summary>
    public readonly struct NextLevelRequested { }
}
