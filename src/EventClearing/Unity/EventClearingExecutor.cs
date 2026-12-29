using System;
using EnhancedUI.EnhancedScroller;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using Project;
using Project.Common.Scroller;
using Project.MainStory.StaminaRecovery;
using Project.Outgame;
using Project.Outgame.Event;
using Project.Outgame.UIParts;
using Project.QuestSelect.SpecialQuest;
using Project.StoryEvent.Top;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Unity;

public static class EventClearingExecutor
{
    public static bool Execute(EventClearingAction action)
    {
        try
        {
            return action.Kind switch
            {
                EventClearingActionKind.None => true,
                EventClearingActionKind.ClickFooterQuestSelect => GameActionExecutor.ClickFooterQuestSelect(),
                EventClearingActionKind.ClickHeaderBack => GameActionExecutor.ClickHeaderBack(),
                EventClearingActionKind.ClickQuestSelectBannerLeft => ClickQuestSelectBannerArrow(isLeft: true),
                EventClearingActionKind.ClickQuestSelectBannerRight => ClickQuestSelectBannerArrow(isLeft: false),
                EventClearingActionKind.ClickQuestSelectEventBanner => ClickQuestSelectEventBanner(action.TargetId),
                EventClearingActionKind.ClickStoryEventMainTab => ClickStoryEventMainTab(action.TargetIndex),
                EventClearingActionKind.ClickStoryEventDifficultyTab => ClickStoryEventDifficultyTab(action.TargetIndex),
                EventClearingActionKind.ScrollStoryListToIndex => ScrollStoryListToIndex(action.TargetIndex),
                EventClearingActionKind.ClickStoryPlayButton => ClickStoryPlayButton(action.TargetIndex),
                EventClearingActionKind.ScrollStageListToIndex => ScrollStageListToIndex(action.TargetIndex),
                EventClearingActionKind.ClickStageChallengeButton => ClickStageChallengeButton(action.TargetIndex),
                EventClearingActionKind.ClickNovelSkip => ClickNovelSkip(),
                EventClearingActionKind.ClickTopPopupConfirm => GameActionExecutor.ClickTopPopupConfirm(),
                EventClearingActionKind.ClickTopPopupCancel => ClickTopPopupCancelSafe(),
                EventClearingActionKind.ClickTopPopupClose => GameActionExecutor.ClickTopPopupClose(),
                EventClearingActionKind.ClickTopPopupPagerRight => GameActionExecutor.ClickTopPopupPagerRight(),
                EventClearingActionKind.ClickExplorationResultNext => GameActionExecutor.ClickExplorationResultNext(),
                EventClearingActionKind.ClickDisasterResultNext => GameActionExecutor.ClickDisasterResultNext(),
                _ => false
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[EventClearing] Action {action.Kind} failed: {ex}");
            return false;
        }
    }

    private static bool ClickTopPopupCancelSafe()
    {
        PopupBase? popup = GameStateObserver.ResolveTopMostPopup();
        if (popup != null && popup.TryCast<StaminaRecoveryPopup>() != null)
        {
            AppButton? cancelBtn = popup.GetCancelButton()
                ?? GameStateObserver.FindChildAppButton(popup.transform, "Box/Contents/Popup_ButtonSet3/Button_Cancel");
            return GameActionExecutor.TryClickAppButton(cancelBtn, "StaminaRecoveryPopup.Cancel");
        }

        return GameActionExecutor.ClickTopPopupCancel();
    }

    private static bool ClickQuestSelectBannerArrow(bool isLeft)
    {
        EventBannerViewController? bannerCtrl = EventClearingObserver.FindQuestSelectEventBannerController();
        if (bannerCtrl == null || bannerCtrl._isPlayingAnimation)
        {
            return false;
        }

        AppButton? btn = isLeft ? bannerCtrl._leftButton : bannerCtrl._rightButton;
        return GameActionExecutor.TryClickAppButton(btn, isLeft ? "EventBanner.Left" : "EventBanner.Right");
    }

    private static bool ClickQuestSelectEventBanner(long eventId)
    {
        if (eventId <= 0)
        {
            return false;
        }

        EventBannerViewController? bannerCtrl = EventClearingObserver.FindQuestSelectEventBannerController();
        if (bannerCtrl == null || bannerCtrl._isPlayingAnimation)
        {
            return false;
        }

        EventContentView? view = EventClearingObserver.FindFocusedEventContentView(bannerCtrl, eventId);
        if (view == null || view._model == null || view._model.MEventId != eventId)
        {
            return false;
        }

        bool isLocked = view._model.IsFeatureLocked ||
                        (view._lockedObjectRoot != null && view._lockedObjectRoot.activeInHierarchy);
        bool isReceiving = view._closeAtRoot != null && view._closeAtRoot.activeInHierarchy;
        if (isLocked || isReceiving)
        {
            Plugin.Log.LogWarning($"[EventClearing] Refused to click EventBanner {eventId} (locked={isLocked}, receiving={isReceiving}).");
            return false;
        }

        return GameActionExecutor.TryClickAppButton(view._button, $"EventBanner[{eventId}]");
    }

    private static bool ClickStoryEventMainTab(int tabIndex)
    {
        if (tabIndex < 0)
        {
            return false;
        }

        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StageSelectViewController? selectVc = topScene?._topSubViewController?._stageSelectController;
        TabGroupView? tabGroup = selectVc?._stageTypeTabGroup;
        if (tabGroup == null || tabGroup._tabViewList == null || tabIndex >= tabGroup._tabViewList.Count)
        {
            return false;
        }

        StageTypeTabView? tab = tabGroup._tabViewList[tabIndex]?.TryCast<StageTypeTabView>();
        if (tab == null)
        {
            return false;
        }

        if (tab.LockButton != null && tab.LockButton.gameObject != null && tab.LockButton.gameObject.activeInHierarchy)
        {
            Plugin.Log.LogWarning($"[EventClearing] Refused to click locked main tab #{tabIndex}.");
            return false;
        }

        AppButton? btn = tab._toggleView != null ? tab._toggleView._button : null;
        return GameActionExecutor.TryClickAppButton(btn, $"StoryEvent.MainTab[{tabIndex}]");
    }

    private static bool ClickStoryEventDifficultyTab(int tabIndex)
    {
        if (tabIndex < 0)
        {
            return false;
        }

        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StageScrollViewController? scroller = topScene?._topSubViewController?._stageSelectController?._stageScroller;
        TabGroupView? tabGroup = scroller?._activeDifficultyTabGroup;
        if (tabGroup == null || tabGroup._tabViewList == null || tabIndex >= tabGroup._tabViewList.Count)
        {
            return false;
        }

        DifficultyTypeTabView? tab = tabGroup._tabViewList[tabIndex]?.TryCast<DifficultyTypeTabView>();
        if (tab == null)
        {
            return false;
        }

        if (tab.LockButton != null && tab.LockButton.gameObject != null && tab.LockButton.gameObject.activeInHierarchy)
        {
            Plugin.Log.LogWarning($"[EventClearing] Refused to click locked difficulty tab #{tabIndex}.");
            return false;
        }

        AppButton? btn = tab._toggleView != null ? tab._toggleView._button : null;
        return GameActionExecutor.TryClickAppButton(btn, $"StoryEvent.DifficultyTab[{tabIndex}]");
    }

    private static bool ScrollStoryListToIndex(int index)
    {
        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StoryScrollViewController? scroller = topScene?._topSubViewController?._stageSelectController?._storyScroller;
        return JumpSimpleScroller(scroller?._simpleScrollerView, index, "StoryEvent.StoryList");
    }

    private static bool ScrollStageListToIndex(int index)
    {
        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StageScrollViewController? scroller = topScene?._topSubViewController?._stageSelectController?._stageScroller;
        return JumpSimpleScroller(scroller?._simpleScrollerView, index, "StoryEvent.StageList");
    }

    private static bool JumpSimpleScroller(SimpleScrollerView? simpleScroller, int index, string label)
    {
        if (index < 0 || simpleScroller == null || simpleScroller._enhancedScroller == null)
        {
            return false;
        }

        int cellContentCount = simpleScroller._simpleCellView != null
            ? Math.Max(1, simpleScroller._simpleCellView.ContentCount)
            : 1;
        int cellDataIndex = index / cellContentCount;

        simpleScroller._enhancedScroller.JumpToDataIndex(
            cellDataIndex,
            0.5f,
            0.5f,
            true,
            EnhancedScroller.TweenType.immediate,
            0f,
            null,
            EnhancedScroller.LoopJumpDirectionEnum.Closest,
            true);

        Plugin.Log.LogInfo($"[EventClearing] Scrolled {label} to item #{index} (cell={cellDataIndex})");
        return true;
    }

    private static bool ClickStoryPlayButton(int index)
    {
        if (index < 0)
        {
            return false;
        }

        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StoryScrollViewController? scroller = topScene?._topSubViewController?._stageSelectController?._storyScroller;
        var list = scroller != null ? scroller.ContentViewList : null;
        if (list == null)
        {
            return false;
        }

        for (int i = 0; i < list.Count; i++)
        {
            ScrollContentView<StoryContentView>? item = list[i];
            if (item == null || item.Index != index || item.Content == null)
            {
                continue;
            }

            if (item.Content.gameObject == null || !item.Content.gameObject.activeInHierarchy)
            {
                continue;
            }

            return GameActionExecutor.TryClickAppButton(item.Content._playButton, $"StoryEvent.StoryPlay[{index}]");
        }

        return false;
    }

    private static bool ClickStageChallengeButton(int index)
    {
        if (index < 0)
        {
            return false;
        }

        Project.StoryEvent.TopScene? topScene = EventClearingObserver.FindStoryEventTopScene();
        StageScrollViewController? scroller = topScene?._topSubViewController?._stageSelectController?._stageScroller;
        var list = scroller != null ? scroller.ContentViewList : null;
        if (list == null)
        {
            return false;
        }

        for (int i = 0; i < list.Count; i++)
        {
            ScrollContentView<StageContentView>? item = list[i];
            if (item == null || item.Index != index || item.Content == null)
            {
                continue;
            }

            if (item.Content.gameObject == null || !item.Content.gameObject.activeInHierarchy)
            {
                continue;
            }

            return GameActionExecutor.TryClickAppButton(item.Content._challengeButton, $"StoryEvent.StageChallenge[{index}]");
        }

        return false;
    }

    private static bool ClickNovelSkip()
    {
        Project.Novel.TopView? topView = EventClearingObserver.FindNovelTopView();
        if (topView == null || !topView._isButtonEnable)
        {
            return false;
        }

        return GameActionExecutor.TryClickAppButton(topView._buttonSkip, "Novel.Skip");
    }
}
