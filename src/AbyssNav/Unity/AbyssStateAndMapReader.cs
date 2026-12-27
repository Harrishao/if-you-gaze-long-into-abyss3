using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Absf;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether;
using Project.Nether.AbyssCodeBuffListPopup;
using Project.Nether.AbyssCodeLevelUpPopup;
using Project.Nether.AbyssCodeReceivedPopup;
using Project.Nether.AbyssCodeReplaceCompletePopup;
using Project.Nether.AbyssCodeReplacePopup;
using Project.Nether.AbyssCodeSelectPopup;
using Project.Nether.FloorSelection;
using FloorSubViewController = Project.Nether.FloorSelection.SubViewController;
using Project.Nether.NetherAbyssCodeListPopup;
using Project.Nether.NetherBoostConfirmPopup;
using Project.Nether.NetherContentAcquiredPopup;
using Project.Nether.NetherContinueConfirmPopup;
using Project.Nether.NetherEventPopup;
using Project.Nether.NetherFloorEventHintBox;
using Project.Nether.NetherGameOverPopup;
using Project.Nether.NetherInsuranceApplicationConfirmPopup;
using Project.Nether.NetherInsuranceApplicationPopup;
using Project.Nether.NetherRecoverPopup;
using Project.Nether.NetherReturnItemSelectionPopup;
using Project.Nether.NetherShopConfirmPopup;
using Project.Nether.NetherShopPopup;
using Project.Nether.NetherTreasurePopup;
using Project.NetherSkipPopup;
using Project.NetherTop.AbyssCode;
using Project.Home;
using Project.Home.Mission;
using Project.Ingame;
using Project.Outgame;
using Project.Outgame.Event.BonusQuest;
using Project.RecommendInfoPopup;
using Project.Shop.Recommend;
using Project.User;
using Project.WafCaptcha;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public sealed class AbyssActivePopupSnapshot
{
    public AbyssNavPopupKind Kind { get; init; } = AbyssNavPopupKind.None;
    public long HintInstanceId { get; init; }
    public List<AbyssEventOptionSnapshot>? EventOptions { get; init; }
    public List<AbyssShopItemSnapshot>? ShopItems { get; init; }
    public AbyssReturnItemsSnapshot? ReturnItems { get; init; }
    public int CodeCandidateCount { get; init; }
    public List<string>? CodeCandidateSummaries { get; init; }
    public AbyssCodeSelectPopupSnapshot? CodeSelectSnapshot { get; init; }
    public AbyssCodeReplaceListPopupSnapshot? CodeReplaceListSnapshot { get; init; }
    public AbyssCodeReplaceConfirmPopupSnapshot? CodeReplaceConfirmSnapshot { get; init; }
    public string? InventorySignature { get; init; }
    public string? BlockingReason { get; init; }
}

public static class AbyssStateAndMapReader
{
    private const float MasterCacheSeconds = 30f;
    private const string PopupServicePath = "Engine/View/Canvas/Front/PopupService";

    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);

    private static readonly NetherCodeCategoryType[] AllCodeCategories =
    {
        NetherCodeCategoryType.Technique,
        NetherCodeCategoryType.Strength,
        NetherCodeCategoryType.ErosionResistance,
        NetherCodeCategoryType.ErosionEnhancement
    };

    private static Dictionary<long, int>? _floorTypeById;
    private static Dictionary<long, int>? _battleCodeDropRatioByFloorId;
    private static Dictionary<long, List<MNetherFloorShopContents>>? _shopContentsByShopId;
    private static Dictionary<long, int>? _netherTypeByNetherId;
    private static Dictionary<long, int>? _netherCodeCategoryById;
    private static Dictionary<long, int>? _netherCodeTypeById;
    private static Dictionary<long, long>? _netherCodeNetherIdById;
    private static Dictionary<long, long>? _netherCodeDefaultParam1ById;
    private static Dictionary<long, int>? _netherCodeDefaultPowerById;
    private static Dictionary<(long CodeId, int Level), long>? _netherCodeLevelParam1ByKey;
    private static Dictionary<(long CodeId, int Level), int>? _netherCodeLevelPowerByKey;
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
            // The first boost popup can open before a map exists or the last synced mode changes.
            NetherType? ticketType = AbyssNavHooks.TryGetActiveBoostConfirm(out var boost, out _)
                ? boost._netherType
                : AbyssNavHooks.TryGetActiveContinueConfirm(out var continuation, out _)
                    ? continuation._netherModel?.NetherType
                    : null;
            if (ticketType is NetherType.Nether1 or NetherType.Nether2)
            {
                return ticketType.Value;
            }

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
        EnsureMasterCachesSafe();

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
            List<AbyssPartyMemberSnapshot> members = ReadPartyMembers(netherModel?.PartyModel);
            snapshot.PartyMembers = members;

            if (members.Count > 0)
            {
                int aliveCount = 0;
                double? minHp = null;
                double? maxHp = null;
                double sumHp = 0.0;
                int hpCount = 0;

                for (int i = 0; i < members.Count; i++)
                {
                    AbyssPartyMemberSnapshot ch = members[i];
                    if (!ch.IsAlive)
                    {
                        continue;
                    }

                    if (ch.HpPercent.HasValue)
                    {
                        if (ch.HpPercent.Value > 0.0)
                        {
                            aliveCount++;
                            sumHp += ch.HpPercent.Value;
                            hpCount++;
                            if (!minHp.HasValue || ch.HpPercent.Value < minHp.Value) minHp = ch.HpPercent.Value;
                            if (!maxHp.HasValue || ch.HpPercent.Value > maxHp.Value) maxHp = ch.HpPercent.Value;
                        }
                        else
                        {
                            snapshot.Diagnostics.Add($"队员 #{ch.PartyIndex} IsAlive=true 但 HpPercent=0");
                        }
                    }
                    else
                    {
                        aliveCount++;
                        snapshot.Diagnostics.Add($"队员 #{ch.PartyIndex} IsAlive=true 但 HpRatio 异常");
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

        // Mode-isolated possession & erosion modifiers (§4.2).
        PopulateModeScopedErosionModifiers(snapshot, netherType, netherDataStore);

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
                        isCurrent ? rouletteSuccessCount : 0,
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

        NetherDataStore? store = null;
        try
        {
            store = Engine.Get<UserData>()?.NetherDataStore;
        }
        catch
        {
            store = null;
        }

        string? inventorySignature = ReadInventorySignature(activeNetherType, store);
        PopupBase? frontMost = TryGetFrontMostPopup();
        AbyssNavPopupKind kind = ResolveTopPopupKind(frontMost, out string? blockingReason);
        if (kind is AbyssNavPopupKind.FloorEventHintBoxPopup or AbyssNavPopupKind.UnknownBlockingPopup ||
            (kind == AbyssNavPopupKind.HintBoxPopup && SceneManager.GetActiveScene().name == "Nether"))
        {
            var close = frontMost != null ? FindHintClose(frontMost) : null;
            if (close == null)
            {
                return new AbyssActivePopupSnapshot
                {
                    Kind = AbyssNavPopupKind.UnknownBlockingPopup,
                    InventorySignature = inventorySignature
                };
            }

            return new AbyssActivePopupSnapshot
            {
                Kind = AbyssNavPopupKind.FloorEventHintBoxPopup,
                HintInstanceId = SafeGetInstanceId(frontMost!),
                BlockingReason = !close.interactable || GameStateObserver.DetectInputBlocked()
                    ? "等待深渊提示允许点击" : null,
                InventorySignature = inventorySignature
            };
        }
        if (kind == AbyssNavPopupKind.None)
        {
            return new AbyssActivePopupSnapshot
            {
                Kind = AbyssNavPopupKind.None,
                InventorySignature = inventorySignature
            };
        }

        if (kind is AbyssNavPopupKind.ManualDecisionBlockingPopup or AbyssNavPopupKind.GlobalGuardManagedPopup)
        {
            return new AbyssActivePopupSnapshot
            {
                Kind = kind,
                InventorySignature = inventorySignature,
                BlockingReason = blockingReason
            };
        }

        switch (kind)
        {
            case AbyssNavPopupKind.ReturnItemSelectionPopup:
                return new AbyssActivePopupSnapshot
                {
                    Kind = kind,
                    InventorySignature = inventorySignature,
                    ReturnItems = ReadReturnItems(frontMost?.TryCast<NetherReturnItemSelectionPopup>(), out _)
                };

            case AbyssNavPopupKind.EventPopup:
                if (AbyssNavHooks.TryGetActiveEvent(out NetherEventPopupController evCtrl, out _))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        EventOptions = ReadLiveEventOptions(evCtrl, activeNetherType),
                        InventorySignature = inventorySignature
                    };
                }
                break;

            case AbyssNavPopupKind.TreasurePopup:
                if (AbyssNavHooks.TryGetActiveTreasure(out NetherTreasurePopupController trCtrl, out _))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        EventOptions = ReadLiveTreasureOptions(trCtrl, activeNetherType),
                        InventorySignature = inventorySignature
                    };
                }
                break;

            case AbyssNavPopupKind.ShopPopup:
                if (AbyssNavHooks.TryGetActiveShop(out NetherShopPopupController shCtrl, out NetherShopPopup shPopup))
                {
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        ShopItems = ReadLiveShopItems(shCtrl, shPopup, ToAbyssMode(activeNetherType), currentFloorLevel ?? 0, slRules),
                        InventorySignature = inventorySignature
                    };
                }
                break;

            case AbyssNavPopupKind.CodeSelectPopup:
                if (AbyssNavHooks.TryGetActiveCodeSelect(out AbyssCodeSelectPopupController codeCtrl, out AbyssCodeSelectPopup codePopup) &&
                    (frontMost == null || frontMost.TryCast<AbyssCodeSelectPopup>()?.Pointer == codePopup.Pointer))
                {
                    EnsureMasterCachesSafe();
                    AbyssCodeSelectPopupSnapshot selectSnap = ReadCodeSelectSnapshot(codeCtrl, codePopup, store, out List<string> summaries);
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        CodeCandidateCount = selectSnap.Candidates.Count,
                        CodeCandidateSummaries = summaries,
                        CodeSelectSnapshot = selectSnap,
                        InventorySignature = inventorySignature
                    };
                }
                break;

            case AbyssNavPopupKind.CodeReplaceListPopup:
                if (AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController listCtrl, out AbyssCodeListPopup listPopup) &&
                    (frontMost == null || frontMost.TryCast<AbyssCodeListPopup>()?.Pointer == listPopup.Pointer))
                {
                    EnsureMasterCachesSafe();
                    AbyssCodeReplaceListPopupSnapshot replaceListSnap = ReadCodeReplaceListSnapshot(listCtrl, listPopup);
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        CodeReplaceListSnapshot = replaceListSnap,
                        InventorySignature = inventorySignature
                    };
                }
                break;

            case AbyssNavPopupKind.CodeReplacePopup:
                if (AbyssNavHooks.TryGetActiveCodeReplace(out AbyssCodeReplacePopupController repCtrl, out AbyssCodeReplacePopup repPopup) &&
                    (frontMost == null || frontMost.TryCast<AbyssCodeReplacePopup>()?.Pointer == repPopup.Pointer))
                {
                    EnsureMasterCachesSafe();
                    AbyssCodeReplaceConfirmPopupSnapshot replaceConfirmSnap = ReadCodeReplaceConfirmSnapshot(repCtrl, repPopup);
                    return new AbyssActivePopupSnapshot
                    {
                        Kind = kind,
                        CodeReplaceConfirmSnapshot = replaceConfirmSnap,
                        InventorySignature = inventorySignature
                    };
                }
                break;
        }

        return new AbyssActivePopupSnapshot
        {
            Kind = kind,
            InventorySignature = inventorySignature
        };
    }

    public static string? ReadInventorySignature(NetherType netherType, NetherDataStore? store = null)
    {
        try
        {
            store ??= Engine.Get<UserData>()?.NetherDataStore;
            if (store == null)
            {
                return null;
            }

            var possessedEnum = store.GetPossessionNetherCodeDataEnumerable(netherType);
            if (possessedEnum == null)
            {
                return null;
            }

            var list = new Il2CppSystem.Collections.Generic.List<NetherCodeData>(possessedEnum);
            var tokens = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                NetherCodeData? data = list[i];
                if (data == null)
                {
                    continue;
                }

                tokens.Add($"{data.MNetherCodeId}:{data.NetherCodeLevel}:{data.Amount}");
            }

            tokens.Sort(StringComparer.Ordinal);
            return $"{ToAbyssMode(netherType).ToKey()}|n={tokens.Count}|{string.Join(",", tokens)}";
        }
        catch
        {
            return null;
        }
    }

    internal static AbyssReturnItemsSnapshot? ReadReturnItems(NetherReturnItemSelectionPopup? popup, out AppButton? confirm)
    {
        confirm = null;
        if (popup == null || GameStateObserver.DetectInputBlocked()) return null;
        if (AbyssNavHooks.TryGetActiveReturnItems(out var controller, out var captured) &&
            captured.Pointer == popup.Pointer && controller._isProcessingRequest)
        {
            return null;
        }

        var list = popup.ReturnableItemScrollViewController;
        var items = list?._contentModelList;
        var selected = list?.SelectedContentIndexList;
        if (list == null || !list.gameObject.activeInHierarchy || items == null || selected == null) return null;

        var indices = new int[selected.Count];
        for (int i = 0; i < indices.Length; i++) indices[i] = selected[i];
        confirm = FindChildAppButton(popup.transform, "Anim/Contnet/ItemList/Popup_ButtonSet2/Button_Confirm");
        return new AbyssReturnItemsSnapshot(items.Count, list._maxSelectedCount, indices, IsAppButtonReady(confirm));
    }

    internal static UnityEngine.UI.Button? FindHintClose(PopupBase popup)
    {
        string typeName = popup.GetIl2CppType()?.FullName ?? string.Empty;
        string popupName = popup.gameObject.name;
        if (!AbyssHintPolicy.IsHintFamily(typeName, popupName)) return null;

        Transform? parent = popup.transform.parent;
        var service = parent?.GetComponentInParent<PopupService>();
        bool normalRoot = parent != null && service != null && parent == service._normalPopupRoot;
        // Include disabled choices so an opening animation cannot turn a decision into a notice.
        var controls = popup.GetComponentsInChildren<UnityEngine.UI.Selectable>(includeInactive: true);
        var close = controls.Length == 1 ? controls[0]?.TryCast<UnityEngine.UI.Button>() : null;
        return close != null && close.gameObject.activeInHierarchy &&
               AbyssHintPolicy.Matches(SceneManager.GetActiveScene().name, typeName, popupName,
                   normalRoot, controls.Length, close.gameObject.name)
            ? close
            : null;
    }

    private static AbyssNavPopupKind ResolveTopPopupKind(PopupBase? frontMost, out string? blockingReason)
    {
        blockingReason = null;
        if (frontMost != null)
        {
            // Strict topmost modal priority & anti-passthrough (§6.2).
            if (frontMost.TryCast<AbyssCodeReplaceCompletePopup>() != null) return AbyssNavPopupKind.CodeReplaceCompletePopup;
            if (frontMost.TryCast<AbyssCodeLevelUpPopup>() != null) return AbyssNavPopupKind.CodeLevelUpPopup;
            if (frontMost.TryCast<AbyssCodeReceivedPopup>() != null) return AbyssNavPopupKind.CodeReceivedPopup;
            if (frontMost.TryCast<AbyssCodeReplacePopup>() != null) return AbyssNavPopupKind.CodeReplacePopup;

            AbyssCodeListPopup? listPopup = frontMost.TryCast<AbyssCodeListPopup>();
            if (listPopup != null)
            {
                if (AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController? listCtrl, out AbyssCodeListPopup? cachedListPopup) &&
                    listCtrl != null &&
                    cachedListPopup != null &&
                    cachedListPopup.Pointer == listPopup.Pointer &&
                    (listCtrl.IsReplaceMode || listCtrl._popupType == AbyssCodeListPopupType.Replace))
                {
                    return AbyssNavPopupKind.CodeReplaceListPopup;
                }

                return AbyssNavPopupKind.UnknownBlockingPopup;
            }

            if (frontMost.TryCast<AbyssCodeSelectPopup>() != null) return AbyssNavPopupKind.CodeSelectPopup;
            if (frontMost.TryCast<AbyssCodeBuffListPopup>() != null) return AbyssNavPopupKind.UnknownBlockingPopup;

            if (frontMost.TryCast<NetherShopConfirmPopup>() != null) return AbyssNavPopupKind.ShopConfirmPopup;
            if (frontMost.TryCast<NetherBoostConfirmPopup>() != null) return AbyssNavPopupKind.BoostConfirmPopup;
            if (frontMost.TryCast<NetherContinueConfirmPopup>() != null) return AbyssNavPopupKind.ContinueConfirmPopup;
            if (frontMost.TryCast<NetherShopPopup>() != null) return AbyssNavPopupKind.ShopPopup;
            if (frontMost.TryCast<NetherRecoverPopup>() != null) return AbyssNavPopupKind.RecoverPopup;
            if (frontMost.TryCast<NetherEventPopup>() != null) return AbyssNavPopupKind.EventPopup;
            if (frontMost.TryCast<NetherTreasurePopup>() != null) return AbyssNavPopupKind.TreasurePopup;
            if (frontMost.TryCast<ErosionPointNotificationPopup>() != null) return AbyssNavPopupKind.ErosionNotificationPopup;
            if (frontMost.TryCast<NetherErosionCautionPopup>() != null) return AbyssNavPopupKind.ErosionCautionPopup;
            if (frontMost.TryCast<NetherSkipPopup>() != null) return AbyssNavPopupKind.SkipPopup;
            if (frontMost.TryCast<NetherFloorEventHintBoxPopup>() != null) return AbyssNavPopupKind.FloorEventHintBoxPopup;
            if (frontMost.TryCast<HintBoxPopup>() != null) return AbyssNavPopupKind.HintBoxPopup;
            if (frontMost.TryCast<NetherContentAcquiredPopup>() != null) return AbyssNavPopupKind.ContentAcquiredPopup;

            if (frontMost.TryCast<NetherGameOverPopup>() != null)
            {
                blockingReason = "深渊阵亡结算弹窗，暂停等待人工处理";
                return AbyssNavPopupKind.ManualDecisionBlockingPopup;
            }

            if (frontMost.TryCast<NetherReturnItemSelectionPopup>() != null)
            {
                return AbyssNavPopupKind.ReturnItemSelectionPopup;
            }

            if (frontMost.TryCast<NetherInsuranceApplicationConfirmPopup>() != null ||
                frontMost.TryCast<NetherInsuranceApplicationPopup>() != null)
            {
                blockingReason = "深渊保险确认弹窗，暂停等待人工处理";
                return AbyssNavPopupKind.ManualDecisionBlockingPopup;
            }

            if (frontMost.TryCast<RetreatPopup>() != null)
            {
                blockingReason = "深渊撤退确认弹窗，暂停等待人工处理";
                return AbyssNavPopupKind.ManualDecisionBlockingPopup;
            }

            if (frontMost.TryCast<ErrorPopup>() != null ||
                frontMost.TryCast<NormalRecommendPopup>() != null ||
                frontMost.TryCast<SkinRecommendPopup>() != null ||
                frontMost.TryCast<RecommendInfoPopup>() != null ||
                frontMost.TryCast<VipRankUpPopup>() != null ||
                frontMost.TryCast<PlayerLvUpPopup>() != null ||
                frontMost.TryCast<EventBonusQuestPopup>() != null ||
                frontMost.TryCast<WafCaptchaPopup>() != null ||
                frontMost.TryCast<ExitPopup>() != null ||
                frontMost.TryCast<BattleSessionConfirmPopup>() != null)
            {
                blockingReason = "全局异常防护接管弹窗处理中";
                return AbyssNavPopupKind.GlobalGuardManagedPopup;
            }

            // Any other unrecognized active front-most popup blocks automation (never fall through).
            return AbyssNavPopupKind.UnknownBlockingPopup;
        }

        // Only fallback to cached hook references when frontMost is null (§6.2 priority order).
        if (AbyssNavHooks.TryGetActiveCodeReplaceComplete(out _, out _)) return AbyssNavPopupKind.CodeReplaceCompletePopup;
        if (AbyssNavHooks.TryGetActiveCodeLevelUp(out _, out _)) return AbyssNavPopupKind.CodeLevelUpPopup;
        if (AbyssNavHooks.TryGetActiveCodeReceived(out _, out _)) return AbyssNavPopupKind.CodeReceivedPopup;
        if (AbyssNavHooks.TryGetActiveCodeReplace(out _, out _)) return AbyssNavPopupKind.CodeReplacePopup;
        if (AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController? activeListCtrl, out _))
        {
            return activeListCtrl != null && (activeListCtrl.IsReplaceMode || activeListCtrl._popupType == AbyssCodeListPopupType.Replace)
                ? AbyssNavPopupKind.CodeReplaceListPopup
                : AbyssNavPopupKind.UnknownBlockingPopup;
        }
        if (AbyssNavHooks.TryGetActiveCodeSelect(out _, out _)) return AbyssNavPopupKind.CodeSelectPopup;

        if (AbyssNavHooks.TryGetActiveShopConfirm(out _, out _)) return AbyssNavPopupKind.ShopConfirmPopup;
        if (AbyssNavHooks.TryGetActiveBoostConfirm(out _, out _)) return AbyssNavPopupKind.BoostConfirmPopup;
        if (AbyssNavHooks.TryGetActiveFloorEventHintBox(out _, out _)) return AbyssNavPopupKind.FloorEventHintBoxPopup;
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

    internal static PopupBase? TryGetFrontMostPopup()
    {
        try
        {
            PopupBase? front = GameStateObserver.ResolveTopMostPopup();
            return AbyssNavHooks.IsPopupActive(front) ? front : null;
        }
        catch
        {
            return null;
        }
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
            if (node.NodeType is AbyssNodeType.Event or AbyssNodeType.Treasure)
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

    private static AbyssCodeSelectPopupSnapshot ReadCodeSelectSnapshot(
        AbyssCodeSelectPopupController ctrl,
        AbyssCodeSelectPopup popup,
        NetherDataStore? store,
        out List<string> summaries)
    {
        summaries = new List<string>();
        try
        {
            AbyssCodeObserver.ObserveCodeSelectPopup(ctrl, popup);
        }
        catch
        {
            // Passive observer failure must not affect popup snapshots.
        }

        NetherType netherType = ctrl._netherType;
        bool isTouchGuardActive = SafeCallBool(() => popup._touchGuardRoot != null && popup._touchGuardRoot.activeInHierarchy) ?? false;
        AbyssCodeSelectPopupModel? model = null;
        Il2CppReferenceArray<Il2CppSystem.ValueTuple<AbyssCodeDetailViewModel, bool, int>>? detailVms = null;
        Il2CppStructArray<long>? selectableIds = null;
        bool hasDetailViews = false;

        try
        {
            model = ctrl._model;
            detailVms = model?.DetailViewModels;
            selectableIds = ctrl._selectableMNetherCodeIds;
            hasDetailViews = popup._abyssCodeDetailViews != null;
        }
        catch
        {
            // Leave nulls so IsReady evaluates to false.
        }

        int maxCodeCount = 0;
        try
        {
            if (model?.CurrentInfoViewModel?.Max > 0)
            {
                maxCodeCount = model.CurrentInfoViewModel.Max;
            }
        }
        catch
        {
            maxCodeCount = 0;
        }

        if (maxCodeCount <= 0)
        {
            maxCodeCount = SafeCallInt(() => store != null ? store.GetMaxNetherCodeCount(netherType) : 0) ?? 0;
            if (maxCodeCount <= 0)
            {
                maxCodeCount = netherType == NetherType.Nether2 ? 15 : 20;
            }
        }

        var ownedCodes = new List<AbyssOwnedCodeSnapshot>();
        var ownedLevelById = new Dictionary<long, int>();
        try
        {
            Il2CppSystem.Collections.Generic.List<NetherCodeData>? codeList = ctrl._netherCodeList;
            if (codeList == null && store != null)
            {
                var possessedEnum = store.GetPossessionNetherCodeDataEnumerable(netherType);
                if (possessedEnum != null)
                {
                    codeList = new Il2CppSystem.Collections.Generic.List<NetherCodeData>(possessedEnum);
                }
            }

            if (codeList != null)
            {
                for (int i = 0; i < codeList.Count; i++)
                {
                    NetherCodeData? data = codeList[i];
                    if (data == null || data.MNetherCodeId <= 0)
                    {
                        continue;
                    }

                    long codeId = data.MNetherCodeId;
                    int level = Math.Max(1, data.NetherCodeLevel);
                    int maxLevel = SafeCallInt(() => NetherUtility.GetNetherCodeMaxLevel(codeId)) ?? level;
                    int category = LookupCodeCategory(codeId);
                    bool isHappening = SafeCallBool(() => NetherUtility.IsHappeningMNetherCode(codeId))
                        ?? (LookupCodeType(codeId) == (int)NetherCodeType.Happening);
                    bool canRemove = SafeCallBool(() => NetherUtility.CanRemoveNetherCodeOnReplace(codeId)) ?? !isHappening;

                    ownedCodes.Add(new AbyssOwnedCodeSnapshot
                    {
                        CodeId = codeId,
                        Level = level,
                        MaxLevel = maxLevel,
                        Category = category,
                        IsHappening = isHappening,
                        CanRemoveOnReplace = canRemove,
                        IsInteractable = true,
                        Power = LookupLevelPower(codeId, level)
                    });

                    ownedLevelById[codeId] = level;
                }
            }
        }
        catch
        {
            // Keep partial owned list.
        }

        var candidates = new List<AbyssCodeCandidateSnapshot>();
        bool anyRequiresCompletion = false;
        bool anyCanRemoveHappening = false;
        long? selectedCodeId = null;

        if (selectableIds != null)
        {
            for (int i = 0; i < selectableIds.Length; i++)
            {
                long id = selectableIds[i];
                AbyssCodeDetailViewModel? vm = null;
                AbyssCodeThumbnailModel? thumb = null;

                if (detailVms != null && i < detailVms.Length)
                {
                    var tuple = detailVms[i];
                    if (tuple != null)
                    {
                        vm = tuple.Item1;
                        thumb = vm?.ThumbnailModel;
                        // In live IL2CPP runs, Il2CppReferenceArray<Il2CppSystem.ValueTuple<AbyssCodeDetailViewModel, bool, int>>.Item3
                        // reads corrupted -802798880 (0xD0265460) due to struct-array offset layout, so RuntimePowerDelta must stay null
                        // and AbyssCodeScoringEngine computes level-aware PowerDelta from LevelEffects.Power.
                    }
                }

                int ownedLevel = ownedLevelById.TryGetValue(id, out int lv) ? lv : 0;
                int grantPreviewLevel = SafeCallInt(() => NetherUtility.GetNetherCodeGrantPreviewLevel(id))
                    ?? Math.Max(1, ownedLevel > 0 ? ownedLevel + 1 : 1);
                bool canLevelUp = SafeCallBool(() => NetherUtility.CanLevelUpNetherCode(id)) ?? false;
                bool? needsReplace = SafeCallBool(() => NetherUtility.NeedsReplaceBeforeGrantNetherCode(netherType, id));
                bool isHappening = SafeCallBool(() => NetherUtility.IsHappeningMNetherCode(id))
                    ?? (LookupCodeType(id) == (int)NetherCodeType.Happening);

                if (SafeCallBool(() => NetherUtility.RequiresAbyssCodeGrantCompletion(netherType, id)) == true)
                {
                    anyRequiresCompletion = true;
                }

                if (SafeCallBool(() => NetherUtility.CanRemoveHappeningCodeOnGrant(netherType, id)) == true)
                {
                    anyCanRemoveHappening = true;
                }

                bool isInteractable = thumb?.IsInteractable ?? true;
                bool isSelected = thumb?.IsSelected ?? false;
                if (isSelected && !selectedCodeId.HasValue)
                {
                    selectedCodeId = id;
                }

                string codeName = thumb?.NetherCodeName ?? string.Empty;
                string desc = StripRichText(vm?.Description);
                string summary = !string.IsNullOrWhiteSpace(codeName)
                    ? $"{codeName}: {desc}"
                    : (!string.IsNullOrWhiteSpace(desc) ? desc : $"code#{id}");
                summaries.Add(summary);

                candidates.Add(new AbyssCodeCandidateSnapshot
                {
                    SlotIndex = i,
                    CodeId = id,
                    IsInteractable = isInteractable,
                    IsSelected = isSelected,
                    IsHappening = isHappening,
                    OwnedLevel = ownedLevel,
                    GrantPreviewLevel = grantPreviewLevel,
                    CanLevelUp = canLevelUp,
                    NeedsReplaceBeforeGrant = needsReplace,
                    RuntimePowerDelta = null,
                    ReplaceRemoveExcludeCodeId = id,
                    Summary = summary
                });
            }
        }

        bool isForcedGrant = (SafeCallBool(() => NetherUtility.IsPendingHappeningAbyssCodeSelect(netherType)) ?? false) ||
                             anyRequiresCompletion;

        NetherPartyModel? partyModel = null;
        try
        {
            partyModel = ctrl._partyModel;
        }
        catch
        {
            partyModel = null;
        }

        partyModel ??= FindBestSubViewController(netherType)?._netherModel?.PartyModel;

        int remainingReroll = 0;
        try
        {
            remainingReroll = model?.RemainingReroll ?? 0;
        }
        catch
        {
            remainingReroll = 0;
        }

        return new AbyssCodeSelectPopupSnapshot
        {
            PopupInstanceId = SafeGetInstanceId(popup),
            Mode = ToAbyssMode(netherType),
            IsTouchGuardActive = isTouchGuardActive,
            IsReady = !isTouchGuardActive &&
                      AbyssNavHooks.IsPopupActive(popup) &&
                      detailVms != null &&
                      hasDetailViews &&
                      selectableIds != null,
            CanReceive = IsAppButtonReady(popup._receiveButton),
            CanReroll = IsAppButtonReady(popup._rerollButton),
            CanDecline = IsAppButtonReady(popup._declineButton),
            RemainingReroll = remainingReroll,
            RerollSequence = AbyssNavHooks.GetCodeSelectRerollSequence(popup),
            MaxCodeCount = maxCodeCount,
            OwnedCodes = ownedCodes,
            Candidates = candidates,
            IsForcedGrant = isForcedGrant,
            AllowHappeningAsReplaceSource = anyCanRemoveHappening,
            SelectedCodeId = selectedCodeId,
            PartyMembers = ReadPartyMembers(partyModel)
        };
    }

    private static AbyssCodeReplaceListPopupSnapshot ReadCodeReplaceListSnapshot(
        AbyssCodeListPopupController ctrl,
        AbyssCodeListPopup popup)
    {
        NetherType netherType = ctrl._netherType;
        bool isReplaceMode = false;
        try
        {
            isReplaceMode = ctrl.IsReplaceMode || ctrl._popupType == AbyssCodeListPopupType.Replace;
        }
        catch
        {
            isReplaceMode = false;
        }

        bool isReady = false;
        try
        {
            isReady = isReplaceMode &&
                      AbyssNavHooks.IsPopupActive(popup) &&
                      ctrl._modelDictionary != null &&
                      ctrl._popup != null &&
                      popup._tabGroupView != null;
        }
        catch
        {
            isReady = false;
        }

        long afterCodeId = ctrl._afterMNetherCodeId;
        int afterGrantLevel = SafeCallInt(() => NetherUtility.GetNetherCodeGrantPreviewLevel(afterCodeId)) ?? 1;
        int currentTabIndex = SafeCallInt(() => popup.CurrentIndex) ?? -1;
        int tabGroupCurrentIndex = -1;
        try
        {
            tabGroupCurrentIndex = popup._tabGroupView != null ? popup._tabGroupView.CurrentIndex : -1;
        }
        catch
        {
            tabGroupCurrentIndex = -1;
        }

        var ownedCodes = new List<AbyssOwnedCodeSnapshot>();
        try
        {
            var tabIndexes = AbyssCodeListPopupController.TabIndexes;
            var modelDict = ctrl._modelDictionary;
            if (tabIndexes != null && modelDict != null)
            {
                for (int c = 0; c < AllCodeCategories.Length; c++)
                {
                    NetherCodeCategoryType cat = AllCodeCategories[c];
                    if (!tabIndexes.TryGetValue(cat, out int tabIndex))
                    {
                        continue;
                    }

                    if (!modelDict.TryGetValue(tabIndex, out var list) || list == null)
                    {
                        continue;
                    }

                    for (int m = 0; m < list.Count; m++)
                    {
                        AbyssCodeThumbnailModel? tm = list[m];
                        if (tm == null || tm.MNetherCodeId <= 0)
                        {
                            continue;
                        }

                        long codeId = tm.MNetherCodeId;
                        int level = tm.NetherCodeLevel;
                        ownedCodes.Add(new AbyssOwnedCodeSnapshot
                        {
                            CodeId = codeId,
                            Level = level,
                            MaxLevel = tm.MaxNetherCodeLevel,
                            Category = (int)tm.NetherCodeCategoryType,
                            IsHappening = tm.NetherCodeType == NetherCodeType.Happening,
                            CanRemoveOnReplace = SafeCallBool(() => ctrl.CanSelectAsReplaceRemoveTarget(codeId)) ?? false,
                            IsInteractable = tm.IsInteractable,
                            IsSelected = tm.IsSelected,
                            TabIndex = tabIndex,
                            ModelIndex = m,
                            Power = LookupLevelPower(codeId, level)
                        });
                    }
                }
            }
        }
        catch
        {
            // Keep partial owned list.
        }

        long? selectedRemoveCodeId = null;
        if (currentTabIndex >= 0)
        {
            long? sel = SafeCallLong(() => ctrl.GetSelectedThumbnailModel(currentTabIndex)?.MNetherCodeId ?? 0L);
            if (sel is > 0)
            {
                selectedRemoveCodeId = sel.Value;
            }
        }

        return new AbyssCodeReplaceListPopupSnapshot
        {
            PopupInstanceId = SafeGetInstanceId(popup),
            Mode = ToAbyssMode(netherType),
            IsReady = isReady,
            IsReplaceMode = isReplaceMode,
            AfterCodeId = afterCodeId,
            AfterGrantLevel = afterGrantLevel,
            CanCancelReplace = ctrl._canCancelReplace,
            AllowHappeningAsReplaceSource = ctrl._allowHappeningAsReplaceSource,
            CurrentTabIndex = currentTabIndex,
            TabGroupCurrentIndex = tabGroupCurrentIndex,
            SelectedRemoveCodeId = selectedRemoveCodeId,
            CanClickReplace = IsAppButtonReady(popup._replace),
            OwnedCodes = ownedCodes,
            PartyMembers = ReadPartyMembers(FindBestSubViewController(netherType)?._netherModel?.PartyModel)
        };
    }

    private static AbyssCodeReplaceConfirmPopupSnapshot ReadCodeReplaceConfirmSnapshot(
        AbyssCodeReplacePopupController ctrl,
        AbyssCodeReplacePopup popup)
    {
        long beforeCodeId = ctrl._beforeMNetherCodeId;
        long afterCodeId = ctrl._afterMNetherCodeId;
        return new AbyssCodeReplaceConfirmPopupSnapshot
        {
            PopupInstanceId = SafeGetInstanceId(popup),
            Mode = InferModeFromCodeId(afterCodeId, beforeCodeId),
            IsReady = AbyssNavHooks.IsPopupActive(popup),
            BeforeCodeId = beforeCodeId,
            AfterCodeId = afterCodeId,
            CanConfirm = IsAppButtonReady(ResolveConfirmButton(popup))
        };
    }

    private static List<AbyssPartyMemberSnapshot> ReadPartyMembers(NetherPartyModel? partyModel)
    {
        var members = new List<AbyssPartyMemberSnapshot>();
        if (partyModel == null || partyModel.Pointer == IntPtr.Zero)
        {
            return members;
        }

        Il2CppReferenceArray<NetherPartyCharacterModel>? chars = null;
        try
        {
            chars = partyModel.GetValidCharacterModels();
        }
        catch
        {
            chars = null;
        }

        if (chars == null || chars.Length == 0)
        {
            try
            {
                chars = partyModel.CharacterModels;
            }
            catch
            {
                chars = null;
            }
        }

        if (chars == null)
        {
            return members;
        }

        for (int i = 0; i < chars.Length; i++)
        {
            NetherPartyCharacterModel? ch = chars[i];
            if (ch == null || ch.Pointer == IntPtr.Zero || ch.MCharacterId <= 0)
            {
                continue;
            }

            members.Add(new AbyssPartyMemberSnapshot
            {
                PartyIndex = ch.PartyIndex,
                CharacterId = ch.MCharacterId,
                PartyPosition = (int)ch.PartyPosition,
                IsAlive = ch.IsAlive,
                HpPercent = NormalizeHpRatioToPercent(ch.HpRatio),
                Power = ch.Power,
                ElementType = (int)ch.ElementType,
                ManaType = (int)ch.ManaType
            });
        }

        return members;
    }

    private static void PopulateModeScopedErosionModifiers(
        AbyssTelemetrySnapshot snapshot,
        NetherType netherType,
        NetherDataStore? netherDataStore)
    {
        snapshot.HasErosionReduceCode30024 = false;
        snapshot.HasErosionEnhanceCode40024 = false;
        snapshot.BlueNetCount = null;
        snapshot.HasBlue5ErosionSkill = null;
        snapshot.ErosionRiseDelta = null;
        snapshot.ErosionFallDelta = null;
        snapshot.HasResolvedErosionModifiers = false;

        if (netherDataStore == null)
        {
            snapshot.Diagnostics.Add("NetherDataStore 不可用，无法解析侵蚀修正");
            return;
        }

        try
        {
            var possessedEnum = netherDataStore.GetPossessionNetherCodeDataEnumerable(netherType);
            if (possessedEnum == null)
            {
                snapshot.Diagnostics.Add("持有代码集合为空，无法解析侵蚀修正");
                return;
            }

            var list = new Il2CppSystem.Collections.Generic.List<NetherCodeData>(possessedEnum);
            var mNetherCodes = Engine.Get<MasterDataStore>()?.GetCache<MNetherCodes>();
            if (mNetherCodes == null || mNetherCodes.Length == 0)
            {
                snapshot.Diagnostics.Add("MNetherCodes 主表不可用，无法解析蓝5分类收益");
                return;
            }

            Il2CppReferenceArray<MNetherCodes>? mNetherCodesArr = mNetherCodes as Il2CppReferenceArray<MNetherCodes>;
            if (mNetherCodesArr == null)
            {
                mNetherCodesArr = new Il2CppReferenceArray<MNetherCodes>(mNetherCodes.Length);
                for (int m = 0; m < mNetherCodes.Length; m++)
                {
                    mNetherCodesArr[m] = mNetherCodes[m];
                }
            }

            var iterArg = list.TryCast<Il2CppSystem.Collections.Generic.IEnumerable<NetherCodeData>>() ?? possessedEnum;
            var rawDict = NetherUtility.CreateBenefitLevelSumByCategoryFromPossessedCodes(iterArg, mNetherCodesArr);
            var roDict = rawDict?.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<NetherCodeCategoryType, int>>();
            if (roDict == null)
            {
                snapshot.Diagnostics.Add("分类收益字典转换 IReadOnlyDictionary 失败，无法解析蓝5");
                return;
            }

            int blueNet = NetherUtility.GetExclusiveBenefitLevelRaw(NetherCodeCategoryType.ErosionResistance, roDict);
            bool hasBlue5 = blueNet >= 5;

            bool hasReduce = false;
            bool hasEnhance = false;
            int reduceParam = 0;
            int enhanceParam = 0;
            bool paramsResolved = true;

            for (int i = 0; i < list.Count; i++)
            {
                NetherCodeData? data = list[i];
                if (data == null)
                {
                    continue;
                }

                long codeId = data.MNetherCodeId;
                int rawLevel = data.NetherCodeLevel;

                if (netherType == NetherType.Nether1)
                {
                    if (codeId == 30024L)
                    {
                        hasReduce = true;
                        reduceParam = LookupNether1ErosionParam(30024L, rawLevel);
                    }
                    else if (codeId == 40024L)
                    {
                        hasEnhance = true;
                        enhanceParam = LookupNether1ErosionParam(40024L, rawLevel);
                    }
                }
                else if (netherType == NetherType.Nether2)
                {
                    if (codeId == 130024L)
                    {
                        hasReduce = true;
                        int? p = LookupNether2ErosionParam(130024L, rawLevel);
                        if (p.HasValue)
                        {
                            reduceParam = p.Value;
                        }
                        else
                        {
                            paramsResolved = false;
                            snapshot.Diagnostics.Add($"未找到 130024 Lv{rawLevel} 的 Param1 缓存");
                        }
                    }
                    else if (codeId == 140024L)
                    {
                        hasEnhance = true;
                        int? p = LookupNether2ErosionParam(140024L, rawLevel);
                        if (p.HasValue)
                        {
                            enhanceParam = p.Value;
                        }
                        else
                        {
                            paramsResolved = false;
                            snapshot.Diagnostics.Add($"未找到 140024 Lv{rawLevel} 的 Param1 缓存");
                        }
                    }
                }
            }

            if (netherType == NetherType.Nether1)
            {
                snapshot.HasErosionReduceCode30024 = hasReduce;
                snapshot.HasErosionEnhanceCode40024 = hasEnhance;
            }

            snapshot.BlueNetCount = blueNet;
            snapshot.HasBlue5ErosionSkill = hasBlue5;

            if (paramsResolved)
            {
                snapshot.ErosionRiseDelta = -(hasReduce ? reduceParam : 0) + (hasEnhance ? enhanceParam : 0) - (hasBlue5 ? 5 : 0);
                snapshot.ErosionFallDelta = (hasReduce ? reduceParam : 0) - (hasEnhance ? enhanceParam : 0) + (hasBlue5 ? 5 : 0);
                snapshot.HasResolvedErosionModifiers = true;
            }
        }
        catch (Exception ex)
        {
            snapshot.Diagnostics.Add($"解析模式隔离侵蚀修正失败: {ex.Message}");
        }
    }

    private static int LookupNether1ErosionParam(long codeId, int rawLevel)
    {
        int clampedLevel = ClampToRuntimeMaxLevel(codeId, rawLevel);
        if (_netherCodeLevelParam1ByKey != null &&
            _netherCodeLevelParam1ByKey.TryGetValue((codeId, clampedLevel), out long levelParam) &&
            levelParam > 0)
        {
            return (int)levelParam;
        }

        if (_netherCodeDefaultParam1ById != null &&
            _netherCodeDefaultParam1ById.TryGetValue(codeId, out long defaultParam) &&
            defaultParam > 0)
        {
            return (int)defaultParam;
        }

        return 5;
    }

    private static int? LookupNether2ErosionParam(long codeId, int rawLevel)
    {
        int clampedLevel = ClampToRuntimeMaxLevel(codeId, rawLevel);
        if (_netherCodeLevelParam1ByKey != null &&
            _netherCodeLevelParam1ByKey.TryGetValue((codeId, clampedLevel), out long levelParam))
        {
            return (int)levelParam;
        }

        return null;
    }

    private static int ClampToRuntimeMaxLevel(long codeId, int rawLevel)
    {
        int? runtimeMax = SafeCallInt(() => NetherUtility.GetNetherCodeMaxLevel(codeId));
        int maxLevel = runtimeMax is > 0 ? runtimeMax.Value : Math.Max(1, rawLevel);
        return Math.Clamp(rawLevel, 1, maxLevel);
    }

    private static int LookupCodeCategory(long codeId) =>
        codeId > 0 && _netherCodeCategoryById != null && _netherCodeCategoryById.TryGetValue(codeId, out int category)
            ? category
            : 0;

    private static int LookupCodeType(long codeId) =>
        codeId > 0 && _netherCodeTypeById != null && _netherCodeTypeById.TryGetValue(codeId, out int codeType)
            ? codeType
            : 0;

    private static int? LookupLevelPower(long codeId, int level)
    {
        if (codeId <= 0)
        {
            return null;
        }

        int clampedLevel = Math.Max(1, level);
        if (_netherCodeLevelPowerByKey != null &&
            _netherCodeLevelPowerByKey.TryGetValue((codeId, clampedLevel), out int levelPower))
        {
            return levelPower;
        }

        if (_netherCodeDefaultPowerById != null &&
            _netherCodeDefaultPowerById.TryGetValue(codeId, out int defaultPower))
        {
            return defaultPower;
        }

        return null;
    }

    private static AbyssMode? InferModeFromCodeId(long afterCodeId, long beforeCodeId)
    {
        AbyssMode? fromAfter = LookupModeForCodeId(afterCodeId);
        if (fromAfter.HasValue)
        {
            return fromAfter;
        }

        return LookupModeForCodeId(beforeCodeId);
    }

    private static AbyssMode? LookupModeForCodeId(long codeId)
    {
        if (codeId <= 0 || _netherCodeNetherIdById == null ||
            !_netherCodeNetherIdById.TryGetValue(codeId, out long netherId))
        {
            return null;
        }

        if (_netherTypeByNetherId != null && _netherTypeByNetherId.TryGetValue(netherId, out int rawType))
        {
            if (rawType == (int)NetherType.Nether1) return AbyssMode.Nether1;
            if (rawType == (int)NetherType.Nether2) return AbyssMode.Nether2;
        }

        return netherId switch
        {
            1L => AbyssMode.Nether1,
            2L => AbyssMode.Nether2,
            _ => null
        };
    }

    private static bool IsAppButtonReady(AppButton? btn)
    {
        try
        {
            return btn != null &&
                   btn.Pointer != IntPtr.Zero &&
                   btn.gameObject != null &&
                   btn.gameObject.activeInHierarchy &&
                   btn.interactable &&
                   btn.IsInteractable() &&
                   (!btn.HasRaycastReceiver || btn.RaycastActiveSelf);
        }
        catch
        {
            return false;
        }
    }

    private static AppButton? ResolveConfirmButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        try
        {
            AppButton? direct = popup.GetConfirmButton();
            if (direct != null)
            {
                return direct;
            }

            PopupBaseButtonGroup? group = popup._baseButtonGroup ?? popup.GetComponent<PopupBaseButtonGroup>();
            if (group != null && group._confirmButton != null)
            {
                return group._confirmButton._button;
            }

            return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Confirm")
                ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Confirm")
                ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet/Button_Confirm");
        }
        catch
        {
            return null;
        }
    }

    private static AppButton? FindChildAppButton(Transform? root, string path)
    {
        if (root == null)
        {
            return null;
        }

        Transform? child = root.Find(path);
        return child != null ? child.GetComponent<AppButton>() : null;
    }

    private static long? SafeCallLong(Func<long> fn)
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

    private static long SafeGetInstanceId(UnityEngine.Object obj)
    {
        try
        {
            return obj.GetInstanceID();
        }
        catch
        {
            return 0;
        }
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
            if (_floorTypeById != null &&
                _battleCodeDropRatioByFloorId != null &&
                _shopContentsByShopId != null &&
                _netherTypeByNetherId != null &&
                _netherCodeCategoryById != null &&
                _netherCodeTypeById != null &&
                _netherCodeNetherIdById != null &&
                _netherCodeDefaultParam1ById != null &&
                _netherCodeDefaultPowerById != null &&
                _netherCodeLevelParam1ByKey != null &&
                _netherCodeLevelPowerByKey != null &&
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

            var nethers = master.GetCache<MNethers>();
            if (nethers != null && nethers.Length > 0)
            {
                var netherTypeMap = new Dictionary<long, int>(nethers.Length);
                for (int i = 0; i < nethers.Length; i++)
                {
                    MNethers? row = nethers[i];
                    if (row != null)
                    {
                        netherTypeMap[row.id] = row.type;
                    }
                }
                _netherTypeByNetherId = netherTypeMap;
            }

            var codes = master.GetCache<MNetherCodes>();
            if (codes != null && codes.Length > 0)
            {
                var catMap = new Dictionary<long, int>(codes.Length);
                var typeMap = new Dictionary<long, int>(codes.Length);
                var netherIdMap = new Dictionary<long, long>(codes.Length);
                var param1Map = new Dictionary<long, long>(codes.Length);
                var powerMap = new Dictionary<long, int>(codes.Length);

                for (int i = 0; i < codes.Length; i++)
                {
                    MNetherCodes? row = codes[i];
                    if (row == null)
                    {
                        continue;
                    }

                    catMap[row.id] = row.category;
                    typeMap[row.id] = row.type;
                    netherIdMap[row.id] = row.m_nether_id;
                    param1Map[row.id] = row.effect_parameter_1;
                    powerMap[row.id] = row.power;
                }

                _netherCodeCategoryById = catMap;
                _netherCodeTypeById = typeMap;
                _netherCodeNetherIdById = netherIdMap;
                _netherCodeDefaultParam1ById = param1Map;
                _netherCodeDefaultPowerById = powerMap;
            }

            var levelEffects = master.GetCache<MNetherCodeLevelEffects>();
            if (levelEffects != null && levelEffects.Length > 0)
            {
                var levelParam1Map = new Dictionary<(long CodeId, int Level), long>(levelEffects.Length);
                var levelPowerMap = new Dictionary<(long CodeId, int Level), int>(levelEffects.Length);

                for (int i = 0; i < levelEffects.Length; i++)
                {
                    MNetherCodeLevelEffects? row = levelEffects[i];
                    if (row == null)
                    {
                        continue;
                    }

                    var key = (row.m_nether_code_id, row.level);
                    levelParam1Map[key] = row.effect_parameter_1;
                    levelPowerMap[key] = row.power;
                }

                _netherCodeLevelParam1ByKey = levelParam1Map;
                _netherCodeLevelPowerByKey = levelPowerMap;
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
