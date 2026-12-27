using System;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Project;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether;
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
using Project.Nether.NetherInsuranceApplicationConfirmPopup;
using Project.Nether.NetherRecoverPopup;
using Project.Nether.NetherReturnItemSelectionPopup;
using Project.Nether.NetherShopConfirmPopup;
using Project.Nether.NetherShopPopup;
using Project.Nether.NetherTreasurePopup;
using Project.NetherSkipPopup;
using Project.Ingame;
using Project.Outgame;
using Project.Outgame.UIParts;
using Project.RecommendInfoPopup;
using Project.Shop.Recommend;
using Project.WafCaptcha;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssActionExecutor
{
    public static bool IsCodeTransactionCommand(AbyssNavCommandKind kind) => kind is
        AbyssNavCommandKind.SelectCodeOption or
        AbyssNavCommandKind.ConfirmCodeReceive or
        AbyssNavCommandKind.RerollCodeOptions or
        AbyssNavCommandKind.DeclineCodeSelect or
        AbyssNavCommandKind.SwitchReplaceTab or
        AbyssNavCommandKind.SelectReplaceThumbnail or
        AbyssNavCommandKind.ClickReplaceOnList or
        AbyssNavCommandKind.ConfirmCodeReplace;

    public static bool Execute(AbyssNavCommand? command, NetherType activeNetherType)
    {
        if (command == null || command.Kind == AbyssNavCommandKind.None)
        {
            return true;
        }

        try
        {
            return command.Kind switch
            {
                AbyssNavCommandKind.ClickMapNode => ClickMapNode(command, activeNetherType),
                AbyssNavCommandKind.AdvanceNetherResult =>
                    TryInvokeAppButton(ResolveNetherResultNext(), "NetherResult.Next"),
                AbyssNavCommandKind.DismissFloorEventHint => DismissFloorEventHint(command),
                AbyssNavCommandKind.SelectReturnItem or AbyssNavCommandKind.ConfirmReturnItems =>
                    ExecuteReturnItems(command),
                AbyssNavCommandKind.SelectRecoveryChoice => SelectRecoveryOption(command),
                AbyssNavCommandKind.SelectEventOption => SelectEventOption(command),
                AbyssNavCommandKind.SelectTreasureOption => SelectTreasureOption(command),
                AbyssNavCommandKind.SelectCodeOption => SelectCodeOption(command),
                AbyssNavCommandKind.ConfirmCodeReceive => ConfirmCodeReceive(command),
                AbyssNavCommandKind.RerollCodeOptions => RerollCodeOptions(),
                AbyssNavCommandKind.DeclineCodeSelect => DeclineCodeSelect(),
                AbyssNavCommandKind.SwitchReplaceTab => SwitchReplaceTab(command),
                AbyssNavCommandKind.SelectReplaceThumbnail => SelectReplaceThumbnail(command),
                AbyssNavCommandKind.ClickReplaceOnList => ClickReplaceOnList(command),
                AbyssNavCommandKind.ConfirmCodeReplace => ConfirmCodeReplace(command),
                AbyssNavCommandKind.BuyShopItem => BuyShopItem(command),
                AbyssNavCommandKind.ConfirmShopPurchase => ConfirmShopPurchase(),
                AbyssNavCommandKind.CloseShop => CloseShopPopup(),
                AbyssNavCommandKind.CancelSkipPopup => CancelSkipPopup(),
                AbyssNavCommandKind.ConfirmContinue => ClickContinueConfirm(activeNetherType),
                AbyssNavCommandKind.CancelContinue => ClickContinueCancel(),
                AbyssNavCommandKind.ConfirmBoost => SetBoostAndConfirm(command, activeNetherType),
                AbyssNavCommandKind.DismissErosionNotification => activeNetherType == NetherType.Nether2 &&
                    AbyssStateAndMapReader.TryGetFrontMostPopup()?.TryCast<ErosionPointNotificationPopup>() is { } notice &&
                    TryDismissPopup(notice, nameof(ErosionPointNotificationPopup)),
                AbyssNavCommandKind.ConfirmErosionCaution => activeNetherType == NetherType.Nether2 &&
                    AbyssStateAndMapReader.TryGetFrontMostPopup()?.TryCast<NetherErosionCautionPopup>() is { } caution &&
                    TryInvokeAppButton(ResolveConfirmButton(caution), "NetherErosionCautionPopup.Confirm"),
                AbyssNavCommandKind.DismissPopup => DismissInfoPopup(),
                _ => false
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Action {command.Kind} failed: {ex.Message}");
            return false;
        }
    }

    private static bool ClickMapNode(AbyssNavCommand command, NetherType activeNetherType)
    {
        if (!TryParseNodeKey(command.TargetNodeKey, out int floorLevel, out long mapFloorId))
        {
            Plugin.Log.LogWarning($"[AbyssNav] ClickMapNode invalid TargetNodeKey '{command.TargetNodeKey}'.");
            return false;
        }

        SubViewController? svc = AbyssStateAndMapReader.FindBestSubViewController(activeNetherType);
        if (svc == null || svc._netherModel == null || svc._mapViewController == null)
        {
            Plugin.Log.LogWarning("[AbyssNav] ClickMapNode: SubViewController/MapViewController not ready.");
            return false;
        }

        if (svc._sceneTouchGuardCounter != 0)
        {
            return false;
        }

        var modelPerLevel = svc._netherModel.MapModel?.FloorModelListPerFloorLevel;
        var viewPerLevel = svc._mapViewController._floatViewListPerFloorLevel;
        if (modelPerLevel == null || viewPerLevel == null)
        {
            return false;
        }

        if (!modelPerLevel.TryGetValue(floorLevel, out var floorModels) || floorModels == null)
        {
            return false;
        }

        if (!viewPerLevel.TryGetValue(floorLevel, out var floatViews) || floatViews == null)
        {
            return false;
        }

        int targetIndex = -1;
        NetherFloorModel? targetModel = null;
        for (int i = 0; i < floorModels.Count; i++)
        {
            NetherFloorModel? m = floorModels[i];
            if (m != null && m.MNetherMapFloorId == mapFloorId)
            {
                targetIndex = i;
                targetModel = m;
                break;
            }
        }

        if (targetModel == null || !targetModel.IsUnlocked)
        {
            Plugin.Log.LogWarning($"[AbyssNav] ClickMapNode target {command.TargetNodeKey} missing or locked.");
            return false;
        }

        NetherMapViewController.FloatView? targetView = null;
        if (targetIndex >= 0 && targetIndex < floatViews.Count)
        {
            NetherMapViewController.FloatView? candidate = floatViews[targetIndex];
            if (candidate?.FloorView != null &&
                (targetModel.FloorType == NetherFloorType.None || candidate.FloorView.Type == targetModel.FloorType))
            {
                targetView = candidate;
            }
        }

        if (targetView == null)
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] ClickMapNode {command.TargetNodeKey} view index {targetIndex} mismatched or missing (viewCount={floatViews.Count}, expectedType={targetModel.FloorType}); refusing blind fallback.");
            return false;
        }

        AppButton? btn = targetView.FloorView?._button;
        return TryInvokeAppButton(btn, $"MapNode[{command.TargetNodeKey}]");
    }

    private static bool SelectRecoveryOption(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveRecover(out _, out NetherRecoverPopup popup))
        {
            return false;
        }

        NetherRecoverPanelType desiredType = string.Equals(command.ChoiceKind, "cleanse", StringComparison.OrdinalIgnoreCase)
            ? NetherRecoverPanelType.Cleanse
            : string.Equals(command.ChoiceKind, "rest", StringComparison.OrdinalIgnoreCase)
                ? NetherRecoverPanelType.Rest
                : NetherRecoverPanelType.Invalid;

        if (desiredType == NetherRecoverPanelType.Invalid)
        {
            Plugin.Log.LogWarning($"[AbyssNav] SelectRecoveryOption unknown choiceKind '{command.ChoiceKind}'.");
            return false;
        }

        var views = popup.SelectableViews;
        if (views == null)
        {
            return false;
        }

        for (int i = 0; i < views.Length; i++)
        {
            SelectableView? sv = views[i];
            if (sv == null)
            {
                continue;
            }

            NetherRecoverPanelView? panel = sv.GetView<NetherRecoverPanelView>();
            if (panel == null || panel.Type != desiredType)
            {
                continue;
            }

            if (sv.IsSelected)
            {
                AppButton? confirmBtn = ResolveConfirmButton(popup);
                if (IsButtonClickable(confirmBtn))
                {
                    return TryInvokeAppButton(confirmBtn, $"RecoverPopup.Confirm({desiredType})");
                }
            }

            return TryInvokeAppButton(panel.Button, $"RecoverPopup.{desiredType}[{i}]");
        }

        return false;
    }

    private static bool SelectEventOption(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveEvent(out NetherEventPopupController controller, out NetherEventPopup popup))
        {
            return false;
        }

        var views = popup.SelectableViews;
        if (views == null || views.Length == 0)
        {
            if (IsButtonClickable(popup.SkipButton))
            {
                return TryInvokeAppButton(popup.SkipButton, "EventPopup.SkipAnimation");
            }

            return false;
        }

        int targetIndex = ResolveEventPartIndex(controller, command.OptionPartId, command.OptionSlotIndex);
        if (targetIndex < 0 || targetIndex >= views.Length)
        {
            Plugin.Log.LogWarning($"[AbyssNav] SelectEventOption index out of range (idx={targetIndex}, partId={command.OptionPartId}, slot={command.OptionSlotIndex}).");
            return false;
        }

        SelectableView? sv = views[targetIndex];
        NetherEventPanelView? panel = sv?.GetView<NetherEventPanelView>();
        if (sv == null || panel == null)
        {
            return false;
        }

        if (!IsButtonClickable(panel.Button) && IsButtonClickable(popup.SkipButton))
        {
            return TryInvokeAppButton(popup.SkipButton, "EventPopup.SkipAnimation");
        }

        if (sv.IsSelected)
        {
            AppButton? confirmBtn = ResolveConfirmButton(popup);
            if (IsButtonClickable(confirmBtn))
            {
                return TryInvokeAppButton(confirmBtn, $"EventPopup.Confirm[{targetIndex}]");
            }
        }

        return TryInvokeAppButton(panel.Button, $"EventPopup.Option[{targetIndex}]");
    }

    private static bool SelectTreasureOption(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveTreasure(out NetherTreasurePopupController controller, out NetherTreasurePopup popup))
        {
            return false;
        }

        var views = popup.SelectableViews;
        if (views == null || views.Length == 0)
        {
            return TryInvokeAppButton(popup.SkipAndConfirmButton, "TreasurePopup.SkipAndConfirm");
        }

        int targetIndex = -1;
        var parts = controller._mNetherEventPartsArray;
        if (parts != null)
        {
            if (command.OptionPartId.HasValue && command.OptionPartId.Value > 0)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    MNetherFloorEventParts? part = parts[i];
                    if (part != null && part.id == command.OptionPartId.Value)
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }

            if (targetIndex < 0 && command.OptionSlotIndex.HasValue &&
                command.OptionSlotIndex.Value >= 0 && command.OptionSlotIndex.Value < parts.Length)
            {
                targetIndex = command.OptionSlotIndex.Value;
            }
        }
        else if (command.OptionSlotIndex.HasValue && command.OptionSlotIndex.Value >= 0)
        {
            targetIndex = command.OptionSlotIndex.Value;
        }

        if (targetIndex < 0 || targetIndex >= views.Length)
        {
            if (IsButtonClickable(popup.SkipAndConfirmButton))
            {
                return TryInvokeAppButton(popup.SkipAndConfirmButton, "TreasurePopup.SkipAndConfirmFallback");
            }

            return false;
        }

        SelectableView? sv = views[targetIndex];
        NetherTreasurePanelView? panel = sv?.GetView<NetherTreasurePanelView>();
        if (sv == null || panel == null)
        {
            return false;
        }

        if (sv.IsSelected)
        {
            AppButton? confirmBtn = ResolveConfirmButton(popup);
            if (IsButtonClickable(confirmBtn))
            {
                return TryInvokeAppButton(confirmBtn, $"TreasurePopup.Confirm[{targetIndex}]");
            }

            if (IsButtonClickable(popup.SkipAndConfirmButton))
            {
                return TryInvokeAppButton(popup.SkipAndConfirmButton, $"TreasurePopup.SkipAndConfirm[{targetIndex}]");
            }
        }

        if (!IsButtonClickable(panel.Button) && IsButtonClickable(popup.SkipAndConfirmButton))
        {
            return TryInvokeAppButton(popup.SkipAndConfirmButton, "TreasurePopup.SkipAndConfirm");
        }

        return TryInvokeAppButton(panel.Button, $"TreasurePopup.Option[{targetIndex}]");
    }

    private static bool SelectCodeOption(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeSelect(out AbyssCodeSelectPopupController controller, out AbyssCodeSelectPopup popup))
        {
            return false;
        }

        if (IsCodeSelectTouchGuardActive(popup))
        {
            Plugin.Log.LogWarning("[AbyssNav] SelectCodeOption refused: touch guard active.");
            return false;
        }

        int slotIndex = command.OptionSlotIndex ?? -1;
        var details = popup._abyssCodeDetailViews;
        if (details == null || slotIndex < 0 || slotIndex >= details.Length)
        {
            return false;
        }

        var viewModels = controller._model?.DetailViewModels;
        if (command.CodeId.HasValue)
        {
            if (viewModels == null)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] SelectCodeOption DetailViewModels is null while verifying codeId={command.CodeId.Value} at slot {slotIndex}; refusing click.");
                return false;
            }

            if (slotIndex >= viewModels.Length)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] SelectCodeOption slotIndex={slotIndex} out of DetailViewModels bounds (len={viewModels.Length}).");
                return false;
            }

            long? actualCodeId = viewModels[slotIndex]?.Item1?.ThumbnailModel?.MNetherCodeId;
            if (actualCodeId != command.CodeId.Value)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] SelectCodeOption codeId mismatch at slot {slotIndex} (expected={command.CodeId.Value}, actual={actualCodeId}); refusing click.");
                return false;
            }
        }

        var item = details[slotIndex];
        if (item == null || item._root == null || !item._root.activeInHierarchy)
        {
            return false;
        }

        AppButton? cardBtn = item._abyssCodeDetailView?._thumbnail?._button;
        return TryInvokeAppButton(cardBtn, $"CodeSelect.Card[{slotIndex}]");
    }

    private static bool ConfirmCodeReceive(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeSelect(out AbyssCodeSelectPopupController controller, out AbyssCodeSelectPopup popup))
        {
            return false;
        }

        if (IsCodeSelectTouchGuardActive(popup))
        {
            Plugin.Log.LogWarning("[AbyssNav] ConfirmCodeReceive refused: touch guard active.");
            return false;
        }

        if (command.CodeId.HasValue)
        {
            var viewModels = controller._model?.DetailViewModels;
            long? selectedCodeId = null;
            if (viewModels != null)
            {
                for (int i = 0; i < viewModels.Length; i++)
                {
                    var thumb = viewModels[i]?.Item1?.ThumbnailModel;
                    if (thumb != null && thumb.IsSelected)
                    {
                        selectedCodeId = thumb.MNetherCodeId;
                        break;
                    }
                }
            }

            if (selectedCodeId != command.CodeId.Value)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] ConfirmCodeReceive selected codeId mismatch (expected={command.CodeId.Value}, actual={selectedCodeId}); refusing click.");
                return false;
            }
        }

        return TryInvokeAppButton(popup._receiveButton, "CodeSelect.Receive");
    }

    private static bool RerollCodeOptions()
    {
        if (!AbyssNavHooks.TryGetActiveCodeSelect(out _, out AbyssCodeSelectPopup popup))
        {
            return false;
        }

        if (IsCodeSelectTouchGuardActive(popup))
        {
            Plugin.Log.LogWarning("[AbyssNav] RerollCodeOptions refused: touch guard active.");
            return false;
        }

        return TryInvokeAppButton(popup._rerollButton, "CodeSelect.Reroll");
    }

    private static bool DeclineCodeSelect()
    {
        if (!AbyssNavHooks.TryGetActiveCodeSelect(out _, out AbyssCodeSelectPopup popup))
        {
            return false;
        }

        if (IsCodeSelectTouchGuardActive(popup))
        {
            Plugin.Log.LogWarning("[AbyssNav] DeclineCodeSelect refused: touch guard active.");
            return false;
        }

        return TryInvokeAppButton(popup._declineButton, "CodeSelect.Decline");
    }

    private static bool SwitchReplaceTab(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController controller, out AbyssCodeListPopup popup))
        {
            return false;
        }

        if (!controller.IsReplaceMode && controller._popupType != AbyssCodeListPopupType.Replace)
        {
            return false;
        }

        if (!command.TabIndex.HasValue || command.TabIndex.Value < 0)
        {
            Plugin.Log.LogWarning($"[AbyssNav] SwitchReplaceTab invalid tabIndex={command.TabIndex}.");
            return false;
        }

        int tabIndex = command.TabIndex.Value;
        TabView? tabView = popup._tabGroupView?.GetTabView(tabIndex);
        return TryInvokeAppButton(tabView?.ToggleView?._button, $"CodeList.Tab[{tabIndex}]");
    }

    private static bool SelectReplaceThumbnail(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController controller, out AbyssCodeListPopup popup))
        {
            return false;
        }

        if (!controller.IsReplaceMode && controller._popupType != AbyssCodeListPopupType.Replace)
        {
            return false;
        }

        if (!command.TabIndex.HasValue || command.TabIndex.Value < 0)
        {
            Plugin.Log.LogWarning($"[AbyssNav] SelectReplaceThumbnail invalid tabIndex={command.TabIndex}.");
            return false;
        }

        int tabIndex = command.TabIndex.Value;
        if (popup.CurrentIndex != tabIndex ||
            popup._tabGroupView == null ||
            popup._tabGroupView.CurrentIndex != tabIndex)
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] SelectReplaceThumbnail tab out of sync (target={tabIndex}, popup={popup.CurrentIndex}, tabGroup={popup._tabGroupView?.CurrentIndex}); refusing click.");
            return false;
        }

        if (controller._modelDictionary == null ||
            !controller._modelDictionary.TryGetValue(tabIndex, out var list) ||
            list == null)
        {
            Plugin.Log.LogWarning($"[AbyssNav] SelectReplaceThumbnail model list missing for tab={tabIndex}.");
            return false;
        }

        int modelIndex = -1;
        if (command.OptionSlotIndex.HasValue)
        {
            int slot = command.OptionSlotIndex.Value;
            if (slot >= 0 && slot < list.Count)
            {
                var candidate = list[slot];
                if (candidate != null &&
                    (!command.RemoveCodeId.HasValue || candidate.MNetherCodeId == command.RemoveCodeId.Value))
                {
                    modelIndex = slot;
                }
            }
        }

        if (modelIndex < 0 && command.RemoveCodeId.HasValue)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var candidate = list[i];
                if (candidate != null &&
                    candidate.MNetherCodeId == command.RemoveCodeId.Value &&
                    candidate.IsInteractable)
                {
                    modelIndex = i;
                    break;
                }
            }
        }

        if (modelIndex < 0 || modelIndex >= list.Count)
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] SelectReplaceThumbnail target not found (tab={tabIndex}, slot={command.OptionSlotIndex}, removeCodeId={command.RemoveCodeId}).");
            return false;
        }

        var target = list[modelIndex];
        if (target == null || !target.IsInteractable)
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] SelectReplaceThumbnail target not interactable (tab={tabIndex}, idx={modelIndex}, codeId={target?.MNetherCodeId}).");
            return false;
        }

        long targetId = target.MNetherCodeId;
        if (!controller.CanSelectAsReplaceRemoveTarget(targetId))
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] SelectReplaceThumbnail CanSelectAsReplaceRemoveTarget({targetId}) returned false (tab={tabIndex}, idx={modelIndex}).");
            return false;
        }

        controller.OnClickThumbnail(modelIndex);
        Plugin.Log.LogInfo($"[AbyssNav] Invoked CodeList.SelectThumbnail(tab={tabIndex}, idx={modelIndex}, codeId={targetId}).");
        return true;
    }

    private static bool ClickReplaceOnList(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeList(out AbyssCodeListPopupController controller, out AbyssCodeListPopup popup))
        {
            return false;
        }

        if (!controller.IsReplaceMode && controller._popupType != AbyssCodeListPopupType.Replace)
        {
            return false;
        }

        if (command.CodeId.HasValue && controller._afterMNetherCodeId != command.CodeId.Value)
        {
            Plugin.Log.LogWarning(
                $"[AbyssNav] ClickReplaceOnList afterCodeId mismatch (expected={command.CodeId.Value}, actual={controller._afterMNetherCodeId}); refusing click.");
            return false;
        }

        if (command.RemoveCodeId.HasValue)
        {
            long? selectedRemoveCodeId = controller.GetSelectedThumbnailModel(popup.CurrentIndex)?.MNetherCodeId;
            if (selectedRemoveCodeId != command.RemoveCodeId.Value)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] ClickReplaceOnList selected removeCodeId mismatch (expected={command.RemoveCodeId.Value}, actual={selectedRemoveCodeId}, tab={popup.CurrentIndex}); refusing click.");
                return false;
            }
        }

        return TryInvokeAppButton(popup._replace, "CodeList.Replace");
    }

    private static bool ConfirmCodeReplace(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveCodeReplace(out AbyssCodeReplacePopupController controller, out AbyssCodeReplacePopup popup))
        {
            return false;
        }

        if (!command.RemoveCodeId.HasValue ||
            !command.CodeId.HasValue ||
            controller._beforeMNetherCodeId != command.RemoveCodeId.Value ||
            controller._afterMNetherCodeId != command.CodeId.Value)
        {
            Plugin.Log.LogError(
                $"[AbyssNav] ConfirmCodeReplace HARD VERIFICATION FAILED (expectedBefore={command.RemoveCodeId}, actualBefore={controller._beforeMNetherCodeId}, expectedAfter={command.CodeId}, actualAfter={controller._afterMNetherCodeId}); refusing click.");
            return false;
        }

        return TryInvokeAppButton(ResolveConfirmButton(popup), "CodeReplacePopup.Confirm");
    }

    private static bool BuyShopItem(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveShop(out NetherShopPopupController controller, out NetherShopPopup popup))
        {
            return false;
        }

        var contents = controller._mNetherFloorShopContentsArray;
        var panels = popup.ShopPanelViews;
        if (contents == null || panels == null)
        {
            return false;
        }

        int targetIndex = -1;
        if (command.ShopContentId.HasValue)
        {
            for (int i = 0; i < contents.Length; i++)
            {
                MNetherFloorShopContents? row = contents[i];
                if (row != null && row.id == command.ShopContentId.Value)
                {
                    targetIndex = i;
                    break;
                }
            }
        }

        if (targetIndex < 0 && command.OptionSlotIndex.HasValue && command.OptionSlotIndex.Value >= 0)
        {
            targetIndex = command.OptionSlotIndex.Value;
        }

        if (targetIndex < 0 || targetIndex >= panels.Length)
        {
            Plugin.Log.LogWarning($"[AbyssNav] BuyShopItem could not locate shopContentId={command.ShopContentId}.");
            return false;
        }

        NetherShopPanelView? panel = panels[targetIndex];
        if (panel == null)
        {
            return false;
        }

        if (panel._soldOutObject != null && panel._soldOutObject.activeInHierarchy)
        {
            return false;
        }

        return TryInvokeAppButton(panel._purchaseButton, $"ShopPopup.Buy[{targetIndex}:id={command.ShopContentId}]");
    }

    private static bool ConfirmShopPurchase()
    {
        if (!AbyssNavHooks.TryGetActiveShopConfirm(out _, out NetherShopConfirmPopup popup))
        {
            return false;
        }

        return TryInvokeAppButton(ResolveConfirmButton(popup), "ShopConfirmPopup.Confirm");
    }

    private static bool CloseShopPopup()
    {
        if (!AbyssNavHooks.TryGetActiveShop(out _, out NetherShopPopup popup))
        {
            return false;
        }

        return TryInvokeAppButton(ResolveCancelOrCloseButton(popup), "ShopPopup.Close");
    }

    private static bool CancelSkipPopup()
    {
        if (!AbyssNavHooks.TryGetActiveSkip(out _, out NetherSkipPopup popup))
        {
            return false;
        }

        return TryInvokeAppButton(ResolveCancelOrCloseButton(popup), "SkipPopup.Cancel");
    }

    private static bool ClickContinueConfirm(NetherType activeNetherType)
    {
        if (!AbyssNavHooks.TryGetActiveContinueConfirm(out var controller, out NetherContinueConfirmPopup popup) ||
            controller._netherModel?.NetherType != activeNetherType)
        {
            return false;
        }

        return TryInvokeAppButton(popup.ContinueButton, "ContinueConfirmPopup.Continue");
    }

    private static bool ClickContinueCancel()
    {
        if (!AbyssNavHooks.TryGetActiveContinueConfirm(out _, out NetherContinueConfirmPopup popup))
        {
            return false;
        }

        AppButton? btn = IsButtonClickable(popup.ReturnButton) ? popup.ReturnButton : ResolveCancelOrCloseButton(popup);
        return TryInvokeAppButton(btn, "ContinueConfirmPopup.Return");
    }

    private static bool SetBoostAndConfirm(AbyssNavCommand command, NetherType activeNetherType)
    {
        if (!AbyssNavHooks.TryGetActiveBoostConfirm(out NetherBoostConfirmPopupController controller, out NetherBoostConfirmPopup popup) ||
            controller._netherType != activeNetherType)
        {
            return false;
        }

        int requestedTickets = Math.Max(1, command.TargetTicketCount ?? 1);
        SliderView? slider = popup.ConsumptionSliderView;
        if (slider != null)
        {
            int min = slider.Min();
            int max = slider.Max();
            if (max < requestedTickets || requestedTickets < min)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] BoostConfirmPopup slider bounds [{min}..{max}] do not allow requested tickets={requestedTickets}; refusing confirm.");
                return false;
            }

            if (slider.Value != requestedTickets)
            {
                slider.UpdateViewWithNotify(requestedTickets);
            }

            if (controller._consumedCount != requestedTickets)
            {
                controller.UpdatePopupViews(popup, requestedTickets);
            }

            if (slider.Value != requestedTickets || controller._consumedCount != requestedTickets)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] BoostConfirmPopup ticket mismatch after update (slider={slider.Value}, consumed={controller._consumedCount}, requested={requestedTickets}); refusing confirm.");
                return false;
            }
        }
        else
        {
            if (controller._consumedCount != requestedTickets)
            {
                controller.UpdatePopupViews(popup, requestedTickets);
            }

            if (controller._consumedCount != requestedTickets)
            {
                Plugin.Log.LogWarning(
                    $"[AbyssNav] BoostConfirmPopup slider missing and consumed={controller._consumedCount} != requested={requestedTickets}; refusing confirm.");
                return false;
            }
        }

        AppButton? confirmBtn = ResolveConfirmButton(popup);
        return TryInvokeAppButton(confirmBtn, $"BoostConfirmPopup.Confirm(tickets={requestedTickets})");
    }

    internal static bool CanAdvanceNetherResult() => IsButtonClickable(ResolveNetherResultNext());

    private static AppButton? ResolveNetherResultNext()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!AbyssSlCoordinator.IsNetherResultScene(scene.name) ||
            GameStateObserver.ResolveTopMostPopup() != null || GameStateObserver.DetectInputBlocked())
        {
            return null;
        }

        GameObject? root = GameObject.Find("/ExploreNetherResult");
        if (root == null || root.scene != scene || root.GetComponent<Project.BattleResult.NetherResult.TopScene>() == null)
        {
            return null;
        }

        return FindChildAppButton(root.transform, "UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next");
    }

    private static bool ExecuteReturnItems(AbyssNavCommand command)
    {
        var popup = AbyssStateAndMapReader.TryGetFrontMostPopup()?.TryCast<NetherReturnItemSelectionPopup>();
        if (popup == null) return false;

        var items = AbyssStateAndMapReader.ReadReturnItems(popup, out var confirm);
        var live = AbyssNavCoordinator.PlanReturnItems(items);
        if (live.Kind != command.Kind || live.OptionSlotIndex != command.OptionSlotIndex) return false;

        if (command.Kind == AbyssNavCommandKind.ConfirmReturnItems)
        {
            return TryInvokeAppButton(confirm, "ReturnItemSelection.Send");
        }

        // Recycled cells repeat thumbnail names. Use the same data index as the game's click handler.
        if (live.OptionSlotIndex is not int index) return false;
        popup.ReturnableItemScrollViewController.OnThumbnailClicked(index);
        Plugin.Log.LogInfo($"[AbyssNav] ReturnItemSelection[{index}] {live.Reason}");
        return true;
    }

    private static bool DismissFloorEventHint(AbyssNavCommand command)
    {
        var hint = AbyssStateAndMapReader.TryGetFrontMostPopup();
        if (hint == null || hint.GetInstanceID() != command.HintInstanceId) return false;
        var close = AbyssStateAndMapReader.FindHintClose(hint);
        if (close == null || !close.interactable || GameStateObserver.DetectInputBlocked())
        {
            Plugin.Log.LogInfo($"[AbyssNav] Hint {command.HintInstanceId}: " +
                (close == null ? "popup controls changed" : "input blocked"));
            return false;
        }

        var appButton = close.TryCast<AppButton>();
        bool ready = appButton != null ? IsButtonClickable(appButton) :
            close.isActiveAndEnabled && close.IsInteractable() && close.onClick != null;
        var touch = !ready || command.HintAttempt == 2 ? FindHintTouchArea(hint) : null;
        var target = AbyssHintPolicy.ChooseTarget(ready, touch != null, command.HintAttempt);
        Plugin.Log.LogInfo($"[AbyssNav] Hint {command.HintInstanceId} attempt={command.HintAttempt} " +
            $"button={close.GetIl2CppType()?.FullName} ready={ready} touch={touch != null} target={target}");
        switch (target)
        {
            case AbyssHintTarget.TouchArea:
                return TryInvokeAppButton(touch, "AbyssHint.TouchArea");
            case AbyssHintTarget.CloseButton:
                if (appButton != null) return TryInvokeAppButton(appButton, "AbyssHint.FullScreenCloseButton");
                var click = close.onClick;
                if (click == null) return false;
                click.Invoke();
                return true;
            default:
                return false;
        }
    }

    private static AppButton? FindHintTouchArea(PopupBase hint)
    {
        if (hint.TryCast<NetherFloorEventHintBoxPopup>() == null && !hint.IsBackgroundTapDismissEnabled)
            return null;

        var events = EventSystem.current;
        var service = hint.GetComponentInParent<PopupService>();
        if (events == null || service == null || service.GetFrontMostPopup()?.Pointer != hint.Pointer)
            return null;

        var touch = FindChildAppButton(service._normalPopupRoot, "TouchArea");
        if (touch == null || !IsButtonClickable(touch)) return null;

        // Only use the shared area when it actually receives the tap above the map.
        var pointer = new PointerEventData(events) { position = new Vector2(Screen.width * 0.5f, Screen.height * 0.4f) };
        var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
        events.RaycastAll(pointer, hits);
        return hits.Count > 0 && hits[0].gameObject == touch.gameObject ? touch : null;
    }

    private static bool DismissInfoPopup()
    {
        if (AbyssNavHooks.TryGetActiveCodeReplaceComplete(out _, out AbyssCodeReplaceCompletePopup replaceComplete))
        {
            return TryDismissPopup(replaceComplete, "AbyssCodeReplaceCompletePopup");
        }

        if (AbyssNavHooks.TryGetActiveCodeLevelUp(out _, out AbyssCodeLevelUpPopup levelUp))
        {
            return TryDismissPopup(levelUp, "AbyssCodeLevelUpPopup");
        }

        if (AbyssNavHooks.TryGetActiveCodeReceived(out _, out AbyssCodeReceivedPopup codeReceived))
        {
            return TryDismissPopup(codeReceived, "AbyssCodeReceivedPopup");
        }

        if (AbyssNavHooks.TryGetActiveHintBox(out _, out HintBoxPopup hintBox))
        {
            return TryDismissPopup(hintBox, "HintBoxPopup");
        }

        if (AbyssNavHooks.TryGetActiveContentAcquired(out _, out NetherContentAcquiredPopup acquired))
        {
            return TryDismissPopup(acquired, "NetherContentAcquiredPopup");
        }

        return false;
    }

    private static bool TryDismissPopup(PopupBase popup, string label)
    {
        AppButton? fullScreenClose = FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton");
        if (IsButtonClickable(fullScreenClose))
        {
            return TryInvokeAppButton(fullScreenClose, $"{label}.FullScreenCloseButton");
        }

        AppButton? cancelOrClose = ResolveCancelOrCloseButton(popup);
        if (IsButtonClickable(cancelOrClose))
        {
            return TryInvokeAppButton(cancelOrClose, $"{label}.Close");
        }

        bool isUnsafeConfirmFallback =
            popup.TryCast<NormalRecommendPopup>() != null ||
            popup.TryCast<SkinRecommendPopup>() != null ||
            popup.TryCast<RecommendInfoPopup>() != null ||
            popup.TryCast<ErrorPopup>() != null ||
            popup.TryCast<WafCaptchaPopup>() != null ||
            popup.TryCast<ExitPopup>() != null ||
            popup.TryCast<NetherErosionCautionPopup>() != null ||
            popup.TryCast<NetherInsuranceApplicationConfirmPopup>() != null ||
            popup.TryCast<RetreatPopup>() != null ||
            popup.TryCast<UsePurchasePointPopup>() != null;
        if (isUnsafeConfirmFallback)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Refused Confirm fallback for protected popup {label}.");
            return false;
        }

        AppButton? confirm = ResolveConfirmButton(popup);
        if (IsButtonClickable(confirm))
        {
            return TryInvokeAppButton(confirm, $"{label}.Confirm");
        }

        return false;
    }

    private static int ResolveEventPartIndex(NetherEventPopupController controller, long? partId, int? slotIndex)
    {
        var choices = controller._currentEventChoices;
        if (choices != null && choices.Length > 0)
        {
            if (partId.HasValue && partId.Value > 0)
            {
                for (int i = 0; i < choices.Length; i++)
                {
                    var choice = choices[i];
                    MNetherFloorEventParts? master = choice?.Master;
                    if (master != null && master.id == partId.Value)
                    {
                        return i;
                    }
                }
            }

            if (slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < choices.Length)
            {
                return slotIndex.Value;
            }
        }

        var parts = controller._mNetherEventPartsArray;
        if (parts != null && parts.Length > 0)
        {
            if (partId.HasValue && partId.Value > 0)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i] != null && parts[i].id == partId.Value)
                    {
                        return i;
                    }
                }
            }

            if (slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < parts.Length)
            {
                return slotIndex.Value;
            }
        }

        return slotIndex ?? -1;
    }

    private static AppButton? ResolveConfirmButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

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

    private static AppButton? ResolveCancelOrCloseButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        AppButton? direct = popup.GetCancelButton();
        if (direct != null)
        {
            return direct;
        }

        PopupBaseButtonGroup? group = popup._baseButtonGroup ?? popup.GetComponent<PopupBaseButtonGroup>();
        if (group != null)
        {
            if (group._cancelButton != null && IsButtonClickable(group._cancelButton._button))
            {
                return group._cancelButton._button;
            }

            if (group._closeButton != null && IsButtonClickable(group._closeButton._button))
            {
                return group._closeButton._button;
            }

            if (group._outerAreaButton != null && IsButtonClickable(group._outerAreaButton._button))
            {
                return group._outerAreaButton._button;
            }
        }

        return FindChildAppButton(popup.transform, "Box/Popup_Close");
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

    private static bool IsCodeSelectTouchGuardActive(AbyssCodeSelectPopup popup)
    {
        try
        {
            return popup._touchGuardRoot != null && popup._touchGuardRoot.activeInHierarchy;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsButtonClickable(AppButton? button)
    {
        try
        {
            return button != null &&
                   button.Pointer != IntPtr.Zero &&
                   button.gameObject != null &&
                   button.gameObject.activeInHierarchy &&
                   button.interactable &&
                   button.IsInteractable() &&
                   (!button.HasRaycastReceiver || button.RaycastActiveSelf);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryInvokeAppButton(AppButton? button, string label)
    {
        if (!IsButtonClickable(button) || button == null)
        {
            return false;
        }

        try
        {
            if (button.onClick != null)
            {
                button.onClick.Invoke();
                Plugin.Log.LogInfo($"[AbyssNav] Invoked {label} ({button.gameObject.name}) via onClick.");
                return true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] onClick.Invoke failed for {label}: {ex.Message}; trying ExecuteEvents.");
        }

        EventSystem? eventSystem = EventSystem.current;
        if (eventSystem == null || button.gameObject == null)
        {
            return false;
        }

        GameObject target = button.gameObject;
        Vector2 screenPos = Vector2.zero;
        var rectTransform = target.GetComponent<RectTransform>();
        if (rectTransform != null)
        {
            var canvas = target.GetComponentInParent<Canvas>();
            Camera? cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            screenPos = RectTransformUtility.WorldToScreenPoint(cam, rectTransform.position);
        }

        var pointerData = new PointerEventData(eventSystem)
        {
            button = PointerEventData.InputButton.Left,
            position = screenPos,
            pressPosition = screenPos,
            clickCount = 1
        };

        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerClickHandler);

        Plugin.Log.LogInfo($"[AbyssNav] Clicked {label} ({target.name}) via ExecuteEvents.");
        return true;
    }

    private static bool TryParseNodeKey(string? nodeKey, out int floorLevel, out long mapFloorId)
    {
        floorLevel = 0;
        mapFloorId = 0;
        if (string.IsNullOrWhiteSpace(nodeKey))
        {
            return false;
        }

        int sep = nodeKey.IndexOf(':');
        if (sep <= 0 || sep >= nodeKey.Length - 1)
        {
            return false;
        }

        return int.TryParse(nodeKey.Substring(0, sep), out floorLevel) &&
               long.TryParse(nodeKey.Substring(sep + 1), out mapFloorId) &&
               mapFloorId > 0;
    }
}
