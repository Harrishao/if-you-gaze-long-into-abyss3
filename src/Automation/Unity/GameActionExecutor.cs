using System;
using EnhancedUI.EnhancedScroller;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Project;
using Project.BattleResult;
using Project.Common.Scroller;
using Project.Disaster;
using Project.Disaster.Top;
using Project.Home;
using Project.Home.AI;
using Project.Home.Mission;
using Project.IdleExploration;
using Project.LoginAnnouncement;
using Project.MainStory.ExplorationQuestDetail;
using Project.Master;
using Project.Notice;
using Project.Outgame;
using Project.Outgame.ChallengeCountRecoveryPopup;
using Project.Outgame.Event.BonusQuest;
using Project.Outgame.UIParts;
using Project.PresentBox;
using Project.RecommendInfoPopup;
using Project.Shop.PaymentShop;
using Project.Shop.Recommend;
using Project.UnionRequest;
using Project.WafCaptcha;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Automation.Unity;

public static class GameActionExecutor
{
    public static bool Execute(AutomationAction action)
    {
        try
        {
            return action.Kind switch
            {
                AutomationActionKind.None => true,
                AutomationActionKind.ClickFooterHome => ClickFooterHome(),
                AutomationActionKind.ClickFooterQuestSelect => ClickFooterQuestSelect(),
                AutomationActionKind.ClickHeaderBack => ClickHeaderBack(),
                AutomationActionKind.ClickHeaderAddGold => ClickHeaderAddGold(),
                AutomationActionKind.ClickShopTopPaymentEntry => ClickShopTopPaymentEntry(),
                AutomationActionKind.ClickPaymentSubTab => ClickPaymentSubTab(action.TargetIndex),
                AutomationActionKind.ClickPaymentFreeItem => ClickPaymentFreeItem(action.TargetIndex),
                AutomationActionKind.ClickHomeMissionButton => ClickHomeMissionButton(),
                AutomationActionKind.ClickMissionBulkReceive => ClickMissionBulkReceive(),
                AutomationActionKind.ClickHomePresentBoxButton => ClickHomePresentBoxButton(),
                AutomationActionKind.ClickPresentBoxTab => ClickPresentBoxTab(action.TargetIndex),
                AutomationActionKind.ClickPresentBoxBatchReceive => ClickPresentBoxBatchReceive(),
                AutomationActionKind.ClickIdleRewardsBox => ClickIdleRewardsBox(),
                AutomationActionKind.TriggerHomeGift => TriggerHomeGift(action),
                AutomationActionKind.ClickQuestSelectUnionRequest => ClickQuestSelectUnionRequest(),
                AutomationActionKind.ClickQuestSelectDisaster => ClickQuestSelectDisaster(),
                AutomationActionKind.ClickUnionTowerChallenge => ClickUnionTowerChallenge(action.TargetIndex),
                AutomationActionKind.ClickDisasterSlot => ClickDisasterSlot(action.TargetIndex),
                AutomationActionKind.ClickTopPopupClose => ClickTopPopupClose(),
                AutomationActionKind.ClickTopPopupConfirm => ClickTopPopupConfirm(),
                AutomationActionKind.ClickTopPopupCancel => ClickTopPopupCancel(),
                AutomationActionKind.ClickTopPopupSkip => ClickTopPopupSkip(),
                AutomationActionKind.ClickTopPopupSkipMax => ClickTopPopupSkipMax(),
                AutomationActionKind.ClickTopPopupPagerRight => ClickTopPopupPagerRight(),
                AutomationActionKind.ClickTopPopupLoginSkip => ClickTopPopupLoginSkip(),
                AutomationActionKind.ClickRecommendPopupClose => ClickRecommendPopupClose(),
                AutomationActionKind.ClickErrorPopupRetry => ClickErrorPopupRetry(),
                AutomationActionKind.ClickDisasterResultNext => ClickDisasterResultNext(),
                AutomationActionKind.ClickFooterExploration => ClickFooterExploration(),
                AutomationActionKind.ClickIdleExplorationEncounterEntry => ClickIdleExplorationEncounterEntry(),
                AutomationActionKind.ScrollEncounterQuestIntoView => ScrollEncounterQuestIntoView(action.TargetIndex),
                AutomationActionKind.ClickEncounterQuestChallenge => ClickEncounterQuestChallenge(action.TargetIndex),
                AutomationActionKind.ClickExplorationResultNext => ClickExplorationResultNext(),
                _ => false
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[Automation] Action {action.Kind} failed: {ex}");
            return false;
        }
    }

    private static bool ClickFooterHome()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._homeButton == null)
        {
            return false;
        }

        return TryClickAppButton(footer._homeButton.Button, "Footer.Home");
    }

    internal static bool ClickFooterQuestSelect()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._questButton == null)
        {
            return false;
        }

        return TryClickAppButton(footer._questButton.Button, "Footer.QuestSelect");
    }

    internal static bool ClickHeaderBack()
    {
        AppButton? backBtn = GameStateObserver.FindGlobalBackButton();
        return TryClickAppButton(backBtn, "Header.Back");
    }

    private static bool ClickHeaderAddGold()
    {
        AppButton? addBtn = GameStateObserver.FindHeaderAddGoldButton();
        return TryClickAppButton(addBtn, "Header.AddGold");
    }

    private static bool ClickShopTopPaymentEntry()
    {
        var ctrl = GameStateObserver.FindInScene<Project.Shop.ShopTop.SubViewController>("Shop");
        AppButton? btn = ctrl != null && ctrl._paymentShopButton != null ? ctrl._paymentShopButton._button : null;
        return TryClickAppButton(btn, "ShopTop.PaymentEntry");
    }

    private static bool ClickPaymentSubTab(int index)
    {
        if (index < 0)
        {
            return false;
        }

        var subScene = GameStateObserver.FindInScene<Project.Shop.PaymentShop.SubScene>("Shop");
        var listCtrl = subScene != null && subScene._viewController != null
            ? subScene._viewController._paymentItemListViewController
            : null;
        var tabList = listCtrl != null &&
                      listCtrl._subTabGroup != null &&
                      listCtrl._subTabGroup._tabGroup != null
            ? listCtrl._subTabGroup._tabGroup._tabViewList
            : null;

        if (tabList == null || index >= tabList.Count)
        {
            return false;
        }

        TabView? tabView = tabList[index];
        AppButton? btn = tabView != null && tabView._toggleView != null ? tabView._toggleView._button : null;
        return TryClickAppButton(btn, $"PaymentShop.SubTab[{index}]");
    }

    private static bool ClickPaymentFreeItem(int index)
    {
        if (index < 0)
        {
            return false;
        }

        var subScene = GameStateObserver.FindInScene<Project.Shop.PaymentShop.SubScene>("Shop");
        var listCtrl = subScene != null && subScene._viewController != null
            ? subScene._viewController._paymentItemListViewController
            : null;
        PaymentItemScrollViewService? scroller = GameStateObserver.ResolveActivePaymentScroller(listCtrl);
        if (scroller == null || scroller._viewModels == null || index >= scroller._viewModels.Count)
        {
            return false;
        }

        IPaymentItemContentViewModel? vm = scroller._viewModels[index];
        if (vm == null ||
            !GameStateObserver.TryReadPaymentViewModelInfo(
                vm,
                out long masterId,
                out _,
                out bool isFree,
                out int cost,
                out bool isRemainingStock) ||
            !isFree ||
            cost != 0 ||
            !isRemainingStock)
        {
            Plugin.Log.LogWarning($"[Automation] Refused to click PaymentShop item #{index} because free-item guard failed.");
            return false;
        }

        var views = scroller.GetComponentsInChildren<PaymentItemContentView>(includeInactive: false);
        if (views == null)
        {
            return false;
        }

        for (int i = 0; i < views.Count; i++)
        {
            PaymentItemContentView? contentView = views[i];
            if (contentView == null || contentView.gameObject == null || !contentView.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (contentView._index != index)
            {
                continue;
            }

            bool soldOut = contentView._soldOutObject != null && contentView._soldOutObject.activeInHierarchy;
            bool purchased = contentView._purchasedObject != null && contentView._purchasedObject.activeInHierarchy;
            if (soldOut || purchased)
            {
                Plugin.Log.LogWarning($"[Automation] Refused to click PaymentShop item #{index} (Id={masterId}) because SoldOut/Purchased is active.");
                return false;
            }

            return TryClickAppButton(contentView._button, $"PaymentShop.FreeItem[{index}]");
        }

        return false;
    }

    private static bool ClickHomeMissionButton()
    {
        var ctrl = GameStateObserver.FindInScene<Project.Home.ButtonViewController>("Home");
        AppButton? btn = ctrl != null && ctrl._buttonView != null && ctrl._buttonView._mission != null
            ? ctrl._buttonView._mission._button
            : null;
        if (btn == null)
        {
            var go = GameObject.Find("Home/UICanvas/RootUI/Home/ButtonGroup/Button_Mission");
            btn = go != null ? go.GetComponent<AppButton>() : null;
        }

        return TryClickAppButton(btn, "Home.MissionButton");
    }

    private static bool ClickMissionBulkReceive()
    {
        var vc = GameStateObserver.FindInScene<Project.Home.Mission.MissionViewController>("Home");
        return vc != null && TryClickAppButton(vc._allReceive, "Mission.BulkReceive");
    }

    private static bool ClickHomePresentBoxButton()
    {
        var ctrl = GameStateObserver.FindInScene<Project.Home.ButtonViewController>("Home");
        AppButton? btn = ctrl != null && ctrl._buttonView != null && ctrl._buttonView._presentBox != null
            ? ctrl._buttonView._presentBox._button
            : null;
        if (btn == null)
        {
            var go = GameObject.Find("Home/UICanvas/RootUI/Home/ButtonGroup/Button_PresentBox");
            btn = go != null ? go.GetComponent<AppButton>() : null;
        }

        return TryClickAppButton(btn, "Home.PresentBoxButton");
    }

    private static bool ClickPresentBoxTab(int index)
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        PresentBoxPopup? pb = popup != null ? popup.TryCast<PresentBoxPopup>() : null;
        var tabList = pb != null &&
                      pb._popupView != null &&
                      pb._popupView._tabGroupView != null
            ? pb._popupView._tabGroupView._tabViewList
            : null;

        if (tabList == null || index < 0 || index >= tabList.Count)
        {
            return false;
        }

        TabView? tabView = tabList[index];
        AppButton? btn = tabView != null && tabView._toggleView != null ? tabView._toggleView._button : null;
        return TryClickAppButton(btn, $"PresentBox.Tab[{index}]");
    }

    private static bool ClickPresentBoxBatchReceive()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        PresentBoxPopup? pb = popup != null ? popup.TryCast<PresentBoxPopup>() : null;
        AppButton? btn = pb != null && pb._popupView != null ? pb._popupView._reciveButton : null;
        return TryClickAppButton(btn, "PresentBox.BatchReceive");
    }

    private static bool ClickIdleRewardsBox()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null || footer._explorationRewardsView == null)
        {
            return false;
        }

        return TryClickAppButton(footer._explorationRewardsView._rewardsBoxButton, "Footer.RewardsBox");
    }

    private static bool TriggerHomeGift(AutomationAction action)
    {
        if (!action.TargetIsFixedCharacter)
        {
            Plugin.Log.LogWarning($"[Automation] Refused to trigger non-fixed Home character gift (CharaId={action.TargetCharacterId}, VisitorId={action.TargetVisitorId}).");
            return false;
        }

        var liveFixed = GameStateObserver.CollectLiveFixedHomeCharacters();
        for (int i = 0; i < liveFixed.Count; i++)
        {
            HomeFixedCharacterViewController fc = liveFixed[i];
            HomeFixedCharacterModel? model = fc.Model;
            if (model == null ||
                model.MCharacterId != action.TargetCharacterId ||
                model.MVisitorId != action.TargetVisitorId ||
                !model.HasEvent)
            {
                continue;
            }

            if (model.HomeEventType != HomeEventType.DailyNormal)
            {
                Plugin.Log.LogWarning($"[Automation] Refused to trigger HomeFixedCharacter with unsafe EventType={model.HomeEventType} (CharaId={model.MCharacterId}, VisitorId={model.MVisitorId}).");
                return false;
            }

            if (GameStateObserver.HasStoryEventBubbleMarker(fc))
            {
                Plugin.Log.LogWarning($"[Automation] Refused to trigger HomeFixedCharacter due to story EVENT bubble guard (CharaId={model.MCharacterId}, VisitorId={model.MVisitorId}).");
                return false;
            }

            Plugin.Log.LogInfo($"[Automation] Triggering HomeFixedCharacter {model.HomeEventType} (CharaId={model.MCharacterId}, VisitorId={model.MVisitorId})");
            fc.OpenDailyEventPopup(model);
            return true;
        }

        return false;
    }

    private static bool ClickQuestSelectUnionRequest()
    {
        var ctrl = GameStateObserver.FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        var btn = ctrl != null ? GameStateObserver.ResolveActiveUnionQuestButton(ctrl) : null;
        AppButton? appBtn = btn != null && btn._lockableButton != null ? btn._lockableButton._normalButton : null;
        return TryClickAppButton(appBtn, "QuestSelect.UnionRequest");
    }

    private static bool ClickQuestSelectDisaster()
    {
        var ctrl = GameStateObserver.FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        AppButton? appBtn = ctrl != null && ctrl._disasterButton != null && ctrl._disasterButton._lockableButton != null
            ? ctrl._disasterButton._lockableButton._normalButton
            : null;
        return TryClickAppButton(appBtn, "QuestSelect.Disaster");
    }

    private static bool ClickUnionTowerChallenge(int index)
    {
        var ctrl = GameStateObserver.FindInScene<Project.UnionRequest.Top.SubViewController>("UnionRequest");
        if (ctrl == null || ctrl._unionContentViews == null || index < 0 || index >= ctrl._unionContentViews.Length)
        {
            return false;
        }

        UnionRequestContentView? view = ctrl._unionContentViews[index];
        return view != null && TryClickAppButton(view._challengeButton, $"UnionRequest.Challenge[{index}]");
    }

    private static bool ClickDisasterSlot(int index)
    {
        var ctrl = GameStateObserver.FindInScene<Project.Disaster.Top.SubViewController>("DisasterTop");
        if (ctrl == null || ctrl._disasterThumbnails == null || ctrl._disasterInfoModel?.SlotModels == null)
        {
            return false;
        }

        if (index < 0 || index >= ctrl._disasterThumbnails.Length || index >= ctrl._disasterInfoModel.SlotModels.Length)
        {
            return false;
        }

        DisasterSlotModel? slotModel = ctrl._disasterInfoModel.SlotModels[index];
        DisasterThumbnail? thumb = ctrl._disasterThumbnails[index];
        if (slotModel == null || thumb == null)
        {
            return false;
        }

        // 避让大灾
        if (!slotModel.IsDisasterSet ||
            slotModel.IsSpecialBoss ||
            (thumb._specialLvTextRoot != null && thumb._specialLvTextRoot.activeInHierarchy))
        {
            Plugin.Log.LogWarning($"[Automation] Refused to click Disaster slot #{index} because SpecialBoss guard triggered.");
            return false;
        }

        return TryClickAppButton(thumb._mainButton, $"DisasterTop.Slot[{index}]");
    }

    public static bool ExecuteGlobalGuardAction(GlobalPopupActionKind kind)
    {
        try
        {
            return kind switch
            {
                GlobalPopupActionKind.None => true,
                GlobalPopupActionKind.ClickErrorPopupRetry => ClickErrorPopupRetry(),
                GlobalPopupActionKind.ClickRecommendPopupClose => ClickRecommendPopupClose(),
                GlobalPopupActionKind.ClickTopPopupClose => ClickTopPopupClose(),
                GlobalPopupActionKind.ClickTopPopupCancel => ClickTopPopupCancel(),
                GlobalPopupActionKind.ClickTopPopupPagerRight => ClickTopPopupPagerRight(),
                GlobalPopupActionKind.ClickTopPopupLoginSkip => ClickTopPopupLoginSkip(),
                GlobalPopupActionKind.ClickSoundCautionConfirm => ClickSoundCautionConfirm(),
                GlobalPopupActionKind.ClickTitleMovieSkip => ClickTitleMovieSkip(),
                GlobalPopupActionKind.ClickTitleStart => ClickTitleStart(),
                _ => false
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[GlobalPopupGuard] Action {kind} failed: {ex}");
            return false;
        }
    }

    private static bool ClickRecommendPopupClose()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null || popup.IsClosing)
        {
            return false;
        }

        AppButton? closeBtn = GameStateObserver.ResolveRecommendCloseButton(popup);
        if (closeBtn == null)
        {
            Plugin.Log.LogWarning("[GlobalPopupGuard] Recommend close button not ready; refusing Confirm/Buy fallback.");
            return false;
        }

        return TryClickAppButton(closeBtn, "RecommendPopup.Close");
    }

    private static bool ClickErrorPopupRetry()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        ErrorPopup? errorPopup = popup != null && !popup.IsClosing ? popup.TryCast<ErrorPopup>() : null;
        if (errorPopup == null)
        {
            return false;
        }

        GameStateObserver.ReadErrorPopupTexts(
            errorPopup,
            out string? liveTitle,
            out string? liveBody,
            out string? confirmText,
            out bool cancelClickable,
            out ErrorPopupHookMetadata? meta);

        if (!ExceptionPopupClassifier.IsErrorConfirmSafeToRetry(
                confirmText,
                liveTitle,
                liveBody,
                meta?.OriginalTitle,
                meta?.OriginalMessage,
                meta,
                cancelClickable))
        {
            Plugin.Log.LogWarning($"[GlobalPopupGuard] Refused to click ErrorPopup confirm because live safety re-check failed (confirm='{confirmText}').");
            return false;
        }

        AppButton? confirmBtn = GameStateObserver.ResolvePopupConfirmButton(errorPopup);
        return TryClickAppButton(confirmBtn, "ErrorPopup.Retry");
    }

    private static bool ClickSoundCautionConfirm()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        SoundCautionPopup? soundCaution = popup != null && !popup.IsClosing ? popup.TryCast<SoundCautionPopup>() : null;
        if (soundCaution == null)
        {
            return false;
        }

        AppButton? confirmBtn = GameStateObserver.ResolveSoundCautionConfirmButton(soundCaution);
        if (confirmBtn == null)
        {
            Plugin.Log.LogWarning("[GlobalPopupGuard] SoundCautionPopup confirm button not ready; refusing Option/Cancel fallback.");
            return false;
        }

        return TryClickAppButton(confirmBtn, "SoundCautionPopup.Confirm");
    }

    private static bool ClickTitleMovieSkip()
    {
        if (GameStateObserver.ResolveTopMostPopup() != null || GameStateObserver.DetectInputBlocked())
        {
            return false;
        }

        Project.Title.TopScene? titleScene = GameStateObserver.ResolveTitleTopScene();
        Project.Title.TopView? titleView = GameStateObserver.ResolveTitleTopView(titleScene);
        if (titleScene == null ||
            titleView == null ||
            titleScene._isChangingToHomeScene ||
            GameStateObserver.IsTitleMaintenanceActive(titleScene) ||
            GameStateObserver.IsTitleSplashActive(titleView))
        {
            return false;
        }

        AppButton? skipBtn = GameStateObserver.ResolveTitleMovieSkipButton(titleView);
        return TryClickAppButton(skipBtn, "Title.MovieSkip");
    }

    private static bool ClickTitleStart()
    {
        if (GameStateObserver.ResolveTopMostPopup() != null || GameStateObserver.DetectInputBlocked())
        {
            return false;
        }

        Project.Title.TopScene? titleScene = GameStateObserver.ResolveTitleTopScene();
        Project.Title.TopView? titleView = GameStateObserver.ResolveTitleTopView(titleScene);
        if (titleScene == null ||
            titleView == null ||
            titleScene._isChangingToHomeScene ||
            GameStateObserver.IsTitleMaintenanceActive(titleScene) ||
            GameStateObserver.IsTitleSplashActive(titleView) ||
            GameStateObserver.IsTitleMovieRootActive(titleView) ||
            GameStateObserver.IsButtonClickable(GameStateObserver.ResolveTitleMovieSkipButton(titleView)) ||
            !titleView._movieComplete)
        {
            return false;
        }

        AppButton? startBtn = GameStateObserver.ResolveTitleStartButton(titleView);
        return TryClickAppButton(startBtn, "Title.TouchArea");
    }

    internal static bool ClickTopPopupClose()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null)
        {
            return false;
        }

        var rewardPopup = popup.TryCast<RewardPopup>();
        if (rewardPopup != null)
        {
            return TryClickAppButton(rewardPopup._button, "RewardPopup.FullScreenButton");
        }

        var skipRewardPopup = popup.TryCast<SkipRewardPopup>();
        if (skipRewardPopup != null)
        {
            return TryClickAppButton(skipRewardPopup._button, "SkipRewardPopup.FullScreenButton");
        }

        var imageBanner = popup.TryCast<ImageBannerPopup>();
        if (imageBanner != null)
        {
            AppButton? bannerCloseBtn = imageBanner._closeButtonObject != null
                ? (imageBanner._closeButtonObject.GetComponent<AppButton>() ??
                   imageBanner._closeButtonObject.GetComponentInChildren<AppButton>(false))
                : null;
            bannerCloseBtn ??= GameStateObserver.FindChildAppButton(popup.transform, "Content/Button_Close");
            if (TryClickAppButton(bannerCloseBtn, "ImageBannerPopup.Close"))
            {
                return true;
            }
        }

        var loginBonus = popup.TryCast<LoginBonusPopup>();
        if (loginBonus != null)
        {
            AppButton? touchBtn = loginBonus._nextFullScreenTouchArea != null
                ? (loginBonus._nextFullScreenTouchArea.GetComponent<AppButton>() ??
                   loginBonus._nextFullScreenTouchArea.GetComponentInChildren<AppButton>(false))
                : null;
            if (TryClickAppButton(touchBtn, "LoginBonusPopup.NextTouchArea"))
            {
                return true;
            }

            if (TryClickAppButton(loginBonus._skipButton, "LoginBonusPopup.SkipFallback"))
            {
                return true;
            }
        }

        var singleNote = popup.TryCast<PresentBoxSingleNotePopup>();
        if (singleNote != null && singleNote._view != null &&
            TryClickAppButton(singleNote._view._closeButton, "PresentBoxSingleNote.Close"))
        {
            return true;
        }

        var areaClear = popup.TryCast<ExplorationAreaClearPopup>();
        if (areaClear != null &&
            TryClickAppButton(areaClear._closeButton, "ExplorationAreaClearPopup.Close"))
        {
            return true;
        }

        var eventBonus = popup.TryCast<EventBonusQuestPopup>();
        if (eventBonus != null && TryClickAppButton(eventBonus._skipButton, "EventBonusQuestPopup.Skip"))
        {
            return true;
        }

        bool isUnsafeConfirmFallback = popup.TryCast<ExpiresSoonLimitedItemPopup>() != null ||
                                       popup.TryCast<UsePurchasePointPopup>() != null ||
                                       popup.TryCast<StaminaRecoveryJemConfirmPopup>() != null ||
                                       popup.TryCast<Project.MainStory.StaminaRecovery.StaminaRecoveryPopup>() != null ||
                                       popup.TryCast<ChallengeCountRecoveryPopup>() != null ||
                                       popup.TryCast<PaymentConfirmPopup>() != null ||
                                       popup.TryCast<ConfirmButtonTwoPopup>() != null ||
                                       popup.TryCast<NormalRecommendPopup>() != null ||
                                       popup.TryCast<SkinRecommendPopup>() != null ||
                                       popup.TryCast<RecommendInfoPopup>() != null ||
                                       popup.TryCast<ErrorPopup>() != null ||
                                       popup.TryCast<WafCaptchaPopup>() != null ||
                                       popup.TryCast<BattleSessionConfirmPopup>() != null ||
                                       popup.TryCast<ExitPopup>() != null ||
                                       popup.TryCast<Project.Equipment.ConfirmMaxEquipmentPopup>() != null ||
                                       popup.TryCast<Project.Equipment.ConfirmAutoDisassemblyPopup>() != null;

        var closeAppBtn = GameStateObserver.FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton");
        if (TryClickAppButton(closeAppBtn, "Popup.FullScreenCloseButton"))
        {
            return true;
        }

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if (buttonGroup._closeButton != null && TryClickAppButton(buttonGroup._closeButton._button, "Popup.CloseButton"))
            {
                return true;
            }

            if (buttonGroup._cancelButton != null && TryClickAppButton(buttonGroup._cancelButton._button, "Popup.CancelButton"))
            {
                return true;
            }

            if (buttonGroup._outerAreaButton != null && TryClickAppButton(buttonGroup._outerAreaButton._button, "Popup.OuterAreaButton"))
            {
                return true;
            }
        }

        var boxCloseBtn = GameStateObserver.FindChildAppButton(popup.transform, "Box/Popup_Close");
        if (TryClickAppButton(boxCloseBtn, "Popup.BoxClose"))
        {
            return true;
        }

        if (!isUnsafeConfirmFallback)
        {
            AppButton? confirmFallback = GameStateObserver.ResolvePopupConfirmButton(popup);
            if (TryClickAppButton(confirmFallback, "Popup.ConfirmCloseFallback"))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ClickTopPopupConfirm()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup != null)
        {
            var payConfirm = popup.TryCast<PaymentConfirmPopup>();
            if (payConfirm != null && !GameStateObserver.IsPaymentConfirmPopupSafeFree(payConfirm))
            {
                Plugin.Log.LogWarning("[Automation] Refused to confirm PaymentConfirmPopup because IsFree/Cost==0 guard failed.");
                return false;
            }

            if (popup.TryCast<UsePurchasePointPopup>() != null ||
                popup.TryCast<StaminaRecoveryJemConfirmPopup>() != null ||
                popup.TryCast<Project.MainStory.StaminaRecovery.StaminaRecoveryPopup>() != null ||
                popup.TryCast<ChallengeCountRecoveryPopup>() != null)
            {
                Plugin.Log.LogWarning("[Automation] Refused to confirm purchase/recovery confirmation popup to avoid spending currency.");
                return false;
            }

            if (popup.TryCast<NormalRecommendPopup>() != null ||
                popup.TryCast<SkinRecommendPopup>() != null ||
                popup.TryCast<RecommendInfoPopup>() != null ||
                popup.TryCast<ErrorPopup>() != null ||
                popup.TryCast<WafCaptchaPopup>() != null ||
                popup.TryCast<BattleSessionConfirmPopup>() != null ||
                popup.TryCast<ExitPopup>() != null)
            {
                Plugin.Log.LogWarning("[Automation] Refused to confirm protected system/recommend popup.");
                return false;
            }

            if (popup.TryCast<Project.Equipment.ConfirmMaxEquipmentPopup>() != null ||
                popup.TryCast<Project.Equipment.ConfirmAutoDisassemblyPopup>() != null)
            {
                Plugin.Log.LogWarning("[Automation] Refused to confirm equipment disassembly/max confirmation popup.");
                return false;
            }
        }

        AppButton? confirmBtn = GameStateObserver.ResolvePopupConfirmButton(popup);
        return TryClickAppButton(confirmBtn, "Popup.Confirm");
    }

    internal static bool ClickTopPopupCancel()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        AppButton? cancelBtn = GameStateObserver.ResolvePopupCancelButton(popup);
        return TryClickAppButton(cancelBtn, "Popup.Cancel");
    }

    internal static bool ClickTopPopupPagerRight()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        var banner = popup != null ? popup.TryCast<ImageBannerPopup>() : null;
        return banner != null &&
               banner._pagerView != null &&
               TryClickAppButton(banner._pagerView._rightButton, "ImageBannerPopup.PagerRight");
    }

    private static bool ClickTopPopupLoginSkip()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null)
        {
            return false;
        }

        var simpleReward = popup.TryCast<SimpleRewardPopup>();
        if (simpleReward != null)
        {
            return TryClickAppButton(simpleReward._skip, "SimpleRewardPopup.Skip");
        }

        var loginBonus = popup.TryCast<LoginBonusPopup>();
        if (loginBonus != null)
        {
            return TryClickAppButton(loginBonus._skipButton, "LoginBonusPopup.Skip");
        }

        var eventBonus = popup.TryCast<EventBonusQuestPopup>();
        if (eventBonus != null)
        {
            return TryClickAppButton(eventBonus._skipButton, "EventBonusQuestPopup.Skip");
        }

        return false;
    }

    private static bool ClickTopPopupSkip()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup == null)
        {
            return false;
        }

        var unionDetail = popup.TryCast<UnionRequestDetailPopup>();
        if (unionDetail != null)
        {
            return TryClickAppButton(unionDetail._skipButton, "UnionRequestDetailPopup.Skip");
        }

        var disasterDetail = popup.TryCast<DisasterQuestDetailPopup>();
        if (disasterDetail != null)
        {
            if (disasterDetail._disasterSpBossBadgeToggle != null && disasterDetail._disasterSpBossBadgeToggle.ToggleValue)
            {
                Plugin.Log.LogWarning("[Automation] Refused to click Skip on SpecialBoss DisasterQuestDetailPopup.");
                return false;
            }

            return TryClickAppButton(disasterDetail._skipButton, "DisasterQuestDetailPopup.Skip");
        }

        var explorationDetail = popup.TryCast<ExplorationQuestDetailPopup>();
        if (explorationDetail != null)
        {
            return TryClickAppButton(explorationDetail._skipButton, "ExplorationQuestDetailPopup.Skip");
        }

        return false;
    }

    private static bool ClickTopPopupSkipMax()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        var skipConfirm = popup != null ? popup.TryCast<UnionRequestSkipConfirmPopup>() : null;
        if (skipConfirm == null || skipConfirm._countSelectView == null)
        {
            return false;
        }

        return TryClickAppButton(skipConfirm._countSelectView._maxButton, "UnionRequestSkipConfirmPopup.Max");
    }

    internal static bool ClickDisasterResultNext()
    {
        var nextGo = GameObject.Find(GameStateObserver.DisasterResultNextButtonPath);
        AppButton? nextBtn = nextGo != null ? nextGo.GetComponent<AppButton>() : null;
        return TryClickAppButton(nextBtn, "DisasterResult.Next");
    }

    private static bool ClickFooterExploration()
    {
        var footer = GameStateObserver.FindGlobalFooter(out bool isActive);
        if (!isActive || footer == null)
        {
            return false;
        }

        FeatureLockableGlobalFooterButton? expBtn = footer._explorationButton;
        AppButton? btn = expBtn != null && expBtn._featureLockableButton != null
            ? expBtn._featureLockableButton._normalButton
            : null;
        if (btn == null)
        {
            var fallbackGo = GameObject.Find("Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgS2/Exploration/Button_Exploration");
            btn = fallbackGo != null ? fallbackGo.GetComponent<AppButton>() : null;
        }

        return TryClickAppButton(btn, "Footer.Exploration");
    }

    private static bool ClickIdleExplorationEncounterEntry()
    {
        var ctrl = GameStateObserver.FindInScene<Project.IdleExploration.Top.SubViewController>("IdleExploration");
        AppButton? btn = ctrl != null ? ctrl._encounterQuestButton : null;
        if (btn == null)
        {
            var fallbackGo = GameObject.Find("IdleExploration/UICanvas/RootUI/UIGroup/Top/Right/Button_EncountQuest");
            btn = fallbackGo != null ? fallbackGo.GetComponent<AppButton>() : null;
        }

        return TryClickAppButton(btn, "IdleExploration.EncounterEntry");
    }

    private static bool ScrollEncounterQuestIntoView(int index)
    {
        if (index < 0)
        {
            return false;
        }

        var ctrl = GameStateObserver.FindInScene<Project.IdleExploration.EncounterQuestList.SubViewController>("IdleExploration");
        EncounterQuestListViewService? listService = ctrl != null ? ctrl._encounterQuestListViewService : null;
        SimpleScrollerView? simpleScroller = listService != null ? listService._simpleScrollerView : null;
        EnhancedScroller? enhancedScroller = simpleScroller != null ? simpleScroller._enhancedScroller : null;
        if (simpleScroller == null || enhancedScroller == null)
        {
            return false;
        }

        int cellContentCount = simpleScroller._simpleCellView != null
            ? Math.Max(1, simpleScroller._simpleCellView.ContentCount)
            : 1;
        int cellDataIndex = index / cellContentCount;

        enhancedScroller.JumpToDataIndex(
            cellDataIndex,
            0.5f,
            0.5f,
            true,
            EnhancedScroller.TweenType.immediate,
            0f,
            null,
            EnhancedScroller.LoopJumpDirectionEnum.Closest,
            true);
        Plugin.Log.LogInfo($"[Automation] Scrolled EncounterQuest list to item #{index} (cell={cellDataIndex})");
        return true;
    }

    private static bool ClickEncounterQuestChallenge(int index)
    {
        if (index < 0)
        {
            return false;
        }

        var ctrl = GameStateObserver.FindInScene<Project.IdleExploration.EncounterQuestList.SubViewController>("IdleExploration");
        if (ctrl == null || ctrl._encounterSupplyData == null || ctrl._encounterSupplyData.Amount <= 0)
        {
            Plugin.Log.LogWarning($"[Automation] Refused to click EncounterQuest #{index} because remaining challenge count is 0 or unavailable.");
            return false;
        }

        if (ctrl._encounterQuestModels != null && index < ctrl._encounterQuestModels.Count)
        {
            EncounterQuestModel? model = ctrl._encounterQuestModels[index];
            if (model != null && EncounterQuestTimeLimitUtility.IsEncounterQuestTimeOver(model.EndAt, withDepartMargin: true))
            {
                Plugin.Log.LogWarning($"[Automation] Refused to click EncounterQuest #{index} because quest is expired.");
                return false;
            }
        }

        var contentViews = ctrl._encounterQuestListViewService != null
            ? ctrl._encounterQuestListViewService.ContentViewList
            : null;
        if (contentViews == null)
        {
            return false;
        }

        for (int i = 0; i < contentViews.Count; i++)
        {
            ScrollContentView<EncounterQuestContentView>? item = contentViews[i];
            if (item == null || item.Index != index)
            {
                continue;
            }

            EncounterQuestContentView? content = item.Content;
            if (content == null || content.gameObject == null || !content.gameObject.activeInHierarchy)
            {
                continue;
            }

            return TryClickAppButton(content._challengeButton, $"EncounterQuest.Challenge[{index}]");
        }

        return false;
    }

    internal static bool ClickExplorationResultNext()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        string rawSceneName = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.name)
            ? activeScene.name
            : string.Empty;

        OthersBattleResultViewController? vc = GameStateObserver.FindExplorationResultController(rawSceneName);
        return vc != null && TryClickAppButton(vc._nextButton, "ExplorationResult.Next");
    }

    internal static bool TryClickAppButton(AppButton? button, string label)
    {
        if (!GameStateObserver.IsButtonClickable(button))
        {
            return false;
        }

        var eventSystem = EventSystem.current;
        if (eventSystem == null || button == null || button.gameObject == null)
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

        Plugin.Log.LogInfo($"[Automation] Clicked {label} ({target.name})");
        return true;
    }
}
