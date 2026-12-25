using System;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using Project;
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
using Project.Outgame.UIParts;
using UnityEngine;
using UnityEngine.EventSystems;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssActionExecutor
{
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
                AbyssNavCommandKind.SelectRecoveryChoice => SelectRecoveryOption(command),
                AbyssNavCommandKind.SelectEventOption => SelectEventOption(command),
                AbyssNavCommandKind.SelectTreasureOption => SelectTreasureOption(command),
                AbyssNavCommandKind.SelectCodeOption => SelectCodeOption(command),
                AbyssNavCommandKind.BuyShopItem => BuyShopItem(command),
                AbyssNavCommandKind.ConfirmShopPurchase => ConfirmShopPurchase(),
                AbyssNavCommandKind.CloseShop => CloseShopPopup(),
                AbyssNavCommandKind.CancelSkipPopup => CancelSkipPopup(),
                AbyssNavCommandKind.ConfirmContinue => ClickContinueConfirm(),
                AbyssNavCommandKind.CancelContinue => ClickContinueCancel(),
                AbyssNavCommandKind.ConfirmBoost => SetBoostAndConfirm(command),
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
        if (!AbyssNavHooks.TryGetActiveCodeSelect(out _, out AbyssCodeSelectPopup popup))
        {
            return false;
        }

        int slotIndex = command.OptionSlotIndex ?? -1;
        var details = popup._abyssCodeDetailViews;
        if (details == null || slotIndex < 0 || slotIndex >= details.Length)
        {
            return false;
        }

        var item = details[slotIndex];
        if (item == null || item._root == null || !item._root.activeInHierarchy)
        {
            return false;
        }

        AppButton? cardBtn = item._root.GetComponent<AppButton>() ?? item._root.GetComponentInChildren<AppButton>(false);
        if (cardBtn != null && IsButtonClickable(cardBtn))
        {
            if (TryInvokeAppButton(cardBtn, $"CodeSelect.Card[{slotIndex}]"))
            {
                if (IsButtonClickable(popup._receiveButton))
                {
                    return TryInvokeAppButton(popup._receiveButton, "CodeSelect.Receive");
                }

                return true;
            }
        }

        return false;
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

    private static bool ClickContinueConfirm()
    {
        if (!AbyssNavHooks.TryGetActiveContinueConfirm(out _, out NetherContinueConfirmPopup popup))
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

    private static bool SetBoostAndConfirm(AbyssNavCommand command)
    {
        if (!AbyssNavHooks.TryGetActiveBoostConfirm(out NetherBoostConfirmPopupController controller, out NetherBoostConfirmPopup popup))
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

    private static bool DismissInfoPopup()
    {
        if (AbyssNavHooks.TryGetActiveCodeReceived(out _, out AbyssCodeReceivedPopup codeReceived))
        {
            return TryDismissPopup(codeReceived, "AbyssCodeReceivedPopup");
        }

        if (AbyssNavHooks.TryGetActiveFloorEventHintBox(out _, out NetherFloorEventHintBoxPopup floorHint))
        {
            return TryDismissPopup(floorHint, "NetherFloorEventHintBoxPopup");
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

    private static bool IsButtonClickable(AppButton? button)
    {
        try
        {
            return button != null &&
                   button.Pointer != IntPtr.Zero &&
                   button.gameObject != null &&
                   button.gameObject.activeInHierarchy &&
                   button.interactable;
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
