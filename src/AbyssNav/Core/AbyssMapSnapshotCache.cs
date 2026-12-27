using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

/// <summary>
/// Retains the last valid map snapshot per abyss mode while the player remains inside an abyss run
/// (including battle, SL transitions, result screens, and transient scene loads) and clears it on exit.
/// Not internally synchronized; callers should guard access with their state lock.
/// </summary>
public sealed class AbyssMapSnapshotCache
{
    public const string NetherSceneName = "Nether";
    public const string ExplorationSceneName = "Exploration";

    private readonly Dictionary<AbyssMode, AbyssMapSnapshot> _snapshots = new();
    private bool _wasInAbyss;

    public bool HasAnySnapshot => _snapshots.Count > 0;

    public static bool IsInAbyss(
        string? activeSceneName,
        bool isInNetherMapScene,
        bool isNetherBattleActive,
        bool isAbyssSlBusy,
        bool isNonNetherBattleActive,
        bool hasCachedSnapshot)
    {
        if (isInNetherMapScene || isNetherBattleActive || isAbyssSlBusy)
        {
            return true;
        }

        string scene = (activeSceneName ?? string.Empty).Trim();
        if (string.Equals(scene, NetherSceneName, StringComparison.Ordinal) ||
            AbyssSlCoordinator.IsNetherResultScene(scene))
        {
            return true;
        }

        if (string.IsNullOrEmpty(scene) ||
            string.Equals(scene, AbyssSlCoordinator.BattleSceneName, StringComparison.Ordinal) ||
            string.Equals(scene, ExplorationSceneName, StringComparison.Ordinal))
        {
            return !isNonNetherBattleActive && hasCachedSnapshot;
        }

        return false;
    }

    public bool ClearIfLeftAbyss(
        string? activeSceneName,
        bool isInNetherMapScene,
        bool isNetherBattleActive,
        bool isAbyssSlBusy,
        bool isNonNetherBattleActive,
        out bool leftAbyss)
    {
        bool inAbyss = IsInAbyss(
            activeSceneName,
            isInNetherMapScene,
            isNetherBattleActive,
            isAbyssSlBusy,
            isNonNetherBattleActive,
            HasAnySnapshot);

        if (!inAbyss)
        {
            leftAbyss = _wasInAbyss;
            _wasInAbyss = false;
            _snapshots.Clear();
            return false;
        }

        _wasInAbyss = true;
        leftAbyss = false;
        return true;
    }

    public AbyssMapSnapshot Update(
        AbyssMode mode,
        AbyssMapSnapshot fresh,
        string? activeSceneName,
        bool isInNetherMapScene,
        bool isNetherBattleActive,
        bool isAbyssSlBusy,
        bool isNonNetherBattleActive,
        out bool leftAbyss)
    {
        if (!ClearIfLeftAbyss(
                activeSceneName,
                isInNetherMapScene,
                isNetherBattleActive,
                isAbyssSlBusy,
                isNonNetherBattleActive,
                out leftAbyss))
        {
            return fresh;
        }

        if (IsUsableSnapshot(fresh))
        {
            _snapshots[mode] = fresh;
            return fresh;
        }

        if (_snapshots.TryGetValue(mode, out AbyssMapSnapshot? retained))
        {
            return retained;
        }

        return fresh;
    }

    public bool TryGet(AbyssMode mode, out AbyssMapSnapshot? snapshot) =>
        _snapshots.TryGetValue(mode, out snapshot);

    public void Clear()
    {
        _snapshots.Clear();
        _wasInAbyss = false;
    }

    private static bool IsUsableSnapshot(AbyssMapSnapshot? snapshot) =>
        snapshot != null && snapshot.Available && snapshot.Nodes != null && snapshot.Nodes.Count > 0;
}
