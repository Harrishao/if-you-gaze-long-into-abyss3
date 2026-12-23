using System;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public readonly record struct NetherParamSignal(
    DateTimeOffset CapturedAtUtc,
    int QuestType,
    long QuestId,
    long MapFloorId,
    int FloorLevel,
    int FloorIndex,
    string SourceTag = "");

public readonly record struct NetherDataFallbackSignal(
    int? FloorLevel,
    int? FloorIndex);

public readonly record struct ResolvedNetherContext(
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory,
    string ResolutionSource,
    long ResolvedMapFloorId,
    int ResolvedRawFloorType);

public static class NetherContextResolver
{
    public static readonly TimeSpan SignalFreshnessWindow = TimeSpan.FromSeconds(120);

    public static ResolvedNetherContext Resolve(
        int questType,
        long questId,
        DateTimeOffset nowUtc,
        NetherParamSignal? liveParamSignal,
        NetherParamSignal? hookParamSignal,
        NetherDataFallbackSignal? dataFallback,
        Func<long, int?> lookupMasterFloorType,
        Func<long, int?> lookupModelFloorTypeByFloorId,
        Func<int, int, int, (long MapFloorId, int RawFloorType)?> lookupMapByApiCoords)
    {
        if (questType != 110 && questType != 111)
        {
            return new ResolvedNetherContext(null, null, LootBattleCategory.Unknown, "NonNether", 0, 0);
        }

        int netherTypeCode = questType == 111 ? 2 : 1;
        int? floorLevel = null;
        int? floorIndex = null;
        LootBattleCategory category = LootBattleCategory.Unknown;
        string source = "Unresolved";
        long resolvedMapFloorId = 0;
        int resolvedRawType = 0;

        // Tier 1: live ExplorationScene._service.ExplorationParam (authoritative, no freshness check).
        if (liveParamSignal.HasValue)
        {
            TryApplyParamSignal(
                liveParamSignal.Value,
                requireFresh: false,
                prefix: "LiveParam",
                questType,
                questId,
                netherTypeCode,
                nowUtc,
                lookupMasterFloorType,
                lookupModelFloorTypeByFloorId,
                lookupMapByApiCoords,
                ref floorLevel,
                ref floorIndex,
                ref category,
                ref source,
                ref resolvedMapFloorId,
                ref resolvedRawType);
        }

        // Tier 2: recent NetherParam captured from non-ctor transition hooks.
        if (hookParamSignal.HasValue)
        {
            TryApplyParamSignal(
                hookParamSignal.Value,
                requireFresh: true,
                prefix: "HookParam",
                questType,
                questId,
                netherTypeCode,
                nowUtc,
                lookupMasterFloorType,
                lookupModelFloorTypeByFloorId,
                lookupMapByApiCoords,
                ref floorLevel,
                ref floorIndex,
                ref category,
                ref source,
                ref resolvedMapFloorId,
                ref resolvedRawType);
        }

        // Tier 3: NetherData / CurrentFloorModel coordinates fallback (exact API coordinates only — NEVER fuzzy ±1).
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
        }

        if (category == LootBattleCategory.Unknown && floorLevel.HasValue && floorIndex.HasValue)
        {
            (long MapFloorId, int RawFloorType)? apiMatch = lookupMapByApiCoords(netherTypeCode, floorLevel.Value, floorIndex.Value);
            if (apiMatch.HasValue && apiMatch.Value.RawFloorType > 0)
            {
                LootBattleCategory mapped = LootBattleCategoryMapper.FromRawNetherFloorType(apiMatch.Value.RawFloorType);
                if (mapped != LootBattleCategory.Unknown)
                {
                    category = mapped;
                    source = "ApiCoords";
                    resolvedMapFloorId = apiMatch.Value.MapFloorId;
                    resolvedRawType = apiMatch.Value.RawFloorType;
                }
            }
        }

        return new ResolvedNetherContext(floorLevel, floorIndex, category, source, resolvedMapFloorId, resolvedRawType);
    }

    private static void TryApplyParamSignal(
        NetherParamSignal p,
        bool requireFresh,
        string prefix,
        int questType,
        long questId,
        int netherTypeCode,
        DateTimeOffset nowUtc,
        Func<long, int?> lookupMasterFloorType,
        Func<long, int?> lookupModelFloorTypeByFloorId,
        Func<int, int, int, (long MapFloorId, int RawFloorType)?> lookupMapByApiCoords,
        ref int? floorLevel,
        ref int? floorIndex,
        ref LootBattleCategory category,
        ref string source,
        ref long resolvedMapFloorId,
        ref int resolvedRawType)
    {
        if (p.QuestType != questType)
        {
            return;
        }

        if (requireFresh && !IsFresh(p.CapturedAtUtc, nowUtc))
        {
            return;
        }

        if (p.QuestId > 0 && questId > 0 && p.QuestId != questId)
        {
            return;
        }

        if (!floorLevel.HasValue && p.FloorLevel > 0)
        {
            floorLevel = p.FloorLevel;
        }

        if (!floorIndex.HasValue && p.FloorIndex >= 0)
        {
            floorIndex = p.FloorIndex;
        }

        if (category != LootBattleCategory.Unknown)
        {
            return;
        }

        if (p.MapFloorId > 0)
        {
            int? masterRaw = lookupMasterFloorType(p.MapFloorId);
            if (masterRaw is > 0)
            {
                LootBattleCategory mapped = LootBattleCategoryMapper.FromRawNetherFloorType(masterRaw.Value);
                if (mapped != LootBattleCategory.Unknown)
                {
                    category = mapped;
                    source = $"{prefix}:Master";
                    resolvedMapFloorId = p.MapFloorId;
                    resolvedRawType = masterRaw.Value;
                    return;
                }
            }

            int? modelRaw = lookupModelFloorTypeByFloorId(p.MapFloorId);
            if (modelRaw is > 0)
            {
                LootBattleCategory mapped = LootBattleCategoryMapper.FromRawNetherFloorType(modelRaw.Value);
                if (mapped != LootBattleCategory.Unknown)
                {
                    category = mapped;
                    source = $"{prefix}:ModelById";
                    resolvedMapFloorId = p.MapFloorId;
                    resolvedRawType = modelRaw.Value;
                    return;
                }
            }
        }

        if (floorLevel.HasValue && floorIndex.HasValue)
        {
            (long MapFloorId, int RawFloorType)? apiMatch = lookupMapByApiCoords(netherTypeCode, floorLevel.Value, floorIndex.Value);
            if (apiMatch.HasValue && apiMatch.Value.RawFloorType > 0)
            {
                LootBattleCategory mapped = LootBattleCategoryMapper.FromRawNetherFloorType(apiMatch.Value.RawFloorType);
                if (mapped != LootBattleCategory.Unknown)
                {
                    category = mapped;
                    source = $"{prefix}:ApiCoords";
                    resolvedMapFloorId = apiMatch.Value.MapFloorId;
                    resolvedRawType = apiMatch.Value.RawFloorType;
                }
            }
        }
    }

    private static bool IsFresh(DateTimeOffset signalTimeUtc, DateTimeOffset nowUtc) =>
        Math.Abs((nowUtc - signalTimeUtc).TotalSeconds) <= SignalFreshnessWindow.TotalSeconds;
}
