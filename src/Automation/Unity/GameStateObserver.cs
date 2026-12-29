using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Project;
using Project.BattleResult;
using Project.Common;
using Project.Common.Scroller;
using Project.Disaster;
using Project.Disaster.Top;
using Project.Gacha;
using Project.Home;
using Project.Home.AI;
using Project.Home.Mission;
using Project.IdleExploration;
using Project.Ingame;
using Project.Ingame.Disaster;
using Project.Ingame.Exploration;
using Project.LoginAnnouncement;
using Project.MainStory.ExplorationQuestDetail;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Notice;
using Project.Outgame;
using Project.Outgame.ChallengeCountRecoveryPopup;
using Project.Outgame.Event.BonusQuest;
using Project.Outgame.Mission;
using Project.Outgame.SkipConfirm;
using Project.Outgame.UIParts;
using Project.PresentBox;
using Project.QuestSelect.Top;
using Project.RecommendInfoPopup;
using Project.Shop.PaymentShop;
using Project.Shop.Recommend;
using Project.UnionRequest;
using Project.User;
using Project.WafCaptcha;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Automation.Unity;

public static class GameStateObserver
{
    internal const string GlobalMenuPath = "Engine/View/Canvas/Front/GlobalMenu";
    internal const string GlobalFooterPath = "Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer";
    internal const string HeaderAddGoldButtonPath = "Engine/View/Canvas/Front/GlobalMenu/RootUI/HeaderRoot/Header/Default/InfomationBar/Gold/Body/Button_AddGold";
    internal const string PopupServicePath = "Engine/View/Canvas/Front/PopupService";
    internal const string EngineRootPath = "Engine";
    internal const string SystemViewPath = "Engine/View";
    internal const string DisasterResultNextButtonPath = "DisasterResult/UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next";

    public static GameScreenState Observe()
    {
        var (sceneKind, rawSceneName) = DetectScene();
        bool isInputBlocked = DetectInputBlocked();

        GlobalFooterViewController? footerCtrl = FindGlobalFooter(out bool hasGlobalFooter);
        bool hasGlobalBackButton = FindGlobalBackButton() != null;
        bool hasHeaderAddGoldButton = FindHeaderAddGoldButton() != null;
        IdleRewardsBoxState idleBox = ReadIdleRewardsBoxState(footerCtrl);

        PopupBase? topPopup = ResolveTopMostPopup();
        bool topPopupIsClosing = topPopup != null && topPopup.IsClosing;
        var (
            popupKind,
            popupTypeName,
            hasConfirm,
            hasCancel,
            skipReady,
            skipMaxReady,
            disasterIsSpBoss,
            paymentIsSafeFree,
            closeButtonClickable,
            pagerRightClickable,
            skipClickable,
            presentBoxState) = InspectTopPopup(topPopup, sceneKind);

        IReadOnlyList<HomeGiftCandidate> homeGifts = sceneKind == GameSceneKind.Home
            ? CollectHomeGiftCandidates()
            : Array.Empty<HomeGiftCandidate>();

        bool? homeHasClearMission = null;
        int? homePresentCount = null;
        bool homeMissionButtonClickable = false;
        bool homePresentBoxButtonClickable = false;
        if (sceneKind == GameSceneKind.Home)
        {
            ReadHomeButtonsAndBadges(
                out homeHasClearMission,
                out homePresentCount,
                out homeMissionButtonClickable,
                out homePresentBoxButtonClickable);
        }

        int? questUnionRemaining = null;
        int? questDisasterRemaining = null;
        if (sceneKind == GameSceneKind.QuestSelect)
        {
            ReadQuestSelectCounts(out questUnionRemaining, out questDisasterRemaining);
        }

        IReadOnlyList<UnionTowerState> unionTowers = sceneKind == GameSceneKind.UnionRequest
            ? CollectUnionTowers()
            : Array.Empty<UnionTowerState>();

        IReadOnlyList<DisasterSlotState> disasterSlots = Array.Empty<DisasterSlotState>();
        bool disasterPlayingAnim = false;
        if (sceneKind == GameSceneKind.DisasterTop)
        {
            disasterSlots = CollectDisasterSlots(out disasterPlayingAnim);
        }

        bool paymentShopLoaded = false;
        int paymentShopCurrentSubCategory = -1;
        IReadOnlyList<PaymentSubTabState> paymentSubTabs = Array.Empty<PaymentSubTabState>();
        IReadOnlyList<PaymentFreeItemCandidate> paymentFreeItems = Array.Empty<PaymentFreeItemCandidate>();
        if (sceneKind == GameSceneKind.PaymentShop)
        {
            ReadPaymentShopState(
                out paymentShopLoaded,
                out paymentShopCurrentSubCategory,
                out paymentSubTabs,
                out paymentFreeItems);
        }

        HomeMissionState? homeMissionState = sceneKind == GameSceneKind.HomeMission
            ? CollectHomeMissionState()
            : null;

        IdleExplorationTopState? idleExplorationTopState = sceneKind == GameSceneKind.IdleExplorationTop
            ? CollectIdleExplorationTopState()
            : null;

        EncounterQuestListState? encounterQuestListState = sceneKind == GameSceneKind.IdleExplorationEncounterList
            ? CollectEncounterQuestListState()
            : null;

        ExplorationResultState? explorationResultState = sceneKind == GameSceneKind.ExplorationResult
            ? CollectExplorationResultState(rawSceneName)
            : null;

        return new GameScreenState(
            Scene: sceneKind,
            RawSceneName: rawSceneName,
            IsInputBlocked: isInputBlocked,
            HasGlobalFooter: hasGlobalFooter,
            HasGlobalBackButton: hasGlobalBackButton,
            HasHeaderAddGoldButton: hasHeaderAddGoldButton,
            TopPopup: popupKind,
            TopPopupIsClosing: topPopupIsClosing,
            TopPopupTypeName: popupTypeName,
            TopPopupHasConfirmButton: hasConfirm,
            TopPopupHasCancelButton: hasCancel,
            TopPopupSkipButtonReady: skipReady,
            TopPopupSkipMaxReady: skipMaxReady,
            TopPopupDisasterIsSpecialBoss: disasterIsSpBoss,
            TopPopupPaymentIsSafeFree: paymentIsSafeFree,
            TopPopupCloseButtonClickable: closeButtonClickable,
            TopPopupPagerRightClickable: pagerRightClickable,
            TopPopupSkipClickable: skipClickable,
            IdleRewardsBox: idleBox,
            HomeGiftCandidates: homeGifts,
            HomeHasClearMission: homeHasClearMission,
            HomePresentCount: homePresentCount,
            HomeMissionButtonClickable: homeMissionButtonClickable,
            HomePresentBoxButtonClickable: homePresentBoxButtonClickable,
            QuestSelectUnionRemaining: questUnionRemaining,
            QuestSelectDisasterRemaining: questDisasterRemaining,
            UnionTowers: unionTowers,
            DisasterSlots: disasterSlots,
            DisasterTopHasPlayingAnimation: disasterPlayingAnim,
            PaymentShopLoaded: paymentShopLoaded,
            PaymentShopCurrentSubCategory: paymentShopCurrentSubCategory,
            PaymentSubTabs: paymentSubTabs,
            PaymentFreeItems: paymentFreeItems,
            PresentBox: presentBoxState,
            HomeMission: homeMissionState,
            IdleExplorationTop: idleExplorationTopState,
            EncounterQuestList: encounterQuestListState,
            ExplorationResult: explorationResultState);
    }

    internal static bool IsButtonClickable(AppButton? button)
    {
        if (button == null || button.gameObject == null || !button.gameObject.activeInHierarchy || !button.interactable)
        {
            return false;
        }

        return !button.HasRaycastReceiver || button.RaycastActiveSelf;
    }

    internal static GlobalFooterViewController? FindGlobalFooter(out bool isActive)
    {
        isActive = false;
        var footerGo = GameObject.Find(GlobalFooterPath);
        if (footerGo == null || !footerGo.activeInHierarchy)
        {
            return null;
        }

        var ctrl = footerGo.GetComponent<GlobalFooterViewController>();
        isActive = ctrl != null;
        return ctrl;
    }

    internal static AppButton? FindGlobalBackButton()
    {
        var menuGo = GameObject.Find(GlobalMenuPath);
        if (menuGo == null || !menuGo.activeInHierarchy)
        {
            return null;
        }

        var menuCtrl = menuGo.GetComponent<GlobalMenuViewController>();
        if (menuCtrl == null || menuCtrl._headerViewController == null)
        {
            return null;
        }

        AppButton? backBtn = menuCtrl._headerViewController._backButton;
        return IsButtonClickable(backBtn) ? backBtn : null;
    }

    internal static AppButton? FindHeaderAddGoldButton()
    {
        var menuGo = GameObject.Find(GlobalMenuPath);
        if (menuGo != null && menuGo.activeInHierarchy)
        {
            var menuCtrl = menuGo.GetComponent<GlobalMenuViewController>();
            var headerCtrl = menuCtrl != null ? menuCtrl._headerViewController : null;
            var resourceViews = headerCtrl != null ? headerCtrl._resourceViews : null;
            if (resourceViews != null)
            {
                for (int i = 0; i < resourceViews.Length; i++)
                {
                    GlobalHeaderResourceView? rv = resourceViews[i];
                    if (rv == null || rv.gameObject == null || !rv.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    if (rv.ResourceType == GlobalHeaderUtility.ResourceType.Gold)
                    {
                        AppButton? addBtn = rv.AddButton;
                        if (IsButtonClickable(addBtn))
                        {
                            return addBtn;
                        }
                    }
                }
            }
        }

        var fallbackGo = GameObject.Find(HeaderAddGoldButtonPath);
        AppButton? fallbackBtn = fallbackGo != null ? fallbackGo.GetComponent<AppButton>() : null;
        return IsButtonClickable(fallbackBtn) ? fallbackBtn : null;
    }

    internal static PopupBase? ResolveTopMostPopup()
    {
        var popupServiceGo = GameObject.Find(PopupServicePath);
        if (popupServiceGo == null || !popupServiceGo.activeInHierarchy)
        {
            return null;
        }

        var serviceComp = popupServiceGo.GetComponent<PopupService>();
        if (serviceComp != null)
        {
            if (IsPopupObjectActive(serviceComp._exitPopup))
            {
                return serviceComp._exitPopup;
            }

            if (IsPopupObjectActive(serviceComp._errorPopup))
            {
                return serviceComp._errorPopup;
            }

            if (serviceComp.HasOpenPopup())
            {
                PopupBase? frontPopup = serviceComp.GetFrontMostPopup();
                if (IsPopupObjectActive(frontPopup))
                {
                    return frontPopup;
                }
            }

            PopupBase? fallbackFromRoots =
                FindLastActivePopupUnder(serviceComp._exitPopupRoot) ??
                FindLastActivePopupUnder(serviceComp._errorPopupRoot) ??
                FindLastActivePopupUnder(serviceComp._normalPopupRoot);
            if (fallbackFromRoots != null)
            {
                return fallbackFromRoots;
            }
        }

        Transform serviceTransform = popupServiceGo.transform;
        for (int r = serviceTransform.childCount - 1; r >= 0; r--)
        {
            PopupBase? candidate = FindLastActivePopupUnder(serviceTransform.GetChild(r));
            if (candidate != null)
            {
                return candidate;
            }
        }

        return null;
    }

    internal static bool IsPopupUnderSystemUi(PopupBase? popup)
    {
        if (popup == null || popup.gameObject == null)
        {
            return false;
        }

        var popupServiceGo = GameObject.Find(PopupServicePath);
        var serviceComp = popupServiceGo != null ? popupServiceGo.GetComponent<PopupService>() : null;
        if (serviceComp != null)
        {
            if (serviceComp._errorPopup != null && serviceComp._errorPopup.Pointer == popup.Pointer)
            {
                return true;
            }

            if (serviceComp._exitPopup != null && serviceComp._exitPopup.Pointer == popup.Pointer)
            {
                return true;
            }

            if (serviceComp._errorPopupRoot != null && popup.transform.IsChildOf(serviceComp._errorPopupRoot))
            {
                return true;
            }

            if (serviceComp._exitPopupRoot != null && popup.transform.IsChildOf(serviceComp._exitPopupRoot))
            {
                return true;
            }
        }

        Transform? cur = popup.transform;
        while (cur != null)
        {
            string name = cur.name;
            if (string.Equals(name, "ErrorPopupRoot", StringComparison.Ordinal) ||
                string.Equals(name, "ExitPopupRoot", StringComparison.Ordinal) ||
                string.Equals(name, "System UI", StringComparison.Ordinal))
            {
                return true;
            }

            cur = cur.parent;
        }

        return false;
    }

    internal static AppButton? ResolveRecommendCloseButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        NormalRecommendPopup? normalRec = popup.TryCast<NormalRecommendPopup>();
        SkinRecommendPopup? skinRec = normalRec == null ? popup.TryCast<SkinRecommendPopup>() : null;
        RecommendInfoPopup? infoRec = normalRec == null && skinRec == null ? popup.TryCast<RecommendInfoPopup>() : null;
        if (normalRec == null && skinRec == null && infoRec == null)
        {
            return null;
        }

        IntPtr buyButtonPtr = IntPtr.Zero;
        if (normalRec != null && normalRec._paymentButtonView != null && normalRec._paymentButtonView._payment != null)
        {
            buyButtonPtr = normalRec._paymentButtonView._payment.Pointer;
        }
        else if (skinRec != null && skinRec._paymentButtonView != null && skinRec._paymentButtonView._payment != null)
        {
            buyButtonPtr = skinRec._paymentButtonView._payment.Pointer;
        }

        bool IsSafeCloseCandidate(AppButton? candidate)
        {
            if (!IsButtonClickable(candidate) || candidate == null)
            {
                return false;
            }

            if (buyButtonPtr != IntPtr.Zero && candidate.Pointer == buyButtonPtr)
            {
                return false;
            }

            string goName = candidate.gameObject != null ? candidate.gameObject.name : string.Empty;
            if (goName.Contains("Buy", StringComparison.OrdinalIgnoreCase) ||
                goName.Contains("Payment", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        var buttonGroup = popup._baseButtonGroup ?? popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if (buttonGroup._closeButton != null && IsSafeCloseCandidate(buttonGroup._closeButton._button))
            {
                return buttonGroup._closeButton._button;
            }

            if (buttonGroup._cancelButton != null && IsSafeCloseCandidate(buttonGroup._cancelButton._button))
            {
                return buttonGroup._cancelButton._button;
            }
        }

        AppButton? directCancel = popup.GetCancelButton();
        if (IsSafeCloseCandidate(directCancel))
        {
            return directCancel;
        }

        string[] paths =
        {
            "Anim/ButtonSet/Button_Close",
            "Box/Popup_Close",
            "Box/Parent/Button_Close"
        };
        for (int i = 0; i < paths.Length; i++)
        {
            AppButton? candidate = FindChildAppButton(popup.transform, paths[i]);
            if (IsSafeCloseCandidate(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static GlobalPopupSnapshot ObserveGlobalPopupSnapshot()
    {
        var (sceneKind, rawSceneName) = DetectScene();
        bool isInputBlocked = DetectInputBlocked();
        PopupBase? popup = ResolveTopMostPopup();

        if (popup == null)
        {
            if (sceneKind == GameSceneKind.Title)
            {
                return ObserveTitleStartupSnapshot(rawSceneName, isInputBlocked);
            }

            return new GlobalPopupSnapshot(
                Scene: sceneKind,
                RawSceneName: rawSceneName,
                IsInputBlocked: isInputBlocked,
                Kind: GlobalPopupKind.None);
        }

        string? typeName = popup.GetIl2CppType()?.FullName;
        bool isClosing = popup.IsClosing;
        bool isSystemUi = IsPopupUnderSystemUi(popup);

        AppButton? confirmBtn = ResolvePopupConfirmButton(popup);
        AppButton? cancelBtn = ResolvePopupCancelButton(popup);
        bool confirmClickable = IsButtonClickable(confirmBtn);
        bool cancelClickable = IsButtonClickable(cancelBtn);
        bool closeClickable = IsGenericPopupClosable(popup, confirmClickable, cancelClickable);
        bool pagerRightClickable = false;
        bool skipClickable = false;
        bool? isSystemNotify = null;
        string? liveTitle = null;
        string? liveBody = null;
        string? hookedTitle = null;
        string? hookedBody = null;
        ErrorPopupHookMetadata? errorMeta = null;

        PopupBaseButtonGroup? buttonGroup = popup._baseButtonGroup ?? popup.GetComponent<PopupBaseButtonGroup>();
        string? confirmText = ReadButtonLabel(buttonGroup?._confirmButtonText, confirmBtn);
        string? cancelText = ReadButtonLabel(buttonGroup?._cancelButtonText, cancelBtn);

        GlobalPopupKind kind = GlobalPopupKind.OtherManagedOrUnknown;

        var errorPopup = popup.TryCast<ErrorPopup>();
        if (errorPopup != null)
        {
            kind = GlobalPopupKind.ErrorPopup;
            liveTitle = errorPopup._title != null ? errorPopup._title.text : null;
            liveBody = errorPopup._text != null ? errorPopup._text.text : null;
            errorMeta = PopupExceptionHooks.TryGetErrorMetadata(errorPopup);
            hookedTitle = errorMeta?.OriginalTitle;
            hookedBody = errorMeta?.OriginalMessage;
        }
        else if (popup.TryCast<WafCaptchaPopup>() != null)
        {
            kind = GlobalPopupKind.WafCaptcha;
        }
        else if (popup.TryCast<BattleSessionConfirmPopup>() != null)
        {
            kind = GlobalPopupKind.BattleSessionConfirm;
        }
        else if (popup.TryCast<ExitPopup>() != null)
        {
            kind = GlobalPopupKind.ExitConfirm;
        }
        else if (popup.TryCast<SoundCautionPopup>() is { } soundCaution)
        {
            kind = GlobalPopupKind.SoundCaution;
            confirmClickable = ResolveSoundCautionConfirmButton(soundCaution) != null;
        }
        else if (popup.TryCast<NormalRecommendPopup>() != null || popup.TryCast<SkinRecommendPopup>() != null)
        {
            kind = GlobalPopupKind.RecommendPack;
            isSystemNotify = PopupExceptionHooks.TryGetRecommendIsNotify(popup);
            closeClickable = ResolveRecommendCloseButton(popup) != null;
            // Never allow confirm button fallback on recommend packs.
            confirmClickable = false;
        }
        else if (popup.TryCast<RecommendInfoPopup>() != null)
        {
            kind = GlobalPopupKind.RecommendInfo;
            isSystemNotify = true;
            closeClickable = ResolveRecommendCloseButton(popup) != null;
            confirmClickable = false;
        }
        else if (popup.TryCast<LoginBonusPopup>() is { } loginBonus)
        {
            kind = GlobalPopupKind.LoginBonus;
            skipClickable = IsButtonClickable(loginBonus._skipButton);
            AppButton? touchBtn = loginBonus._nextFullScreenTouchArea != null
                ? (loginBonus._nextFullScreenTouchArea.GetComponent<AppButton>() ??
                   loginBonus._nextFullScreenTouchArea.GetComponentInChildren<AppButton>(false))
                : null;
            closeClickable = IsButtonClickable(touchBtn) || cancelClickable;
        }
        else if (popup.TryCast<SimpleRewardPopup>() is { } simpleReward)
        {
            kind = GlobalPopupKind.SimpleReward;
            skipClickable = IsButtonClickable(simpleReward._skip);
            closeClickable = IsButtonClickable(FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton"));
        }
        else if (popup.TryCast<ImageBannerPopup>() is { } imageBanner)
        {
            kind = GlobalPopupKind.ImageBanner;
            AppButton? bannerCloseBtn = imageBanner._closeButtonObject != null
                ? (imageBanner._closeButtonObject.GetComponent<AppButton>() ??
                   imageBanner._closeButtonObject.GetComponentInChildren<AppButton>(false))
                : null;
            bannerCloseBtn ??= FindChildAppButton(popup.transform, "Content/Button_Close");
            closeClickable = IsButtonClickable(bannerCloseBtn);
            pagerRightClickable = imageBanner._pagerView != null && IsButtonClickable(imageBanner._pagerView._rightButton);
        }
        else if (popup.TryCast<ConfirmButtonTwoPopup>() is { } confirmTwo)
        {
            kind = GlobalPopupKind.ConfirmButtonTwo;
            liveTitle = confirmTwo._title != null ? confirmTwo._title.text : null;
            liveBody = confirmTwo._text != null ? confirmTwo._text.text : null;
        }
        else if (popup.TryCast<FriendPointGetPopup>() != null)
        {
            kind = GlobalPopupKind.FriendPointGet;
            closeClickable = IsButtonClickable(FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton"));
        }
        else if (popup.TryCast<LoginLimitedDaysBonusRewardsPopup>() != null)
        {
            kind = GlobalPopupKind.LoginLimitedDaysBonus;
        }
        else if (popup.TryCast<ExpiresSoonLimitedItemPopup>() != null)
        {
            kind = GlobalPopupKind.ExpiresSoonLimitedItem;
        }
        else if (popup.TryCast<SubscriptionUpdatePopup>() != null)
        {
            kind = GlobalPopupKind.SubscriptionUpdate;
        }
        else if (popup.TryCast<ConvertItemPopup>() != null)
        {
            kind = GlobalPopupKind.ConvertItem;
        }
        else if (popup.TryCast<VipRankUpPopup>() != null)
        {
            kind = GlobalPopupKind.VipRankUp;
        }
        else if (popup.TryCast<PlayerLvUpPopup>() != null)
        {
            kind = GlobalPopupKind.PlayerLvUp;
        }
        else if (popup.TryCast<EventBonusQuestPopup>() is { } eventBonus)
        {
            kind = GlobalPopupKind.EventBonusQuest;
            skipClickable = IsButtonClickable(eventBonus._skipButton);
        }
        else if (popup.TryCast<ExplorationLvUpPopup>() != null ||
                 popup.TryCast<ExplorationLvPopup>() != null ||
                 popup.TryCast<EncounterEventDetailPopup>() != null ||
                 popup.TryCast<EncounterBonusQuestPopup>() != null)
        {
            kind = GlobalPopupKind.ExplorationInfoNotice;
        }
        else if (popup.TryCast<ExplorationAreaClearPopup>() is { } areaClear)
        {
            kind = GlobalPopupKind.ExplorationInfoNotice;
            closeClickable = IsButtonClickable(areaClear._closeButton) || cancelClickable || confirmClickable;
        }
        else if (popup.TryCast<HintBoxPopup>() != null)
        {
            kind = GlobalPopupKind.HintBox;
            liveBody = ReadFirstPopupBodyText(popup);
        }
        else if (popup.TryCast<TextWithNotePopup>() is { } textWithNote)
        {
            kind = GlobalPopupKind.TextWithNote;
            liveTitle = textWithNote._title != null ? textWithNote._title.text : null;
            string? body = textWithNote._text != null ? textWithNote._text.text : null;
            string? note = textWithNote._note != null ? textWithNote._note.text : null;
            liveBody = string.IsNullOrWhiteSpace(note) ? body : (string.IsNullOrWhiteSpace(body) ? note : $"{body}\n{note}");
            PopupExceptionHooks.TryGetOriginalText(textWithNote, out hookedTitle, out hookedBody);
            cancelClickable = IsButtonClickable(ResolvePopupExplicitCancelButton(popup));
        }
        else if (popup.TryCast<TextPopup>() is { } textPopup)
        {
            kind = GlobalPopupKind.TextNotice;
            liveTitle = textPopup._titleText != null ? textPopup._titleText.text : null;
            liveBody = textPopup._contentText != null ? textPopup._contentText.text : null;
            PopupExceptionHooks.TryGetOriginalText(textPopup, out hookedTitle, out hookedBody);
            cancelClickable = IsButtonClickable(ResolvePopupExplicitCancelButton(popup));
        }
        else if (popup.TryCast<UsePurchasePointPopup>() != null ||
                 popup.TryCast<StaminaRecoveryJemConfirmPopup>() != null ||
                 popup.TryCast<ChallengeCountRecoveryPopup>() != null)
        {
            kind = GlobalPopupKind.UnsafePurchaseConfirm;
        }

        return new GlobalPopupSnapshot(
            Scene: sceneKind,
            RawSceneName: rawSceneName,
            IsInputBlocked: isInputBlocked,
            Kind: kind,
            TypeName: typeName,
            IsClosing: isClosing,
            IsSystemUiLayer: isSystemUi,
            LiveTitle: liveTitle,
            LiveBody: liveBody,
            ConfirmButtonText: confirmText,
            CancelButtonText: cancelText,
            ConfirmButtonClickable: confirmClickable,
            CancelButtonClickable: cancelClickable,
            CloseButtonClickable: closeClickable,
            PagerRightClickable: pagerRightClickable,
            SkipClickable: skipClickable,
            IsSystemNotify: isSystemNotify,
            ErrorMetadata: errorMeta,
            HookedOriginalTitle: hookedTitle,
            HookedOriginalBody: hookedBody);
    }

    internal static void ReadErrorPopupTexts(
        ErrorPopup errorPopup,
        out string? liveTitle,
        out string? liveBody,
        out string? confirmText,
        out bool cancelClickable,
        out ErrorPopupHookMetadata? metadata)
    {
        liveTitle = errorPopup._title != null ? errorPopup._title.text : null;
        liveBody = errorPopup._text != null ? errorPopup._text.text : null;
        AppButton? confirmBtn = ResolvePopupConfirmButton(errorPopup);
        AppButton? cancelBtn = ResolvePopupCancelButton(errorPopup);
        cancelClickable = IsButtonClickable(cancelBtn);
        PopupBaseButtonGroup? group = errorPopup._baseButtonGroup ?? errorPopup.GetComponent<PopupBaseButtonGroup>();
        confirmText = ReadButtonLabel(group?._confirmButtonText, confirmBtn);
        metadata = PopupExceptionHooks.TryGetErrorMetadata(errorPopup);
    }

    private static bool IsPopupObjectActive(PopupBase? popup) =>
        popup != null && popup.Pointer != IntPtr.Zero && popup.gameObject != null && popup.gameObject.activeInHierarchy;

    private static PopupBase? FindLastActivePopupUnder(Transform? rootChild)
    {
        if (rootChild == null || rootChild.gameObject == null || !rootChild.gameObject.activeInHierarchy)
        {
            return null;
        }

        for (int p = rootChild.childCount - 1; p >= 0; p--)
        {
            Transform candidate = rootChild.GetChild(p);
            if (candidate == null || candidate.gameObject == null || !candidate.gameObject.activeInHierarchy)
            {
                continue;
            }

            var popup = candidate.GetComponent<PopupBase>();
            if (popup != null)
            {
                return popup;
            }
        }

        return null;
    }

    private static string? ReadButtonLabel(TMP_Text? groupText, AppButton? button)
    {
        if (groupText != null && groupText.gameObject != null && groupText.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(groupText.text))
        {
            return groupText.text;
        }

        if (button != null && button.gameObject != null)
        {
            var texts = button.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            if (texts != null)
            {
                for (int i = 0; i < texts.Count; i++)
                {
                    TMP_Text? tmp = texts[i];
                    if (tmp != null && !string.IsNullOrWhiteSpace(tmp.text))
                    {
                        return tmp.text;
                    }
                }
            }
        }

        return groupText != null ? groupText.text : null;
    }

    private static string? ReadFirstPopupBodyText(PopupBase popup)
    {
        var texts = popup.GetComponentsInChildren<TMP_Text>(includeInactive: false);
        if (texts == null)
        {
            return null;
        }

        for (int i = 0; i < texts.Count; i++)
        {
            TMP_Text? tmp = texts[i];
            if (tmp != null && !string.IsNullOrWhiteSpace(tmp.text))
            {
                return tmp.text;
            }
        }

        return null;
    }

    internal static AppButton? ResolvePopupConfirmButton(PopupBase? popup)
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

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null && buttonGroup._confirmButton != null && buttonGroup._confirmButton._button != null)
        {
            return buttonGroup._confirmButton._button;
        }

        return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Confirm")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Confirm")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet/Button_Confirm");
    }

    internal static AppButton? ResolvePopupCancelButton(PopupBase? popup)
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

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if (buttonGroup._cancelButton != null && buttonGroup._cancelButton._button != null)
            {
                return buttonGroup._cancelButton._button;
            }

            if (buttonGroup._closeButton != null && buttonGroup._closeButton._button != null)
            {
                return buttonGroup._closeButton._button;
            }
        }

        return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Cancel")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Cancel")
            ?? FindChildAppButton(popup.transform, "Box/Parent/Button_Close")
            ?? FindChildAppButton(popup.transform, "Box/Popup_Close");
    }

    internal static AppButton? ResolvePopupExplicitCancelButton(PopupBase? popup)
    {
        if (popup == null)
        {
            return null;
        }

        var buttonGroup = popup._baseButtonGroup ?? popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null && buttonGroup._cancelButton != null && buttonGroup._cancelButton._button != null)
        {
            return buttonGroup._cancelButton._button;
        }

        return FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Cancel")
            ?? FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet2/Button_Cancel");
    }

    internal static AppButton? ResolveSoundCautionConfirmButton(SoundCautionPopup? popup)
    {
        if (popup == null)
        {
            return null;
        }

        IntPtr optionPtr = popup._optionButton != null ? popup._optionButton.Pointer : IntPtr.Zero;
        AppButton? explicitCancel = ResolvePopupExplicitCancelButton(popup);
        IntPtr cancelPtr = explicitCancel != null ? explicitCancel.Pointer : IntPtr.Zero;
        AppButton? confirmBtn = ResolvePopupConfirmButton(popup);
        if (!IsButtonClickable(confirmBtn) || confirmBtn == null)
        {
            return null;
        }

        if ((optionPtr != IntPtr.Zero && confirmBtn.Pointer == optionPtr) ||
            (cancelPtr != IntPtr.Zero && confirmBtn.Pointer == cancelPtr))
        {
            return null;
        }

        string goName = confirmBtn.gameObject != null ? confirmBtn.gameObject.name : string.Empty;
        if (goName.Contains("Option", StringComparison.OrdinalIgnoreCase) ||
            goName.Contains("Cancel", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return confirmBtn;
    }

    internal static Project.Title.TopScene? ResolveTitleTopScene() =>
        FindSceneRootComponent<Project.Title.TopScene>() ?? FindInScene<Project.Title.TopScene>("Title");

    internal static Project.Title.TopView? ResolveTitleTopView(Project.Title.TopScene? titleScene) =>
        (titleScene != null ? titleScene._topView : null) ??
        FindSceneRootComponent<Project.Title.TopView>() ??
        FindInScene<Project.Title.TopView>("Title");

    internal static bool IsTitleMaintenanceActive(Project.Title.TopScene? titleScene)
    {
        if (titleScene == null)
        {
            return false;
        }

        if (titleScene._maintenanceModel != null && titleScene._maintenanceModel.IsMaintenance)
        {
            return true;
        }

        Project.Title.MaintenanceViewController? mv = titleScene._maintenanceView;
        if (mv == null)
        {
            return false;
        }

        bool softActive = mv._soft != null && mv._soft.gameObject != null && mv._soft.gameObject.activeInHierarchy;
        bool hardActive = mv._hard != null && mv._hard.gameObject != null && mv._hard.gameObject.activeInHierarchy;
        return softActive || hardActive;
    }

    internal static bool IsTitleSplashActive(Project.Title.TopView? titleView) =>
        titleView != null && titleView._splashRoot != null && titleView._splashRoot.activeInHierarchy;

    internal static bool IsTitleMovieRootActive(Project.Title.TopView? titleView) =>
        titleView != null && titleView._movieRoot != null && titleView._movieRoot.activeInHierarchy;

    internal static AppButton? ResolveTitleMovieSkipButton(Project.Title.TopView? titleView) =>
        titleView != null
            ? (titleView._movieSkipButton ?? FindChildAppButton(titleView.transform, "UICanvas/RootUI/MovieSkip"))
            : null;

    internal static AppButton? ResolveTitleStartButton(Project.Title.TopView? titleView) =>
        titleView != null
            ? (titleView._startButton ?? FindChildAppButton(titleView.transform, "UICanvas/RootUI/TouchArea"))
            : null;

    private static GlobalPopupSnapshot ObserveTitleStartupSnapshot(string rawSceneName, bool isInputBlocked)
    {
        GlobalPopupSnapshot None() => new(
            Scene: GameSceneKind.Title,
            RawSceneName: rawSceneName,
            IsInputBlocked: isInputBlocked,
            Kind: GlobalPopupKind.None);

        Project.Title.TopScene? titleScene = ResolveTitleTopScene();
        Project.Title.TopView? titleView = ResolveTitleTopView(titleScene);
        if (titleScene == null ||
            titleView == null ||
            titleScene._isChangingToHomeScene ||
            IsTitleMaintenanceActive(titleScene) ||
            IsTitleSplashActive(titleView))
        {
            return None();
        }

        // Check PV first: TouchArea remains ACTIVE and interactable underneath MovieSkip during playback.
        bool movieSkipClickable = IsButtonClickable(ResolveTitleMovieSkipButton(titleView));
        if (movieSkipClickable)
        {
            return new GlobalPopupSnapshot(
                Scene: GameSceneKind.Title,
                RawSceneName: rawSceneName,
                IsInputBlocked: isInputBlocked,
                Kind: GlobalPopupKind.TitleMovie,
                TypeName: "Project.Title.TopView",
                SkipClickable: true);
        }

        if (IsTitleMovieRootActive(titleView))
        {
            return None();
        }

        if (titleView._movieComplete && IsButtonClickable(ResolveTitleStartButton(titleView)))
        {
            return new GlobalPopupSnapshot(
                Scene: GameSceneKind.Title,
                RawSceneName: rawSceneName,
                IsInputBlocked: isInputBlocked,
                Kind: GlobalPopupKind.TitleStart,
                TypeName: "Project.Title.TopView",
                ConfirmButtonClickable: true);
        }

        return None();
    }

    internal static bool IsPostTitleSceneActive()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
        {
            return false;
        }

        string name = activeScene.name ?? string.Empty;
        if (name.Length == 0)
        {
            return false;
        }

        return name is "LoginBonus"
            or "Home"
            or "Shop"
            or "QuestSelect"
            or "UnionRequest"
            or "DisasterTop"
            or "DisasterResult"
            or "IdleExploration"
            or "ExplorationResult"
            or "ExplorarionNetherResult"
            or "ExplorationNetherResult"
            or "NetherTop"
            or "Nether"
            or "Party"
            or "StoryEvent"
            or "Novel"
            || name.StartsWith("Nether", StringComparison.Ordinal)
            || name.StartsWith("Exploration", StringComparison.Ordinal)
            || name.StartsWith("Disaster", StringComparison.Ordinal);
    }

    internal static bool IsPaymentConfirmPopupSafeFree(PaymentConfirmPopup? payConfirm)
    {
        if (payConfirm == null || payConfirm._model == null || !payConfirm._model.IsRemainingStock)
        {
            return false;
        }

        bool isFree = false;
        int cost = -1;

        var common = payConfirm._model.TryCast<PaymentCommonItemContentViewModel>();
        if (common != null)
        {
            isFree = common.IsFree;
            cost = common.Cost;
        }
        else
        {
            var itemVm = payConfirm._model.TryCast<IPaymentItemViewModel>();
            if (itemVm == null)
            {
                return false;
            }

            isFree = itemVm.IsFree;
            cost = itemVm.Cost;
        }

        if (!isFree || cost != 0)
        {
            return false;
        }

        if (payConfirm._cost != null &&
            payConfirm._cost._displayCostView != null &&
            payConfirm._cost._displayCostView._value != null)
        {
            if (!AutomationParsers.IsZeroCostText(payConfirm._cost._displayCostView._value.text))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryReadPaymentViewModelInfo(
        IPaymentItemContentViewModel model,
        out long paymentMasterId,
        out int subCategoryType,
        out bool isFree,
        out int cost,
        out bool isRemainingStock)
    {
        paymentMasterId = 0;
        subCategoryType = model.SubCategoryType;
        isFree = false;
        cost = -1;
        isRemainingStock = false;

        var common = model.TryCast<PaymentCommonItemContentViewModel>();
        if (common != null)
        {
            paymentMasterId = common.PaymentMasterId;
            subCategoryType = common.SubCategoryType;
            isFree = common.IsFree;
            cost = common.Cost;
            isRemainingStock = common.IsRemainingStock;
            return true;
        }

        var itemVm = model.TryCast<IPaymentItemViewModel>();
        if (itemVm != null)
        {
            paymentMasterId = itemVm.PaymentMasterId;
            isFree = itemVm.IsFree;
            cost = itemVm.Cost;
            isRemainingStock = itemVm.IsUnlimited || (itemVm.HasStock && itemVm.StockCurrentValue > 0);
            return true;
        }

        return false;
    }

    internal static AppButton? FindChildAppButton(Transform? root, string relativePath)
    {
        if (root == null)
        {
            return null;
        }

        Transform? child = root.Find(relativePath);
        return child != null ? child.GetComponent<AppButton>() : null;
    }

    internal static T? FindInScene<T>(string sceneName) where T : Component
    {
        int sceneCount = SceneManager.sceneCount;
        for (int s = 0; s < sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.name, sceneName, StringComparison.Ordinal))
            {
                continue;
            }

            var roots = scene.GetRootGameObjects();
            if (roots == null)
            {
                continue;
            }

            for (int r = 0; r < roots.Length; r++)
            {
                var rootGo = roots[r];
                if (rootGo == null || !rootGo.activeInHierarchy)
                {
                    continue;
                }

                var comp = rootGo.GetComponentInChildren<T>(includeInactive: false);
                if (comp != null)
                {
                    return comp;
                }
            }
        }

        return null;
    }

    internal static QuestSelectButton? ResolveActiveUnionQuestButton(Project.QuestSelect.Top.SubViewController ctrl)
    {
        if (ctrl == null)
        {
            return null;
        }

        if (ctrl._unionQuestButtonGroup != null && ctrl._unionQuestButtonGroup.gameObject != null)
        {
            Transform groupTransform = ctrl._unionQuestButtonGroup.transform;
            var buttons = groupTransform.GetComponentsInChildren<QuestSelectButton>(includeInactive: false);
            if (buttons != null)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    var btn = buttons[i];
                    if (btn != null && btn.gameObject != null && btn.gameObject.activeInHierarchy)
                    {
                        return btn;
                    }
                }
            }
        }

        return ctrl._unionQuestButton;
    }

    internal static bool HasStoryEventBubbleMarker(HomeFixedCharacterViewController? fc)
    {
        if (fc == null || fc.gameObject == null)
        {
            return true;
        }

        HomeFixedCharacterView? view = fc._view;
        if (view != null && view._emote != null && view._emote._heartEmoteOriginal != null)
        {
            IntPtr origPtr = view._emote._heartEmoteOriginal.Pointer;
            if (view._loveEventEmoteOriginal != null && origPtr == view._loveEventEmoteOriginal.Pointer)
            {
                return true;
            }

            if (view._collaboEventEmoteOriginal != null && origPtr == view._collaboEventEmoteOriginal.Pointer)
            {
                return true;
            }
        }

        return HasStoryEventBubbleMarker(fc.gameObject);
    }

    internal static bool HasStoryEventBubbleMarker(GameObject root)
    {
        if (root == null)
        {
            return false;
        }

        var texts = root.GetComponentsInChildren<TMP_Text>(includeInactive: false);
        if (texts != null)
        {
            for (int i = 0; i < texts.Count; i++)
            {
                var tmp = texts[i];
                if (tmp == null || tmp.gameObject == null || !tmp.gameObject.activeInHierarchy)
                {
                    continue;
                }

                string? value = tmp.text;
                if (!string.IsNullOrEmpty(value) && value.Contains("EVENT", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        var sprites = root.GetComponentsInChildren<SpriteRenderer>(includeInactive: false);
        if (sprites != null)
        {
            for (int i = 0; i < sprites.Count; i++)
            {
                var sr = sprites[i];
                if (sr == null || sr.gameObject == null || !sr.gameObject.activeInHierarchy || sr.sprite == null)
                {
                    continue;
                }

                string? spriteName = sr.sprite.name;
                if (!string.IsNullOrEmpty(spriteName) &&
                    (spriteName.Contains("limited", StringComparison.OrdinalIgnoreCase) ||
                     spriteName.Contains("love", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static (GameSceneKind Kind, string RawName) DetectScene()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        string rawName = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.name)
            ? activeScene.name
            : string.Empty;

        string disasterBattleSceneName = DisasterScene.SceneName ?? string.Empty;
        if (string.Equals(rawName, disasterBattleSceneName, StringComparison.Ordinal) ||
            FindSceneRootComponent<DisasterScene>() != null)
        {
            return (GameSceneKind.DisasterBattle, string.IsNullOrEmpty(rawName) ? disasterBattleSceneName : rawName);
        }

        string explorationBattleSceneName = ExplorationScene.SceneName ?? string.Empty;
        if ((!string.IsNullOrEmpty(explorationBattleSceneName) &&
             string.Equals(rawName, explorationBattleSceneName, StringComparison.Ordinal)) ||
            FindSceneRootComponent<ExplorationScene>() != null)
        {
            return (GameSceneKind.ExplorationBattle, string.IsNullOrEmpty(rawName) ? explorationBattleSceneName : rawName);
        }

        string explorationResultSceneName = Project.BattleResult.ExplorationResult.TopScene.SceneName ?? string.Empty;
        if ((!string.IsNullOrEmpty(explorationResultSceneName) &&
             string.Equals(rawName, explorationResultSceneName, StringComparison.Ordinal)) ||
            string.Equals(rawName, "ExplorationResult", StringComparison.Ordinal) ||
            FindSceneRootComponent<Project.BattleResult.ExplorationResult.TopScene>() != null)
        {
            return (GameSceneKind.ExplorationResult, string.IsNullOrEmpty(rawName) ? explorationResultSceneName : rawName);
        }

        string storyEventSceneName = Project.StoryEvent.TopScene.SceneName ?? string.Empty;
        if ((!string.IsNullOrEmpty(storyEventSceneName) &&
             string.Equals(rawName, storyEventSceneName, StringComparison.Ordinal)) ||
            FindSceneRootComponent<Project.StoryEvent.TopScene>() != null)
        {
            return (GameSceneKind.StoryEvent, string.IsNullOrEmpty(rawName) ? storyEventSceneName : rawName);
        }

        string novelSceneName = Project.Novel.TopScene.SceneName ?? string.Empty;
        if ((!string.IsNullOrEmpty(novelSceneName) &&
             string.Equals(rawName, novelSceneName, StringComparison.Ordinal)) ||
            FindSceneRootComponent<Project.Novel.TopScene>() != null)
        {
            return (GameSceneKind.Novel, string.IsNullOrEmpty(rawName) ? novelSceneName : rawName);
        }

        GameSceneKind kind = rawName switch
        {
            "Title" => GameSceneKind.Title,
            "LoginBonus" => GameSceneKind.LoginBonus,
            "Home" => DetectHomeSubScene(),
            "Shop" => DetectShopSubScene(),
            "QuestSelect" => GameSceneKind.QuestSelect,
            "UnionRequest" => GameSceneKind.UnionRequest,
            "DisasterTop" => GameSceneKind.DisasterTop,
            "DisasterResult" => GameSceneKind.DisasterResult,
            "IdleExploration" => DetectIdleExplorationSubScene(),
            _ => GameSceneKind.Unknown
        };

        if (kind == GameSceneKind.Unknown)
        {
            string titleSceneName = Project.Title.TopScene.SceneName ?? string.Empty;
            if ((!string.IsNullOrEmpty(titleSceneName) &&
                 string.Equals(rawName, titleSceneName, StringComparison.Ordinal)) ||
                FindSceneRootComponent<Project.Title.TopScene>() != null)
            {
                return (GameSceneKind.Title, string.IsNullOrEmpty(rawName) ? titleSceneName : rawName);
            }
        }

        return (kind, rawName);
    }

    private static GameSceneKind DetectIdleExplorationSubScene()
    {
        if (FindInScene<Project.IdleExploration.EncounterQuestList.SubScene>("IdleExploration") != null)
        {
            return GameSceneKind.IdleExplorationEncounterList;
        }

        if (FindInScene<Project.IdleExploration.Top.SubScene>("IdleExploration") != null)
        {
            return GameSceneKind.IdleExplorationTop;
        }

        return GameSceneKind.Unknown;
    }

    private static GameSceneKind DetectHomeSubScene()
    {
        if (FindInScene<Project.Home.Mission.SubScene>("Home") != null)
        {
            return GameSceneKind.HomeMission;
        }

        if (FindInScene<Project.Home.Top.SubScene>("Home") != null)
        {
            return GameSceneKind.Home;
        }

        return GameSceneKind.Unknown;
    }

    private static GameSceneKind DetectShopSubScene()
    {
        if (FindInScene<Project.Shop.PaymentShop.SubScene>("Shop") != null)
        {
            return GameSceneKind.PaymentShop;
        }

        if (FindInScene<Project.Shop.ShopTop.SubScene>("Shop") != null)
        {
            return GameSceneKind.ShopTop;
        }

        return GameSceneKind.Unknown;
    }

    internal static T? FindSceneRootComponent<T>() where T : Component
    {
        int sceneCount = SceneManager.sceneCount;
        for (int s = 0; s < sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                continue;
            }

            var roots = scene.GetRootGameObjects();
            if (roots == null)
            {
                continue;
            }

            for (int r = 0; r < roots.Length; r++)
            {
                var rootGo = roots[r];
                if (rootGo == null || !rootGo.activeInHierarchy)
                {
                    continue;
                }

                var comp = rootGo.GetComponent<T>();
                if (comp != null)
                {
                    return comp;
                }
            }
        }

        return null;
    }

    internal static bool DetectInputBlocked()
    {
        var engineGo = GameObject.Find(EngineRootPath);
        var loading = engineGo != null ? engineGo.GetComponentInChildren<Absf.Loading>(includeInactive: true) : null;
        bool apiLoading = loading != null && (
            (loading._runningElementInfos != null && loading._runningElementInfos.Count > 0) ||
            (loading._loadingDisplay != null && loading._loadingDisplay.activeInHierarchy));
        if (apiLoading)
        {
            return true;
        }

        var systemViewGo = GameObject.Find(SystemViewPath);
        if (systemViewGo == null)
        {
            return false;
        }

        var systemView = systemViewGo.GetComponent<SystemView>();
        if (systemView == null)
        {
            return false;
        }

        bool masked = systemView.RaycastMask != null && systemView.RaycastMask.IsShown;
        bool transitioning = systemView.Transition != null &&
                             systemView.Transition._showingTransitionTypes != null &&
                             systemView.Transition._showingTransitionTypes.Count > 0;

        return masked || transitioning;
    }

    private static IdleRewardsBoxState ReadIdleRewardsBoxState(GlobalFooterViewController? footerCtrl)
    {
        if (footerCtrl == null || footerCtrl._explorationRewardsView == null)
        {
            return IdleRewardsBoxState.Unknown;
        }

        IdleExplorationRewardsServiceView view = footerCtrl._explorationRewardsView;
        if (!view.IsUnlockedExploration())
        {
            return IdleRewardsBoxState.Empty;
        }

        if (view._rewardsEmpty != null && view._rewardsEmpty.activeInHierarchy)
        {
            return IdleRewardsBoxState.Empty;
        }

        bool hasCharge = view._rewardsCharge != null && view._rewardsCharge.activeInHierarchy;
        bool hasMax = view._rewardsMax != null && view._rewardsMax.activeInHierarchy;
        if ((hasCharge || hasMax) && IsButtonClickable(view._rewardsBoxButton))
        {
            return IdleRewardsBoxState.Claimable;
        }

        return IdleRewardsBoxState.Unknown;
    }

    private static (
        TopPopupKind Kind,
        string? TypeName,
        bool HasConfirm,
        bool HasCancel,
        bool SkipReady,
        bool SkipMaxReady,
        bool DisasterIsSpBoss,
        bool PaymentIsSafeFree,
        bool CloseButtonClickable,
        bool PagerRightClickable,
        bool SkipClickable,
        PresentBoxPopupState? PresentBoxState) InspectTopPopup(PopupBase? popup, GameSceneKind sceneKind)
    {
        if (popup == null)
        {
            return (TopPopupKind.None, null, false, false, false, false, false, false, false, false, false, null);
        }

        string? typeName = popup.GetIl2CppType()?.FullName;
        bool hasConfirm = IsButtonClickable(ResolvePopupConfirmButton(popup));
        bool hasCancel = IsButtonClickable(ResolvePopupCancelButton(popup));

        var simpleReward = popup.TryCast<SimpleRewardPopup>();
        if (simpleReward != null)
        {
            bool skipClickable = IsButtonClickable(simpleReward._skip);
            bool closeClickable = IsButtonClickable(FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton"));
            return (TopPopupKind.SimpleReward, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, skipClickable, null);
        }

        if (popup.TryCast<RewardPopup>() != null)
        {
            return (TopPopupKind.IdleReward, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<QuestClearRewardNotifyPopup>() != null)
        {
            return (TopPopupKind.ClearReward, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<SkipRewardPopup>() != null)
        {
            return (TopPopupKind.SkipReward, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<ItemReceivedPopup>() != null)
        {
            return (TopPopupKind.ItemReceived, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel, false, false, null);
        }

        if (popup.TryCast<PlayerLvUpPopup>() != null)
        {
            return (TopPopupKind.PlayerLvUp, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        var loginBonus = popup.TryCast<LoginBonusPopup>();
        if (loginBonus != null)
        {
            bool skipClickable = IsButtonClickable(loginBonus._skipButton);
            AppButton? touchBtn = loginBonus._nextFullScreenTouchArea != null
                ? (loginBonus._nextFullScreenTouchArea.GetComponent<AppButton>() ??
                   loginBonus._nextFullScreenTouchArea.GetComponentInChildren<AppButton>(false))
                : null;
            bool closeClickable = IsButtonClickable(touchBtn) || hasCancel;
            return (TopPopupKind.LoginBonus, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, skipClickable, null);
        }

        var imageBanner = popup.TryCast<ImageBannerPopup>();
        if (imageBanner != null)
        {
            AppButton? bannerCloseBtn = imageBanner._closeButtonObject != null
                ? (imageBanner._closeButtonObject.GetComponent<AppButton>() ??
                   imageBanner._closeButtonObject.GetComponentInChildren<AppButton>(false))
                : null;
            bannerCloseBtn ??= FindChildAppButton(popup.transform, "Content/Button_Close");
            bool closeClickable = IsButtonClickable(bannerCloseBtn);
            bool pagerRightClickable = imageBanner._pagerView != null && IsButtonClickable(imageBanner._pagerView._rightButton);
            return (TopPopupKind.ImageBanner, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, pagerRightClickable, false, null);
        }

        var confirmTwo = popup.TryCast<ConfirmButtonTwoPopup>();
        if (confirmTwo != null)
        {
            string? bodyText = confirmTwo._text != null ? confirmTwo._text.text : null;
            TopPopupKind kind = AutomationParsers.IsBrowserNewsConfirmText(bodyText)
                ? TopPopupKind.BrowserNewsConfirm
                : TopPopupKind.Unknown;
            return (kind, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<FriendPointGetPopup>() != null)
        {
            bool closeClickable = IsButtonClickable(FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton"));
            return (TopPopupKind.FriendPointGet, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, false, null);
        }

        if (popup.TryCast<LoginLimitedDaysBonusRewardsPopup>() != null)
        {
            return (TopPopupKind.LoginLimitedDaysBonus, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        if (popup.TryCast<ExpiresSoonLimitedItemPopup>() != null)
        {
            return (TopPopupKind.ExpiresSoonLimitedItem, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel, false, false, null);
        }

        if (popup.TryCast<SubscriptionUpdatePopup>() != null)
        {
            return (TopPopupKind.SubscriptionUpdate, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        if (popup.TryCast<ConvertItemPopup>() != null)
        {
            return (TopPopupKind.ConvertItem, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        var paymentConfirm = popup.TryCast<PaymentConfirmPopup>();
        if (paymentConfirm != null)
        {
            bool safeFree = IsPaymentConfirmPopupSafeFree(paymentConfirm);
            return (TopPopupKind.PaymentConfirm, typeName, hasConfirm, hasCancel, false, false, false, safeFree, false, false, false, null);
        }

        var presentBox = popup.TryCast<PresentBoxPopup>();
        if (presentBox != null)
        {
            PresentBoxPopupState? pbState = ReadPresentBoxState(presentBox);
            return (TopPopupKind.PresentBox, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel, false, false, pbState);
        }

        if (popup.TryCast<PresentBoxSingleNotePopup>() != null)
        {
            return (TopPopupKind.PresentBoxSingleNote, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel, false, false, null);
        }

        var unionDetail = popup.TryCast<UnionRequestDetailPopup>();
        if (unionDetail != null)
        {
            bool skipReady = IsButtonClickable(unionDetail._skipButton);
            return (TopPopupKind.UnionRequestDetail, typeName, hasConfirm, hasCancel, skipReady, false, false, false, false, false, false, null);
        }

        var unionSkipConfirm = popup.TryCast<UnionRequestSkipConfirmPopup>();
        if (unionSkipConfirm != null)
        {
            bool maxReady = IsSkipMaxNeededAndClickable(unionSkipConfirm._countSelectView);
            return (TopPopupKind.UnionRequestSkipConfirm, typeName, hasConfirm, hasCancel, false, maxReady, false, false, false, false, false, null);
        }

        var disasterDetail = popup.TryCast<DisasterQuestDetailPopup>();
        if (disasterDetail != null)
        {
            bool skipReady = IsButtonClickable(disasterDetail._skipButton);
            bool isSpBoss = disasterDetail._disasterSpBossBadgeToggle != null &&
                            disasterDetail._disasterSpBossBadgeToggle.ToggleValue;
            return (TopPopupKind.DisasterDetail, typeName, hasConfirm, hasCancel, skipReady, false, isSpBoss, false, false, false, false, null);
        }

        if (popup.TryCast<UsePurchasePointPopup>() != null)
        {
            return (TopPopupKind.UsePurchasePoint, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<Project.Equipment.MileageResultPopup>() != null)
        {
            bool closeClickable = IsGenericPopupClosable(popup, hasConfirm, hasCancel);
            return (TopPopupKind.EquipmentDisassemblyResult, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, false, null);
        }

        if (popup.TryCast<Project.Equipment.MileageLevelUpPopup>() != null)
        {
            bool closeClickable = IsGenericPopupClosable(popup, hasConfirm, hasCancel);
            return (TopPopupKind.EquipmentMileageLevelUp, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, false, null);
        }

        if (popup.TryCast<Project.Equipment.ConfirmMaxEquipmentPopup>() != null ||
            popup.TryCast<Project.Equipment.ConfirmAutoDisassemblyPopup>() != null)
        {
            return (TopPopupKind.EquipmentDisassemblyConfirm, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        var explorationDetail = popup.TryCast<ExplorationQuestDetailPopup>();
        if (explorationDetail != null)
        {
            bool skipReady = IsButtonClickable(explorationDetail._skipButton);
            return (TopPopupKind.ExplorationQuestDetail, typeName, hasConfirm, hasCancel, skipReady, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<ExplorationLvUpPopup>() != null ||
            popup.TryCast<ExplorationLvPopup>() != null ||
            popup.TryCast<EncounterEventDetailPopup>() != null ||
            popup.TryCast<EncounterBonusQuestPopup>() != null)
        {
            return (TopPopupKind.ExplorationInfoNotice, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        var areaClear = popup.TryCast<ExplorationAreaClearPopup>();
        if (areaClear != null)
        {
            bool areaCloseClickable = IsButtonClickable(areaClear._closeButton) || hasCancel || hasConfirm;
            return (TopPopupKind.ExplorationInfoNotice, typeName, hasConfirm, hasCancel, false, false, false, false, areaCloseClickable, false, false, null);
        }

        if (popup.TryCast<TextPopup>() != null &&
            sceneKind is GameSceneKind.IdleExplorationTop
                or GameSceneKind.IdleExplorationEncounterList
                or GameSceneKind.ExplorationResult)
        {
            return (TopPopupKind.EncounterNoticeText, typeName, hasConfirm, hasCancel, false, false, false, false, hasCancel || hasConfirm, false, false, null);
        }

        if (popup.TryCast<SimpleSkipConfirmPopup>() != null)
        {
            return (TopPopupKind.SimpleSkipConfirm, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<ConfirmNoteButtonTwoPopup>() != null)
        {
            return (TopPopupKind.ConfirmNoteButton2, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<ErrorPopup>() is { } ep)
        {
            ReadErrorPopupTexts(ep, out string? liveTitle, out string? liveBody, out string? confirmText, out bool cancelClickable, out ErrorPopupHookMetadata? meta);
            bool safeRetry = ExceptionPopupClassifier.IsErrorConfirmSafeToRetry(
                confirmText,
                liveTitle,
                liveBody,
                meta?.OriginalTitle,
                meta?.OriginalMessage,
                meta,
                cancelClickable);
            return (safeRetry ? TopPopupKind.ErrorPopupRetryable : TopPopupKind.ErrorPopupFatal, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<NormalRecommendPopup>() != null || popup.TryCast<SkinRecommendPopup>() != null)
        {
            bool recClose = ResolveRecommendCloseButton(popup) != null;
            return (TopPopupKind.RecommendPack, typeName, false, recClose, false, false, false, false, recClose, false, false, null);
        }

        if (popup.TryCast<RecommendInfoPopup>() != null)
        {
            bool recClose = ResolveRecommendCloseButton(popup) != null;
            return (TopPopupKind.RecommendInfo, typeName, false, recClose, false, false, false, false, recClose, false, false, null);
        }

        if (popup.TryCast<WafCaptchaPopup>() != null)
        {
            return (TopPopupKind.WafCaptcha, typeName, false, false, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<BattleSessionConfirmPopup>() != null)
        {
            return (TopPopupKind.BattleSessionConfirm, typeName, false, false, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<ExitPopup>() != null)
        {
            return (TopPopupKind.ExitConfirm, typeName, false, false, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<VipRankUpPopup>() != null)
        {
            bool closeClickable = IsGenericPopupClosable(popup, hasConfirm, hasCancel);
            return (TopPopupKind.VipRankUp, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, false, null);
        }

        if (popup.TryCast<EventBonusQuestPopup>() is { } eb)
        {
            bool skipClickable = IsButtonClickable(eb._skipButton);
            bool closeClickable = IsGenericPopupClosable(popup, hasConfirm, hasCancel);
            return (TopPopupKind.EventBonusQuest, typeName, hasConfirm, hasCancel, false, false, false, false, closeClickable, false, skipClickable, null);
        }

        if (popup.TryCast<StaminaRecoveryJemConfirmPopup>() != null ||
            popup.TryCast<ChallengeCountRecoveryPopup>() != null)
        {
            return (TopPopupKind.UsePurchasePoint, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
        }

        if (popup.TryCast<TextWithNotePopup>() is { } twn)
        {
            string? liveTitle = twn._title != null ? twn._title.text : null;
            string? body = twn._text != null ? twn._text.text : null;
            string? note = twn._note != null ? twn._note.text : null;
            string? liveBody = string.IsNullOrWhiteSpace(note) ? body : (string.IsNullOrWhiteSpace(body) ? note : $"{body}\n{note}");
            PopupExceptionHooks.TryGetOriginalText(twn, out string? origTitle, out string? origBody);
            bool hasExplicitCancel = IsButtonClickable(ResolvePopupExplicitCancelButton(popup));
            var snap = new GlobalPopupSnapshot(
                Scene: sceneKind,
                Kind: GlobalPopupKind.TextWithNote,
                LiveTitle: liveTitle,
                LiveBody: liveBody,
                HookedOriginalTitle: origTitle,
                HookedOriginalBody: origBody,
                CancelButtonClickable: hasExplicitCancel,
                ConfirmButtonClickable: hasConfirm);
            var (disp, _) = ExceptionPopupClassifier.Classify(snap, new GlobalPopupGuardContext(DailyRoutineRunning: true));
            TopPopupKind mapped = disp == GlobalPopupDisposition.DismissSafeNotice
                ? TopPopupKind.SafeNoticeText
                : TopPopupKind.Unknown;
            return (mapped, typeName, hasConfirm, hasCancel, false, false, false, false, mapped == TopPopupKind.SafeNoticeText && IsGenericPopupClosable(popup, hasConfirm, hasCancel), false, false, null);
        }

        if (popup.TryCast<TextPopup>() is { } tp)
        {
            string? liveTitle = tp._titleText != null ? tp._titleText.text : null;
            string? liveBody = tp._contentText != null ? tp._contentText.text : null;
            PopupExceptionHooks.TryGetOriginalText(tp, out string? origTitle, out string? origBody);
            bool hasExplicitCancel = IsButtonClickable(ResolvePopupExplicitCancelButton(popup));
            var snap = new GlobalPopupSnapshot(
                Scene: sceneKind,
                Kind: GlobalPopupKind.TextNotice,
                LiveTitle: liveTitle,
                LiveBody: liveBody,
                HookedOriginalTitle: origTitle,
                HookedOriginalBody: origBody,
                CancelButtonClickable: hasExplicitCancel,
                ConfirmButtonClickable: hasConfirm);
            var (disp, _) = ExceptionPopupClassifier.Classify(snap, new GlobalPopupGuardContext(DailyRoutineRunning: true));
            TopPopupKind mapped = disp == GlobalPopupDisposition.DismissSafeNotice
                ? TopPopupKind.SafeNoticeText
                : TopPopupKind.Unknown;
            return (mapped, typeName, hasConfirm, hasCancel, false, false, false, false, mapped == TopPopupKind.SafeNoticeText && IsGenericPopupClosable(popup, hasConfirm, hasCancel), false, false, null);
        }

        return (TopPopupKind.Unknown, typeName, hasConfirm, hasCancel, false, false, false, false, false, false, false, null);
    }

    internal static bool IsGenericPopupClosable(PopupBase popup, bool hasConfirm, bool hasCancel)
    {
        if (hasCancel || hasConfirm)
        {
            return true;
        }

        if (IsButtonClickable(FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton")) ||
            IsButtonClickable(FindChildAppButton(popup.transform, "Box/Popup_Close")))
        {
            return true;
        }

        var buttonGroup = popup.GetComponent<PopupBaseButtonGroup>();
        if (buttonGroup != null)
        {
            if ((buttonGroup._closeButton != null && IsButtonClickable(buttonGroup._closeButton._button)) ||
                (buttonGroup._cancelButton != null && IsButtonClickable(buttonGroup._cancelButton._button)) ||
                (buttonGroup._outerAreaButton != null && IsButtonClickable(buttonGroup._outerAreaButton._button)))
            {
                return true;
            }
        }

        return false;
    }

    private static PresentBoxPopupState? ReadPresentBoxState(PresentBoxPopup popup)
    {
        PresentBoxPopupView? view = popup._popupView;
        if (view == null || popup._model == null)
        {
            return null;
        }

        bool batchClickable = IsButtonClickable(view._reciveButton);
        bool isEmpty = view._empty != null && view._empty.activeInHierarchy;

        int displayedUnclaimedCount = -1;
        if (view._remaindText != null &&
            view._remaindText.gameObject != null &&
            view._remaindText.gameObject.activeInHierarchy &&
            AutomationParsers.TryParseFraction(view._remaindText.text, out int unclaimed, out _))
        {
            displayedUnclaimedCount = unclaimed;
        }

        bool deadlineClickable = false;
        bool nonDeadlineClickable = false;
        if (view._tabGroupView != null && view._tabGroupView._tabViewList != null)
        {
            var tabs = view._tabGroupView._tabViewList;
            if (tabs.Count > 0 && tabs[0] != null && tabs[0]._toggleView != null)
            {
                deadlineClickable = IsButtonClickable(tabs[0]._toggleView._button);
            }

            if (tabs.Count > 1 && tabs[1] != null && tabs[1]._toggleView != null)
            {
                nonDeadlineClickable = IsButtonClickable(tabs[1]._toggleView._button);
            }
        }

        return new PresentBoxPopupState(
            CurrentTabIndex: (int)popup.TabIndex,
            IsBatchReceiveClickable: batchClickable,
            IsEmpty: isEmpty,
            DisplayedUnclaimedCount: displayedUnclaimedCount,
            DeadlineTabClickable: deadlineClickable,
            NonDeadlineTabClickable: nonDeadlineClickable);
    }

    private static bool IsSkipMaxNeededAndClickable(CountSelectView? countSelectView)
    {
        if (countSelectView == null || !IsButtonClickable(countSelectView._maxButton))
        {
            return false;
        }

        if (countSelectView._maxCount <= 1)
        {
            return false;
        }

        if (countSelectView._sliderView != null)
        {
            return countSelectView._sliderView.Value < countSelectView._maxCount;
        }

        if (countSelectView._currentSkipCountText != null &&
            int.TryParse(countSelectView._currentSkipCountText.text?.Trim(), out int currentCount))
        {
            return currentCount < countSelectView._maxCount;
        }

        return false;
    }

    internal static List<HomeFixedCharacterViewController> CollectLiveFixedHomeCharacters()
    {
        var result = new List<HomeFixedCharacterViewController>();
        HomeCharacterController? controller = FindInScene<HomeCharacterController>("Home");
        if (controller == null || !controller._canTapCharacter || !controller._isShow)
        {
            return result;
        }

        FixedCharacterController? fixedCtrl = controller._fixedController;
        var fixedHash = fixedCtrl != null ? fixedCtrl._fixedCharacterHash : null;
        if (fixedCtrl == null || fixedHash == null || fixedHash.Count == 0)
        {
            return result;
        }

        var fixedModelList = fixedCtrl._model != null
            ? fixedCtrl._model.FixedCharacterModelList
            : controller._model?.FixedCharacterModelList;

        var candidates = new List<HomeFixedCharacterViewController>();
        GameObject? parentGo = fixedCtrl._characterParent != null
            ? fixedCtrl._characterParent.gameObject
            : (controller._characterParent != null ? controller._characterParent.gameObject : null);

        if (parentGo != null && parentGo.activeInHierarchy)
        {
            var underParent = parentGo.GetComponentsInChildren<HomeFixedCharacterViewController>(includeInactive: false);
            if (underParent != null)
            {
                for (int i = 0; i < underParent.Count; i++)
                {
                    var item = underParent[i];
                    if (item != null)
                    {
                        candidates.Add(item);
                    }
                }
            }
        }
        else
        {
            int sceneCount = SceneManager.sceneCount;
            for (int s = 0; s < sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.name, "Home", StringComparison.Ordinal))
                {
                    continue;
                }

                var roots = scene.GetRootGameObjects();
                if (roots == null)
                {
                    continue;
                }

                for (int r = 0; r < roots.Length; r++)
                {
                    var rootGo = roots[r];
                    if (rootGo == null || !rootGo.activeInHierarchy)
                    {
                        continue;
                    }

                    var underRoot = rootGo.GetComponentsInChildren<HomeFixedCharacterViewController>(includeInactive: false);
                    if (underRoot != null)
                    {
                        for (int i = 0; i < underRoot.Count; i++)
                        {
                            var item = underRoot[i];
                            if (item != null)
                            {
                                candidates.Add(item);
                            }
                        }
                    }
                }
            }
        }

        var seenPointers = new HashSet<IntPtr>();
        for (int i = 0; i < candidates.Count; i++)
        {
            HomeFixedCharacterViewController fc = candidates[i];
            if (fc == null ||
                fc.gameObject == null ||
                !fc.gameObject.activeInHierarchy ||
                !fc._canOpenEventPopup ||
                !seenPointers.Add(fc.Pointer))
            {
                continue;
            }

            if (!fixedHash.Contains(fc))
            {
                continue;
            }

            HomeFixedCharacterModel? model = fc.Model;
            if (model == null)
            {
                continue;
            }

            if (fixedModelList != null && !ContainsFixedCharacterModel(fixedModelList, model))
            {
                continue;
            }

            HomeFixedCharacterView? view = fc._view;
            if (view == null)
            {
                continue;
            }

            if (view._collider != null && !view._collider.enabled)
            {
                continue;
            }

            if (view._characterColor != null && (view._characterColor._isForcing || view._characterColor._alpha <= 0.5f))
            {
                continue;
            }

            if (view._emote != null && view._emote._isForcing)
            {
                continue;
            }

            result.Add(fc);
        }

        return result;
    }

    private static bool ContainsFixedCharacterModel(
        Il2CppSystem.Collections.Generic.List<HomeFixedCharacterModel> list,
        HomeFixedCharacterModel target)
    {
        IntPtr targetPtr = target.Pointer;
        for (int i = 0; i < list.Count; i++)
        {
            HomeFixedCharacterModel? item = list[i];
            if (item != null && item.Pointer == targetPtr)
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<HomeGiftCandidate> CollectHomeGiftCandidates()
    {
        var liveFixed = CollectLiveFixedHomeCharacters();
        if (liveFixed.Count == 0)
        {
            return Array.Empty<HomeGiftCandidate>();
        }

        var candidates = new List<HomeGiftCandidate>(liveFixed.Count);
        for (int i = 0; i < liveFixed.Count; i++)
        {
            HomeFixedCharacterViewController fc = liveFixed[i];
            HomeFixedCharacterModel? model = fc.Model;
            if (model == null)
            {
                continue;
            }

            candidates.Add(new HomeGiftCandidate(
                CharacterId: model.MCharacterId,
                VisitorId: model.MVisitorId,
                IsFixedCharacter: true,
                EventTypeCode: (int)model.HomeEventType,
                HasEvent: model.HasEvent,
                HasStoryEventBubble: HasStoryEventBubbleMarker(fc)));
        }

        return candidates;
    }

    private static void ReadQuestSelectCounts(out int? unionRemaining, out int? disasterRemaining)
    {
        unionRemaining = null;
        disasterRemaining = null;

        var ctrl = FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        if (ctrl == null)
        {
            return;
        }

        QuestSelectButton? unionBtn = ResolveActiveUnionQuestButton(ctrl);
        if (unionBtn != null && unionBtn._valueText != null &&
            AutomationParsers.TryParseFraction(unionBtn._valueText.text, out int unionCur, out _))
        {
            unionRemaining = unionCur;
        }

        if (ctrl._disasterButton != null && ctrl._disasterButton._valueText != null &&
            AutomationParsers.TryParseFraction(ctrl._disasterButton._valueText.text, out int disasterCur, out _))
        {
            disasterRemaining = disasterCur;
        }
    }

    private static IReadOnlyList<UnionTowerState> CollectUnionTowers()
    {
        var ctrl = FindInScene<Project.UnionRequest.Top.SubViewController>("UnionRequest");
        if (ctrl == null || ctrl._unionContentViews == null || ctrl._model == null)
        {
            return Array.Empty<UnionTowerState>();
        }

        var towers = new List<UnionTowerState>();
        var views = ctrl._unionContentViews;
        for (int i = 0; i < views.Length; i++)
        {
            var view = views[i];
            if (view == null || view.gameObject == null || !view.gameObject.activeInHierarchy)
            {
                continue;
            }

            bool buttonClickable = IsButtonClickable(view._challengeButton);
            IUnionRequestContentViewModel? model = view._model;
            if (model != null)
            {
                bool openObjActive = view._openRootObject == null || view._openRootObject.activeInHierarchy;
                bool isOpen = model.IsOpeningStage && openObjActive;
                bool entryReady = (model.CanChallenge || model.CanSkip) && buttonClickable;
                towers.Add(new UnionTowerState(
                    Index: i,
                    UnionKey: model.UnionType.ToString(),
                    IsOpen: isOpen,
                    RemainingCount: model.ChallengeRemainingCount,
                    MaxCount: model.ChallengeMaxCount,
                    CanChallenge: model.CanChallenge,
                    CanSkip: model.CanSkip,
                    IsEntryButtonClickable: entryReady));
                continue;
            }

            bool fallbackOpen = view._openRootObject != null && view._openRootObject.activeInHierarchy;
            int rem = 0;
            int max = 0;
            if (view._challengeCountText != null)
            {
                AutomationParsers.TryParseFraction(view._challengeCountText.text, out rem, out max);
            }

            towers.Add(new UnionTowerState(
                Index: i,
                UnionKey: view._unionType.ToString(),
                IsOpen: fallbackOpen,
                RemainingCount: rem,
                MaxCount: max,
                CanChallenge: buttonClickable,
                CanSkip: true,
                IsEntryButtonClickable: buttonClickable));
        }

        return towers;
    }

    private static IReadOnlyList<DisasterSlotState> CollectDisasterSlots(out bool isPlayingInAnimations)
    {
        isPlayingInAnimations = false;
        var ctrl = FindInScene<Project.Disaster.Top.SubViewController>("DisasterTop");
        if (ctrl == null)
        {
            return Array.Empty<DisasterSlotState>();
        }

        isPlayingInAnimations = ctrl._isPlayingDisasterInAnimations;

        var thumbs = ctrl._disasterThumbnails;
        var slotModels = ctrl._disasterInfoModel?.SlotModels;
        if (thumbs == null || slotModels == null)
        {
            return Array.Empty<DisasterSlotState>();
        }

        int count = Math.Min(thumbs.Length, slotModels.Length);
        var slots = new List<DisasterSlotState>(count);

        for (int i = 0; i < count; i++)
        {
            DisasterThumbnail? thumb = thumbs[i];
            DisasterSlotModel? model = slotModels[i];
            if (thumb == null || model == null)
            {
                continue;
            }

            bool isNormalArea = thumb.transform != null &&
                                thumb.transform.parent != null &&
                                thumb.transform.parent.parent != null &&
                                string.Equals(thumb.transform.parent.parent.name, "DisasterArea", StringComparison.Ordinal);

            Transform? waitingNode = thumb.transform?.Find("RootUI/Anim/Waiting");
            Transform? noneNode = thumb.transform?.Find("RootUI/Anim/None");
            bool waitingActive = waitingNode != null && waitingNode.gameObject != null && waitingNode.gameObject.activeInHierarchy;
            bool noneActive = noneNode != null && noneNode.gameObject != null && noneNode.gameObject.activeInHierarchy;

            bool uiActive = isNormalArea &&
                            thumb.gameObject != null &&
                            thumb.gameObject.activeInHierarchy &&
                            waitingActive &&
                            !noneActive &&
                            IsButtonClickable(thumb._mainButton);

            bool specialLvActive = thumb._specialLvTextRoot != null && thumb._specialLvTextRoot.activeInHierarchy;

            slots.Add(new DisasterSlotState(
                SlotIndex: i,
                IsDisasterSet: model.IsDisasterSet,
                IsSpecialBoss: model.IsSpecialBoss,
                IsNormalAreaUiActive: uiActive,
                IsSpecialLvBadgeActive: specialLvActive));
        }

        return slots;
    }

    private static void ReadHomeButtonsAndBadges(
        out bool? hasClearMission,
        out int? presentCount,
        out bool missionButtonClickable,
        out bool presentBoxButtonClickable)
    {
        hasClearMission = null;
        presentCount = null;
        missionButtonClickable = false;
        presentBoxButtonClickable = false;

        var ctrl = FindInScene<Project.Home.ButtonViewController>("Home");
        if (ctrl == null)
        {
            return;
        }

        ButtonView? view = ctrl._buttonView;
        if (ctrl._model != null)
        {
            hasClearMission = ctrl._model.HasClearMission;

            string? presentText = ctrl._model.PresentCountText;
            if (presentText != null)
            {
                string trimmed = presentText.Trim();
                if (trimmed.Length == 0 || string.Equals(trimmed, "0", StringComparison.Ordinal))
                {
                    presentCount = 0;
                }
                else if (int.TryParse(trimmed.TrimEnd('+'), out int parsedCount))
                {
                    presentCount = Math.Max(1, parsedCount);
                }
                else
                {
                    presentCount = 1;
                }
            }
            else if (view != null && view._presentBox != null && view._presentBox._badge != null)
            {
                presentCount = view._presentBox._badge.activeInHierarchy ? 1 : 0;
            }
        }

        if (view != null)
        {
            missionButtonClickable = view._mission != null && IsButtonClickable(view._mission._button);
            presentBoxButtonClickable = view._presentBox != null && IsButtonClickable(view._presentBox._button);
        }
    }

    private static void ReadPaymentShopState(
        out bool loaded,
        out int currentSubCategory,
        out IReadOnlyList<PaymentSubTabState> subTabs,
        out IReadOnlyList<PaymentFreeItemCandidate> freeItems)
    {
        loaded = false;
        currentSubCategory = -1;
        var tabStates = new List<PaymentSubTabState>();
        var itemCandidates = new List<PaymentFreeItemCandidate>();
        subTabs = tabStates;
        freeItems = itemCandidates;

        var subScene = FindInScene<Project.Shop.PaymentShop.SubScene>("Shop");
        if (subScene == null)
        {
            return;
        }

        PaymentShopViewService? shopService = subScene._subService != null ? subScene._subService._paymentShopViewService : null;
        PaymentItemModelStore? store = shopService != null ? shopService._paymentItemModelStore : null;
        PaymentShopViewController? viewCtrl = subScene._viewController;
        PaymentItemListViewController? listCtrl = viewCtrl != null ? viewCtrl._paymentItemListViewController : null;

        if (shopService == null || store == null || listCtrl == null)
        {
            return;
        }

        long mainCategoryId = shopService._selectingMPaymentCategoryId;
        currentSubCategory = shopService._selectingSubCategory;
        PaymentItemScrollViewService? scroller = ResolveActivePaymentScroller(listCtrl);

        if (mainCategoryId <= 0 ||
            store._categoryModels == null ||
            store._categoryModels.Count == 0 ||
            scroller == null ||
            scroller._viewModels == null)
        {
            return;
        }

        var viewModels = scroller._viewModels;
        var activeViewsByIndex = new Dictionary<int, PaymentItemContentView>();
        var views = scroller.GetComponentsInChildren<PaymentItemContentView>(includeInactive: false);
        if (views != null)
        {
            for (int i = 0; i < views.Count; i++)
            {
                PaymentItemContentView? v = views[i];
                if (v != null && v.gameObject != null && v.gameObject.activeInHierarchy && v._index >= 0)
                {
                    activeViewsByIndex[v._index] = v;
                }
            }
        }

        if (viewModels.Count > 0 && activeViewsByIndex.Count == 0)
        {
            return;
        }

        loaded = true;

        if (listCtrl._subCategoryRoot != null &&
            listCtrl._subCategoryRoot.activeInHierarchy &&
            listCtrl._subTabGroup != null &&
            listCtrl._subTabGroup._tabGroup != null &&
            listCtrl._subTabGroup._tabGroup._tabViewList != null)
        {
            var tabList = listCtrl._subTabGroup._tabGroup._tabViewList;
            for (int i = 0; i < tabList.Count; i++)
            {
                TabView? tabView = tabList[i];
                if (tabView == null)
                {
                    continue;
                }

                PaymentCategoryTab? catTab = tabView.TryCast<PaymentCategoryTab>();
                if (catTab == null)
                {
                    continue;
                }

                bool isActive = catTab.gameObject != null && catTab.gameObject.activeInHierarchy;
                ToggleView? toggle = catTab.ToggleView;
                bool isSelected = toggle != null && toggle.IsOn;
                bool isClickable = toggle != null && IsButtonClickable(toggle._button);
                bool hasFreeItem = false;

                if (isActive)
                {
                    PaymentCategoryModel? catModel = store.GetByMainCategoryType(
                        mainCategoryId,
                        new Il2CppSystem.Nullable<int>(catTab.CategoryType));
                    hasFreeItem = catModel != null && catModel.HasPurchasableFreeItem();
                }

                tabStates.Add(new PaymentSubTabState(
                    TabIndex: i,
                    CategoryType: catTab.CategoryType,
                    IsSelected: isSelected,
                    IsActive: isActive,
                    IsClickable: isClickable,
                    HasPurchasableFreeItem: hasFreeItem));
            }
        }

        for (int i = 0; i < viewModels.Count; i++)
        {
            IPaymentItemContentViewModel? vm = viewModels[i];
            if (vm == null)
            {
                continue;
            }

            if (!TryReadPaymentViewModelInfo(
                    vm,
                    out long masterId,
                    out int subCatType,
                    out bool isFree,
                    out int cost,
                    out bool isRemainingStock))
            {
                continue;
            }

            bool isClickable = false;
            if (activeViewsByIndex.TryGetValue(i, out PaymentItemContentView? contentView))
            {
                bool soldOut = contentView._soldOutObject != null && contentView._soldOutObject.activeInHierarchy;
                bool purchased = contentView._purchasedObject != null && contentView._purchasedObject.activeInHierarchy;
                isClickable = !soldOut && !purchased && IsButtonClickable(contentView._button);
            }

            itemCandidates.Add(new PaymentFreeItemCandidate(
                ItemIndex: i,
                PaymentMasterId: masterId,
                SubCategoryType: subCatType,
                IsFree: isFree,
                Cost: cost,
                IsRemainingStock: isRemainingStock,
                IsClickable: isClickable));
        }
    }

    internal static PaymentItemScrollViewService? ResolveActivePaymentScroller(PaymentItemListViewController? listCtrl)
    {
        if (listCtrl == null)
        {
            return null;
        }

        if (listCtrl._currentDisplayScroller != null &&
            listCtrl._currentDisplayScroller.gameObject != null &&
            listCtrl._currentDisplayScroller.gameObject.activeInHierarchy)
        {
            return listCtrl._currentDisplayScroller;
        }

        if (listCtrl._subCategoryScroller != null &&
            listCtrl._subCategoryScroller.gameObject != null &&
            listCtrl._subCategoryScroller.gameObject.activeInHierarchy)
        {
            return listCtrl._subCategoryScroller;
        }

        if (listCtrl._allAreaScroller != null &&
            listCtrl._allAreaScroller.gameObject != null &&
            listCtrl._allAreaScroller.gameObject.activeInHierarchy)
        {
            return listCtrl._allAreaScroller;
        }

        return null;
    }

    private static HomeMissionState? CollectHomeMissionState()
    {
        var vc = FindInScene<Project.Home.Mission.MissionViewController>("Home");
        if (vc == null)
        {
            return null;
        }

        var missions = vc._missions;
        if (missions == null || missions.Count == 0)
        {
            return new HomeMissionState(IsLoaded: false, UnreceivedCount: 0, IsBulkReceiveClickable: false);
        }

        int unreceivedCount = 0;
        for (int key = 0; key <= 16; key++)
        {
            if (!missions.TryGetValue(key, out var list) || list == null)
            {
                continue;
            }

            for (int i = 0; i < list.Count; i++)
            {
                MissionCellModel? cell = list[i];
                if (cell != null && cell.StatusType == MissionStatusType.Unreceived)
                {
                    unreceivedCount++;
                }
            }
        }

        bool bulkClickable = IsButtonClickable(vc._allReceive);
        return new HomeMissionState(
            IsLoaded: true,
            UnreceivedCount: unreceivedCount,
            IsBulkReceiveClickable: bulkClickable);
    }

    internal static OthersBattleResultViewController? FindExplorationResultController(string rawSceneName)
    {
        var topScene = FindSceneRootComponent<Project.BattleResult.ExplorationResult.TopScene>();
        if (topScene != null &&
            topScene._battleResultTopSubViewController != null &&
            topScene._battleResultTopSubViewController._currentBattleResultViewController != null)
        {
            var current = topScene._battleResultTopSubViewController._currentBattleResultViewController.TryCast<OthersBattleResultViewController>();
            if (current != null && current.gameObject != null && current.gameObject.activeInHierarchy)
            {
                return current;
            }
        }

        if (!string.IsNullOrEmpty(rawSceneName))
        {
            var byRaw = FindInScene<OthersBattleResultViewController>(rawSceneName);
            if (byRaw != null)
            {
                return byRaw;
            }
        }

        string? sceneConst = Project.BattleResult.ExplorationResult.TopScene.SceneName;
        if (!string.IsNullOrEmpty(sceneConst) && !string.Equals(sceneConst, rawSceneName, StringComparison.Ordinal))
        {
            var byConst = FindInScene<OthersBattleResultViewController>(sceneConst);
            if (byConst != null)
            {
                return byConst;
            }
        }

        return FindInScene<OthersBattleResultViewController>("ExplorationResult");
    }

    private static IdleExplorationTopState CollectIdleExplorationTopState()
    {
        var ctrl = FindInScene<Project.IdleExploration.Top.SubViewController>("IdleExploration");
        if (ctrl == null || ctrl._model == null)
        {
            return new IdleExplorationTopState(
                IsLoaded: false,
                EncounterCount: 0,
                RemainingChallengeCount: null,
                IsEncounterListButtonClickable: false);
        }

        int? remainingCount = null;
        if (ctrl._userData != null)
        {
            try
            {
                TimedParameterData? supply = EncounterUtility.GetEncounterChallengeSupply(ctrl._userData);
                if (supply != null)
                {
                    remainingCount = supply.Amount;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[Automation] Failed to read EncounterChallengeSupply on IdleExplorationTop: {ex.Message}");
            }
        }

        return new IdleExplorationTopState(
            IsLoaded: true,
            EncounterCount: ctrl._model.EncounterCount,
            RemainingChallengeCount: remainingCount,
            IsEncounterListButtonClickable: IsButtonClickable(ctrl._encounterQuestButton));
    }

    private static EncounterQuestListState CollectEncounterQuestListState()
    {
        var ctrl = FindInScene<Project.IdleExploration.EncounterQuestList.SubViewController>("IdleExploration");
        if (ctrl == null || ctrl._encounterQuestModels == null || ctrl._encounterSupplyData == null)
        {
            return new EncounterQuestListState(
                IsLoaded: false,
                RemainingChallengeCount: 0,
                MaxChallengeCount: 0,
                Quests: Array.Empty<EncounterQuestItemState>());
        }

        var models = ctrl._encounterQuestModels;
        var activeViewsByIndex = new Dictionary<int, EncounterQuestContentView>();
        var contentViews = ctrl._encounterQuestListViewService != null
            ? ctrl._encounterQuestListViewService.ContentViewList
            : null;
        if (contentViews != null)
        {
            for (int i = 0; i < contentViews.Count; i++)
            {
                ScrollContentView<EncounterQuestContentView>? item = contentViews[i];
                if (item == null || item.Index < 0 || item.Content == null)
                {
                    continue;
                }

                EncounterQuestContentView content = item.Content;
                if (content.gameObject != null && content.gameObject.activeInHierarchy)
                {
                    activeViewsByIndex[item.Index] = content;
                }
            }
        }

        if (models.Count > 0 && activeViewsByIndex.Count == 0)
        {
            return new EncounterQuestListState(
                IsLoaded: false,
                RemainingChallengeCount: ctrl._encounterSupplyData.Amount,
                MaxChallengeCount: ctrl._encounterSupplyData.Capacity,
                Quests: Array.Empty<EncounterQuestItemState>());
        }

        var items = new List<EncounterQuestItemState>(models.Count);
        for (int i = 0; i < models.Count; i++)
        {
            EncounterQuestModel? model = models[i];
            if (model == null)
            {
                continue;
            }

            EncounterQuestCategory category = model.EncountType switch
            {
                EncountType.CampaignBonus => EncounterQuestCategory.CampaignBonus,
                EncountType.Campaign => EncounterQuestCategory.Campaign,
                _ => EncounterQuestCategory.Default
            };

            var rewardEntries = new List<EncounterRewardEntry>();
            var rewards = model.EncounterQuestRewards;
            if (rewards != null)
            {
                for (int r = 0; r < rewards.Length; r++)
                {
                    MEncounterQuestRewards? reward = rewards[r];
                    if (reward == null)
                    {
                        continue;
                    }

                    int itemTypeCode = -1;
                    try
                    {
                        itemTypeCode = (int)Project.Common.IItemModel.FetchItemType(
                            (Project.Master.ContentType)reward.content_type,
                            reward.content_id);
                    }
                    catch
                    {
                        itemTypeCode = -1;
                    }

                    rewardEntries.Add(new EncounterRewardEntry(
                        ContentTypeCode: reward.content_type,
                        ItemTypeCode: itemTypeCode,
                        Amount: reward.amount));
                }
            }

            var (isExpReward, primaryAmount, totalAmount) = EncounterQuestSelector.EvaluateRewards(rewardEntries);

            bool isTimeOver = false;
            try
            {
                isTimeOver = EncounterQuestTimeLimitUtility.IsEncounterQuestTimeOver(model.EndAt, withDepartMargin: true);
            }
            catch
            {
                isTimeOver = false;
            }

            bool isClickable = activeViewsByIndex.TryGetValue(i, out EncounterQuestContentView? activeView) &&
                               IsButtonClickable(activeView._challengeButton);

            items.Add(new EncounterQuestItemState(
                Index: i,
                TEncounterQuestId: model.TEncounterQuestId,
                MEncounterQuestId: model.MEncounterQuestId,
                Category: category,
                IsExpReward: isExpReward,
                PrimaryRewardAmount: primaryAmount,
                TotalRewardAmount: totalAmount,
                CanSkip: model.CanSkip,
                IsTimeOver: isTimeOver,
                IsChallengeButtonClickable: isClickable));
        }

        return new EncounterQuestListState(
            IsLoaded: true,
            RemainingChallengeCount: ctrl._encounterSupplyData.Amount,
            MaxChallengeCount: ctrl._encounterSupplyData.Capacity,
            Quests: items);
    }

    private static ExplorationResultState CollectExplorationResultState(string rawSceneName)
    {
        OthersBattleResultViewController? vc = FindExplorationResultController(rawSceneName);
        if (vc == null || vc._model == null)
        {
            return new ExplorationResultState(
                IsLoaded: false,
                Outcome: BattleOutcomeKind.Unknown,
                IsNextButtonClickable: false);
        }

        BattleResultType resultType = vc._model.ResultType;
        BattleOutcomeKind outcome;
        try
        {
            BattleResultClearStatusViewController.Status clearStatus = BattleResultViewControllerBase.ResolveCommonBattleClearStatus(resultType);
            outcome = clearStatus == BattleResultClearStatusViewController.Status.Clear ||
                      clearStatus == BattleResultClearStatusViewController.Status.Finish
                ? BattleOutcomeKind.Win
                : BattleOutcomeKind.Lose;
        }
        catch
        {
            outcome = resultType is BattleResultType.Win or BattleResultType.DefeatWin or BattleResultType.QuestFinish
                ? BattleOutcomeKind.Win
                : BattleOutcomeKind.Lose;
        }

        return new ExplorationResultState(
            IsLoaded: true,
            Outcome: outcome,
            IsNextButtonClickable: IsButtonClickable(vc._nextButton));
    }
}
