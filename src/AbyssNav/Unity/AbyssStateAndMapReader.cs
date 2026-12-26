using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Absf;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether;
using Project.Nether.AbyssCodeReceivedPopup;
using Project.Nether.AbyssCodeSelectPopup;
using Project.Nether.FloorSelection;
using FloorSubViewController = Project.Nether.FloorSelection.SubViewController;
using Project.Nether.NetherBoostConfirmPopup;
using Project.Nether.NetherContentAcquiredPopup;
using Project.Nether.NetherContinueConfirmPopup;
using Project.Nether.NetherEventPopup;
using Project.Nether.NetherFloorEventHintBox;
using Project.Nether.NetherRecoverPopup;
using Project.Nether.NetherShopConfirmPopup;
using Project.Nether.NetherShopPopup;
using Project.Nether.NetherTreasurePopup;
using Project.NetherSkipPopup;
using Project.NetherTop.AbyssCode;
using Project.Outgame;
using Project.User;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public sealed class AbyssActivePopupSnapshot
{
    public AbyssNavPopupKind Kind { get; init; } = AbyssNavPopupKind.None;
    public List<AbyssEventOptionSnapshot>? EventOptions { get; init; }
    public List<AbyssShopItemSnapshot>? ShopItems { get; init; }
    public int CodeCandidateCount { get; init; }
    public List<string>? CodeCandidateSummaries { get; init; }
}

public static class AbyssStateAndMapReader
{
    private const float MasterCacheSeconds = 30f;
    private const string PopupServicePath = "Engine/View/Canvas/Front/PopupService";

    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);

    private static Dictionary<long, int>? _floorTypeById;
    private static Dictionary<long, int>? _battleCodeDropRatioByFloorId;
    private static Dictionary<long, List<MNetherFloorShopContents>>? _shopContentsByShopId;
    private static float _lastMasterRefreshTime = -999f;

    private static readonly Dictionary<NetherType, (long MapId, int StartFloor, HashSet<string> VisitedKeys)> VisitedStateByType = new();

    public static NetherType ToNetherType(AbyssMode mode) =>
        mode == AbyssMode.Nether2 ? NetherType.Nether2 : NetherType.Nether1;

    public static AbyssMode ToAbyssMode(NetherType netherType) =>
        netherType == NetherType.Nether2 ? AbyssMode.Nether2 : AbyssMode.Nether1;

    public static bool IsInNetherMapScene(out NetherType? activeNetherType)
    {
        activeNetherType = null;
        try
        {
            Scene activeScene = SceneManager.GetActiveScene();
            var controllers = Resources.FindObjectsOfTypeAll<FloorSubViewController>();
            if (controllers == null || controllers.Length == 0)
            {
                return false;
            }

            FloorSubViewController? best = null;
            int bestScore = int.MinValue;
            for (int i = 0; i < controllers.Length; i++)
            {
                FloorSubViewController? ctrl = controllers[i];
                if (ctrl == null || ctrl.Pointer == IntPtr.Zero || ctrl.gameObject == null ||
                    !ctrl.gameObject.activeInHierarchy || ctrl._netherModel == null)
                {
                    continue;
                }

                int score = 0;
                if (activeScene.IsValid() && ctrl.gameObject.scene == activeScene) score += 50;
                if (ctrl._netherModel.MapModel != null) score += 20;
                if (ctrl._netherModel.CurrentFloorModel != null) score += 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = ctrl;
                }
            }

            if (best?._netherModel != null)
            {
                activeNetherType = best._netherModel.NetherType;
                return true;
            }
        }
        catch
        {
            // Keep false on transient scene transitions.
        }

        return false;
    }

    public static NetherType DetectPreferredNetherType()
    {
        if (IsInNetherMapScene(out NetherType? mapType) && mapType.HasValue)
        {
            return mapType.Value;
        }

        try
        {
            UserData? userData = Engine.Get<UserData>();
            NetherDataStore? store = userData?.NetherDataStore;
            if (store != null)
            {
                NetherType last = store.GetLastSyncedNetherType();
                if (last is NetherType.Nether1 or NetherType.Nether2)
                {
                    return last;
                }
            }
        }
        catch
        {
            // Fallback below.
        }

        return NetherType.Nether1;
    }

    public static FloorSubViewController? FindBestSubViewController(NetherType netherType)
    {
        try
        {
            var controllers = Resources.FindObjectsOfTypeAll<FloorSubViewController>();
            if (controllers == null || controllers.Length == 0)
            {
                return null;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            FloorSubViewController? best = null;
            int bestScore = int.MinValue;

            for (int i = 0; i < controllers.Length; i++)
            {
                FloorSubViewController? ctrl = controllers[i];
                if (ctrl == null || ctrl.Pointer == IntPtr.Zero || ctrl.gameObject == null)
                {
                    continue;
                }

                NetherModel? model = ctrl._netherModel;
                if (model != null && model.NetherType != netherType)
                {
                    continue;
                }

                if (model == null)
                {
                    continue;
                }

                int score = 0;
                if (ctrl.gameObject.activeInHierarchy) score += 100;
                if (activeScene.IsValid() && ctrl.gameObject.scene == activeScene) score += 50;
                if (model.MapModel != null) score += 20;
                if (model.CurrentFloorModel != null) score += 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = ctrl;
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
    }

    public static AbyssTelemetrySnapshot ReadTelemetry(NetherType netherType, FloorSubViewController? svc = null)
    {
        var snapshot = new AbyssTelemetrySnapshot();
        svc ??= FindBestSubViewController(netherType);
        NetherModel? netherModel = svc?._netherModel;

        NetherDataStore? netherDataStore = null;
        NetherData? netherData = null;
        try
        {
            UserData? userData = Engine.Get<UserData>();
            netherDataStore = userData?.NetherDataStore;
            netherData = netherDataStore?.GetNetherData(netherType);
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"读取 UserData/NetherData 失败: {ex.Message}");
        }

        // Floor coordinates.
        try
        {
            NetherFloorModel? currentFloor = netherModel?.CurrentFloorModel;
            if (currentFloor != null)
            {
                int lv = currentFloor.ApiFloorLevel > 0 ? currentFloor.ApiFloorLevel : currentFloor.FloorLevel;
                int idx = currentFloor.ApiFloorIndex >= 0 ? currentFloor.ApiFloorIndex : currentFloor.FloorIndex;
                snapshot.FloorLevel = lv > 0 ? lv : null;
                snapshot.FloorIndex = idx >= 0 ? idx : null;
            }
            else if (netherData != null)
            {
                snapshot.FloorLevel = netherData.FloorLevel > 0 ? netherData.FloorLevel : null;
                snapshot.FloorIndex = netherData.FloorIndex >= 0 ? netherData.FloorIndex : null;
            }
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"读取楼层失败: {ex.Message}");
        }

        // Erosion point: NetherModel primary, NetherData fallback ONLY when NetherModel is null.
        // Game's max_erosion_point / MaxErosionPoint is the run's historical peak erosion, NOT the cap.
        // Nether1 uses a fixed cap of 100; Nether2 has no 100 cap.
        AbyssMode mode = ToAbyssMode(netherType);
        if (netherModel != null)
        {
            try
            {
                snapshot.ErosionPoint = netherModel.ErosionPoint;
                snapshot.PeakErosionPoint = netherModel.MaxErosionPoint;
                snapshot.ErosionSource = "NetherModel";
            }
            catch (Exception ex)
            {
                snapshot.Diagnostics.Add($"读取 NetherModel 侵蚀度失败: {ex.Message}");
            }
        }
        else if (netherData != null)
        {
            try
            {
                snapshot.ErosionPoint = netherData.ErosionPoint;
                snapshot.PeakErosionPoint = netherData.MaxErosionPoint;
                snapshot.ErosionSource = "NetherData";
            }
            catch (Exception ex)
            {
                snapshot.Diagnostics.Add($"读取 NetherData 侵蚀度失败: {ex.Message}");
            }
        }

        snapshot.MaxErosionPoint = AbyssNavHelpers.ResolveMaxErosionPoint(mode);
        snapshot.IsErosionAnomalous = AbyssNavHelpers.IsErosionAnomalous(
            mode,
            snapshot.ErosionPoint,
            snapshot.MaxErosionPoint);

        if (snapshot.IsErosionAnomalous)
        {
            string limitText = snapshot.MaxErosionPoint?.ToString() ?? "∞";
            snapshot.Diagnostics.Add(
                $"侵蚀度异常: {snapshot.ErosionPoint}/{limitText} (source={snapshot.ErosionSource})");
        }

        // Party members & HP stats.
        try
        {
            Il2CppReferenceArray<NetherPartyCharacterModel>? chars = netherModel?.PartyModel?.CharacterModels;
            if (chars != null)
            {
                int aliveCount = 0;
                double? minHp = null;
                double? maxHp = null;
                double sumHp = 0.0;
                int hpCount = 0;

                for (int i = 0; i < chars.Length; i++)
                {
                    NetherPartyCharacterModel? ch = chars[i];
                    if (ch == null)
                    {
                        continue;
                    }

                    double? hpPercent = NormalizeHpRatioToPercent(ch.HpRatio);
                    bool isAlive = ch.IsAlive;

                    snapshot.PartyMembers.Add(new AbyssPartyMemberSnapshot
                    {
                        PartyIndex = ch.PartyIndex,
                        CharacterId = ch.MCharacterId,
                        PartyPosition = (int)ch.PartyPosition,
                        IsAlive = isAlive,
                        HpPercent = hpPercent,
                        Power = ch.Power
                    });

                    if (isAlive)
                    {
                        if (hpPercent.HasValue)
                        {
                            if (hpPercent.Value > 0.0)
                            {
                                aliveCount++;
                                sumHp += hpPercent.Value;
                                hpCount++;
                                if (!minHp.HasValue || hpPercent.Value < minHp.Value) minHp = hpPercent.Value;
                                if (!maxHp.HasValue || hpPercent.Value > maxHp.Value) maxHp = hpPercent.Value;
                            }
                            else
                            {
                                snapshot.Diagnostics.Add($"队员 #{ch.PartyIndex} IsAlive=true 但 HpPercent=0");
                            }
                        }
                        else
                        {
                            aliveCount++;
                            snapshot.Diagnostics.Add($"队员 #{ch.PartyIndex} IsAlive=true 但 HpRatio 异常 ({ch.HpRatio})");
                        }
                    }
                }

                snapshot.AliveCount = aliveCount;
                snapshot.MinAliveHpPercent = minHp;
                snapshot.MaxAliveHpPercent = maxHp;
                snapshot.AvgAliveHpPercent = hpCount > 0 ? sumHp / hpCount : null;
            }
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"读取队伍状态失败: {ex.Message}");
        }

        // Resources & tickets.
        try
        {
            if (netherModel != null)
            {
                snapshot.NetherGold = netherModel.NetherGold;
                snapshot.TreasureKey = netherModel.TreasureKey;
            }
            else if (netherData != null)
            {
                snapshot.NetherGold = netherData.NetherGold;
                snapshot.TreasureKey = netherData.TreasureKey;
            }
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"读取深渊金币/钥匙失败: {ex.Message}");
        }

        try
        {
            snapshot.TicketCount = netherDataStore != null ? netherDataStore.GetTicketCount() : null;
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"读取门票数量失败: {ex.Message}");
        }

        snapshot.FreeStack = SafeCallInt(() => NetherUtility.GetFreeStack(netherType));
        snapshot.AvailablePlayCount = SafeCallInt(() => NetherUtility.GetAvailablePlayCount(netherType));
        snapshot.UsedTicket = netherData != null ? netherData.UsedTicket : null;
        snapshot.EffectiveMultiplier = Math.Max(1, snapshot.UsedTicket ?? 1);
        snapshot.CanNetherBoost = SafeCallBool(() => NetherUtility.CanNetherBoost(netherType));

        // Erosion-modifying codes.
        snapshot.HasErosionReduceCode30024 = SafeHasCode(netherDataStore, 30024L);
        snapshot.HasErosionEnhanceCode40024 = SafeHasCode(netherDataStore, 40024L);

        try
        {
            AbyssCodeObserver.ObserveInventoryAndCategoryBenefits(netherType, netherDataStore);
        }
        catch
        {
            // Passive observer failure must not affect telemetry.
        }

        return snapshot;
    }

    public static AbyssMapSnapshot ReadMapSnapshot(AbyssMode mode, AbyssSlRulesDocument? slRules)
    {
        NetherType netherType = ToNetherType(mode);
        EnsureMasterCachesSafe();

        FloorSubViewController? svc = FindBestSubViewController(netherType);
        AbyssTelemetrySnapshot telemetry = ReadTelemetry(netherType, svc);
        NetherModel? netherModel = svc?._netherModel;
        NetherMapModel? mapModel = netherModel?.MapModel ?? AbyssNavHooks.TryGetCachedMapModel(netherType);

        var snapshot = new AbyssMapSnapshot
        {
            Mode = mode,
            FloorLevel = telemetry.FloorLevel,
            Telemetry = telemetry
        };

        if (mapModel == null)
        {
            snapshot.Available = false;
            snapshot.Error = mode == AbyssMode.Nether2
                ? "未找到第二深渊地图实例（请先进入第二深渊地图）"
                : "未找到深渊地图实例（请先进入深渊地图）";
            return snapshot;
        }

        var perLevel = mapModel.FloorModelListPerFloorLevel;
        if (perLevel == null || perLevel.Count == 0)
        {
            snapshot.Available = false;
            snapshot.Error = "地图节点字典为空";
            return snapshot;
        }

        MasterDataStore? master = null;
        int rouletteSuccessCount = 0;
        try
        {
            master = Engine.Get<MasterDataStore>();
            NetherData? nd = Engine.Get<UserData>()?.NetherDataStore?.GetNetherData(netherType);
            rouletteSuccessCount = nd != null ? nd.RouletteSuccessCount : 0;
        }
        catch
        {
            // Continue with best-effort metadata.
        }

        snapshot.StartFloorLevel = mapModel.StartFloorLevel;
        snapshot.MaxTotalFloorSize = mapModel.MaxTotalFloorSize;

        // Collect all floor models into composite-keyed dictionaries.
        var floorModelsByKey = new Dictionary<string, NetherFloorModel>(StringComparer.Ordinal);
        var keysByLevelAndId = new Dictionary<(int Level, long MapFloorId), List<string>>();
        var nodesByKey = new Dictionary<string, AbyssMapNodeSnapshot>(StringComparer.Ordinal);
        var orderedNodes = new List<AbyssMapNodeSnapshot>();
        var shopLeavesByFloor = new Dictionary<int, List<SlConditionNode>>();

        int targetLevels = perLevel.Count;
        int startLv = Math.Max(0, mapModel.StartFloorLevel);
        int maxScan = Math.Max(300, startLv + Math.Max(30, mapModel.MaxTotalFloorSize) + 15);
        int visitedLevels = 0;

        NetherFloorModel? currentFloorModel = netherModel?.CurrentFloorModel;
        string? currentKey = null;
        if (currentFloorModel != null)
        {
            currentKey = AbyssNavHelpers.MakeNodeKey(currentFloorModel.FloorLevel, currentFloorModel.MNetherMapFloorId);
        }

        for (int lv = 0; lv <= maxScan && visitedLevels < targetLevels; lv++)
        {
            if (!perLevel.TryGetValue(lv, out var list) || list == null)
            {
                continue;
            }

            visitedLevels++;
            for (int i = 0; i < list.Count; i++)
            {
                NetherFloorModel? floor = list[i];
                if (floor == null)
                {
                    continue;
                }

                int nodeLevel = lv;
                long mapFloorId = floor.MNetherMapFloorId;
                string key = AbyssNavHelpers.MakeNodeKey(nodeLevel, mapFloorId);
                if (nodesByKey.ContainsKey(key))
                {
                    // Guard against duplicate IDs on the same floor level by keeping first canonical entry.
                    continue;
                }

                bool isCurrent = currentFloorModel != null &&
                                 (floor.Pointer == currentFloorModel.Pointer ||
                                  (floor.MNetherMapFloorId == currentFloorModel.MNetherMapFloorId &&
                                   floor.FloorLevel == currentFloorModel.FloorLevel));
                if (isCurrent)
                {
                    currentKey = key;
                    snapshot.CurrentNodeKey = key;
                }

                int rawFloorType = LookupMasterFloorType(mapFloorId) ?? (int)floor.FloorType;
                AbyssNodeType nodeType = AbyssNavHelpers.MapNodeType(rawFloorType);
                int codeDropRatio = LookupCodeDropRatio(mapFloorId);

                var nodeSnap = new AbyssMapNodeSnapshot
                {
                    NodeKey = key,
                    MapFloorId = mapFloorId,
                    ExtendId = floor.ExtendId,
                    FloorLevel = nodeLevel,
                    FloorIndex = floor.FloorIndex,
                    FloorPosition = floor.FloorPosition,
                    RawFloorType = rawFloorType,
                    NodeType = nodeType,
                    IsUnlocked = floor.IsUnlocked,
                    IsCurrent = isCurrent,
                    CodeDropRatio = codeDropRatio
                };

                if (master != null)
                {
                    PopulateNodeDetails(
                        nodeSnap,
                        netherType,
                        mode,
                        master,
                        rouletteSuccessCount,
                        telemetry.NetherGold ?? 0,
                        slRules,
                        shopLeavesByFloor);
                }

                floorModelsByKey[key] = floor;
                nodesByKey[key] = nodeSnap;
                orderedNodes.Add(nodeSnap);

                var levelIdTuple = (nodeLevel, mapFloorId);
                if (!keysByLevelAndId.TryGetValue(levelIdTuple, out List<string>? bucket))
                {
                    bucket = new List<string>(1);
                    keysByLevelAndId[levelIdTuple] = bucket;
                }
                bucket.Add(key);
            }
        }

        if (currentFloorModel != null && snapshot.CurrentNodeKey == null)
        {
            snapshot.CurrentNodeKey = currentKey;
        }

        // Build edges using MNetherMapFloorPrevIds (composite lookup: level-1 first, then same level)
        // plus defensive NextFloorModelList traversal (deduplicated).
        var edgeSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void AddEdge(string fromKey, string toKey)
        {
            if (string.Equals(fromKey, toKey, StringComparison.Ordinal))
            {
                return;
            }

            if (!edgeSets.TryGetValue(fromKey, out HashSet<string>? set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                edgeSets[fromKey] = set;
            }

            if (set.Add(toKey) && nodesByKey.TryGetValue(fromKey, out AbyssMapNodeSnapshot? fromNode))
            {
                fromNode.NextKeys.Add(toKey);
            }
        }

        for (int i = 0; i < orderedNodes.Count; i++)
        {
            AbyssMapNodeSnapshot node = orderedNodes[i];
            if (!floorModelsByKey.TryGetValue(node.NodeKey, out NetherFloorModel? model))
            {
                continue;
            }

            Il2CppStructArray<long>? prevIds = model.MNetherMapFloorPrevIds;
            if (prevIds != null)
            {
                for (int p = 0; p < prevIds.Length; p++)
                {
                    long prevId = prevIds[p];
                    if (prevId <= 0)
                    {
                        continue;
                    }

                    if (keysByLevelAndId.TryGetValue((node.FloorLevel - 1, prevId), out List<string>? prevKeys))
                    {
                        for (int k = 0; k < prevKeys.Count; k++)
                        {
                            AddEdge(prevKeys[k], node.NodeKey);
                        }
                    }
                    else if (keysByLevelAndId.TryGetValue((node.FloorLevel, prevId), out List<string>? sameKeys))
                    {
                        for (int k = 0; k < sameKeys.Count; k++)
                        {
                            AddEdge(sameKeys[k], node.NodeKey);
                        }
                    }
                }
            }

            var nextList = model.NextFloorModelList;
            if (nextList != null)
            {
                for (int n = 0; n < nextList.Count; n++)
                {
                    NetherFloorModel? nextFloor = nextList[n];
                    if (nextFloor == null)
                    {
                        continue;
                    }

                    string nextKey = AbyssNavHelpers.MakeNodeKey(nextFloor.FloorLevel, nextFloor.MNetherMapFloorId);
                    if (nodesByKey.ContainsKey(nextKey))
                    {
                        AddEdge(node.NodeKey, nextKey);
                    }
                }
            }
        }

        // Update visited tracking (observed current nodes + unambiguous single-predecessor chain).
        long mapId = netherModel != null ? netherModel.MNetherMapId : 0;
        HashSet<string> visitedSet = UpdateVisitedTracking(
            netherType,
            mapId,
            mapModel.StartFloorLevel,
            currentFloorModel,
            currentKey,
            nodesByKey);

        for (int i = 0; i < orderedNodes.Count; i++)
        {
            AbyssMapNodeSnapshot node = orderedNodes[i];
            if (visitedSet.Contains(node.NodeKey))
            {
                node.IsVisited = true;
                snapshot.VisitedNodeKeys.Add(node.NodeKey);
            }
        }

        orderedNodes.Sort((a, b) =>
        {
            int lvCmp = a.FloorLevel.CompareTo(b.FloorLevel);
            if (lvCmp != 0) return lvCmp;
            int posCmp = a.FloorPosition.CompareTo(b.FloorPosition);
            if (posCmp != 0) return posCmp;
            int idxCmp = a.FloorIndex.CompareTo(b.FloorIndex);
            if (idxCmp != 0) return idxCmp;
            return a.MapFloorId.CompareTo(b.MapFloorId);
        });

        snapshot.Nodes = orderedNodes;
        snapshot.Available = true;
        snapshot.Plan = AbyssRoutePlanner.Plan(snapshot, slRules);
        return snapshot;
    }

    public static AbyssActivePopupSnapshot ReadActivePopupSnapshot(
        NetherType activeNetherType,
        AbyssSlRulesDocument? slRules,
        int? currentFloorLevel)
    {
        AbyssNavHooks.ClearInactive();

        PopupBase? frontMost = TryGetFrontMostPopup();
        AbyssNavPopupKind kind = ResolveTopPopupKind(frontMost);
        if (kind == AbyssNavPopupKind.None)
        {
            return new AbyssActivePopupSnapshot();
        }

        switch (kind)
        {
            case AbyssNavPopupKind.EventPopup:
                if (AbyssNavHooks.TryGetActiveEvent(out NetherEventPopupController evCtrl, out _))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        EventOptions = ReadLiveEventOptions(evCtrl, activeNetherType)
                    };
                }
                break;

            case AbyssNavPopupKind.TreasurePopup:
                if (AbyssNavHooks.TryGetActiveTreasure(out NetherTreasurePopupController trCtrl, out _))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        EventOptions = ReadLiveTreasureOptions(trCtrl, activeNetherType)
                    };
                }
                break;

            case AbyssNavPopupKind.ShopPopup:
                if (AbyssNavHooks.TryGetActiveShop(out NetherShopPopupController shCtrl, out NetherShopPopup shPopup))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        ShopItems = ReadLiveShopItems(shCtrl, shPopup, ToAbyssMode(activeNetherType), currentFloorLevel ?? 0, slRules)
                    };
                }
                break;

            case AbyssNavPopupKind.CodeSelectPopup:
                if (AbyssNavHooks.TryGetActiveCodeSelect(out AbyssCodeSelectPopupController codeCtrl, out AbyssCodeSelectPopup codePopup))
                {
                    List<string> summaries = ReadCodeSelectSummaries(codeCtrl, codePopup, out int count);
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        CodeCandidateCount = count,
                        CodeCandidateSummaries = summaries
                    };
                }
                break;
        }

        return new AbyssActivePopupSnapshot { Kind = kind };
    }

    private static AbyssNavPopupKind ResolveTopPopupKind(PopupBase? frontMost)
    {
        if (frontMost != null)
        {
            if (frontMost.TryCast<NetherShopConfirmPopup>() != null) return AbyssNavPopupKind.ShopConfirmPopup;
            if (frontMost.TryCast<NetherBoostConfirmPopup>() != null) return AbyssNavPopupKind.BoostConfirmPopup;
            if (frontMost.TryCast<NetherContinueConfirmPopup>() != null) return AbyssNavPopupKind.ContinueConfirmPopup;
            if (frontMost.TryCast<AbyssCodeSelectPopup>() != null) return AbyssNavPopupKind.CodeSelectPopup;
            if (frontMost.TryCast<NetherShopPopup>() != null) return AbyssNavPopupKind.ShopPopup;
            if (frontMost.TryCast<NetherRecoverPopup>() != null) return AbyssNavPopupKind.RecoverPopup;
            if (frontMost.TryCast<NetherEventPopup>() != null) return AbyssNavPopupKind.EventPopup;
            if (frontMost.TryCast<NetherTreasurePopup>() != null) return AbyssNavPopupKind.TreasurePopup;
            if (frontMost.TryCast<NetherSkipPopup>() != null) return AbyssNavPopupKind.SkipPopup;
            if (frontMost.TryCast<AbyssCodeReceivedPopup>() != null) return AbyssNavPopupKind.CodeReceivedPopup;
            if (frontMost.TryCast<NetherFloorEventHintBoxPopup>() != null) return AbyssNavPopupKind.HintBoxPopup;
            if (frontMost.TryCast<HintBoxPopup>() != null) return AbyssNavPopupKind.HintBoxPopup;
            if (frontMost.TryCast<NetherContentAcquiredPopup>() != null) return AbyssNavPopupKind.ContentAcquiredPopup;
        }

        // Fallback priority check from cached hook references (child confirm popups ahead of parents).
        if (AbyssNavHooks.TryGetActiveShopConfirm(out _, out _)) return AbyssNavPopupKind.ShopConfirmPopup;
        if (AbyssNavHooks.TryGetActiveBoostConfirm(out _, out _)) return AbyssNavPopupKind.BoostConfirmPopup;
        if (AbyssNavHooks.TryGetActiveCodeSelect(out _, out _)) return AbyssNavPopupKind.CodeSelectPopup;
        if (AbyssNavHooks.TryGetActiveCodeReceived(out _, out _)) return AbyssNavPopupKind.CodeReceivedPopup;
        if (AbyssNavHooks.TryGetActiveFloorEventHintBox(out _, out _)) return AbyssNavPopupKind.HintBoxPopup;
        if (AbyssNavHooks.TryGetActiveHintBox(out _, out _)) return AbyssNavPopupKind.HintBoxPopup;
        if (AbyssNavHooks.TryGetActiveContentAcquired(out _, out _)) return AbyssNavPopupKind.ContentAcquiredPopup;
        if (AbyssNavHooks.TryGetActiveSkip(out _, out _)) return AbyssNavPopupKind.SkipPopup;
        if (AbyssNavHooks.TryGetActiveContinueConfirm(out _, out _)) return AbyssNavPopupKind.ContinueConfirmPopup;
        if (AbyssNavHooks.TryGetActiveShop(out _, out _)) return AbyssNavPopupKind.ShopPopup;
        if (AbyssNavHooks.TryGetActiveRecover(out _, out _)) return AbyssNavPopupKind.RecoverPopup;
        if (AbyssNavHooks.TryGetActiveTreasure(out _, out _)) return AbyssNavPopupKind.TreasurePopup;
        if (AbyssNavHooks.TryGetActiveEvent(out _, out _)) return AbyssNavPopupKind.EventPopup;

        return AbyssNavPopupKind.None;
    }

    private static PopupBase? TryGetFrontMostPopup()
    {
        try
        {
            GameObject? go = GameObject.Find(PopupServicePath);
            if (go == null || !go.activeInHierarchy)
            {
                return null;
            }

            PopupService? service = go.GetComponent<PopupService>();
            if (service != null && service.HasOpenPopup())
            {
                PopupBase? front = service.GetFrontMostPopup();
                if (AbyssNavHooks.IsPopupActive(front))
                {
                    return front;
                }
            }
        }
        catch
        {
            // Ignore transient lookup issues.
        }

        return null;
    }

    private static void PopulateNodeDetails(
        AbyssMapNodeSnapshot node,
        NetherType netherType,
        AbyssMode mode,
        MasterDataStore master,
        int rouletteSuccessCount,
        int previewNetherGold,
        AbyssSlRulesDocument? slRules,
        Dictionary<int, List<SlConditionNode>> shopLeavesByFloor)
    {
        try
        {
            if (node.NodeType is AbyssNodeType.Event or AbyssNodeType.Treasure or AbyssNodeType.Roulette or AbyssNodeType.GreedAltar)
            {
                MNetherFloorEvents? ev = NetherFloorMasterResolver.GetMNetherFloorEvents(master, node.MapFloorId, node.ExtendId);
                if (ev == null)
                {
                    return;
                }

                node.EventId = ev.id;
                var parts = NetherFloorMasterResolver.GetMNetherFloorEventPartsArray(master, ev);
                var summaries = new List<string>();
                if (parts != null)
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        MNetherFloorEventParts? part = parts[i];
                        if (part == null)
                        {
                            continue;
                        }

                        AbyssEventOptionSnapshot opt = BuildEventOptionSnapshot(part, i, netherType, rouletteSuccessCount, previewNetherGold);
                        node.EventOptions.Add(opt);

                        string piece = !string.IsNullOrWhiteSpace(opt.SelectText) ? opt.SelectText : $"选项{i + 1}";
                        if (!string.IsNullOrWhiteSpace(opt.OfficialSummaryText))
                        {
                            piece = $"{piece}: {opt.OfficialSummaryText}";
                        }
                        if (opt.IsRoulette && !string.IsNullOrWhiteSpace(opt.RouletteSuccessRateText))
                        {
                            piece = $"{piece} ({opt.RouletteSuccessRateText})";
                        }
                        summaries.Add(piece);
                    }
                }

                if (summaries.Count > 0)
                {
                    node.DetailSummary = string.Join(" | ", summaries);
                }
                else if (!string.IsNullOrWhiteSpace(ev.description))
                {
                    node.DetailSummary = StripRichText(ev.description);
                }
            }
            else if (node.NodeType == AbyssNodeType.Shop)
            {
                MNetherFloorShops? shop = NetherFloorMasterResolver.GetMNetherFloorShops(master, node.MapFloorId, node.ExtendId);
                if (shop == null || _shopContentsByShopId == null ||
                    !_shopContentsByShopId.TryGetValue(shop.id, out List<MNetherFloorShopContents>? contents) ||
                    contents == null)
                {
                    return;
                }

                if (!shopLeavesByFloor.TryGetValue(node.FloorLevel, out List<SlConditionNode>? shopLeaves))
                {
                    shopLeaves = SlShopTargetMatcher.ExtractPositiveLeaves(slRules, mode, node.FloorLevel);
                    shopLeavesByFloor[node.FloorLevel] = shopLeaves;
                }

                var itemSummaries = new List<string>(contents.Count);
                for (int i = 0; i < contents.Count; i++)
                {
                    AbyssShopItemSnapshot item = BuildShopItemSnapshot(contents[i], i, soldOut: false, shopLeaves);
                    node.ShopItems.Add(item);
                    string tag = item.MatchesSlRule ? "[SL]" : string.Empty;
                    itemSummaries.Add($"{tag}{item.Name}({item.Price})");
                }

                node.DetailSummary = string.Join(" | ", itemSummaries);
            }
        }
        catch
        {
            // Leave node detail summary empty on master decode failure.
        }
    }

    private static AbyssEventOptionSnapshot BuildEventOptionSnapshot(
        MNetherFloorEventParts part,
        int slotIndex,
        NetherType netherType,
        int rouletteSuccessCount,
        int previewNetherGold)
    {
        string officialSummary = string.Empty;
        try
        {
            officialSummary = StripRichText(part.GetChoicePanelEffectSummaryText(rouletteSuccessCount, previewNetherGold));
        }
        catch
        {
            officialSummary = string.Empty;
        }

        bool isRoulette = false;
        string rouletteRate = string.Empty;
        try
        {
            isRoulette = part.IsRouletteChoice();
            if (part.TryGetRouletteMasterId(out long rouletteId) && rouletteId > 0)
            {
                rouletteRate = StripRichText(MNetherFloorEventPartsExtensions.GetRouletteSuccessRateText(rouletteId, rouletteSuccessCount));
            }
        }
        catch
        {
            // Leave default.
        }

        bool isSelectable = true;
        string notEnough = string.Empty;
        try
        {
            isSelectable = part.IsChoiceSelectable(netherType, out notEnough);
            notEnough = StripRichText(notEnough);
        }
        catch
        {
            isSelectable = true;
        }

        return new AbyssEventOptionSnapshot
        {
            PartId = part.id,
            SlotIndex = slotIndex,
            SelectText = StripRichText(part.select_text),
            EffectText = StripRichText(part.effect_text),
            OfficialSummaryText = officialSummary,
            TargetType1 = part.target_type_1,
            TargetType2 = part.target_type_2,
            TargetType3 = part.target_type_3,
            Param1 = part.select_parameter_1,
            Param2 = part.select_parameter_2,
            Param3 = part.select_parameter_3,
            ContentType = part.content_type,
            ContentId = part.content_id,
            Amount = part.amount,
            IsRoulette = isRoulette,
            RouletteSuccessRateText = rouletteRate,
            IsSelectable = isSelectable,
            NotEnoughText = notEnough
        };
    }

    private static AbyssShopItemSnapshot BuildShopItemSnapshot(
        MNetherFloorShopContents row,
        int slotIndex,
        bool soldOut,
        IReadOnlyList<SlConditionNode> shopLeaves)
    {
        int contentType = row.content_type;
        long contentId = row.content_id;

        ResolvedItemMetadata meta = LootRuntimeHost.ResolveItemMetadata(contentType, contentId);
        bool isLens = LootItemClassifier.IsAppraisalLens(contentType, contentId);
        bool isBag = !isLens && LootItemClassifier.IsEquipmentBag(contentType, contentId, meta.IsEquipmentBagFromMaster);
        LootEquipmentType? equipType = LootItemClassifier.ResolveEquipmentType(isBag, contentId, meta.EquipmentTypeFromMaster);
        LootRarity effectiveRarity = LootItemClassifier.ResolveEffectiveRarity(contentType, contentId, dropRarityLevel: 0, meta.Rarity, isBag);
        int? bagRank = LootItemClassifier.InferBagRank(isBag, contentId);
        string name = !string.IsNullOrWhiteSpace(meta.Name)
            ? meta.Name
            : LootItemClassifier.BuildFallbackName(contentType, contentId, effectiveRarity, isBag, equipType);

        var item = new AbyssShopItemSnapshot
        {
            ShopContentId = row.id,
            SlotIndex = slotIndex,
            ContentType = contentType,
            ContentId = contentId,
            Name = name,
            Price = row.consume_amount,
            CurrencyType = row.consume_content_type,
            Rarity = (int)effectiveRarity,
            Amount = Math.Max(1, row.amount),
            IsEquipmentBag = isBag,
            EquipmentType = equipType.HasValue ? (int)equipType.Value : null,
            BagRank = bagRank,
            IsAppraisalLens = isLens,
            SoldOut = soldOut
        };

        item.MatchesSlRule = SlShopTargetMatcher.IsShopItemMatched(item, shopLeaves);
        return item;
    }

    private static List<AbyssEventOptionSnapshot> ReadLiveEventOptions(NetherEventPopupController ctrl, NetherType netherType)
    {
        var list = new List<AbyssEventOptionSnapshot>();
        try
        {
            NetherData? nd = Engine.Get<UserData>()?.NetherDataStore?.GetNetherData(netherType);
            int rouletteSuccess = nd != null ? nd.RouletteSuccessCount : 0;
            int gold = nd != null ? nd.NetherGold : 0;

            var choices = ctrl._currentEventChoices;
            if (choices != null && choices.Length > 0)
            {
                for (int i = 0; i < choices.Length; i++)
                {
                    var choice = choices[i];
                    if (choice?.Master == null)
                    {
                        continue;
                    }

                    AbyssEventOptionSnapshot opt = BuildEventOptionSnapshot(choice.Master, i, netherType, rouletteSuccess, gold);
                    opt.IsSelectable = choice.IsSelectable;
                    if (!string.IsNullOrWhiteSpace(choice.NotEnoughText))
                    {
                        opt.NotEnoughText = StripRichText(choice.NotEnoughText);
                    }
                    list.Add(opt);
                }
                return list;
            }

            var parts = ctrl._mNetherEventPartsArray;
            if (parts != null)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i] != null)
                    {
                        list.Add(BuildEventOptionSnapshot(parts[i], i, netherType, rouletteSuccess, gold));
                    }
                }
            }
        }
        catch
        {
            // Keep partial list.
        }

        return list;
    }

    private static List<AbyssEventOptionSnapshot> ReadLiveTreasureOptions(NetherTreasurePopupController ctrl, NetherType netherType)
    {
        var list = new List<AbyssEventOptionSnapshot>();
        try
        {
            var parts = ctrl._mNetherEventPartsArray;
            if (parts == null)
            {
                return list;
            }

            NetherData? nd = Engine.Get<UserData>()?.NetherDataStore?.GetNetherData(netherType);
            int rouletteSuccess = nd != null ? nd.RouletteSuccessCount : 0;
            int gold = nd != null ? nd.NetherGold : 0;

            for (int i = 0; i < parts.Length; i++)
            {
                MNetherFloorEventParts? part = parts[i];
                if (part != null)
                {
                    list.Add(BuildEventOptionSnapshot(part, i, netherType, rouletteSuccess, gold));
                }
            }
        }
        catch
        {
            // Keep partial list.
        }

        return list;
    }

    private static List<AbyssShopItemSnapshot> ReadLiveShopItems(
        NetherShopPopupController ctrl,
        NetherShopPopup popup,
        AbyssMode mode,
        int floorLevel,
        AbyssSlRulesDocument? slRules)
    {
        var items = new List<AbyssShopItemSnapshot>();
        try
        {
            var contents = ctrl._mNetherFloorShopContentsArray;
            if (contents == null)
            {
                return items;
            }

            var vms = ctrl._viewModels;
            var panels = popup.ShopPanelViews;
            List<SlConditionNode> leaves = SlShopTargetMatcher.ExtractPositiveLeaves(slRules, mode, floorLevel);

            for (int i = 0; i < contents.Length; i++)
            {
                MNetherFloorShopContents? row = contents[i];
                if (row == null)
                {
                    continue;
                }

                bool soldOut = false;
                if (vms != null && i < vms.Length && vms[i] != null)
                {
                    soldOut = vms[i].IsSoldOut;
                }
                else if (panels != null && i < panels.Length)
                {
                    GameObject? soldOutGo = panels[i]?._soldOutObject;
                    if (soldOutGo != null)
                    {
                        soldOut = soldOutGo.activeInHierarchy;
                    }
                }

                items.Add(BuildShopItemSnapshot(row, i, soldOut, leaves));
            }
        }
        catch
        {
            // Keep partial list.
        }

        return items;
    }

    private static List<string> ReadCodeSelectSummaries(
        AbyssCodeSelectPopupController ctrl,
        AbyssCodeSelectPopup popup,
        out int count)
    {
        var summaries = new List<string>();
        count = 0;
        try
        {
            AbyssCodeObserver.ObserveCodeSelectPopup(ctrl, popup);
        }
        catch
        {
            // Passive observer failure must not affect popup snapshots.
        }

        try
        {
            var detailVms = ctrl._model?.DetailViewModels;
            if (detailVms != null && detailVms.Length > 0)
            {
                count = detailVms.Length;
                for (int i = 0; i < detailVms.Length; i++)
                {
                    var tuple = detailVms[i];
                    AbyssCodeDetailViewModel? vm = tuple?.Item1;
                    string codeName = vm?.ThumbnailModel?.NetherCodeName ?? string.Empty;
                    string desc = StripRichText(vm?.Description);
                    summaries.Add(!string.IsNullOrWhiteSpace(codeName) ? $"{codeName}: {desc}" : desc);
                }
                return summaries;
            }

            var ids = ctrl._selectableMNetherCodeIds;
            if (ids != null && ids.Length > 0)
            {
                count = ids.Length;
                for (int i = 0; i < ids.Length; i++)
                {
                    summaries.Add($"code#{ids[i]}");
                }
                return summaries;
            }

            var views = popup._abyssCodeDetailViews;
            if (views != null)
            {
                for (int i = 0; i < views.Length; i++)
                {
                    GameObject? root = views[i]?._root;
                    if (root != null && root.activeInHierarchy)
                    {
                        count++;
                    }
                }
            }
        }
        catch
        {
            // Return best effort count.
        }

        return summaries;
    }

    private static HashSet<string> UpdateVisitedTracking(
        NetherType netherType,
        long mapId,
        int startFloor,
        NetherFloorModel? currentFloorModel,
        string? currentKey,
        Dictionary<string, AbyssMapNodeSnapshot> nodesByKey)
    {
        lock (VisitedStateByType)
        {
            if (!VisitedStateByType.TryGetValue(netherType, out var state) ||
                state.MapId != mapId ||
                state.StartFloor != startFloor)
            {
                state = (mapId, startFloor, new HashSet<string>(StringComparer.Ordinal));
            }

            if (!string.IsNullOrEmpty(currentKey))
            {
                state.VisitedKeys.Add(currentKey);
            }

            // Walk unambiguous single-predecessor ancestors backwards.
            NetherFloorModel? cursor = currentFloorModel;
            int guard = 0;
            while (cursor != null && guard++ < 64)
            {
                var prevs = cursor.PrevFloorModelList;
                if (prevs == null || prevs.Count != 1 || prevs[0] == null)
                {
                    break;
                }

                NetherFloorModel prev = prevs[0];
                string prevKey = AbyssNavHelpers.MakeNodeKey(prev.FloorLevel, prev.MNetherMapFloorId);
                if (!nodesByKey.ContainsKey(prevKey) || !state.VisitedKeys.Add(prevKey))
                {
                    break;
                }

                cursor = prev;
            }

            VisitedStateByType[netherType] = state;
            return new HashSet<string>(state.VisitedKeys, StringComparer.Ordinal);
        }
    }

    private static double? NormalizeHpRatioToPercent(float raw)
    {
        if (float.IsNaN(raw) || float.IsInfinity(raw) || raw < 0f)
        {
            return null;
        }

        if (raw > 100f)
        {
            return raw / 10.0;
        }

        if (raw > 1f)
        {
            return raw;
        }

        return raw * 100.0;
    }

    private static int? SafeCallInt(Func<int> fn)
    {
        try
        {
            return fn();
        }
        catch
        {
            return null;
        }
    }

    private static bool? SafeCallBool(Func<bool> fn)
    {
        try
        {
            return fn();
        }
        catch
        {
            return null;
        }
    }

    private static bool SafeHasCode(NetherDataStore? store, long codeId)
    {
        if (store == null)
        {
            return false;
        }

        try
        {
            return store.HasPossessionNetherCode(codeId);
        }
        catch
        {
            return false;
        }
    }

    private static int? LookupMasterFloorType(long mapFloorId) =>
        mapFloorId > 0 && _floorTypeById != null && _floorTypeById.TryGetValue(mapFloorId, out int type) && type > 0
            ? type
            : null;

    private static int LookupCodeDropRatio(long mapFloorId) =>
        mapFloorId > 0 && _battleCodeDropRatioByFloorId != null && _battleCodeDropRatioByFloorId.TryGetValue(mapFloorId, out int ratio)
            ? ratio
            : 0;

    private static void EnsureMasterCachesSafe()
    {
        try
        {
            float now = Time.unscaledTime;
            if (_floorTypeById != null && _battleCodeDropRatioByFloorId != null && _shopContentsByShopId != null &&
                now - _lastMasterRefreshTime < MasterCacheSeconds)
            {
                return;
            }

            MasterDataStore? master = Engine.Get<MasterDataStore>();
            if (master == null)
            {
                return;
            }

            var floors = master.GetCache<MNetherMapFloors>();
            if (floors != null && floors.Length > 0)
            {
                var floorMap = new Dictionary<long, int>(floors.Length);
                for (int i = 0; i < floors.Length; i++)
                {
                    MNetherMapFloors? row = floors[i];
                    if (row != null)
                    {
                        floorMap[row.id] = row.type;
                    }
                }
                _floorTypeById = floorMap;
            }

            var battles = master.GetCache<MNetherFloorBattles>();
            if (battles != null && battles.Length > 0)
            {
                var ratioMap = new Dictionary<long, int>(battles.Length);
                for (int i = 0; i < battles.Length; i++)
                {
                    MNetherFloorBattles? row = battles[i];
                    if (row != null && row.m_nether_map_floor_id > 0)
                    {
                        if (!ratioMap.TryGetValue(row.m_nether_map_floor_id, out int existing) || row.code_drop_ratio > existing)
                        {
                            ratioMap[row.m_nether_map_floor_id] = row.code_drop_ratio;
                        }
                    }
                }
                _battleCodeDropRatioByFloorId = ratioMap;
            }

            var shopContents = master.GetCache<MNetherFloorShopContents>();
            if (shopContents != null && shopContents.Length > 0)
            {
                var shopMap = new Dictionary<long, List<MNetherFloorShopContents>>();
                for (int i = 0; i < shopContents.Length; i++)
                {
                    MNetherFloorShopContents? row = shopContents[i];
                    if (row == null)
                    {
                        continue;
                    }

                    if (!shopMap.TryGetValue(row.m_nether_floor_shop_id, out List<MNetherFloorShopContents>? list))
                    {
                        list = new List<MNetherFloorShopContents>();
                        shopMap[row.m_nether_floor_shop_id] = list;
                    }

                    list.Add(row);
                }
                _shopContentsByShopId = shopMap;
            }

            _lastMasterRefreshTime = now;
        }
        catch
        {
            // Keep existing caches or nulls.
        }
    }

    private static string StripRichText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string cleaned = RichTextTagRegex.Replace(input, string.Empty);
        return cleaned.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
