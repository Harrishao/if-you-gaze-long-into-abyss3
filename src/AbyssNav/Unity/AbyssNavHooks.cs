using System;
using System.Collections.Generic;
using System.Reflection;
using Absf;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Api;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether.AbyssCodeReceivedPopup;
using Project.Nether.AbyssCodeSelectPopup;
using Project.Nether.FloorSelection;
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
using Project.Outgame;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssNavHooks
{
    public const string HarmonyId = "com.harrishao.if-you-gaze-long-into-abyss3.abyssnav";

    private static readonly object CacheLock = new();
    private static readonly Dictionary<NetherType, NetherMapModel> LatestMapModelsByType = new();

    private static bool _installed;
    private static Harmony? _harmony;
    private static long _mapDirtyVersion = 1;
    private static NetherMapModel? _latestCreatedMapModel;

    private static (NetherRecoverPopupController Controller, NetherRecoverPopup Popup)? _recover;
    private static (NetherEventPopupController Controller, NetherEventPopup Popup)? _event;
    private static (NetherTreasurePopupController Controller, NetherTreasurePopup Popup)? _treasure;
    private static (NetherShopPopupController Controller, NetherShopPopup Popup)? _shop;
    private static (NetherShopConfirmPopupController Controller, NetherShopConfirmPopup Popup)? _shopConfirm;
    private static (NetherSkipPopupController Controller, NetherSkipPopup Popup)? _skip;
    private static (NetherContinueConfirmPopupController Controller, NetherContinueConfirmPopup Popup)? _continueConfirm;
    private static (NetherBoostConfirmPopupController Controller, NetherBoostConfirmPopup Popup)? _boostConfirm;
    private static (AbyssCodeSelectPopupController Controller, AbyssCodeSelectPopup Popup)? _codeSelect;
    private static (AbyssCodeReceivedPopupController Controller, AbyssCodeReceivedPopup Popup)? _codeReceived;
    private static (HintBoxPopupController Controller, HintBoxPopup Popup)? _hintBox;
    private static (NetherFloorEventHintBoxPopupController Controller, NetherFloorEventHintBoxPopup Popup)? _floorEventHintBox;
    private static (NetherContentAcquiredPopupController Controller, NetherContentAcquiredPopup Popup)? _contentAcquired;

    public static long MapDirtyVersion
    {
        get
        {
            lock (CacheLock)
            {
                return _mapDirtyVersion;
            }
        }
    }

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        int patched = 0;
        int total = 0;

        TryPatch(ref total, ref patched,
            "NetherMapViewController.CreateFloorView",
            () => AccessTools.DeclaredMethod(
                typeof(NetherMapViewController),
                nameof(NetherMapViewController.CreateFloorView),
                new[] { typeof(NetherFloorModel), typeof(NetherFloatAnchorView), typeof(int) }),
            nameof(MapDirtyPostfix));

        TryPatch(ref total, ref patched,
            "NetherMapViewController.UpdateMapViewVisibilityStates",
            () => AccessTools.DeclaredMethod(
                typeof(NetherMapViewController),
                nameof(NetherMapViewController.UpdateMapViewVisibilityStates),
                new[] { typeof(NetherMapModel), typeof(NetherFloorModel) }),
            nameof(MapDirtyPostfix));

        TryPatch(ref total, ref patched,
            "NetherMapModel.CreateModel",
            () => AccessTools.DeclaredMethod(
                typeof(NetherMapModel),
                nameof(NetherMapModel.CreateModel),
                new[] { typeof(int), typeof(Il2CppReferenceArray<NetherMapFloorEntity>) }),
            nameof(MapModelCreatePostfix));

        TryPatch(ref total, ref patched,
            "NetherRecoverPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherRecoverPopupController),
                nameof(NetherRecoverPopupController.SetupPopupEvent),
                new[] { typeof(NetherRecoverPopup), typeof(Il2CppSystem.Action) }),
            nameof(RecoverSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherEventPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherEventPopupController),
                nameof(NetherEventPopupController.SetupPopupEvent),
                new[] { typeof(NetherEventPopup), typeof(Il2CppSystem.Action) }),
            nameof(EventSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherTreasurePopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherTreasurePopupController),
                nameof(NetherTreasurePopupController.SetupPopupEvent),
                new[] { typeof(NetherTreasurePopup), typeof(Il2CppSystem.Action) }),
            nameof(TreasureSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherShopPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherShopPopupController),
                nameof(NetherShopPopupController.SetupPopupEvent),
                new[] { typeof(NetherShopPopup), typeof(Il2CppSystem.Action) }),
            nameof(ShopSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherShopConfirmPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherShopConfirmPopupController),
                nameof(NetherShopConfirmPopupController.SetupPopupEvent),
                new[] { typeof(NetherShopConfirmPopup), typeof(Il2CppSystem.Action) }),
            nameof(ShopConfirmSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherSkipPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherSkipPopupController),
                nameof(NetherSkipPopupController.SetupPopupEvent),
                new[] { typeof(NetherSkipPopup), typeof(Il2CppSystem.Action) }),
            nameof(SkipSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherContinueConfirmPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherContinueConfirmPopupController),
                nameof(NetherContinueConfirmPopupController.SetupPopupEvent),
                new[] { typeof(NetherContinueConfirmPopup), typeof(Il2CppSystem.Action) }),
            nameof(ContinueConfirmSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherBoostConfirmPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherBoostConfirmPopupController),
                nameof(NetherBoostConfirmPopupController.SetupPopupEvent),
                new[] { typeof(NetherBoostConfirmPopup), typeof(Il2CppSystem.Action) }),
            nameof(BoostConfirmSetupPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeSelectPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeSelectPopupController),
                nameof(AbyssCodeSelectPopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeSelectPopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeSelectSetupPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeSelectPopupController.InitializePopupAsync",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeSelectPopupController),
                nameof(AbyssCodeSelectPopupController.InitializePopupAsync),
                new[] { typeof(AbyssCodeSelectPopup) }),
            nameof(CodeSelectInitAsyncPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeReceivedPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeReceivedPopupController),
                nameof(AbyssCodeReceivedPopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeReceivedPopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeReceivedSetupPostfix));

        TryPatch(ref total, ref patched,
            "HintBoxPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(HintBoxPopupController),
                nameof(HintBoxPopupController.SetupPopupEvent),
                new[] { typeof(HintBoxPopup), typeof(Il2CppSystem.Action) }),
            nameof(HintBoxSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherFloorEventHintBoxPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherFloorEventHintBoxPopupController),
                nameof(NetherFloorEventHintBoxPopupController.SetupPopupEvent),
                new[] { typeof(NetherFloorEventHintBoxPopup), typeof(Il2CppSystem.Action) }),
            nameof(FloorEventHintBoxSetupPostfix));

        TryPatch(ref total, ref patched,
            "NetherContentAcquiredPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherContentAcquiredPopupController),
                nameof(NetherContentAcquiredPopupController.SetupPopupEvent),
                new[] { typeof(NetherContentAcquiredPopup), typeof(Il2CppSystem.Action) }),
            nameof(ContentAcquiredSetupPostfix));

        _installed = true;
        Plugin.Log.LogInfo($"[AbyssNav] Installed {patched}/{total} hooks.");
    }

    public static void MarkMapDirty()
    {
        lock (CacheLock)
        {
            _mapDirtyVersion++;
        }
    }

    public static void ClearCaches()
    {
        lock (CacheLock)
        {
            LatestMapModelsByType.Clear();
            _latestCreatedMapModel = null;
            _recover = null;
            _event = null;
            _treasure = null;
            _shop = null;
            _shopConfirm = null;
            _skip = null;
            _continueConfirm = null;
            _boostConfirm = null;
            _codeSelect = null;
            _codeReceived = null;
            _hintBox = null;
            _floorEventHintBox = null;
            _contentAcquired = null;
        }
    }

    public static void ClearInactive()
    {
        lock (CacheLock)
        {
            if (_recover.HasValue && !IsPopupActive(_recover.Value.Popup)) _recover = null;
            if (_event.HasValue && !IsPopupActive(_event.Value.Popup)) _event = null;
            if (_treasure.HasValue && !IsPopupActive(_treasure.Value.Popup)) _treasure = null;
            if (_shop.HasValue && !IsPopupActive(_shop.Value.Popup)) _shop = null;
            if (_shopConfirm.HasValue && !IsPopupActive(_shopConfirm.Value.Popup)) _shopConfirm = null;
            if (_skip.HasValue && !IsPopupActive(_skip.Value.Popup)) _skip = null;
            if (_continueConfirm.HasValue && !IsPopupActive(_continueConfirm.Value.Popup)) _continueConfirm = null;
            if (_boostConfirm.HasValue && !IsPopupActive(_boostConfirm.Value.Popup)) _boostConfirm = null;
            if (_codeSelect.HasValue && !IsPopupActive(_codeSelect.Value.Popup)) _codeSelect = null;
            if (_codeReceived.HasValue && !IsPopupActive(_codeReceived.Value.Popup)) _codeReceived = null;
            if (_hintBox.HasValue && !IsPopupActive(_hintBox.Value.Popup)) _hintBox = null;
            if (_floorEventHintBox.HasValue && !IsPopupActive(_floorEventHintBox.Value.Popup)) _floorEventHintBox = null;
            if (_contentAcquired.HasValue && !IsPopupActive(_contentAcquired.Value.Popup)) _contentAcquired = null;
        }
    }

    public static NetherMapModel? TryGetCachedMapModel(NetherType netherType)
    {
        lock (CacheLock)
        {
            if (LatestMapModelsByType.TryGetValue(netherType, out NetherMapModel? model) && model != null && model.Pointer != IntPtr.Zero)
            {
                return model;
            }

            if (_latestCreatedMapModel != null && _latestCreatedMapModel.Pointer != IntPtr.Zero)
            {
                NetherType? inferred = InferNetherTypeFromMapModel(_latestCreatedMapModel);
                if (inferred.HasValue)
                {
                    LatestMapModelsByType[inferred.Value] = _latestCreatedMapModel;
                    if (inferred.Value == netherType)
                    {
                        return _latestCreatedMapModel;
                    }
                }
            }

            return null;
        }
    }

    public static bool IsPopupActive(PopupBase? popup)
    {
        try
        {
            return popup != null &&
                   popup.Pointer != IntPtr.Zero &&
                   popup.gameObject != null &&
                   popup.gameObject.activeInHierarchy &&
                   !popup.IsClosing;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetActiveRecover(out NetherRecoverPopupController controller, out NetherRecoverPopup popup)
        => TryGetActive(ref _recover, out controller, out popup);

    public static bool TryGetActiveEvent(out NetherEventPopupController controller, out NetherEventPopup popup)
        => TryGetActive(ref _event, out controller, out popup);

    public static bool TryGetActiveTreasure(out NetherTreasurePopupController controller, out NetherTreasurePopup popup)
        => TryGetActive(ref _treasure, out controller, out popup);

    public static bool TryGetActiveShop(out NetherShopPopupController controller, out NetherShopPopup popup)
        => TryGetActive(ref _shop, out controller, out popup);

    public static bool TryGetActiveShopConfirm(out NetherShopConfirmPopupController controller, out NetherShopConfirmPopup popup)
        => TryGetActive(ref _shopConfirm, out controller, out popup);

    public static bool TryGetActiveSkip(out NetherSkipPopupController controller, out NetherSkipPopup popup)
        => TryGetActive(ref _skip, out controller, out popup);

    public static bool TryGetActiveContinueConfirm(out NetherContinueConfirmPopupController controller, out NetherContinueConfirmPopup popup)
        => TryGetActive(ref _continueConfirm, out controller, out popup);

    public static bool TryGetActiveBoostConfirm(out NetherBoostConfirmPopupController controller, out NetherBoostConfirmPopup popup)
        => TryGetActive(ref _boostConfirm, out controller, out popup);

    public static bool TryGetActiveCodeSelect(out AbyssCodeSelectPopupController controller, out AbyssCodeSelectPopup popup)
        => TryGetActive(ref _codeSelect, out controller, out popup);

    public static bool TryGetActiveCodeReceived(out AbyssCodeReceivedPopupController controller, out AbyssCodeReceivedPopup popup)
        => TryGetActive(ref _codeReceived, out controller, out popup);

    public static bool TryGetActiveHintBox(out HintBoxPopupController controller, out HintBoxPopup popup)
        => TryGetActive(ref _hintBox, out controller, out popup);

    public static bool TryGetActiveFloorEventHintBox(out NetherFloorEventHintBoxPopupController controller, out NetherFloorEventHintBoxPopup popup)
        => TryGetActive(ref _floorEventHintBox, out controller, out popup);

    public static bool TryGetActiveContentAcquired(out NetherContentAcquiredPopupController controller, out NetherContentAcquiredPopup popup)
        => TryGetActive(ref _contentAcquired, out controller, out popup);

    private static bool TryGetActive<TController, TPopup>(
        ref (TController Controller, TPopup Popup)? slot,
        out TController controller,
        out TPopup popup)
        where TController : class
        where TPopup : PopupBase
    {
        lock (CacheLock)
        {
            if (slot.HasValue && IsPopupActive(slot.Value.Popup))
            {
                controller = slot.Value.Controller;
                popup = slot.Value.Popup;
                return true;
            }

            slot = null;
        }

        controller = null!;
        popup = null!;
        return false;
    }

    private static void TryPatch(ref int total, ref int patched, string label, Func<MethodInfo?> resolver, string postfixName)
    {
        total++;
        try
        {
            MethodInfo? target = resolver();
            if (target == null)
            {
                Plugin.Log.LogWarning($"[AbyssNav] Hook target not found: {label}");
                return;
            }

            _harmony!.Patch(
                target,
                postfix: new HarmonyMethod(typeof(AbyssNavHooks), postfixName));
            patched++;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Failed to patch {label}: {ex.Message}");
        }
    }

    private static void MapDirtyPostfix()
    {
        MarkMapDirty();
    }

    private static void MapModelCreatePostfix(NetherMapModel? __result)
    {
        try
        {
            if (__result == null || __result.Pointer == IntPtr.Zero)
            {
                return;
            }

            NetherType? inferred = InferNetherTypeFromMapModel(__result);
            lock (CacheLock)
            {
                _latestCreatedMapModel = __result;
                if (inferred.HasValue)
                {
                    LatestMapModelsByType[inferred.Value] = __result;
                }

                _mapDirtyVersion++;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] NetherMapModel.CreateModel postfix error: {ex.Message}");
        }
    }

    private static NetherType? InferNetherTypeFromMapModel(NetherMapModel mapModel)
    {
        try
        {
            var perLevel = mapModel.FloorModelListPerFloorLevel;
            if (perLevel == null || perLevel.Count == 0)
            {
                return null;
            }

            long sampleFloorId = 0;
            int maxScan = Math.Max(300, mapModel.StartFloorLevel + Math.Max(30, mapModel.MaxTotalFloorSize) + 10);
            for (int lv = 0; lv <= maxScan; lv++)
            {
                if (!perLevel.TryGetValue(lv, out var list) || list == null || list.Count == 0)
                {
                    continue;
                }

                for (int i = 0; i < list.Count; i++)
                {
                    NetherFloorModel? floor = list[i];
                    if (floor != null && floor.MNetherMapFloorId > 0)
                    {
                        sampleFloorId = floor.MNetherMapFloorId;
                        break;
                    }
                }

                if (sampleFloorId > 0)
                {
                    break;
                }
            }

            if (sampleFloorId <= 0)
            {
                return null;
            }

            MasterDataStore? master = Engine.Get<MasterDataStore>();
            if (master == null)
            {
                return null;
            }

            long mapId = 0;
            var mapFloors = master.GetCache<MNetherMapFloors>();
            if (mapFloors != null)
            {
                for (int i = 0; i < mapFloors.Length; i++)
                {
                    MNetherMapFloors? row = mapFloors[i];
                    if (row != null && row.id == sampleFloorId)
                    {
                        mapId = row.m_nether_map_id;
                        break;
                    }
                }
            }

            if (mapId <= 0)
            {
                return null;
            }

            long netherId = 0;
            var maps = master.GetCache<MNetherMaps>();
            if (maps != null)
            {
                for (int i = 0; i < maps.Length; i++)
                {
                    MNetherMaps? row = maps[i];
                    if (row != null && row.id == mapId)
                    {
                        netherId = row.m_nether_id;
                        break;
                    }
                }
            }

            if (netherId <= 0)
            {
                return null;
            }

            var nethers = master.GetCache<MNethers>();
            if (nethers != null)
            {
                for (int i = 0; i < nethers.Length; i++)
                {
                    MNethers? row = nethers[i];
                    if (row != null && row.id == netherId)
                    {
                        if (row.type == (int)NetherType.Nether1) return NetherType.Nether1;
                        if (row.type == (int)NetherType.Nether2) return NetherType.Nether2;
                        break;
                    }
                }
            }
        }
        catch
        {
            // Keep null so caller falls back gracefully.
        }

        return null;
    }

    private static void RecoverSetupPostfix(NetherRecoverPopupController __instance, NetherRecoverPopup __0)
        => Capture(ref _recover, __instance, __0);

    private static void EventSetupPostfix(NetherEventPopupController __instance, NetherEventPopup __0)
        => Capture(ref _event, __instance, __0);

    private static void TreasureSetupPostfix(NetherTreasurePopupController __instance, NetherTreasurePopup __0)
        => Capture(ref _treasure, __instance, __0);

    private static void ShopSetupPostfix(NetherShopPopupController __instance, NetherShopPopup __0)
        => Capture(ref _shop, __instance, __0);

    private static void ShopConfirmSetupPostfix(NetherShopConfirmPopupController __instance, NetherShopConfirmPopup __0)
        => Capture(ref _shopConfirm, __instance, __0);

    private static void SkipSetupPostfix(NetherSkipPopupController __instance, NetherSkipPopup __0)
        => Capture(ref _skip, __instance, __0);

    private static void ContinueConfirmSetupPostfix(NetherContinueConfirmPopupController __instance, NetherContinueConfirmPopup __0)
        => Capture(ref _continueConfirm, __instance, __0);

    private static void BoostConfirmSetupPostfix(NetherBoostConfirmPopupController __instance, NetherBoostConfirmPopup __0)
        => Capture(ref _boostConfirm, __instance, __0);

    private static void CodeSelectSetupPostfix(AbyssCodeSelectPopupController __instance, AbyssCodeSelectPopup __0)
        => Capture(ref _codeSelect, __instance, __0);

    private static void CodeSelectInitAsyncPostfix(AbyssCodeSelectPopupController __instance, AbyssCodeSelectPopup __0)
        => Capture(ref _codeSelect, __instance, __0);

    private static void CodeReceivedSetupPostfix(AbyssCodeReceivedPopupController __instance, AbyssCodeReceivedPopup __0)
        => Capture(ref _codeReceived, __instance, __0);

    private static void HintBoxSetupPostfix(HintBoxPopupController __instance, HintBoxPopup __0)
        => Capture(ref _hintBox, __instance, __0);

    private static void FloorEventHintBoxSetupPostfix(NetherFloorEventHintBoxPopupController __instance, NetherFloorEventHintBoxPopup __0)
        => Capture(ref _floorEventHintBox, __instance, __0);

    private static void ContentAcquiredSetupPostfix(NetherContentAcquiredPopupController __instance, NetherContentAcquiredPopup __0)
        => Capture(ref _contentAcquired, __instance, __0);

    private static void Capture<TController, TPopup>(
        ref (TController Controller, TPopup Popup)? slot,
        TController? controller,
        TPopup? popup)
        where TController : class
        where TPopup : PopupBase
    {
        if (controller == null || popup == null || popup.Pointer == IntPtr.Zero)
        {
            return;
        }

        lock (CacheLock)
        {
            slot = (controller, popup);
        }
    }
}
