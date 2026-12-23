using System;
using System.Collections.Generic;
using Absf;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether.FloorSelection;
using Project.User;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public readonly record struct NetherContextSnapshot(
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory);

public static class NetherContextReader
{
    private const float FloorMasterCacheSeconds = 30f;

    private static readonly object SignalLock = new();
    private static readonly Dictionary<int, NetherParamSignal> LatestParamByQuestType = new();
    private static readonly Dictionary<int, NetherClickSignal> LatestClickByNetherType = new();
    private static readonly Dictionary<(int NetherTypeCode, int FloorLevel, int FloorIndex), int> MapRegistryFloorTypes = new();

    private static Dictionary<long, int>? _floorTypeByMasterId;
    private static Dictionary<long, LootBattleCategory>? _stageCategoryByStageId;
    private static float _lastMasterCacheTime = -999f;

    public static void RecordNetherParam(
        int questType,
        long questId,
        long mNetherMapFloorId,
        int floorLevel,
        int floorIndex)
    {
        if (questType != 110 && questType != 111)
        {
            return;
        }

        lock (SignalLock)
        {
            LatestParamByQuestType[questType] = new NetherParamSignal(
                DateTimeOffset.UtcNow,
                questType,
                questId,
                mNetherMapFloorId,
                floorLevel,
                floorIndex);
        }
    }

    public static void RecordClickedFloor(SubViewController? controller, int floorLevel, int floorIndex)
    {
        try
        {
            NetherModel? model = controller?._netherModel;
            if (model == null)
            {
                return;
            }

            RecordMapModelSnapshot(model);

            int netherTypeCode = (int)model.NetherType;
            long mapFloorId = 0;
            int rawFloorType = 0;

            var perLevel = model.MapModel?.FloorModelListPerFloorLevel;
            if (perLevel != null)
            {
                int[] candidateLevels = { floorLevel, floorLevel + 1, floorLevel - 1 };
                for (int li = 0; li < candidateLevels.Length && mapFloorId == 0; li++)
                {
                    if (!perLevel.TryGetValue(candidateLevels[li], out var floorList) || floorList == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < floorList.Count; i++)
                    {
                        NetherFloorModel? floor = floorList[i];
                        if (floor == null || floor.FloorIndex != floorIndex)
                        {
                            continue;
                        }

                        mapFloorId = floor.MNetherMapFloorId;
                        rawFloorType = (int)floor.FloorType;
                        break;
                    }
                }
            }

            lock (SignalLock)
            {
                LatestClickByNetherType[netherTypeCode] = new NetherClickSignal(
                    DateTimeOffset.UtcNow,
                    netherTypeCode,
                    mapFloorId,
                    floorLevel,
                    floorIndex,
                    rawFloorType);
            }
        }
        catch
        {
            // Defensive: never interrupt floor click handling.
        }
    }

    public static void RecordMapModelSnapshot(NetherModel? model)
    {
        try
        {
            if (model?.MapModel?.FloorModelListPerFloorLevel == null)
            {
                return;
            }

            int netherTypeCode = (int)model.NetherType;
            var map = model.MapModel;
            var perLevel = map.FloorModelListPerFloorLevel;

            int start = Math.Max(0, map.StartFloorLevel - 2);
            int end = map.StartFloorLevel + Math.Max(20, map.MaxTotalFloorSize + 2);

            EnsureFloorMasterCacheSafe();

            lock (SignalLock)
            {
                RecordFloorRange(perLevel, netherTypeCode, start, end);
                if (start > 15)
                {
                    RecordFloorRange(perLevel, netherTypeCode, 0, 15);
                }
            }
        }
        catch
        {
            // Defensive snapshot read only.
        }
    }

    public static NetherContextSnapshot Read(int questType, long questId)
    {
        if (questType != 110 && questType != 111)
        {
            return new NetherContextSnapshot(null, null, LootBattleCategory.Unknown);
        }

        NetherType netherType = questType == 111 ? NetherType.Nether2 : NetherType.Nether1;
        int netherTypeCode = (int)netherType;

        EnsureFloorMasterCacheSafe();

        // Populate map registry from live active SubViewController if available.
        int? modelFloorLevel = null;
        int? modelFloorIndex = null;
        try
        {
            var controllers = Resources.FindObjectsOfTypeAll<SubViewController>();
            if (controllers != null)
            {
                for (int i = 0; i < controllers.Length; i++)
                {
                    SubViewController? controller = controllers[i];
                    if (controller == null)
                    {
                        continue;
                    }

                    NetherModel? model = controller._netherModel;
                    if (model == null || model.NetherType != netherType)
                    {
                        continue;
                    }

                    RecordMapModelSnapshot(model);

                    NetherFloorModel? currentFloor = model.CurrentFloorModel;
                    if (currentFloor != null)
                    {
                        if (currentFloor.FloorLevel > 0)
                        {
                            modelFloorLevel = currentFloor.FloorLevel;
                        }

                        if (currentFloor.FloorIndex >= 0)
                        {
                            modelFloorIndex = currentFloor.FloorIndex;
                        }
                    }

                    break;
                }
            }
        }
        catch
        {
            // Keep honest nulls.
        }

        // Fallback floorLevel / floorIndex only from NetherData (NEVER MNetherMapFloorId!).
        int? dataFloorLevel = null;
        int? dataFloorIndex = null;
        try
        {
            UserData? userData = Engine.Get<UserData>();
            NetherData? data = userData?.NetherDataStore?.GetNetherData(netherType);
            if (data != null)
            {
                if (data.FloorLevel > 0)
                {
                    dataFloorLevel = data.FloorLevel;
                }

                if (data.FloorIndex >= 0)
                {
                    dataFloorIndex = data.FloorIndex;
                }
            }
        }
        catch
        {
            // Keep honest nulls.
        }

        NetherDataFallbackSignal? fallback = null;
        int? fbLevel = dataFloorLevel ?? modelFloorLevel;
        int? fbIndex = dataFloorIndex ?? modelFloorIndex;
        if (fbLevel.HasValue || fbIndex.HasValue)
        {
            fallback = new NetherDataFallbackSignal(fbLevel, fbIndex);
        }

        NetherParamSignal? paramSignal;
        NetherClickSignal? clickSignal;
        lock (SignalLock)
        {
            paramSignal = LatestParamByQuestType.TryGetValue(questType, out var p) ? p : null;
            clickSignal = LatestClickByNetherType.TryGetValue(netherTypeCode, out var c) ? c : null;
        }

        ResolvedNetherContext resolved = NetherContextResolver.Resolve(
            questType,
            questId,
            DateTimeOffset.UtcNow,
            paramSignal,
            clickSignal,
            fallback,
            LookupMasterFloorType,
            LookupMapRegistryFloorType,
            LookupUnambiguousStageCategory);

        return new NetherContextSnapshot(resolved.FloorLevel, resolved.FloorIndex, resolved.BattleCategory);
    }

    private static void RecordFloorRange(
        Il2CppSystem.Collections.Generic.Dictionary<int, Il2CppSystem.Collections.Generic.List<NetherFloorModel>> perLevel,
        int netherTypeCode,
        int minFloor,
        int maxFloor)
    {
        for (int lv = minFloor; lv <= maxFloor; lv++)
        {
            if (!perLevel.TryGetValue(lv, out var list) || list == null)
            {
                continue;
            }

            for (int i = 0; i < list.Count; i++)
            {
                NetherFloorModel? floor = list[i];
                if (floor == null)
                {
                    continue;
                }

                int rawType = LookupMasterFloorType(floor.MNetherMapFloorId) ?? (int)floor.FloorType;
                if (rawType > 0)
                {
                    MapRegistryFloorTypes[(netherTypeCode, floor.FloorLevel, floor.FloorIndex)] = rawType;
                    MapRegistryFloorTypes[(netherTypeCode, lv, floor.FloorIndex)] = rawType;
                }
            }
        }
    }

    private static int? LookupMasterFloorType(long mapFloorId) =>
        mapFloorId > 0 && _floorTypeByMasterId != null && _floorTypeByMasterId.TryGetValue(mapFloorId, out int type)
            ? type
            : null;

    private static int? LookupMapRegistryFloorType(int netherTypeCode, int floorLevel, int floorIndex)
    {
        lock (SignalLock)
        {
            return MapRegistryFloorTypes.TryGetValue((netherTypeCode, floorLevel, floorIndex), out int rawType)
                ? rawType
                : null;
        }
    }

    private static LootBattleCategory LookupUnambiguousStageCategory(long stageId) =>
        stageId > 0 && _stageCategoryByStageId != null && _stageCategoryByStageId.TryGetValue(stageId, out var cat)
            ? cat
            : LootBattleCategory.Unknown;

    private static void EnsureFloorMasterCacheSafe()
    {
        try
        {
            float now = Time.unscaledTime;
            if (_floorTypeByMasterId != null && _stageCategoryByStageId != null &&
                now - _lastMasterCacheTime < FloorMasterCacheSeconds)
            {
                return;
            }

            MasterDataStore? master = Engine.Get<MasterDataStore>();
            if (master == null)
            {
                return;
            }

            Il2CppArrayBase<MNetherMapFloors>? floors = master.GetCache<MNetherMapFloors>();
            if (floors == null || floors.Length == 0)
            {
                return;
            }

            var floorMap = new Dictionary<long, int>(floors.Length);
            for (int i = 0; i < floors.Length; i++)
            {
                MNetherMapFloors? floor = floors[i];
                if (floor == null)
                {
                    continue;
                }

                floorMap[floor.id] = floor.type;
            }

            var stageMap = new Dictionary<long, LootBattleCategory>();
            Il2CppArrayBase<MNetherFloorBattles>? battles = master.GetCache<MNetherFloorBattles>();
            if (battles != null && battles.Length > 0)
            {
                var candidatesByStage = new Dictionary<long, List<int>>();
                for (int i = 0; i < battles.Length; i++)
                {
                    MNetherFloorBattles? row = battles[i];
                    if (row == null || row.m_nether_battle_stage_id <= 0)
                    {
                        continue;
                    }

                    if (!floorMap.TryGetValue(row.m_nether_map_floor_id, out int floorType) || floorType <= 0)
                    {
                        continue;
                    }

                    if (!candidatesByStage.TryGetValue(row.m_nether_battle_stage_id, out List<int>? list))
                    {
                        list = new List<int>();
                        candidatesByStage[row.m_nether_battle_stage_id] = list;
                    }

                    list.Add(floorType);
                }

                foreach (var kv in candidatesByStage)
                {
                    LootBattleCategory resolved = NetherContextResolver.ResolveUnambiguousStageCategory(kv.Value);
                    if (resolved != LootBattleCategory.Unknown)
                    {
                        stageMap[kv.Key] = resolved;
                    }
                }
            }

            _floorTypeByMasterId = floorMap;
            _stageCategoryByStageId = stageMap;
            _lastMasterCacheTime = now;
        }
        catch
        {
            // Master cache refresh is optional.
        }
    }
}
