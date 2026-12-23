using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public readonly record struct NetherParamSignal(
    DateTimeOffset CapturedAtUtc,
    int QuestType,
    long QuestId,
    long MapFloorId,
    int FloorLevel,
    int FloorIndex);

public readonly record struct NetherClickSignal(
    DateTimeOffset CapturedAtUtc,
    int NetherTypeCode,
    long MapFloorId,
    int FloorLevel,
    int FloorIndex,
    int RawFloorType);

public readonly record struct NetherDataFallbackSignal(
    int? FloorLevel,
    int? FloorIndex);

public readonly record struct ResolvedNetherContext(
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory);

public static class NetherContextResolver
{
    public static readonly TimeSpan SignalFreshnessWindow = TimeSpan.FromSeconds(120);

    public static ResolvedNetherContext Resolve(
        int questType,
        long questId,
        DateTimeOffset nowUtc,
        NetherParamSignal? paramSignal,
        NetherClickSignal? clickSignal,
        NetherDataFallbackSignal? dataFallback,
        Func<long, int?> lookupMasterFloorType,
        Func<int, int, int, int?> lookupMapRegistryFloorType,
        Func<long, LootBattleCategory> lookupUnambiguousStageCategory)
    {
        if (questType != 110 && questType != 111)
        {
            return new ResolvedNetherContext(null, null, LootBattleCategory.Unknown);
        }

        int netherTypeCode = questType == 111 ? 2 : 1;
        int? floorLevel = null;
        int? floorIndex = null;
        LootBattleCategory category = LootBattleCategory.Unknown;

        // 1. Fresh NetherParam from ExplorationService (authoritative for the battle being entered).
        if (paramSignal.HasValue &&
            IsFresh(paramSignal.Value.CapturedAtUtc, nowUtc) &&
            paramSignal.Value.QuestType == questType &&
            (paramSignal.Value.QuestId <= 0 || questId <= 0 || paramSignal.Value.QuestId == questId))
        {
            NetherParamSignal p = paramSignal.Value;
            if (p.FloorLevel > 0)
            {
                floorLevel = p.FloorLevel;
            }

            if (p.FloorIndex >= 0)
            {
                floorIndex = p.FloorIndex;
            }

            category = ResolveFromMasterId(p.MapFloorId, lookupMasterFloorType);

            if (category == LootBattleCategory.Unknown && floorLevel.HasValue && floorIndex.HasValue)
            {
                category = ResolveFromRawType(lookupMapRegistryFloorType(netherTypeCode, floorLevel.Value, floorIndex.Value));
            }
        }

        // 2. Fresh click signal from SubViewController.OnFloorClickedEventAsync.
        if (clickSignal.HasValue &&
            IsFresh(clickSignal.Value.CapturedAtUtc, nowUtc) &&
            clickSignal.Value.NetherTypeCode == netherTypeCode)
        {
            NetherClickSignal c = clickSignal.Value;
            bool coordinatesCompatible =
                (!floorLevel.HasValue || c.FloorLevel <= 0 || floorLevel.Value == c.FloorLevel) &&
                (!floorIndex.HasValue || c.FloorIndex < 0 || floorIndex.Value == c.FloorIndex);

            if (!floorLevel.HasValue && c.FloorLevel > 0)
            {
                floorLevel = c.FloorLevel;
            }

            if (!floorIndex.HasValue && c.FloorIndex >= 0)
            {
                floorIndex = c.FloorIndex;
            }

            if (category == LootBattleCategory.Unknown && coordinatesCompatible)
            {
                category = ResolveFromMasterId(c.MapFloorId, lookupMasterFloorType);
                if (category == LootBattleCategory.Unknown && c.RawFloorType > 0)
                {
                    category = LootBattleCategoryMapper.FromRawNetherFloorType(c.RawFloorType);
                }
            }
        }

        // 3. NetherData fallback (floorLevel / floorIndex only — NEVER trust stale MNetherMapFloorId!).
        if (dataFallback.HasValue)
        {
            if (!floorLevel.HasValue && dataFallback.Value.FloorLevel is > 0)
            {
                floorLevel = dataFallback.Value.FloorLevel;
            }

            if (!floorIndex.HasValue && dataFallback.Value.FloorIndex is >= 0)
            {
                floorIndex = dataFallback.Value.FloorIndex;
            }

            if (category == LootBattleCategory.Unknown && floorLevel.HasValue && floorIndex.HasValue)
            {
                category = ResolveFromRawType(lookupMapRegistryFloorType(netherTypeCode, floorLevel.Value, floorIndex.Value));
            }
        }

        // 4. Unambiguous MNetherFloorBattles lookup by stage ID.
        if (category == LootBattleCategory.Unknown && questId > 0)
        {
            category = lookupUnambiguousStageCategory(questId);
        }

        return new ResolvedNetherContext(floorLevel, floorIndex, category);
    }

    public static LootBattleCategory ResolveUnambiguousStageCategory(IEnumerable<int>? candidateRawFloorTypes)
    {
        if (candidateRawFloorTypes == null)
        {
            return LootBattleCategory.Unknown;
        }

        LootBattleCategory? found = null;
        foreach (int rawType in candidateRawFloorTypes)
        {
            if (rawType <= 0)
            {
                continue;
            }

            LootBattleCategory mapped = LootBattleCategoryMapper.FromRawNetherFloorType(rawType);
            if (mapped == LootBattleCategory.Unknown)
            {
                continue;
            }

            if (!found.HasValue)
            {
                found = mapped;
            }
            else if (found.Value != mapped)
            {
                return LootBattleCategory.Unknown;
            }
        }

        return found ?? LootBattleCategory.Unknown;
    }

    private static bool IsFresh(DateTimeOffset signalTimeUtc, DateTimeOffset nowUtc) =>
        Math.Abs((nowUtc - signalTimeUtc).TotalSeconds) <= SignalFreshnessWindow.TotalSeconds;

    private static LootBattleCategory ResolveFromMasterId(long mapFloorId, Func<long, int?> lookupMasterFloorType)
    {
        if (mapFloorId <= 0)
        {
            return LootBattleCategory.Unknown;
        }

        return ResolveFromRawType(lookupMasterFloorType(mapFloorId));
    }

    private static LootBattleCategory ResolveFromRawType(int? rawFloorType) =>
        rawFloorType is > 0
            ? LootBattleCategoryMapper.FromRawNetherFloorType(rawFloorType.Value)
            : LootBattleCategory.Unknown;
}
