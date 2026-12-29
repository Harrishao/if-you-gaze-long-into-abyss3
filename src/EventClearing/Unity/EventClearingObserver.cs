using System;
using System.Collections.Generic;
using Absf;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using Project;
using Project.BattleResult;
using Project.Common.Scroller;
using Project.Ingame;
using Project.MainStory.StaminaRecovery;
using Project.Novel;
using Project.Outgame;
using Project.Outgame.ChallengeCountRecoveryPopup;
using Project.Outgame.Event;
using Project.Outgame.UIParts;
using Project.QuestSelect.SpecialQuest;
using Project.StoryEvent;
using Project.StoryEvent.Top;
using Project.User;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Unity;

public static class EventClearingObserver
{
    private static readonly StageType[] BattleStageTypes =
    {
        StageType.Quest,
        StageType.Boss,
        StageType.Challenge,
        StageType.Disaster
    };

    private static readonly DifficultyType[] DifficultyTypes =
    {
        DifficultyType.Normal,
        DifficultyType.Hard,
        DifficultyType.Nightmare
    };

    public static EventClearingScreenState Observe(long targetEventId)
    {
        var (sceneKind, rawSceneName) = GameStateObserver.DetectScene();
        bool isInputBlocked = GameStateObserver.DetectInputBlocked();

        GameStateObserver.FindGlobalFooter(out bool hasGlobalFooter);
        bool hasGlobalBackButton = GameStateObserver.FindGlobalBackButton() != null;

        PopupBase? topPopup = GameStateObserver.ResolveTopMostPopup();
        bool topPopupIsClosing = topPopup != null && topPopup.IsClosing;
        var (popupKind, popupTypeName, confirmClickable, cancelClickable, closeClickable, pagerRightClickable) =
            InspectPopup(topPopup, sceneKind);

        QuestSelectEventBannerState? bannerState = sceneKind == GameSceneKind.QuestSelect
            ? ObserveQuestSelectBanner(targetEventId)
            : null;

        StoryEventScreenSnapshot? storyEventState = sceneKind == GameSceneKind.StoryEvent
            ? ObserveStoryEvent()
            : null;

        NovelScreenSnapshot? novelState = sceneKind == GameSceneKind.Novel
            ? ObserveNovel()
            : null;

        BattleResultSnapshot? explorationResult = sceneKind == GameSceneKind.ExplorationResult
            ? ObserveExplorationResult(rawSceneName)
            : null;

        BattleResultSnapshot? disasterResult = sceneKind == GameSceneKind.DisasterResult
            ? ObserveDisasterResult()
            : null;

        return new EventClearingScreenState(
            Scene: sceneKind,
            RawSceneName: rawSceneName,
            IsInputBlocked: isInputBlocked,
            HasGlobalFooter: hasGlobalFooter,
            HasGlobalBackButton: hasGlobalBackButton,
            TopPopup: popupKind,
            TopPopupTypeName: popupTypeName,
            TopPopupIsClosing: topPopupIsClosing,
            TopPopupConfirmClickable: confirmClickable,
            TopPopupCancelClickable: cancelClickable,
            TopPopupCloseClickable: closeClickable,
            TopPopupPagerRightClickable: pagerRightClickable,
            QuestSelectBanner: bannerState,
            StoryEvent: storyEventState,
            Novel: novelState,
            ExplorationResult: explorationResult,
            DisasterResult: disasterResult);
    }

    private static (
        EventClearingPopupKind Kind,
        string? TypeName,
        bool ConfirmClickable,
        bool CancelClickable,
        bool CloseClickable,
        bool PagerRightClickable) InspectPopup(PopupBase? popup, GameSceneKind sceneKind)
    {
        if (popup == null)
        {
            return (EventClearingPopupKind.None, null, false, false, false, false);
        }

        string? typeName = popup.GetIl2CppType()?.FullName;
        bool confirmClickable = GameStateObserver.IsButtonClickable(GameStateObserver.ResolvePopupConfirmButton(popup));
        bool cancelClickable = GameStateObserver.IsButtonClickable(GameStateObserver.ResolvePopupCancelButton(popup));

        if (popup.TryCast<StaminaRecoveryPopup>() != null)
        {
            return (EventClearingPopupKind.StaminaRecovery, typeName, false, cancelClickable, false, false);
        }

        if (popup.TryCast<StoryEventQuestDetailPopup>() != null)
        {
            return (EventClearingPopupKind.StoryEventQuestDetail, typeName, confirmClickable, cancelClickable, false, false);
        }

        if (popup.TryCast<NovelSkipPopup>() != null)
        {
            return (EventClearingPopupKind.NovelSkipConfirm, typeName, confirmClickable, cancelClickable, false, false);
        }

        if (popup.TryCast<ConfirmButtonTwoPopup>() != null)
        {
            return (EventClearingPopupKind.StoryPlayConfirm, typeName, confirmClickable, cancelClickable, false, false);
        }

        var imageBanner = popup.TryCast<ImageBannerPopup>();
        if (imageBanner != null)
        {
            AppButton? bannerCloseBtn = imageBanner._closeButtonObject != null
                ? (imageBanner._closeButtonObject.GetComponent<AppButton>() ??
                   imageBanner._closeButtonObject.GetComponentInChildren<AppButton>(false))
                : null;
            bannerCloseBtn ??= GameStateObserver.FindChildAppButton(popup.transform, "Content/Button_Close");
            bool bannerCloseClickable = GameStateObserver.IsButtonClickable(bannerCloseBtn);
            bool pagerRight = imageBanner._pagerView != null && GameStateObserver.IsButtonClickable(imageBanner._pagerView._rightButton);
            return (EventClearingPopupKind.ImageBanner, typeName, false, cancelClickable, bannerCloseClickable, pagerRight);
        }

        if (popup.TryCast<QuestClearRewardNotifyPopup>() != null)
        {
            bool clearClose = GameStateObserver.IsButtonClickable(
                GameStateObserver.FindChildAppButton(popup.transform, "Box/Parent/FullScreenCloseButton"));
            return (EventClearingPopupKind.ClearReward, typeName, false, cancelClickable, clearClose, false);
        }

        var rewardPopup = popup.TryCast<RewardPopup>();
        if (rewardPopup != null)
        {
            bool rewardClose = GameStateObserver.IsButtonClickable(rewardPopup._button) ||
                               GameStateObserver.IsButtonClickable(
                                   GameStateObserver.FindChildAppButton(popup.transform, "Box/Parent/FullScreenButton"));
            return (EventClearingPopupKind.RewardPopup, typeName, false, cancelClickable, rewardClose, false);
        }

        if (popup.TryCast<Project.Equipment.MileageResultPopup>() != null)
        {
            bool closeOk = GameStateObserver.IsGenericPopupClosable(popup, confirmClickable, cancelClickable);
            return (EventClearingPopupKind.EquipmentDisassemblyResult, typeName, false, cancelClickable, closeOk, false);
        }

        if (popup.TryCast<Project.Equipment.MileageLevelUpPopup>() != null)
        {
            bool closeOk = GameStateObserver.IsGenericPopupClosable(popup, confirmClickable, cancelClickable);
            return (EventClearingPopupKind.EquipmentMileageLevelUp, typeName, false, cancelClickable, closeOk, false);
        }

        if (popup.TryCast<Project.Equipment.ConfirmMaxEquipmentPopup>() != null ||
            popup.TryCast<Project.Equipment.ConfirmAutoDisassemblyPopup>() != null)
        {
            return (EventClearingPopupKind.EquipmentDisassemblyConfirm, typeName, false, cancelClickable, false, false);
        }

        if (popup.TryCast<UsePurchasePointPopup>() != null ||
            popup.TryCast<StaminaRecoveryJemConfirmPopup>() != null ||
            popup.TryCast<ChallengeCountRecoveryPopup>() != null)
        {
            return (EventClearingPopupKind.UnsafePurchaseConfirm, typeName, false, cancelClickable, false, false);
        }

        if (popup.TryCast<TextWithNotePopup>() is { } textWithNote)
        {
            string? liveTitle = textWithNote._title != null ? textWithNote._title.text : null;
            string? body = textWithNote._text != null ? textWithNote._text.text : null;
            string? note = textWithNote._note != null ? textWithNote._note.text : null;
            string? liveBody = string.IsNullOrWhiteSpace(note) ? body : (string.IsNullOrWhiteSpace(body) ? note : $"{body}\n{note}");
            PopupExceptionHooks.TryGetOriginalText(textWithNote, out string? origTitle, out string? origBody);
            bool hasExplicitCancel = GameStateObserver.IsButtonClickable(GameStateObserver.ResolvePopupExplicitCancelButton(popup));
            var snap = new GlobalPopupSnapshot(
                Scene: sceneKind,
                Kind: GlobalPopupKind.TextWithNote,
                LiveTitle: liveTitle,
                LiveBody: liveBody,
                HookedOriginalTitle: origTitle,
                HookedOriginalBody: origBody,
                CancelButtonClickable: hasExplicitCancel,
                ConfirmButtonClickable: confirmClickable);
            var (disp, _) = ExceptionPopupClassifier.Classify(snap, new GlobalPopupGuardContext(EventClearingActive: true));
            if (disp == GlobalPopupDisposition.DismissSafeNotice)
            {
                bool closeOk = GameStateObserver.IsGenericPopupClosable(popup, confirmClickable, cancelClickable);
                return (EventClearingPopupKind.SafeNoticeText, typeName, confirmClickable, cancelClickable, closeOk, false);
            }
        }

        if (popup.TryCast<TextPopup>() is { } textPopup)
        {
            string? liveTitle = textPopup._titleText != null ? textPopup._titleText.text : null;
            string? liveBody = textPopup._contentText != null ? textPopup._contentText.text : null;
            PopupExceptionHooks.TryGetOriginalText(textPopup, out string? origTitle, out string? origBody);
            bool hasExplicitCancel = GameStateObserver.IsButtonClickable(GameStateObserver.ResolvePopupExplicitCancelButton(popup));
            var snap = new GlobalPopupSnapshot(
                Scene: sceneKind,
                Kind: GlobalPopupKind.TextNotice,
                LiveTitle: liveTitle,
                LiveBody: liveBody,
                HookedOriginalTitle: origTitle,
                HookedOriginalBody: origBody,
                CancelButtonClickable: hasExplicitCancel,
                ConfirmButtonClickable: confirmClickable);
            var (disp, _) = ExceptionPopupClassifier.Classify(snap, new GlobalPopupGuardContext(EventClearingActive: true));
            if (disp == GlobalPopupDisposition.DismissSafeNotice)
            {
                bool closeOk = GameStateObserver.IsGenericPopupClosable(popup, confirmClickable, cancelClickable);
                return (EventClearingPopupKind.SafeNoticeText, typeName, confirmClickable, cancelClickable, closeOk, false);
            }
        }

        return (EventClearingPopupKind.Unknown, typeName, confirmClickable, cancelClickable, false, false);
    }

    internal static EventBannerViewController? FindQuestSelectEventBannerController()
    {
        var questCtrl = GameStateObserver.FindInScene<Project.QuestSelect.Top.SubViewController>("QuestSelect");
        return questCtrl != null ? questCtrl._eventBannerViewController : null;
    }

    private static QuestSelectEventBannerState ObserveQuestSelectBanner(long targetEventId)
    {
        EventBannerViewController? bannerCtrl = FindQuestSelectEventBannerController();
        if (bannerCtrl == null || bannerCtrl._specialQuestModel == null)
        {
            return new QuestSelectEventBannerState(false, false, 0, 0, null, false, false, false, false, false, false);
        }

        var pages = bannerCtrl._specialQuestModel.EventBannerViewModels;
        int pageCount = pages != null ? pages.Count : 0;
        int? targetPage = null;
        bool modelLocked = false;
        bool modelReceiving = false;

        if (pages != null)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                EventBannerViewModel? vm = pages[i];
                if (vm == null)
                {
                    continue;
                }

                EventModel? matched = null;
                if (vm.Left != null && vm.Left.MEventId == targetEventId)
                {
                    matched = vm.Left;
                }
                else if (vm.Right != null && vm.Right.MEventId == targetEventId)
                {
                    matched = vm.Right;
                }

                if (matched != null)
                {
                    targetPage = i;
                    modelLocked = matched.IsFeatureLocked;
                    modelReceiving = matched.EventEndTerm != null && matched.EventEndTerm.IsAfterEnd;
                    break;
                }
            }
        }

        EventContentView? focusedView = FindFocusedEventContentView(bannerCtrl, targetEventId);
        bool visible = focusedView != null && focusedView.gameObject != null && focusedView.gameObject.activeInHierarchy;
        bool clickable = visible && focusedView != null && GameStateObserver.IsButtonClickable(focusedView._button);
        bool locked = modelLocked || (visible && focusedView?._lockedObjectRoot != null && focusedView._lockedObjectRoot.activeInHierarchy);
        bool receiving = modelReceiving || (visible && focusedView?._closeAtRoot != null && focusedView._closeAtRoot.activeInHierarchy);

        return new QuestSelectEventBannerState(
            IsLoaded: true,
            IsPlayingAnimation: bannerCtrl._isPlayingAnimation,
            FocusPageIndex: bannerCtrl.FocusIndex,
            PageCount: pageCount,
            TargetEventPageIndex: targetPage,
            TargetBannerVisibleOnFocusPage: visible,
            TargetBannerClickable: clickable,
            TargetBannerLocked: locked,
            TargetBannerReceivingPeriod: receiving,
            LeftButtonClickable: GameStateObserver.IsButtonClickable(bannerCtrl._leftButton),
            RightButtonClickable: GameStateObserver.IsButtonClickable(bannerCtrl._rightButton));
    }

    internal static EventContentView? FindFocusedEventContentView(EventBannerViewController bannerCtrl, long targetEventId)
    {
        var banners = bannerCtrl._banners;
        if (banners == null)
        {
            return null;
        }

        int focusIndex = bannerCtrl.FocusIndex;
        for (int i = 0; i < banners.Length; i++)
        {
            EventBannerView? view = banners[i];
            if (view == null || view.gameObject == null || !view.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (bannerCtrl.GetModelIndex(view) != focusIndex)
            {
                continue;
            }

            if (view._left != null && view._left._model != null && view._left._model.MEventId == targetEventId)
            {
                return view._left;
            }

            if (view._right != null && view._right._model != null && view._right._model.MEventId == targetEventId)
            {
                return view._right;
            }
        }

        return null;
    }

    internal static Project.StoryEvent.TopScene? FindStoryEventTopScene() =>
        GameStateObserver.FindSceneRootComponent<Project.StoryEvent.TopScene>();

    private static StoryEventScreenSnapshot ObserveStoryEvent()
    {
        Project.StoryEvent.TopScene? topScene = FindStoryEventTopScene();
        Project.StoryEvent.Top.SubViewController? subVc = topScene != null ? topScene._topSubViewController : null;
        StoryEventModel? model = subVc != null ? subVc._model : null;
        StageSelectViewController? selectVc = subVc != null ? subVc._stageSelectController : null;

        if (topScene == null || subVc == null || model == null || selectVc == null)
        {
            return new StoryEventScreenSnapshot(
                IsLoaded: false,
                ActiveEventId: 0,
                IsStageOpen: false,
                IsReceivingPeriod: false,
                ActiveMainTab: StoryStageKind.Unknown,
                ActiveDifficultyTab: StoryDifficultyKind.Unknown,
                MainTabs: Array.Empty<StoryEventTabSnapshot>(),
                DifficultyTabs: Array.Empty<StoryEventDifficultyTabSnapshot>(),
                Stories: Array.Empty<StoryEventStoryItemSnapshot>(),
                CurrentTabStages: Array.Empty<StoryEventStageItemSnapshot>(),
                AllStages: Array.Empty<StoryEventStageItemSnapshot>(),
                BossTicketAmount: null);
        }

        long activeEventId = topScene._model != null ? topScene._model.MEventId : model.MEventId;
        bool isStageOpen = true;
        try
        {
            isStageOpen = subVc.IsStageOpen();
        }
        catch
        {
            isStageOpen = true;
        }

        bool isReceiving = subVc._receivingPeriod != null && subVc._receivingPeriod.activeInHierarchy;

        var mainTabs = new List<StoryEventTabSnapshot>();
        StoryStageKind activeMainTab = StoryStageKind.Unknown;
        TabGroupView? mainTabGroup = selectVc._stageTypeTabGroup;
        if (mainTabGroup != null && mainTabGroup._tabViewList != null)
        {
            var tabList = mainTabGroup._tabViewList;
            for (int i = 0; i < tabList.Count; i++)
            {
                TabView? baseTab = tabList[i];
                if (baseTab == null || baseTab.gameObject == null || !baseTab.gameObject.activeInHierarchy)
                {
                    continue;
                }

                StageTypeTabView? stageTab = baseTab.TryCast<StageTypeTabView>();
                if (stageTab == null)
                {
                    continue;
                }

                StoryStageKind kind = MapStageKind(stageTab.StageType);
                bool isSelected = i == mainTabGroup.CurrentIndex ||
                                  (stageTab._toggleView != null && stageTab._toggleView.IsOn);
                if (isSelected)
                {
                    activeMainTab = kind;
                }

                bool isLocked = IsTabLocked(stageTab.LockButton) || model.IsLocked(stageTab.StageType);
                AppButton? btn = stageTab._toggleView != null ? stageTab._toggleView._button : null;
                bool isClickable = !isLocked && GameStateObserver.IsButtonClickable(btn);

                mainTabs.Add(new StoryEventTabSnapshot(kind, i, isSelected, isLocked, isClickable));
            }
        }

        StageScrollViewController? stageScroller = selectVc._stageScroller;
        StoryScrollViewController? storyScroller = selectVc._storyScroller;

        var diffTabs = new List<StoryEventDifficultyTabSnapshot>();
        StoryDifficultyKind activeDifficulty = StoryDifficultyKind.Unknown;
        if (stageScroller != null)
        {
            activeDifficulty = MapDifficulty(stageScroller._currentDifficulty);
            TabGroupView? diffGroup = stageScroller._activeDifficultyTabGroup;
            if (diffGroup != null && diffGroup._tabViewList != null &&
                diffGroup.gameObject != null && diffGroup.gameObject.activeInHierarchy)
            {
                var tabList = diffGroup._tabViewList;
                for (int i = 0; i < tabList.Count; i++)
                {
                    TabView? baseTab = tabList[i];
                    if (baseTab == null || baseTab.gameObject == null || !baseTab.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    DifficultyTypeTabView? diffTab = baseTab.TryCast<DifficultyTypeTabView>();
                    if (diffTab == null)
                    {
                        continue;
                    }

                    StoryDifficultyKind diffKind = MapDifficulty(diffTab.Difficulty);
                    bool isSelected = i == diffGroup.CurrentIndex ||
                                      (diffTab._toggleView != null && diffTab._toggleView.IsOn);
                    if (isSelected)
                    {
                        activeDifficulty = diffKind;
                    }

                    bool isLocked = IsTabLocked(diffTab.LockButton) ||
                                    model.IsLockedDifficulty(stageScroller._currentStageType, diffTab.Difficulty);
                    AppButton? btn = diffTab._toggleView != null ? diffTab._toggleView._button : null;
                    bool isClickable = !isLocked && GameStateObserver.IsButtonClickable(btn);

                    diffTabs.Add(new StoryEventDifficultyTabSnapshot(diffKind, i, isSelected, isLocked, isClickable));
                }
            }
        }

        var activeStoryViews = BuildActiveStoryViewMap(storyScroller);
        var stories = new List<StoryEventStoryItemSnapshot>();
        if (model._storyContentModels != null)
        {
            var storyModels = model._storyContentModels;
            for (int i = 0; i < storyModels.Count; i++)
            {
                StoryContentViewModel? svm = storyModels[i];
                if (svm == null)
                {
                    continue;
                }

                EventStageStatusCode status = MapStatus(svm.IsUnreleased, svm.IsNew, svm.IsCleared);
                bool visible = activeStoryViews.TryGetValue(i, out StoryContentView? sv) &&
                               sv != null && sv.gameObject != null && sv.gameObject.activeInHierarchy;
                bool clickable = visible && sv != null && GameStateObserver.IsButtonClickable(sv._playButton);

                stories.Add(new StoryEventStoryItemSnapshot(
                    Index: i,
                    StageId: svm.MEventStoryStageId,
                    Title: svm.Title ?? $"Story {i + 1}",
                    Status: status,
                    IsPlayButtonVisible: visible,
                    IsPlayButtonClickable: clickable));
            }
        }

        var activeStageViews = BuildActiveStageViewMap(stageScroller);
        var allStages = new List<StoryEventStageItemSnapshot>();
        var currentTabStages = new List<StoryEventStageItemSnapshot>();

        StageType currentStageType = stageScroller != null ? stageScroller._currentStageType : StageType.Quest;
        DifficultyType currentDiffType = stageScroller != null ? stageScroller._currentDifficulty : DifficultyType.Normal;

        for (int t = 0; t < BattleStageTypes.Length; t++)
        {
            StageType st = BattleStageTypes[t];
            for (int d = 0; d < DifficultyTypes.Length; d++)
            {
                DifficultyType dt = DifficultyTypes[d];
                int count;
                try
                {
                    count = model.GetViewModelCount(st, dt);
                }
                catch
                {
                    count = 0;
                }

                if (count <= 0)
                {
                    continue;
                }

                bool isCurrentList = activeMainTab != StoryStageKind.Novel &&
                                     st == currentStageType &&
                                     (diffTabs.Count == 0 || dt == currentDiffType);

                for (int i = 0; i < count; i++)
                {
                    StageContentViewModel? cvm;
                    try
                    {
                        cvm = model.GetViewModel(st, dt, i);
                    }
                    catch
                    {
                        cvm = null;
                    }

                    if (cvm == null)
                    {
                        continue;
                    }

                    bool visible = false;
                    bool clickable = false;
                    if (isCurrentList && activeStageViews.TryGetValue(i, out StageContentView? view) &&
                        view != null && view.gameObject != null && view.gameObject.activeInHierarchy)
                    {
                        visible = true;
                        clickable = GameStateObserver.IsButtonClickable(view._challengeButton);
                    }

                    var snap = new StoryEventStageItemSnapshot(
                        Index: i,
                        StageId: cvm.MEventStoryStageId,
                        StageType: MapStageKind(cvm.StageType),
                        Difficulty: MapDifficulty(cvm.Difficulty),
                        Title: cvm.Title ?? $"{st}-{dt}-{i + 1}",
                        Status: MapStatus(cvm.IsUnreleased, cvm.IsNew, cvm.IsCleared),
                        CostType: MapCostKind(cvm.CostType),
                        CostAmount: cvm.CostAmount,
                        IsChallengeButtonVisible: visible,
                        IsChallengeButtonClickable: clickable);

                    allStages.Add(snap);
                    if (isCurrentList)
                    {
                        currentTabStages.Add(snap);
                    }
                }
            }
        }

        int? bossTicketAmount = null;
        try
        {
            long ticketId = model.MEvents != null ? model.MEvents.m_event_boss_ticket_id : 0;
            if (ticketId > 0)
            {
                UserData? userData = Engine.Get<UserData>();
                if (userData?.EventDataStore != null)
                {
                    bossTicketAmount = userData.EventDataStore.GetBossTicketAmount(ticketId);
                }
            }
        }
        catch
        {
            bossTicketAmount = null;
        }

        return new StoryEventScreenSnapshot(
            IsLoaded: true,
            ActiveEventId: activeEventId,
            IsStageOpen: isStageOpen,
            IsReceivingPeriod: isReceiving,
            ActiveMainTab: activeMainTab,
            ActiveDifficultyTab: activeDifficulty,
            MainTabs: mainTabs,
            DifficultyTabs: diffTabs,
            Stories: stories,
            CurrentTabStages: currentTabStages,
            AllStages: allStages,
            BossTicketAmount: bossTicketAmount);
    }

    internal static Project.Novel.TopView? FindNovelTopView()
    {
        var topScene = GameStateObserver.FindSceneRootComponent<Project.Novel.TopScene>();
        if (topScene != null && topScene._topView != null)
        {
            return topScene._topView;
        }

        return GameStateObserver.FindSceneRootComponent<Project.Novel.TopView>();
    }

    private static NovelScreenSnapshot ObserveNovel()
    {
        var topScene = GameStateObserver.FindSceneRootComponent<Project.Novel.TopScene>();
        if (topScene == null || topScene._topView == null)
        {
            return new NovelScreenSnapshot(false, false, false, false);
        }

        Project.Novel.TopView topView = topScene._topView;
        return new NovelScreenSnapshot(
            IsLoaded: true,
            IsEnd: topScene._isEnd,
            IsButtonEnable: topView._isButtonEnable,
            IsSkipButtonClickable: GameStateObserver.IsButtonClickable(topView._buttonSkip));
    }

    private static BattleResultSnapshot ObserveExplorationResult(string rawSceneName)
    {
        OthersBattleResultViewController? vc = GameStateObserver.FindExplorationResultController(rawSceneName);
        return ReadOthersBattleResult(vc);
    }

    private static BattleResultSnapshot ObserveDisasterResult()
    {
        OthersBattleResultViewController? vc = null;
        var topScene = GameStateObserver.FindSceneRootComponent<Project.BattleResult.DisasterResult.TopScene>();
        if (topScene != null &&
            topScene._battleResultTopSubViewController != null &&
            topScene._battleResultTopSubViewController._currentBattleResultViewController != null)
        {
            vc = topScene._battleResultTopSubViewController._currentBattleResultViewController.TryCast<OthersBattleResultViewController>();
        }

        vc ??= GameStateObserver.FindInScene<OthersBattleResultViewController>("DisasterResult");
        return ReadOthersBattleResult(vc);
    }

    private static BattleResultSnapshot ReadOthersBattleResult(OthersBattleResultViewController? vc)
    {
        if (vc == null || vc._model == null)
        {
            return new BattleResultSnapshot(false, BattleOutcomeKind.Unknown, false);
        }

        BattleResultType resultType = vc._model.ResultType;
        BattleOutcomeKind outcome;
        try
        {
            BattleResultClearStatusViewController.Status clearStatus =
                BattleResultViewControllerBase.ResolveCommonBattleClearStatus(resultType);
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

        return new BattleResultSnapshot(
            IsLoaded: true,
            Outcome: outcome,
            IsNextButtonClickable: GameStateObserver.IsButtonClickable(vc._nextButton));
    }

    private static Dictionary<int, StoryContentView> BuildActiveStoryViewMap(StoryScrollViewController? scroller)
    {
        var map = new Dictionary<int, StoryContentView>();
        var list = scroller != null ? scroller.ContentViewList : null;
        if (list == null)
        {
            return map;
        }

        for (int i = 0; i < list.Count; i++)
        {
            ScrollContentView<StoryContentView>? item = list[i];
            if (item != null && item.Index >= 0 && item.Content != null)
            {
                map[item.Index] = item.Content;
            }
        }

        return map;
    }

    private static Dictionary<int, StageContentView> BuildActiveStageViewMap(StageScrollViewController? scroller)
    {
        var map = new Dictionary<int, StageContentView>();
        var list = scroller != null ? scroller.ContentViewList : null;
        if (list == null)
        {
            return map;
        }

        for (int i = 0; i < list.Count; i++)
        {
            ScrollContentView<StageContentView>? item = list[i];
            if (item != null && item.Index >= 0 && item.Content != null)
            {
                map[item.Index] = item.Content;
            }
        }

        return map;
    }

    private static bool IsTabLocked(LockButton? lockButton) =>
        lockButton != null &&
        lockButton.gameObject != null &&
        lockButton.gameObject.activeInHierarchy;

    private static EventStageStatusCode MapStatus(bool isUnreleased, bool isNew, bool isCleared)
    {
        if (isCleared) return EventStageStatusCode.Cleared;
        if (isUnreleased) return EventStageStatusCode.Unreleased;
        if (isNew) return EventStageStatusCode.Unseen;
        return EventStageStatusCode.UnCleared;
    }

    private static StoryStageKind MapStageKind(StageType type) => type switch
    {
        StageType.Novel => StoryStageKind.Novel,
        StageType.Quest => StoryStageKind.Quest,
        StageType.Challenge => StoryStageKind.Challenge,
        StageType.Boss => StoryStageKind.Boss,
        StageType.Disaster => StoryStageKind.Disaster,
        _ => StoryStageKind.Unknown
    };

    private static StoryDifficultyKind MapDifficulty(DifficultyType diff) => diff switch
    {
        DifficultyType.Normal => StoryDifficultyKind.Normal,
        DifficultyType.Hard => StoryDifficultyKind.Hard,
        DifficultyType.Nightmare => StoryDifficultyKind.Nightmare,
        _ => StoryDifficultyKind.Unknown
    };

    private static StoryStageCostKind MapCostKind(StageCostType costType) => costType switch
    {
        StageCostType.None => StoryStageCostKind.None,
        StageCostType.Stamina => StoryStageCostKind.Stamina,
        StageCostType.Ticket => StoryStageCostKind.Ticket,
        _ => StoryStageCostKind.None
    };
}
