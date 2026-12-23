using System;
using System.Collections.Generic;
using Absf;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project.Ingame.Exploration;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether.FloorSelection;
using Project.User;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public readonly record struct NetherContextSnapshot(
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory,
    string ResolutionSource = "",
    string Diagnostic = "");

public static class NetherContextReader
{
    private const float FloorMasterCacheSeconds = 30f;

    private static readonly object SignalLock = new();
    private static readonly Dictionary<int, NetherParamSignal> LatestHookParamByQuestType = new();
    private static readonly Dictionary<(int NetherTypeCode, int ApiFloorLevel, int ApiFloorIndex), (long MapFloorId, int RawFloorType)> MapByApiCoords = new();
    private static readonly Dictionary<long, int> MapFloorTypeByFloorId = new();

    private static Dictionary<long, int>? _floorTypeByMasterId;
    private static float _lastMasterCacheTime = -999f;

    public static NetherParamSignal? TryReadLiveNetherParam(StageDetailData? stageDetail)
    {
        try
        {
            var scenes = Resources.FindObjectsOfTypeAll<ExplorationScene>();
            if (scenes == null)
            {
                return null;
            }

            long targetPtr = stageDetail != null ? stageDetail.Pointer.ToInt64() : 0;
            ExplorationService.NetherParam? fallbackParam = null;

            for (int i = 0; i < scenes.Length; i++)
            {
                ExplorationScene? scene = scenes[i];
                ExplorationService? service = scene?._service;
                if (service == null)
                {
                    continue;
                }

                ExplorationService.NetherParam? np = service.ExplorationParam?.TryCast<ExplorationService.NetherParam>();
                if (np == null)
                {
                    continue;
                }

                if (targetPtr != 0 &&
                    service.StageDetailData != null &&
                    service.StageDetailData.Pointer.ToInt64() == targetPtr)
                {
                    return CreateSignal(np, "LiveExplorationScene");
                }

                fallbackParam ??= np;
            }

            return fallbackParam != null ? CreateSignal(fallbackParam, "LiveExplorationScene") : null;
        }
        catch
        {
            return null;
        }
    }

    public static void RecordHookNetherParam(ExplorationService.NetherParam? netherParam, string sourceTag)
    {
        try
        {
            if (netherParam == null)
            {
                return;
            }

            int questType = (int)netherParam.QuestType;
            if (questType != 110 && questType != 111)
            {
                return;
            }

            NetherParamSignal signal = CreateSignal(netherParam, sourceTag);
            lock (SignalLock)
            {
                LatestHookParamByQuestType[questType] = signal;
            }
        }
        catch
        {
            // Defensive: never interrupt scene transition.
        }
    }

    public static void RecordMapModelSnapshot(NetherType netherType, NetherMapModel? mapModel)
    {
        try
        {
            var perLevel = mapModel?.FloorModelListPerFloorLevel;
            if (mapModel == null || perLevel == null)
            {
                return;
            }

            EnsureFloorMasterCacheSafe();

            int netherTypeCode = (int)netherType;
            int targetCount = perLevel.Count;
            int maxScan = Math.Max(300, mapModel.StartFloorLevel + Math.Max(30, mapModel.MaxTotalFloorSize) + 10);
            int visited = 0;

            for (int lv = 0; lv <= maxScan && visited < targetCount; lv++)
            {
                if (!perLevel.TryGetValue(lv, out var list) || list == null)
                {
                    continue;
                }

                visited++;
                for (int i = 0; i < list.Count; i++)
                {
                    NetherFloorModel? floor = list[i];
                    if (floor == null)
                    {
                        continue;
                    }

                    long mapFloorId = floor.MNetherMapFloorId;
                    int rawType = LookupMasterFloorType(mapFloorId) ?? (int)floor.FloorType;
                    if (rawType <= 0)
                    {
                        continue;
                    }

                    int apiLv = floor.ApiFloorLevel > 0 ? floor.ApiFloorLevel : floor.FloorLevel;
                    int apiIdx = floor.ApiFloorIndex >= 0 ? floor.ApiFloorIndex : floor.FloorIndex;

                    lock (SignalLock)
                    {
                        if (mapFloorId > 0)
                        {
                            MapFloorTypeByFloorId[mapFloorId] = rawType;
                        }

                        if (apiLv > 0 && apiIdx >= 0)
                        {
                            MapByApiCoords[(netherTypeCode, apiLv, apiIdx)] = (mapFloorId, rawType);
                        }
                    }
                }
            }
        }
        catch
        {
            // Defensive snapshot read only.
        }
    }

    public static NetherContextSnapshot Read(int questType, long questId, NetherParamSignal? liveParamSignal)
    {
        if (questType != 110 && questType != 111)
        {
            return new NetherContextSnapshot(null, null, LootBattleCategory.Unknown, "NonNether");
        }

        NetherType netherType = questType == 111 ? NetherType.Nether2 : NetherType.Nether1;

        EnsureFloorMasterCacheSafe();

        if (!liveParamSignal.HasValue)
        {
            liveParamSignal = TryReadLiveNetherParam(null);
        }

        // Refresh map snapshot from any live SubViewController and capture fallback coordinates.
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
                    NetherModel? model = controller?._netherModel;
                    if (model == null || model.NetherType != netherType)
                    {
                        continue;
                    }

                    RecordMapModelSnapshot(model.NetherType, model.MapModel);

                    NetherFloorModel? currentFloor = model.CurrentFloorModel;
                    if (currentFloor != null)
                    {
                        int apiLv = currentFloor.ApiFloorLevel > 0 ? currentFloor.ApiFloorLevel : currentFloor.FloorLevel;
                        int apiIdx = currentFloor.ApiFloorIndex >= 0 ? currentFloor.ApiFloorIndex : currentFloor.FloorIndex;
                        if (apiLv > 0)
                        {
                            modelFloorLevel = apiLv;
                        }

                        if (apiIdx >= 0)
                        {
                            modelFloorIndex = apiIdx;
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

        // Fallback floorLevel / floorIndex ONLY from NetherData (NEVER MNetherMapFloorId!).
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

        NetherParamSignal? hookParamSignal;
        int apiMapCount;
        lock (SignalLock)
        {
            hookParamSignal = LatestHookParamByQuestType.TryGetValue(questType, out var h) ? h : null;
            apiMapCount = MapByApiCoords.Count;
        }

        ResolvedNetherContext resolved = NetherContextResolver.Resolve(
            questType,
            questId,
            DateTimeOffset.UtcNow,
            liveParamSignal,
            hookParamSignal,
            fallback,
            LookupMasterFloorType,
            LookupModelFloorTypeByFloorId,
            LookupMapByApiCoords);

        string diagnostic = string.Empty;
        if (resolved.BattleCategory == LootBattleCategory.Unknown || PluginConfig.LogCaptureSummary.Value)
        {
            int masterCount = _floorTypeByMasterId?.Count ?? 0;
            diagnostic =
                $"src={resolved.ResolutionSource} " +
                $"live={FormatParam(liveParamSignal)} " +
                $"hook={FormatParam(hookParamSignal)} " +
                $"data=({dataFloorLevel?.ToString() ?? "-"}/{dataFloorIndex?.ToString() ?? "-"}) " +
                $"masterCount={masterCount} apiMapCount={apiMapCount}";

            if (resolved.BattleCategory == LootBattleCategory.Unknown)
            {
                diagnostic += " " + ProbeFloorBattles(questId);
            }
        }

        return new NetherContextSnapshot(
            resolved.FloorLevel,
            resolved.FloorIndex,
            resolved.BattleCategory,
            resolved.ResolutionSource,
            diagnostic);
    }

    private static NetherParamSignal CreateSignal(ExplorationService.NetherParam np, string sourceTag) =>
        new(
            DateTimeOffset.UtcNow,
            (int)np.QuestType,
            np.QuestId,
            np.MNetherMapFloorId,
            np.FloorLevel,
            np.FloorIndex,
            sourceTag);

    private static string FormatParam(NetherParamSignal? signal)
    {
        if (!signal.HasValue)
        {
            return "null";
        }

        NetherParamSignal s = signal.Value;
        return string.IsNullOrEmpty(s.SourceTag)
            ? $"({s.QuestType}/{s.QuestId}/{s.MapFloorId}/{s.FloorLevel}/{s.FloorIndex})"
            : $"({s.SourceTag}/{s.QuestType}/{s.QuestId}/{s.MapFloorId}/{s.FloorLevel}/{s.FloorIndex})";
    }

    private static string ProbeFloorBattles(long questId)
    {
        if (questId <= 0)
        {
            return "probe=skipped";
        }

        try
        {
            MasterDataStore? master = Engine.Get<MasterDataStore>();
            Il2CppArrayBase<MNetherFloorBattles>? battles = master?.GetCache<MNetherFloorBattles>();
            if (battles == null || battles.Length == 0)
            {
                return "probe=empty";
            }

            string byId = "none";
            string byStage = "none";
            for (int i = 0; i < battles.Length; i++)
            {
                MNetherFloorBattles? row = battles[i];
                if (row == null)
                {
                    continue;
                }

                if (byId == "none" && row.id == questId)
                {
                    byId = $"(id={row.id},floorId={row.m_nether_map_floor_id},type={row.type},stageId={row.m_nether_battle_stage_id})";
                }

                if (byStage == "none" && row.m_nether_battle_stage_id == questId)
                {
                    byStage = $"(id={row.id},floorId={row.m_nether_map_floor_id},type={row.type},stageId={row.m_nether_battle_stage_id})";
                }

                if (byId != "none" && byStage != "none")
                {
                    break;
                }
            }

            return $"probeById={byId} probeByStage={byStage}";
        }
        catch
        {
            return "probe=err";
        }
    }

    private static int? LookupMasterFloorType(long mapFloorId) =>
        mapFloorId > 0 && _floorTypeByMasterId != null && _floorTypeByMasterId.TryGetValue(mapFloorId, out int type) && type > 0
            ? type
            : null;

    private static int? LookupModelFloorTypeByFloorId(long mapFloorId)
    {
        if (mapFloorId <= 0)
        {
            return null;
        }

        lock (SignalLock)
        {
            return MapFloorTypeByFloorId.TryGetValue(mapFloorId, out int rawType) && rawType > 0
                ? rawType
                : null;
        }
    }

    private static (long MapFloorId, int RawFloorType)? LookupMapByApiCoords(int netherTypeCode, int apiFloorLevel, int apiFloorIndex)
    {
        lock (SignalLock)
        {
            return MapByApiCoords.TryGetValue((netherTypeCode, apiFloorLevel, apiFloorIndex), out var entry)
                ? entry
                : null;
        }
    }

    private static void EnsureFloorMasterCacheSafe()
    {
        try
        {
            float now = Time.unscaledTime;
            if (_floorTypeByMasterId != null && now - _lastMasterCacheTime < FloorMasterCacheSeconds)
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

            var map = new Dictionary<long, int>(floors.Length);
            for (int i = 0; i < floors.Length; i++)
            {
                MNetherMapFloors? floor = floors[i];
                if (floor == null)
                {
                    continue;
                }

                map[floor.id] = floor.type;
            }

            _floorTypeByMasterId = map;
            _lastMasterCacheTime = now;
        }
        catch
        {
            // Master cache refresh is optional.
        }
    }
}
