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
using Project.Nether.AbyssCodeLevelUpPopup;
using Project.Nether.AbyssCodeReceivedPopup;
using Project.Nether.AbyssCodeReplaceCompletePopup;
using Project.Nether.AbyssCodeReplacePopup;
using Project.Nether.AbyssCodeSelectPopup;
using Project.Nether.FloorSelection;
using Project.Nether.NetherAbyssCodeListPopup;
using Project.Nether.NetherBoostConfirmPopup;
using Project.Nether.NetherContentAcquiredPopup;
using Project.Nether.NetherContinueConfirmPopup;
using Project.Nether.NetherEventPopup;
using Project.Nether.NetherFloorEventHintBox;
using Project.Nether.NetherRecoverPopup;
using Project.Nether.NetherReturnItemSelectionPopup;
using Project.Nether.NetherShopConfirmPopup;
using Project.Nether.NetherShopPopup;
using Project.Nether.NetherTreasurePopup;
using Project.NetherSkipPopup;
using Project.Outgame;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public enum AbyssPopupReadiness
{
    None,
    Captured,
    Initializing,
    Ready,
    Closing
}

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
    private static (NetherReturnItemSelectionPopupController Controller, NetherReturnItemSelectionPopup Popup)? _returnItems;
    private static (NetherBoostConfirmPopupController Controller, NetherBoostConfirmPopup Popup)? _boostConfirm;
    private static (AbyssCodeSelectPopupController Controller, AbyssCodeSelectPopup Popup)? _codeSelect;
    private static (AbyssCodeListPopupController Controller, AbyssCodeListPopup Popup)? _codeList;
    private static (AbyssCodeReplacePopupController Controller, AbyssCodeReplacePopup Popup)? _codeReplace;
    private static (AbyssCodeReplaceCompletePopupController Controller, AbyssCodeReplaceCompletePopup Popup)? _codeReplaceComplete;
    private static (AbyssCodeLevelUpPopupController Controller, AbyssCodeLevelUpPopup Popup)? _codeLevelUp;
    private static (AbyssCodeReceivedPopupController Controller, AbyssCodeReceivedPopup Popup)? _codeReceived;
    private static (HintBoxPopupController Controller, HintBoxPopup Popup)? _hintBox;
    private static (NetherFloorEventHintBoxPopupController Controller, NetherFloorEventHintBoxPopup Popup)? _floorEventHintBox;
    private static (NetherContentAcquiredPopupController Controller, NetherContentAcquiredPopup Popup)? _contentAcquired;

    private static AbyssPopupReadiness _codeSelectReadiness;
    private static AbyssPopupReadiness _codeListReadiness;
    private static IntPtr _codeSelectRerollPopupPtr;
    private static int _codeSelectRerollPopupInstanceId;
    private static int _codeSelectRerollSequence;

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
            "NetherReturnItemSelectionPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(NetherReturnItemSelectionPopupController),
                nameof(NetherReturnItemSelectionPopupController.SetupPopupEvent),
                new[] { typeof(NetherReturnItemSelectionPopup), typeof(Il2CppSystem.Action) }),
            nameof(ReturnItemsSetupPostfix));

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
            "AbyssCodeSelectPopup.UpdateReroll",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeSelectPopup),
                nameof(AbyssCodeSelectPopup.UpdateReroll),
                new[] { typeof(int), typeof(int) }),
            nameof(CodeSelectUpdateRerollPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeListPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeListPopupController),
                nameof(AbyssCodeListPopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeListPopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeListSetupPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeListPopupController.InitializePopupAsync",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeListPopupController),
                nameof(AbyssCodeListPopupController.InitializePopupAsync),
                new[] { typeof(AbyssCodeListPopup) }),
            nameof(CodeListInitAsyncPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeReplacePopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeReplacePopupController),
                nameof(AbyssCodeReplacePopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeReplacePopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeReplaceSetupPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeReplaceCompletePopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeReplaceCompletePopupController),
                nameof(AbyssCodeReplaceCompletePopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeReplaceCompletePopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeReplaceCompleteSetupPostfix));

        TryPatch(ref total, ref patched,
            "AbyssCodeLevelUpPopupController.SetupPopupEvent",
            () => AccessTools.DeclaredMethod(
                typeof(AbyssCodeLevelUpPopupController),
                nameof(AbyssCodeLevelUpPopupController.SetupPopupEvent),
                new[] { typeof(AbyssCodeLevelUpPopup), typeof(Il2CppSystem.Action) }),
            nameof(CodeLevelUpSetupPostfix));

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

    public static void ClearCachedMapModels()
    {
        lock (CacheLock)
        {
            LatestMapModelsByType.Clear();
            _latestCreatedMapModel = null;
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
            _returnItems = null;
            _boostConfirm = null;
            _codeSelect = null;
            _codeList = null;
            _codeReplace = null;
            _codeReplaceComplete = null;
            _codeLevelUp = null;
            _codeReceived = null;
            _hintBox = null;
            _floorEventHintBox = null;
            _contentAcquired = null;
            ResetCodeSelectTrackingLocked();
            _codeListReadiness = AbyssPopupReadiness.None;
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
            if (_returnItems.HasValue && !IsPopupActive(_returnItems.Value.Popup)) _returnItems = null;
            if (_boostConfirm.HasValue && !IsPopupActive(_boostConfirm.Value.Popup)) _boostConfirm = null;
            if (_codeSelect.HasValue && !IsPopupActive(_codeSelect.Value.Popup))
            {
                _codeSelect = null;
                ResetCodeSelectTrackingLocked();
            }
            if (_codeList.HasValue && !IsPopupActive(_codeList.Value.Popup))
            {
                _codeList = null;
                _codeListReadiness = AbyssPopupReadiness.None;
            }
            if (_codeReplace.HasValue && !IsPopupActive(_codeReplace.Value.Popup)) _codeReplace = null;
            if (_codeReplaceComplete.HasValue && !IsPopupActive(_codeReplaceComplete.Value.Popup)) _codeReplaceComplete = null;
            if (_codeLevelUp.HasValue && !IsPopupActive(_codeLevelUp.Value.Popup)) _codeLevelUp = null;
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

    public static bool TryGetActiveReturnItems(out NetherReturnItemSelectionPopupController controller, out NetherReturnItemSelectionPopup popup)
        => TryGetActive(ref _returnItems, out controller, out popup);

    public static bool TryGetActiveBoostConfirm(out NetherBoostConfirmPopupController controller, out NetherBoostConfirmPopup popup)
        => TryGetActive(ref _boostConfirm, out controller, out popup);

    public static bool TryGetActiveCodeSelect(out AbyssCodeSelectPopupController controller, out AbyssCodeSelectPopup popup)
    {
        lock (CacheLock)
        {
            if (_codeSelect.HasValue && IsPopupActive(_codeSelect.Value.Popup))
            {
                controller = _codeSelect.Value.Controller;
                popup = _codeSelect.Value.Popup;
                return true;
            }

            _codeSelect = null;
            ResetCodeSelectTrackingLocked();
        }

        controller = null!;
        popup = null!;
        return false;
    }

    public static bool TryGetActiveCodeList(out AbyssCodeListPopupController controller, out AbyssCodeListPopup popup)
    {
        lock (CacheLock)
        {
            if (_codeList.HasValue && IsPopupActive(_codeList.Value.Popup))
            {
                controller = _codeList.Value.Controller;
                popup = _codeList.Value.Popup;
                return true;
            }

            _codeList = null;
            _codeListReadiness = AbyssPopupReadiness.None;
        }

        controller = null!;
        popup = null!;
        return false;
    }

    public static bool TryGetActiveCodeReplace(out AbyssCodeReplacePopupController controller, out AbyssCodeReplacePopup popup)
        => TryGetActive(ref _codeReplace, out controller, out popup);

    public static bool TryGetActiveCodeReplaceComplete(out AbyssCodeReplaceCompletePopupController controller, out AbyssCodeReplaceCompletePopup popup)
        => TryGetActive(ref _codeReplaceComplete, out controller, out popup);

    public static bool TryGetActiveCodeLevelUp(out AbyssCodeLevelUpPopupController controller, out AbyssCodeLevelUpPopup popup)
        => TryGetActive(ref _codeLevelUp, out controller, out popup);

    public static AbyssPopupReadiness GetCodeSelectReadiness()
    {
        lock (CacheLock)
        {
            if (!_codeSelect.HasValue)
            {
                _codeSelectReadiness = AbyssPopupReadiness.None;
                return AbyssPopupReadiness.None;
            }

            AbyssCodeSelectPopupController ctrl = _codeSelect.Value.Controller;
            AbyssCodeSelectPopup popup = _codeSelect.Value.Popup;
            if (popup == null || popup.Pointer == IntPtr.Zero)
            {
                _codeSelect = null;
                ResetCodeSelectTrackingLocked();
                return AbyssPopupReadiness.None;
            }

            if (SafeIsClosing(popup))
            {
                _codeSelectReadiness = AbyssPopupReadiness.Closing;
                return AbyssPopupReadiness.Closing;
            }

            if (!IsPopupActive(popup))
            {
                _codeSelect = null;
                ResetCodeSelectTrackingLocked();
                return AbyssPopupReadiness.None;
            }

            bool ready = false;
            try
            {
                ready = ctrl._model?.DetailViewModels != null &&
                        popup._abyssCodeDetailViews != null &&
                        !(popup._touchGuardRoot != null && popup._touchGuardRoot.activeInHierarchy);
            }
            catch
            {
                ready = false;
            }

            if (ready)
            {
                _codeSelectReadiness = AbyssPopupReadiness.Ready;
                return AbyssPopupReadiness.Ready;
            }

            if (_codeSelectReadiness == AbyssPopupReadiness.Ready)
            {
                _codeSelectReadiness = AbyssPopupReadiness.Initializing;
            }

            return _codeSelectReadiness == AbyssPopupReadiness.None
                ? AbyssPopupReadiness.Captured
                : _codeSelectReadiness;
        }
    }

    public static AbyssPopupReadiness GetCodeListReadiness()
    {
        lock (CacheLock)
        {
            if (!_codeList.HasValue)
            {
                _codeListReadiness = AbyssPopupReadiness.None;
                return AbyssPopupReadiness.None;
            }

            AbyssCodeListPopupController ctrl = _codeList.Value.Controller;
            AbyssCodeListPopup popup = _codeList.Value.Popup;
            if (popup == null || popup.Pointer == IntPtr.Zero)
            {
                _codeList = null;
                _codeListReadiness = AbyssPopupReadiness.None;
                return AbyssPopupReadiness.None;
            }

            if (SafeIsClosing(popup))
            {
                _codeListReadiness = AbyssPopupReadiness.Closing;
                return AbyssPopupReadiness.Closing;
            }

            if (!IsPopupActive(popup))
            {
                _codeList = null;
                _codeListReadiness = AbyssPopupReadiness.None;
                return AbyssPopupReadiness.None;
            }

            bool ready = false;
            try
            {
                ready = ctrl._modelDictionary != null &&
                        ctrl._popup != null &&
                        popup._tabGroupView != null;
            }
            catch
            {
                ready = false;
            }

            if (ready)
            {
                _codeListReadiness = AbyssPopupReadiness.Ready;
                return AbyssPopupReadiness.Ready;
            }

            if (_codeListReadiness == AbyssPopupReadiness.Ready)
            {
                _codeListReadiness = AbyssPopupReadiness.Initializing;
            }

            return _codeListReadiness == AbyssPopupReadiness.None
                ? AbyssPopupReadiness.Captured
                : _codeListReadiness;
        }
    }

    public static int GetCodeSelectRerollSequence(AbyssCodeSelectPopup? popup)
    {
        if (popup == null || popup.Pointer == IntPtr.Zero)
        {
            return 0;
        }

        int instanceId = SafeGetInstanceId(popup);
        lock (CacheLock)
        {
            if (popup.Pointer == _codeSelectRerollPopupPtr && instanceId == _codeSelectRerollPopupInstanceId)
            {
                return _codeSelectRerollSequence;
            }

            return 0;
        }
    }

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

    private static void ReturnItemsSetupPostfix(NetherReturnItemSelectionPopupController __instance, NetherReturnItemSelectionPopup __0)
        => Capture(ref _returnItems, __instance, __0);

    private static void BoostConfirmSetupPostfix(NetherBoostConfirmPopupController __instance, NetherBoostConfirmPopup __0)
        => Capture(ref _boostConfirm, __instance, __0);

    private static void CodeSelectSetupPostfix(AbyssCodeSelectPopupController __instance, AbyssCodeSelectPopup __0)
        => CaptureCodeSelect(__instance, __0, isInitAsync: false);

    private static void CodeSelectInitAsyncPostfix(AbyssCodeSelectPopupController __instance, AbyssCodeSelectPopup __0)
        => CaptureCodeSelect(__instance, __0, isInitAsync: true);

    private static void CodeSelectUpdateRerollPostfix(AbyssCodeSelectPopup __instance)
    {
        if (__instance == null || __instance.Pointer == IntPtr.Zero)
        {
            return;
        }

        int instanceId = SafeGetInstanceId(__instance);
        lock (CacheLock)
        {
            if (__instance.Pointer != _codeSelectRerollPopupPtr || instanceId != _codeSelectRerollPopupInstanceId)
            {
                _codeSelectRerollPopupPtr = __instance.Pointer;
                _codeSelectRerollPopupInstanceId = instanceId;
                _codeSelectRerollSequence = 0;
            }

            _codeSelectRerollSequence++;
        }
    }

    private static void CodeListSetupPostfix(AbyssCodeListPopupController __instance, AbyssCodeListPopup __0)
        => CaptureAsyncPopup(ref _codeList, ref _codeListReadiness, __instance, __0, isInitAsync: false);

    private static void CodeListInitAsyncPostfix(AbyssCodeListPopupController __instance, AbyssCodeListPopup __0)
        => CaptureAsyncPopup(ref _codeList, ref _codeListReadiness, __instance, __0, isInitAsync: true);

    private static void CodeReplaceSetupPostfix(AbyssCodeReplacePopupController __instance, AbyssCodeReplacePopup __0)
        => Capture(ref _codeReplace, __instance, __0);

    private static void CodeReplaceCompleteSetupPostfix(AbyssCodeReplaceCompletePopupController __instance, AbyssCodeReplaceCompletePopup __0)
        => Capture(ref _codeReplaceComplete, __instance, __0);

    private static void CodeLevelUpSetupPostfix(AbyssCodeLevelUpPopupController __instance, AbyssCodeLevelUpPopup __0)
        => Capture(ref _codeLevelUp, __instance, __0);

    private static void CodeReceivedSetupPostfix(AbyssCodeReceivedPopupController __instance, AbyssCodeReceivedPopup __0)
        => Capture(ref _codeReceived, __instance, __0);

    private static void HintBoxSetupPostfix(HintBoxPopupController __instance, HintBoxPopup __0)
        => Capture(ref _hintBox, __instance, __0);

    private static void FloorEventHintBoxSetupPostfix(NetherFloorEventHintBoxPopupController __instance, NetherFloorEventHintBoxPopup __0)
        => Capture(ref _floorEventHintBox, __instance, __0);

    private static void ContentAcquiredSetupPostfix(NetherContentAcquiredPopupController __instance, NetherContentAcquiredPopup __0)
        => Capture(ref _contentAcquired, __instance, __0);

    private static void CaptureCodeSelect(AbyssCodeSelectPopupController? controller, AbyssCodeSelectPopup? popup, bool isInitAsync)
    {
        if (controller == null || popup == null || popup.Pointer == IntPtr.Zero)
        {
            return;
        }

        int instanceId = SafeGetInstanceId(popup);
        lock (CacheLock)
        {
            bool isSameTracked = _codeSelect.HasValue &&
                                 _codeSelect.Value.Popup != null &&
                                 _codeSelect.Value.Popup.Pointer == popup.Pointer &&
                                 _codeSelectRerollPopupPtr == popup.Pointer &&
                                 _codeSelectRerollPopupInstanceId == instanceId &&
                                 _codeSelectReadiness != AbyssPopupReadiness.Closing;

            _codeSelect = (controller, popup);
            if (!isSameTracked)
            {
                _codeSelectRerollPopupPtr = popup.Pointer;
                _codeSelectRerollPopupInstanceId = instanceId;
                _codeSelectRerollSequence = 0;
                _codeSelectReadiness = isInitAsync ? AbyssPopupReadiness.Initializing : AbyssPopupReadiness.Captured;
            }
            else if (isInitAsync && _codeSelectReadiness is AbyssPopupReadiness.None or AbyssPopupReadiness.Captured)
            {
                _codeSelectReadiness = AbyssPopupReadiness.Initializing;
            }
        }
    }

    private static void CaptureAsyncPopup<TController, TPopup>(
        ref (TController Controller, TPopup Popup)? slot,
        ref AbyssPopupReadiness readiness,
        TController? controller,
        TPopup? popup,
        bool isInitAsync)
        where TController : class
        where TPopup : PopupBase
    {
        if (controller == null || popup == null || popup.Pointer == IntPtr.Zero)
        {
            return;
        }

        lock (CacheLock)
        {
            bool isSame = slot.HasValue &&
                          slot.Value.Popup != null &&
                          slot.Value.Popup.Pointer == popup.Pointer &&
                          readiness != AbyssPopupReadiness.Closing;

            slot = (controller, popup);
            if (!isSame)
            {
                readiness = isInitAsync ? AbyssPopupReadiness.Initializing : AbyssPopupReadiness.Captured;
            }
            else if (isInitAsync && readiness is AbyssPopupReadiness.None or AbyssPopupReadiness.Captured)
            {
                readiness = AbyssPopupReadiness.Initializing;
            }
        }
    }

    private static void ResetCodeSelectTrackingLocked()
    {
        _codeSelectReadiness = AbyssPopupReadiness.None;
        _codeSelectRerollPopupPtr = IntPtr.Zero;
        _codeSelectRerollPopupInstanceId = 0;
        _codeSelectRerollSequence = 0;
    }

    private static bool SafeIsClosing(PopupBase popup)
    {
        try
        {
            return popup.IsClosing;
        }
        catch
        {
            return false;
        }
    }

    private static int SafeGetInstanceId(UnityEngine.Object obj)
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
