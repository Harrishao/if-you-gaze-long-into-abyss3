using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.EventClearing;

public class EventClearingCoordinatorTests
{
    private const long TargetEventId = 300008;

    private static EventClearingCoordinator CreateStarted(
        bool skipStory = false,
        float cooldown = 0.0f,
        float stepTimeout = 25f,
        float battleTimeout = 360f,
        int maxSameAction = 8)
    {
        var c = new EventClearingCoordinator();
        bool started = c.TryStart(
            TargetEventId,
            "新年活动",
            "Story",
            new EventClearingOptions(skipStory, cooldown, stepTimeout, battleTimeout, maxSameAction));
        Assert.True(started);
        return c;
    }

    private static EventClearingScreenState Screen(
        GameSceneKind scene = GameSceneKind.StoryEvent,
        bool isInputBlocked = false,
        bool hasFooter = true,
        bool hasBack = true,
        EventClearingPopupKind popup = EventClearingPopupKind.None,
        string? popupTypeName = null,
        bool popupClosing = false,
        bool popupConfirm = true,
        bool popupCancel = true,
        bool popupClose = true,
        bool popupPagerRight = false,
        QuestSelectEventBannerState? banner = null,
        StoryEventScreenSnapshot? storyEvent = null,
        NovelScreenSnapshot? novel = null,
        BattleResultSnapshot? explorationResult = null,
        BattleResultSnapshot? disasterResult = null) =>
        new(
            Scene: scene,
            RawSceneName: scene.ToString(),
            IsInputBlocked: isInputBlocked,
            HasGlobalFooter: hasFooter,
            HasGlobalBackButton: hasBack,
            TopPopup: popup,
            TopPopupTypeName: popupTypeName,
            TopPopupIsClosing: popupClosing,
            TopPopupConfirmClickable: popupConfirm,
            TopPopupCancelClickable: popupCancel,
            TopPopupCloseClickable: popupClose,
            TopPopupPagerRightClickable: popupPagerRight,
            QuestSelectBanner: banner,
            StoryEvent: storyEvent,
            Novel: novel,
            ExplorationResult: explorationResult,
            DisasterResult: disasterResult);

    private static StoryEventScreenSnapshot StoryScreen(
        long activeEventId = TargetEventId,
        bool isStageOpen = true,
        bool isReceivingPeriod = false,
        StoryStageKind activeMainTab = StoryStageKind.Quest,
        StoryDifficultyKind activeDiffTab = StoryDifficultyKind.Normal,
        IReadOnlyList<StoryEventTabSnapshot>? mainTabs = null,
        IReadOnlyList<StoryEventDifficultyTabSnapshot>? diffTabs = null,
        IReadOnlyList<StoryEventStoryItemSnapshot>? stories = null,
        IReadOnlyList<StoryEventStageItemSnapshot>? currentTabStages = null,
        IReadOnlyList<StoryEventStageItemSnapshot>? allStages = null,
        int? bossTicketAmount = null) =>
        new(
            IsLoaded: true,
            ActiveEventId: activeEventId,
            IsStageOpen: isStageOpen,
            IsReceivingPeriod: isReceivingPeriod,
            ActiveMainTab: activeMainTab,
            ActiveDifficultyTab: activeDiffTab,
            MainTabs: mainTabs ?? new[]
            {
                new StoryEventTabSnapshot(StoryStageKind.Novel, 0, activeMainTab == StoryStageKind.Novel, false, true),
                new StoryEventTabSnapshot(StoryStageKind.Quest, 1, activeMainTab == StoryStageKind.Quest, false, true),
                new StoryEventTabSnapshot(StoryStageKind.Boss, 2, activeMainTab == StoryStageKind.Boss, false, true)
            },
            DifficultyTabs: diffTabs ?? new[]
            {
                new StoryEventDifficultyTabSnapshot(StoryDifficultyKind.Normal, 0, activeDiffTab == StoryDifficultyKind.Normal, false, true),
                new StoryEventDifficultyTabSnapshot(StoryDifficultyKind.Hard, 1, activeDiffTab == StoryDifficultyKind.Hard, false, true)
            },
            Stories: stories ?? new StoryEventStoryItemSnapshot[0],
            CurrentTabStages: currentTabStages ?? allStages ?? new StoryEventStageItemSnapshot[0],
            AllStages: allStages ?? new StoryEventStageItemSnapshot[0],
            BossTicketAmount: bossTicketAmount);

    [Fact]
    public void Navigation_HomeToQuestSelectWithPagingToStoryEvent()
    {
        var c = CreateStarted(skipStory: false);

        var a1 = c.Tick(Screen(scene: GameSceneKind.Home), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickFooterQuestSelect, a1.Kind);

        var a2 = c.Tick(Screen(
            scene: GameSceneKind.QuestSelect,
            banner: new QuestSelectEventBannerState(
                IsLoaded: true,
                IsPlayingAnimation: false,
                FocusPageIndex: 0,
                PageCount: 3,
                TargetEventPageIndex: 2,
                TargetBannerVisibleOnFocusPage: false,
                TargetBannerClickable: false,
                TargetBannerLocked: false,
                TargetBannerReceivingPeriod: false,
                LeftButtonClickable: true,
                RightButtonClickable: true)), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickQuestSelectBannerRight, a2.Kind);

        var a3 = c.Tick(Screen(
            scene: GameSceneKind.QuestSelect,
            banner: new QuestSelectEventBannerState(
                IsLoaded: true,
                IsPlayingAnimation: false,
                FocusPageIndex: 2,
                PageCount: 3,
                TargetEventPageIndex: 2,
                TargetBannerVisibleOnFocusPage: true,
                TargetBannerClickable: true,
                TargetBannerLocked: false,
                TargetBannerReceivingPeriod: false,
                LeftButtonClickable: true,
                RightButtonClickable: true)), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickQuestSelectEventBanner, a3.Kind);
        Assert.Equal(TargetEventId, a3.TargetId);
    }

    [Fact]
    public void ImageBanner_PagesRightThenCloses()
    {
        var c = CreateStarted(skipStory: false);

        var pager = c.Tick(Screen(popup: EventClearingPopupKind.ImageBanner, popupPagerRight: true, popupClose: false), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupPagerRight, pager.Kind);

        var close = c.Tick(Screen(popup: EventClearingPopupKind.ImageBanner, popupPagerRight: false, popupClose: true), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupClose, close.Kind);
    }

    [Fact]
    public void SkipStoryFalse_HaltsImmediatelyOnNovelScene()
    {
        var c = CreateStarted(skipStory: false);

        var action = c.Tick(Screen(
            scene: GameSceneKind.Novel,
            novel: new NovelScreenSnapshot(IsLoaded: true, IsEnd: false, IsButtonEnable: true, IsSkipButtonClickable: true)), 0.1f);

        Assert.Equal(EventClearingActionKind.None, action.Kind);
        Assert.Equal(AutomationRunStatus.Halted, c.Status);
        Assert.Contains("手动观看", c.StatusMessage);
    }

    [Fact]
    public void ConfirmButtonTwoPopup_OnlyAllowedImmediatelyAfterStoryPlayClick()
    {
        // Unexpected ConfirmButtonTwoPopup outside controlled story play -> Halted!
        var unsafeC = CreateStarted(skipStory: true);
        var unsafeAct = unsafeC.Tick(Screen(popup: EventClearingPopupKind.StoryPlayConfirm), 0.1f);
        Assert.Equal(EventClearingActionKind.None, unsafeAct.Kind);
        Assert.Equal(AutomationRunStatus.Halted, unsafeC.Status);

        // Controlled flow: switch to Novel tab -> click play -> ConfirmButtonTwoPopup -> click confirm -> Novel skip -> confirm -> return & count!
        var c = CreateStarted(skipStory: true);
        var story = new StoryEventStoryItemSnapshot(0, 1001, "第1话", EventStageStatusCode.Unseen, true, true);
        var onQuestTab = StoryScreen(activeMainTab: StoryStageKind.Quest, stories: new[] { story });
        var onNovelTab = StoryScreen(activeMainTab: StoryStageKind.Novel, stories: new[] { story });

        Assert.Equal(EventClearingActionKind.ClickStoryEventMainTab, c.Tick(Screen(storyEvent: onQuestTab), 0.1f).Kind);
        var play = c.Tick(Screen(storyEvent: onNovelTab), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickStoryPlayButton, play.Kind);
        Assert.Equal(0, play.TargetIndex);

        var confirmPlay = c.Tick(Screen(popup: EventClearingPopupKind.StoryPlayConfirm), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupConfirm, confirmPlay.Kind);

        var skip = c.Tick(Screen(
            scene: GameSceneKind.Novel,
            novel: new NovelScreenSnapshot(IsLoaded: true, IsEnd: false, IsButtonEnable: true, IsSkipButtonClickable: true)), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickNovelSkip, skip.Kind);

        var confirmSkip = c.Tick(Screen(
            scene: GameSceneKind.Novel,
            popup: EventClearingPopupKind.NovelSkipConfirm), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupConfirm, confirmSkip.Kind);

        // Popup ClearReward after returning to StoryEvent
        var clearReward = c.Tick(Screen(popup: EventClearingPopupKind.ClearReward), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupClose, clearReward.Kind);

        // Back to StoryEvent with story cleared
        var clearedStory = story with { Status = EventStageStatusCode.Cleared };
        var done = c.Tick(Screen(storyEvent: StoryScreen(activeMainTab: StoryStageKind.Novel, stories: new[] { clearedStory })), 0.1f);
        Assert.Equal(EventClearingActionKind.None, done.Kind);
        Assert.Equal(1, c.ClearedStoriesThisRun);
        Assert.Equal(AutomationRunStatus.Completed, c.Status);
    }

    [Fact]
    public void BattleFlow_SwitchesTabAndDifficulty_Scrolls_Fights_CountsWin_AndClosesClearReward()
    {
        var c = CreateStarted(skipStory: true);
        var hardStage = new StoryEventStageItemSnapshot(
            Index: 2,
            StageId: 2003,
            StageType: StoryStageKind.Quest,
            Difficulty: StoryDifficultyKind.Hard,
            Title: "H-3",
            Status: EventStageStatusCode.UnCleared,
            CostType: StoryStageCostKind.Stamina,
            CostAmount: 40,
            IsChallengeButtonVisible: false,
            IsChallengeButtonClickable: false);

        // On Boss tab, switch to Quest tab.
        var s1 = StoryScreen(activeMainTab: StoryStageKind.Boss, activeDiffTab: StoryDifficultyKind.Normal, currentTabStages: new StoryEventStageItemSnapshot[0], allStages: new[] { hardStage });
        var a1 = c.Tick(Screen(storyEvent: s1), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickStoryEventMainTab, a1.Kind);
        Assert.Equal(1, a1.TargetIndex);

        // On Quest/Normal tab, switch to Hard tab.
        var s2 = StoryScreen(activeMainTab: StoryStageKind.Quest, activeDiffTab: StoryDifficultyKind.Normal, currentTabStages: new StoryEventStageItemSnapshot[0], allStages: new[] { hardStage });
        var a2 = c.Tick(Screen(storyEvent: s2), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickStoryEventDifficultyTab, a2.Kind);
        Assert.Equal(1, a2.TargetIndex);

        // Stage off-screen -> scroll to index 2.
        var s3 = StoryScreen(activeMainTab: StoryStageKind.Quest, activeDiffTab: StoryDifficultyKind.Hard, currentTabStages: new[] { hardStage }, allStages: new[] { hardStage });
        var a3 = c.Tick(Screen(storyEvent: s3), 0.1f);
        Assert.Equal(EventClearingActionKind.ScrollStageListToIndex, a3.Kind);
        Assert.Equal(2, a3.TargetIndex);

        // Stage visible & clickable -> challenge.
        var visibleStage = hardStage with { IsChallengeButtonVisible = true, IsChallengeButtonClickable = true };
        var s4 = StoryScreen(activeMainTab: StoryStageKind.Quest, activeDiffTab: StoryDifficultyKind.Hard, currentTabStages: new[] { visibleStage }, allStages: new[] { visibleStage });
        var a4 = c.Tick(Screen(storyEvent: s4), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickStageChallengeButton, a4.Kind);
        Assert.Equal(2, a4.TargetIndex);

        // Detail popup -> Confirm (depart, never skip).
        var a5 = c.Tick(Screen(popup: EventClearingPopupKind.StoryEventQuestDetail, popupConfirm: true), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupConfirm, a5.Kind);

        // In battle -> wait.
        Assert.Equal(EventClearingActionKind.None, c.Tick(Screen(scene: GameSceneKind.ExplorationBattle), 10f).Kind);

        // Result win -> count once and click Next.
        var winResult = Screen(
            scene: GameSceneKind.ExplorationResult,
            explorationResult: new BattleResultSnapshot(IsLoaded: true, Outcome: BattleOutcomeKind.Win, IsNextButtonClickable: true));
        Assert.Equal(EventClearingActionKind.ClickExplorationResultNext, c.Tick(winResult, 0.1f).Kind);
        Assert.Equal(1, c.ClearedBattlesThisRun);

        // Clear reward popup.
        Assert.Equal(EventClearingActionKind.ClickTopPopupClose, c.Tick(Screen(popup: EventClearingPopupKind.ClearReward), 0.1f).Kind);
    }

    [Fact]
    public void BattleDefeat_HaltsImmediatelyWithoutClickingNext()
    {
        var c = CreateStarted(skipStory: false);
        var lose = Screen(
            scene: GameSceneKind.DisasterResult,
            disasterResult: new BattleResultSnapshot(IsLoaded: true, Outcome: BattleOutcomeKind.Lose, IsNextButtonClickable: true));

        var act = c.Tick(lose, 0.1f);
        Assert.Equal(EventClearingActionKind.None, act.Kind);
        Assert.Equal(AutomationRunStatus.Halted, c.Status);
        Assert.Contains("战斗失败", c.StatusMessage);
    }

    [Fact]
    public void StaminaRecovery_CancelsRecoveryThenCancelsDetailThenHalts()
    {
        var c = CreateStarted(skipStory: false);

        var cancelStamina = c.Tick(Screen(popup: EventClearingPopupKind.StaminaRecovery), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupCancel, cancelStamina.Kind);
        Assert.Equal(AutomationRunStatus.Running, c.Status);

        var cancelDetail = c.Tick(Screen(popup: EventClearingPopupKind.StoryEventQuestDetail), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupCancel, cancelDetail.Kind);
        Assert.Equal(AutomationRunStatus.Halted, c.Status);
        Assert.Contains("体力不足", c.StatusMessage);
    }

    [Fact]
    public void UnsafePurchaseAndDisassemblyConfirm_CancelAndHalt_WhileDisassemblyResultCloses()
    {
        var c1 = CreateStarted();
        Assert.Equal(EventClearingActionKind.ClickTopPopupCancel, c1.Tick(Screen(popup: EventClearingPopupKind.UnsafePurchaseConfirm), 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, c1.Status);

        var c2 = CreateStarted();
        Assert.Equal(EventClearingActionKind.ClickTopPopupCancel, c2.Tick(Screen(popup: EventClearingPopupKind.EquipmentDisassemblyConfirm), 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, c2.Status);

        var c3 = CreateStarted();
        Assert.Equal(EventClearingActionKind.ClickTopPopupClose, c3.Tick(Screen(popup: EventClearingPopupKind.EquipmentDisassemblyResult), 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Running, c3.Status);
    }

    [Fact]
    public void SafeNoticeText_WaitsUntilClosableThenClosesWithoutHalting()
    {
        var c = CreateStarted();

        var wait = c.Tick(Screen(popup: EventClearingPopupKind.SafeNoticeText, popupClose: false), 0.1f);
        Assert.Equal(EventClearingActionKind.None, wait.Kind);
        Assert.Equal(AutomationRunStatus.Running, c.Status);

        var close = c.Tick(Screen(popup: EventClearingPopupKind.SafeNoticeText, popupClose: true), 0.1f);
        Assert.Equal(EventClearingActionKind.ClickTopPopupClose, close.Kind);
        Assert.Equal(AutomationRunStatus.Running, c.Status);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void IsBlockedByGeneralSl_ChecksEnabledOrBusyOnly(bool enabled, bool busy, bool expected)
    {
        Assert.Equal(expected, EventClearingCoordinator.IsBlockedByGeneralSl(enabled, busy));
    }

    [Fact]
    public void UnknownPopup_And_Timeout_And_SameActionStreak_HaltSafely()
    {
        var c1 = CreateStarted();
        Assert.Equal(EventClearingActionKind.None, c1.Tick(Screen(popup: EventClearingPopupKind.Unknown, popupTypeName: "Project.MysteryPopup"), 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, c1.Status);
        Assert.Contains("MysteryPopup", c1.StatusMessage);

        var c2 = CreateStarted(stepTimeout: 5f);
        c2.Tick(Screen(scene: GameSceneKind.Home, hasFooter: false, hasBack: false), 0.1f);
        c2.Tick(Screen(scene: GameSceneKind.Home, hasFooter: false, hasBack: false), 3f);
        c2.Tick(Screen(scene: GameSceneKind.Home, hasFooter: false, hasBack: false), 3f);
        Assert.Equal(AutomationRunStatus.Halted, c2.Status);

        var c3 = CreateStarted(maxSameAction: 2);
        var home = Screen(scene: GameSceneKind.Home);
        Assert.Equal(EventClearingActionKind.ClickFooterQuestSelect, c3.Tick(home, 0.1f).Kind);
        Assert.Equal(EventClearingActionKind.ClickFooterQuestSelect, c3.Tick(home, 0.1f).Kind);
        Assert.Equal(EventClearingActionKind.None, c3.Tick(home, 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, c3.Status);
    }

    [Fact]
    public void LockedTab_And_DifferentEventId_HandledSafely()
    {
        // Different StoryEvent active -> leave via QuestSelect footer.
        var c1 = CreateStarted();
        var otherEvent = StoryScreen(activeEventId: 300001);
        Assert.Equal(EventClearingActionKind.ClickFooterQuestSelect, c1.Tick(Screen(storyEvent: otherEvent), 0.1f).Kind);

        // Required tab locked -> halt instead of clicking Lock mask.
        var c2 = CreateStarted(skipStory: true);
        var story = new StoryEventStoryItemSnapshot(0, 1001, "第1话", EventStageStatusCode.Unseen, true, true);
        var lockedNovel = StoryScreen(
            activeMainTab: StoryStageKind.Quest,
            mainTabs: new[]
            {
                new StoryEventTabSnapshot(StoryStageKind.Novel, 0, false, IsLocked: true, IsClickable: true),
                new StoryEventTabSnapshot(StoryStageKind.Quest, 1, true, IsLocked: false, IsClickable: true)
            },
            stories: new[] { story });
        Assert.Equal(EventClearingActionKind.None, c2.Tick(Screen(storyEvent: lockedNovel), 0.1f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, c2.Status);
    }
}
