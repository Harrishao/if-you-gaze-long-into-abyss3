using System;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class DailyRoutineCoordinatorTests
{
    private static RunOptions SingleTask(
        bool idle = false,
        bool home = false,
        bool freeGems = false,
        bool union = false,
        bool disaster = false,
        bool encounterQuest = false,
        bool mission = false,
        bool presentBox = false,
        float cooldown = 0.65f,
        float stepTimeout = 20f,
        float battleTimeout = 360f,
        int maxSameAction = 8) =>
        new(
            RunIdleRewards: idle,
            RunHomeGifts: home,
            RunFreeGems: freeGems,
            RunUnionRequest: union,
            RunDisaster: disaster,
            RunEncounterQuest: encounterQuest,
            RunMission: mission,
            RunPresentBox: presentBox,
            ActionCooldownSeconds: cooldown,
            StepTimeoutSeconds: stepTimeout,
            BattleTimeoutSeconds: battleTimeout,
            MaxConsecutiveSameAction: maxSameAction);

    private static bool StartDaily(
        DailyRoutineCoordinator coordinator,
        RunOptions options) =>
        coordinator.TryStart(TaskFlowKind.DailyRoutine, options);

    private static bool StartRewards(
        DailyRoutineCoordinator coordinator,
        RunOptions options) =>
        coordinator.TryStart(TaskFlowKind.RewardClaim, options);

    [Fact]
    public void Start_WithNoEnabledTasks_CompletesImmediately()
    {
        var dailyCoord = new DailyRoutineCoordinator();
        Assert.True(dailyCoord.TryStart(TaskFlowKind.DailyRoutine, SingleTask(mission: true, presentBox: true)));

        Assert.Equal(AutomationRunStatus.Completed, dailyCoord.Status);
        Assert.Equal("未勾选任何任务", dailyCoord.StatusMessage);
        Assert.Null(dailyCoord.CurrentTask);
        Assert.Null(dailyCoord.CurrentFlow);
        Assert.True(dailyCoord.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.True(dailyCoord.CanStartFlow(TaskFlowKind.RewardClaim));

        var rewardCoord = new DailyRoutineCoordinator();
        Assert.True(rewardCoord.TryStart(TaskFlowKind.RewardClaim, SingleTask(idle: true, home: true, freeGems: true, union: true, disaster: true, encounterQuest: true)));

        Assert.Equal(AutomationRunStatus.Completed, rewardCoord.Status);
        Assert.Equal("未勾选任何任务", rewardCoord.StatusMessage);
        Assert.Null(rewardCoord.CurrentTask);
        Assert.Null(rewardCoord.CurrentFlow);
    }

    [Fact]
    public void Start_ValidatesOptionsAndThrowsOnInvalidValues()
    {
        var coordinator = new DailyRoutineCoordinator();

        Assert.Throws<ArgumentOutOfRangeException>(() => coordinator.TryStart((TaskFlowKind)999, SingleTask(idle: true)));
        Assert.Throws<ArgumentNullException>(() => coordinator.TryStart(TaskFlowKind.DailyRoutine, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => coordinator.TryStart(TaskFlowKind.DailyRoutine, SingleTask(idle: true, cooldown: -0.1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => coordinator.TryStart(TaskFlowKind.DailyRoutine, SingleTask(idle: true, stepTimeout: 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => coordinator.TryStart(TaskFlowKind.DailyRoutine, SingleTask(idle: true, battleTimeout: 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => coordinator.TryStart(TaskFlowKind.DailyRoutine, SingleTask(idle: true, maxSameAction: 0)));
    }

    [Fact]
    public void Tick_RespectsActionCooldownBetweenEmittedActions()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.65f)));

        var homeState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable);

        var first = coordinator.Tick(homeState, 0.1f);
        Assert.Equal(AutomationActionKind.ClickIdleRewardsBox, first.Kind);

        var secondDuringCooldown = coordinator.Tick(homeState, 0.3f);
        Assert.Equal(AutomationActionKind.None, secondDuringCooldown.Kind);

        var thirdAfterCooldown = coordinator.Tick(homeState, 0.4f);
        Assert.Equal(AutomationActionKind.ClickIdleRewardsBox, thirdAfterCooldown.Kind);
    }

    [Fact]
    public void Tick_WhenInputBlocked_SuppressesActionsAndHaltsAfterStepTimeout()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.5f, stepTimeout: 5f)));

        var blockedState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            IsInputBlocked: true,
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable);

        var a1 = coordinator.Tick(blockedState, 2.5f);
        Assert.Equal(AutomationActionKind.None, a1.Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);

        var a2 = coordinator.Tick(blockedState, 2.6f);
        Assert.Equal(AutomationActionKind.None, a2.Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Contains("超时", coordinator.StatusMessage);
    }

    [Fact]
    public void Tick_WhenUnknownPopupDetected_HaltsImmediatelyWithPopupTypeName()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true)));

        var unknownPopupState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.Unknown,
            TopPopupTypeName: "Project.Outgame.UnexpectedNoticePopup");

        var action = coordinator.Tick(unknownPopupState, 0.1f);

        Assert.Equal(AutomationActionKind.None, action.Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Contains("Project.Outgame.UnexpectedNoticePopup", coordinator.StatusMessage);
    }

    [Fact]
    public void Tick_WhenSameActionExceedsMaxStreakWithoutStateChange_HaltsSafely()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.1f, stepTimeout: 100f, maxSameAction: 2)));

        var stuckHome = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable);

        Assert.Equal(AutomationActionKind.ClickIdleRewardsBox, coordinator.Tick(stuckHome, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickIdleRewardsBox, coordinator.Tick(stuckHome, 0.2f).Kind);

        var third = coordinator.Tick(stuckHome, 0.2f);
        Assert.Equal(AutomationActionKind.None, third.Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Contains("连续重复", coordinator.StatusMessage);
    }

    [Fact]
    public void IdleRewards_SkipsEmptyBoxAndReturnsToHomeCompletion()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.1f)));

        // Starts on QuestSelect, navigates back to Home first
        var questSelect = new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true);
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(questSelect, 0.2f).Kind);

        // Now on Home with empty idle box -> skips IdleRewards, already on Home -> Completed
        var homeEmpty = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty);
        var next = coordinator.Tick(homeEmpty, 0.2f);
        Assert.Equal(AutomationActionKind.None, next.Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.IdleRewards, coordinator.CompletedTasks);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("空"));
    }

    [Fact]
    public void IdleRewards_ClaimsAndClosesTwoStepRewardPopup()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.1f)));

        var claimable = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable);
        Assert.Equal(AutomationActionKind.ClickIdleRewardsBox, coordinator.Tick(claimable, 0.2f).Kind);

        var popupStep1 = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.IdleReward);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(popupStep1, 0.2f).Kind);

        // Second click on same popup (animation skip -> close)
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(popupStep1, 0.2f).Kind);

        var afterClose = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(afterClose, 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.IdleRewards, coordinator.CompletedTasks);
    }

    [Fact]
    public void HomeGifts_TriggersOnlyFixedDailyNormal_IgnoresDailyLoveRoamingLimitedAndVisitorDelegate()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(home: true, cooldown: 0.1f)));

        var candidates = new[]
        {
            new HomeGiftCandidate(101, 0, true, EventTypeCode: 1, HasEvent: true, HasStoryEventBubble: true),    // Limited + EVENT bubble -> MUST SKIP
            new HomeGiftCandidate(102, 0, true, EventTypeCode: 1, HasEvent: true, HasStoryEventBubble: false),   // Limited -> MUST SKIP
            new HomeGiftCandidate(103, 55, true, EventTypeCode: 5, HasEvent: true, HasStoryEventBubble: false),  // VisitorMissionDelegate -> MUST SKIP
            new HomeGiftCandidate(104, 0, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: true),    // Bubble says EVENT -> MUST SKIP
            new HomeGiftCandidate(105, 0, true, EventTypeCode: 0, HasEvent: false, HasStoryEventBubble: false),  // None -> MUST SKIP
            new HomeGiftCandidate(106, 0, true, EventTypeCode: 3, HasEvent: true, HasStoryEventBubble: false),   // Fixed DailyLove (opens NovelPopup) -> MUST SKIP
            new HomeGiftCandidate(107, 0, false, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false),  // Roaming DailyNormal (stub) -> MUST SKIP
            new HomeGiftCandidate(201, 0, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false),   // Fixed DailyNormal character -> SAFE
            new HomeGiftCandidate(0, 12, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false)     // Fixed DailyNormal visitor -> SAFE
        };

        var homeState1 = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeGiftCandidates: candidates);

        var a1 = coordinator.Tick(homeState1, 0.2f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, a1.Kind);
        Assert.Equal(201, a1.TargetCharacterId);
        Assert.Equal(0, a1.TargetVisitorId);
        Assert.True(a1.TargetIsFixedCharacter);

        var rewardPopup = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleReward,
            HomeGiftCandidates: candidates);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(rewardPopup, 0.2f).Kind);

        var a2 = coordinator.Tick(homeState1, 0.2f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, a2.Kind);
        Assert.Equal(0, a2.TargetCharacterId);
        Assert.Equal(12, a2.TargetVisitorId);
        Assert.True(a2.TargetIsFixedCharacter);

        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(rewardPopup, 0.2f).Kind);

        // No more safe gifts -> completes without ever touching 101..107
        var finish = coordinator.Tick(homeState1, 0.2f);
        Assert.Equal(AutomationActionKind.None, finish.Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.HomeGifts, coordinator.CompletedTasks);
    }

    [Fact]
    public void UnionRequest_SweepsAllOpenTowersAndSkipsClosedOrUnskippableOnes()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        // Start on Home -> click QuestSelect
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(
            new GameScreenState(Scene: GameSceneKind.Home, RawSceneName: "Home", HasGlobalFooter: true), 0.2f).Kind);

        // On QuestSelect with 3 remaining -> click UnionRequest
        Assert.Equal(AutomationActionKind.ClickQuestSelectUnionRequest, coordinator.Tick(
            new GameScreenState(Scene: GameSceneKind.QuestSelect, RawSceneName: "QuestSelect", HasGlobalFooter: true, QuestSelectUnionRemaining: 3), 0.2f).Kind);

        var towersInitial = new[]
        {
            new UnionTowerState(0, "Coalition", IsOpen: true, RemainingCount: 3, MaxCount: 3, CanChallenge: true, CanSkip: true),
            new UnionTowerState(1, "Eldorana", IsOpen: false, RemainingCount: 3, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(2, "Empire", IsOpen: true, RemainingCount: 2, MaxCount: 3, CanChallenge: true, CanSkip: true),
            new UnionTowerState(3, "Republic", IsOpen: true, RemainingCount: 1, MaxCount: 3, CanChallenge: true, CanSkip: false)
        };

        // Sweep Tower 0
        var clickTower0 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towersInitial), 0.2f);
        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, clickTower0.Kind);
        Assert.Equal(0, clickTower0.TargetIndex);

        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestDetail, TopPopupSkipButtonReady: true), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupSkipMax, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupSkipMaxReady: true), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupSkipMaxReady: false), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.ClearReward), 0.2f).Kind);

        // Underlying UnionRequestDetail remained open after sweep -> must Cancel/close it rather than re-sweeping
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestDetail, TopPopupSkipButtonReady: false), 0.2f).Kind);

        // Tower 0 now 0/3; Tower 1 closed; Tower 2 still 2/3 -> must proceed to Tower 2
        var towersAfter0 = new[]
        {
            new UnionTowerState(0, "Coalition", IsOpen: true, RemainingCount: 0, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(1, "Eldorana", IsOpen: false, RemainingCount: 3, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(2, "Empire", IsOpen: true, RemainingCount: 2, MaxCount: 3, CanChallenge: true, CanSkip: true),
            new UnionTowerState(3, "Republic", IsOpen: true, RemainingCount: 1, MaxCount: 3, CanChallenge: true, CanSkip: false)
        };
        var clickTower2 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towersAfter0), 0.2f);
        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, clickTower2.Kind);
        Assert.Equal(2, clickTower2.TargetIndex);

        // Finish Tower 2 sweep
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestDetail, TopPopupSkipButtonReady: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupSkipMaxReady: false), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.ClearReward), 0.2f).Kind);

        // Tower 0 and 2 are 0/3; Tower 1 is closed; Tower 3 has CanSkip=false -> skips Tower 3, returns Home, Completes
        var towersAfter2 = new[]
        {
            new UnionTowerState(0, "Coalition", IsOpen: true, RemainingCount: 0, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(1, "Eldorana", IsOpen: false, RemainingCount: 3, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(2, "Empire", IsOpen: true, RemainingCount: 0, MaxCount: 3, CanChallenge: false, CanSkip: false),
            new UnionTowerState(3, "Republic", IsOpen: true, RemainingCount: 1, MaxCount: 3, CanChallenge: true, CanSkip: false)
        };
        var goHome = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towersAfter2), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, goHome.Kind);

        Assert.Equal(AutomationActionKind.None, coordinator.Tick(
            new GameScreenState(Scene: GameSceneKind.Home, RawSceneName: "Home", HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.UnionRequest, coordinator.CompletedTasks);
    }

    [Fact]
    public void UnionRequest_SkipsWhenQuestSelectShowsZeroRemaining()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var action = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0), 0.2f);

        Assert.Equal(AutomationActionKind.ClickFooterHome, action.Kind);
        Assert.Contains(TaskKind.UnionRequest, coordinator.CompletedTasks);
    }

    [Fact]
    public void Disaster_NeverTouchesSpecialBoss_HandlesFirstClearBattleThenSweepsRemaining()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f, stepTimeout: 10f, battleTimeout: 300f)));

        // QuestSelect -> DisasterTop
        Assert.Equal(AutomationActionKind.ClickQuestSelectDisaster, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect, RawSceneName: "QuestSelect", HasGlobalFooter: true, QuestSelectDisasterRemaining: 3), 0.2f).Kind);

        // Slot 0 is Special Boss; Slot 1 has SpecialLvBadgeActive; Slot 2 is safe normal disaster
        var slots1 = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: true, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: true),
            new DisasterSlotState(1, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: true),
            new DisasterSlotState(2, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };
        var clickSlot2 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots1), 0.2f);
        Assert.Equal(AutomationActionKind.ClickDisasterSlot, clickSlot2.Kind);
        Assert.Equal(2, clickSlot2.TargetIndex);

        // First clear: Skip not ready -> click Confirm ("出撃") -> ConfirmNoteButton2 ("決定")
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: false, TopPopupHasConfirmButton: true), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.ConfirmNoteButton2, TopPopupHasConfirmButton: true), 0.2f).Kind);

        // In battle: waits longer than StepTimeout (10s) without halting as long as < BattleTimeout (300s)
        var battleState = new GameScreenState(Scene: GameSceneKind.DisasterBattle, RawSceneName: "Disaster");
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battleState, 50f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battleState, 50f).Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);

        // Battle finishes -> DisasterResult -> Click Next
        Assert.Equal(AutomationActionKind.ClickDisasterResultNext, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterResult, RawSceneName: "DisasterResult", HasGlobalFooter: true), 0.2f).Kind);

        // Back in DisasterTop: Slot 0 is SpecialBoss, Slot 1 is now safe normal disaster
        var slots2 = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: true, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: true),
            new DisasterSlotState(1, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false),
            new DisasterSlotState(2, IsDisasterSet: false, IsSpecialBoss: false, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: false)
        };
        var clickSlot1 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots2), 0.2f);
        Assert.Equal(AutomationActionKind.ClickDisasterSlot, clickSlot1.Kind);
        Assert.Equal(1, clickSlot1.TargetIndex);

        // Sweep is now unlocked
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: true, TopPopupHasConfirmButton: true), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm, TopPopupHasConfirmButton: true), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.SkipReward), 0.2f).Kind);

        // Remaining only SpecialBoss in Slot 0 -> task ends cleanly without clicking Slot 0, returns Home
        var slotsOnlySpecialBoss = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: true, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: true),
            new DisasterSlotState(1, IsDisasterSet: false, IsSpecialBoss: false, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: false),
            new DisasterSlotState(2, IsDisasterSet: false, IsSpecialBoss: false, IsNormalAreaUiActive: false, IsSpecialLvBadgeActive: false)
        };
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slotsOnlySpecialBoss), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home, RawSceneName: "Home", HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.Disaster, coordinator.CompletedTasks);
    }

    [Fact]
    public void Disaster_AbortsAndBlocksSlotIfDetailPopupIsSpecialBoss()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));

        var slot = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };
        Assert.Equal(AutomationActionKind.ClickDisasterSlot, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slot), 0.2f).Kind);

        // Defense-in-depth: popup itself reports IsSpecialBoss == true -> must cancel and never click that slot again
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupDisasterIsSpecialBoss: true, TopPopupSkipButtonReady: true, TopPopupHasConfirmButton: true), 0.2f).Kind);

        var next = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slot), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, next.Kind);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("大灾厄"));
    }

    [Fact]
    public void Disaster_UnexpectedConfirmNoteButton2_HaltsSafely()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));

        var action = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ConfirmNoteButton2,
            TopPopupHasConfirmButton: true), 0.2f);

        Assert.Equal(AutomationActionKind.None, action.Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
    }

    [Fact]
    public void Stop_TransitionsToStoppedAndSubsequentTicksEmitNothing()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.1f)));

        coordinator.Stop("用户中止");

        Assert.Equal(AutomationRunStatus.Stopped, coordinator.Status);
        Assert.Null(coordinator.CurrentTask);
        Assert.Equal("用户中止", coordinator.StatusMessage);

        var action = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable), 0.5f);

        Assert.Equal(AutomationActionKind.None, action.Kind);
        Assert.Equal(AutomationRunStatus.Stopped, coordinator.Status);
    }

    [Fact]
    public void HomeGifts_RecoversIfRewardPopupDoesNotAppearWithinWaitWindow()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(home: true, cooldown: 0.1f)));

        var candidates = new[]
        {
            new HomeGiftCandidate(301, 0, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false),
            new HomeGiftCandidate(302, 0, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false)
        };
        var homeState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeGiftCandidates: candidates);

        var a1 = coordinator.Tick(homeState, 0.2f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, a1.Kind);
        Assert.Equal(301, a1.TargetCharacterId);

        // Popup didn't appear within 3.5s -> still waiting
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(homeState, 3.5f).Kind);

        // Exceeds 4.0s wait window -> moves on to 302 without stalling on 301
        var a2 = coordinator.Tick(homeState, 0.6f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, a2.Kind);
        Assert.Equal(302, a2.TargetCharacterId);
    }

    [Fact]
    public void FullMvp1Sequence_ExecutesTasksInOrderAndReturnsHome()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, new RunOptions(
            RunIdleRewards: true,
            RunHomeGifts: true,
            RunFreeGems: false,
            RunUnionRequest: true,
            RunDisaster: true,
            RunEncounterQuest: false,
            RunMission: false,
            RunPresentBox: false,
            ActionCooldownSeconds: 0.1f)));

        Assert.Equal(TaskKind.HomeGifts, coordinator.CurrentTask);

        // 1. HomeGifts has 0 gifts -> immediately advances to IdleRewards, which is empty -> advances to UnionRequest -> clicks FooterQuestSelect
        var homeEmptyNoGifts = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty);

        var step1 = coordinator.Tick(homeEmptyNoGifts, 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, step1.Kind);
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);
        Assert.Equal(new[] { TaskKind.HomeGifts, TaskKind.IdleRewards }, coordinator.CompletedTasks);

        // 2. QuestSelect -> UnionRequest has 0 remaining, Disaster has 0 remaining -> advances through both to ReturnHome
        var questAllZero = new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0,
            QuestSelectDisasterRemaining: 0);

        var step2 = coordinator.Tick(questAllZero, 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, step2.Kind);
        Assert.Null(coordinator.CurrentTask);
        Assert.Equal(
            new[] { TaskKind.HomeGifts, TaskKind.IdleRewards, TaskKind.UnionRequest, TaskKind.Disaster },
            coordinator.CompletedTasks);

        // 3. Back on Home -> Completed
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(homeEmptyNoGifts, 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
    }

    [Fact]
    public void UnionRequest_PostSweepStackedConfirmPopup_DoesNotReClickConfirmOrMax()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var towers = new[]
        {
            new UnionTowerState(0, "Coalition", IsOpen: true, RemainingCount: 3, MaxCount: 3, CanChallenge: true, CanSkip: true)
        };

        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towers), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestDetail, TopPopupSkipButtonReady: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupSkipMaxReady: false), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.ClearReward), 0.2f).Kind);

        // Race 1: middle UnionRequestSkipConfirm is still closing -> must WAIT
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupIsClosing: true, TopPopupSkipMaxReady: true), 0.2f).Kind);

        // Race 2: middle UnionRequestSkipConfirm remained open and not closing -> must CANCEL, never Confirm/Max
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm, TopPopupIsClosing: false, TopPopupSkipMaxReady: true), 0.2f).Kind);
    }

    [Fact]
    public void Disaster_PostSweepStackedConfirmPopup_DoesNotReClickConfirm()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));

        var slots = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };

        Assert.Equal(AutomationActionKind.ClickDisasterSlot, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm, TopPopupHasConfirmButton: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.SkipReward), 0.2f).Kind);

        // Race: SimpleSkipConfirm is exposed post-sweep -> must CANCEL, never re-confirm
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm, TopPopupHasConfirmButton: true), 0.2f).Kind);
    }

    [Fact]
    public void Disaster_AfterConfirmNoteButton2_WaitsInsteadOfDoubleClickingAttack()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));

        var slots = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };

        Assert.Equal(AutomationActionKind.ClickDisasterSlot, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: false, TopPopupHasConfirmButton: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.ConfirmNoteButton2, TopPopupHasConfirmButton: true), 0.2f).Kind);

        // DisasterDetail momentarily visible before battle scene loads -> MUST WAIT, not re-click Confirm
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: false, TopPopupHasConfirmButton: true), 0.2f).Kind);
    }

    [Fact]
    public void HomeGifts_HoldsTransitionUpToFourSecondsAndRollsBackOnExecutionFailure()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(home: true, cooldown: 0.1f)));

        var candidates = new[]
        {
            new HomeGiftCandidate(401, 0, true, EventTypeCode: 2, HasEvent: true, HasStoryEventBubble: false)
        };
        var homeState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeGiftCandidates: candidates);

        var a1 = coordinator.Tick(homeState, 0.2f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, a1.Kind);

        // If executor fails, NotifyActionExecutionFailed rolls back _triggeredHomeGifts so it can retry
        coordinator.NotifyActionExecutionFailed(a1);
        var retry = coordinator.Tick(homeState, 0.2f);
        Assert.Equal(AutomationActionKind.TriggerHomeGift, retry.Kind);

        // While waiting for async popup up to 3.0s, does NOT prematurely complete HomeGifts
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(homeState, 3.0f).Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);

        // After 4.0s total wait without popup, advances cleanly and completes
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(homeState, 1.1f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
    }

    [Fact]
    public void Disaster_WaitsOnPlayingAnimation_HandlesExhaustedDetail_AndHaltsAfterBattleTimeout()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f, stepTimeout: 10f, battleTimeout: 60f)));

        var slots = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };

        // Playing animation -> wait
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            DisasterSlots: slots, DisasterTopHasPlayingAnimation: true), 0.2f).Kind);

        // Battle timeout triggers Halted after > 60s inside DisasterBattle
        var battle = new GameScreenState(Scene: GameSceneKind.DisasterBattle, RawSceneName: "Disaster");
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battle, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battle, 30f).Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battle, 31f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);

        // Can cleanly TryStart() again after Halted and handle exhausted detail (Skip=false, Confirm=false)
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(AutomationActionKind.ClickDisasterSlot, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail, TopPopupSkipButtonReady: false, TopPopupHasConfirmButton: false), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop, RawSceneName: "DisasterTop", HasGlobalFooter: true, DisasterSlots: slots), 0.2f).Kind);
        Assert.Contains("次数已耗尽", string.Join(",", coordinator.SummaryNotes));
    }

    [Fact]
    public void UnionRequest_DetailNotSkippableFallback_SkipsTowerAndProceeds()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var towers = new[]
        {
            new UnionTowerState(0, "Coalition", IsOpen: true, RemainingCount: 3, MaxCount: 3, CanChallenge: true, CanSkip: true),
            new UnionTowerState(1, "Empire", IsOpen: true, RemainingCount: 2, MaxCount: 3, CanChallenge: true, CanSkip: true)
        };

        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towers), 0.2f).Kind);

        // Inside detail popup, SkipButtonReady turns out false -> cancels and marks tower 0 skipped
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true,
            TopPopup: TopPopupKind.UnionRequestDetail, TopPopupSkipButtonReady: false), 0.2f).Kind);

        // Next tick picks tower 1 instead of tower 0
        var clickTower1 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest, RawSceneName: "UnionRequest", HasGlobalFooter: true, UnionTowers: towers), 0.2f);
        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, clickTower1.Kind);
        Assert.Equal(1, clickTower1.TargetIndex);
    }

    [Fact]
    public void UnionRequest_MaxedTowerWithCanChallengeFalseAndCanSkipTrue_StillSweepsInsteadOfSkipping()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var towers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 4, MaxCount: 4, CanChallenge: false, CanSkip: true, IsEntryButtonClickable: true)
        };

        var action = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: towers), 0.2f);

        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, action.Kind);
        Assert.Equal(0, action.TargetIndex);
        Assert.DoesNotContain(coordinator.SummaryNotes, n => n.Contains("不可扫荡"));
    }

    [Fact]
    public void UnionRequest_SkippableTowerWithUnreadyButton_WaitsInsteadOfPermanentlySkipping()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var unreadyTowers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 4, MaxCount: 4, CanChallenge: false, CanSkip: true, IsEntryButtonClickable: false)
        };

        var waitAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: unreadyTowers), 0.2f);

        Assert.Equal(AutomationActionKind.None, waitAction.Kind);
        Assert.Contains("等待", coordinator.StatusMessage);
        Assert.DoesNotContain(coordinator.SummaryNotes, n => n.Contains("不可扫荡"));

        var readyTowers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 4, MaxCount: 4, CanChallenge: false, CanSkip: true, IsEntryButtonClickable: true)
        };

        var challengeAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: readyTowers), 0.2f);

        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, challengeAction.Kind);
        Assert.Equal(0, challengeAction.TargetIndex);
    }

    [Fact]
    public void UnionRequest_EmptyTowerListWhileLoading_WaitsInsteadOfCompleting()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var action = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: Array.Empty<UnionTowerState>()), 0.2f);

        Assert.Equal(AutomationActionKind.None, action.Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);
        Assert.Contains("等待", coordinator.StatusMessage);
    }

    [Fact]
    public void UnionRequest_WithoutGlobalFooter_UsesHeaderBackToTransitionToDisasterAndReturnHome()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, disaster: true, cooldown: 0.1f)));

        var clearedTowers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 0, MaxCount: 4, CanChallenge: false, CanSkip: false, IsEntryButtonClickable: false)
        };

        // 1. UnionRequest finishes on UnionRequest scene without GlobalFooter -> must click Header Back to advance to Disaster
        var backAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: clearedTowers), 0.2f);

        Assert.Equal(AutomationActionKind.ClickHeaderBack, backAction.Kind);
        Assert.Equal(TaskKind.Disaster, coordinator.CurrentTask);

        // 2. Arrives at QuestSelect -> clicks Disaster
        var disasterAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            QuestSelectDisasterRemaining: 2), 0.2f);

        Assert.Equal(AutomationActionKind.ClickQuestSelectDisaster, disasterAction.Kind);

        // 3. Single-task UnionRequest finishing on UnionRequest without GlobalFooter -> StepReturnHomeAtEnd clicks Header Back, then Footer Home
        var singleUnion = new DailyRoutineCoordinator();
        Assert.True(StartDaily(singleUnion, SingleTask(union: true, cooldown: 0.1f)));

        var returnBack = singleUnion.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: clearedTowers), 0.2f);
        Assert.Equal(AutomationActionKind.ClickHeaderBack, returnBack.Kind);
        Assert.Null(singleUnion.CurrentTask);

        var returnHome = singleUnion.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            HasGlobalBackButton: true), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, returnHome.Kind);

        var done = singleUnion.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f);
        Assert.Equal(AutomationActionKind.None, done.Kind);
        Assert.Equal(AutomationRunStatus.Completed, singleUnion.Status);
    }

    [Fact]
    public void Tick_WaitActionUpdatesStatusMessageInsteadOfKeepingStaleMessage()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, disaster: true, cooldown: 0.1f)));

        var clearedTowers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 0, MaxCount: 4, CanChallenge: false, CanSkip: false, IsEntryButtonClickable: false)
        };

        var waitAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: false,
            UnionTowers: clearedTowers), 0.2f);

        Assert.Equal(AutomationActionKind.None, waitAction.Kind);
        Assert.Equal(TaskKind.Disaster, coordinator.CurrentTask);
        Assert.Contains("等待导航栏", coordinator.StatusMessage);
        Assert.DoesNotContain("切换下一任务", coordinator.StatusMessage);
    }

    [Fact]
    public void UnionRequest_AfterSkipConfirmClick_WaitsInsteadOfDoubleSubmitting_AndRollsBackOnFailure()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(union: true, cooldown: 0.1f)));

        var towers = new[]
        {
            new UnionTowerState(0, "Milesgard", IsOpen: true, RemainingCount: 4, MaxCount: 4, CanChallenge: false, CanSkip: true, IsEntryButtonClickable: true)
        };

        // 1. Open maxed tower directly to skip confirm
        var openAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            UnionTowers: towers), 0.2f);
        Assert.Equal(AutomationActionKind.ClickUnionTowerChallenge, openAction.Kind);

        // 2. Max out skip count
        var maxAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: true), 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupSkipMax, maxAction.Kind);

        // 3. Submit confirm once
        var confirmAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: false), 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, confirmAction.Kind);

        // 4. API latency > cooldown while confirm popup still open -> MUST WAIT, never double-submit
        var waitAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: false), 0.2f);
        Assert.Equal(AutomationActionKind.None, waitAction.Kind);
        Assert.Contains("等待", coordinator.StatusMessage);

        // 5. Rollback on execution failure -> retries Confirm once
        coordinator.NotifyActionExecutionFailed(confirmAction);
        var retryConfirm = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: false), 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, retryConfirm.Kind);

        // Waits again after retry
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: false), 0.2f).Kind);

        // 6. ClearReward arrives -> closes reward popup
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.ClearReward), 0.2f).Kind);

        // 7. Stacked UnionRequestSkipConfirm remains -> cancels instead of re-submitting
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.UnionRequest,
            RawSceneName: "UnionRequest",
            HasGlobalFooter: false,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.UnionRequestSkipConfirm,
            TopPopupSkipMaxReady: false), 0.2f).Kind);
    }

    [Fact]
    public void Disaster_AfterSimpleSkipConfirmClick_WaitsInsteadOfDoubleSubmitting_AndRollsBackOnFailure()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(disaster: true, cooldown: 0.1f)));

        var slots = new[]
        {
            new DisasterSlotState(0, IsDisasterSet: true, IsSpecialBoss: false, IsNormalAreaUiActive: true, IsSpecialLvBadgeActive: false)
        };

        Assert.Equal(AutomationActionKind.ClickDisasterSlot, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            DisasterSlots: slots), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.DisasterDetail,
            TopPopupSkipButtonReady: true), 0.2f).Kind);

        var confirmAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true), 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, confirmAction.Kind);

        // Same popup still visible after cooldown -> MUST WAIT
        var waitAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true), 0.2f);
        Assert.Equal(AutomationActionKind.None, waitAction.Kind);
        Assert.Contains("等待", coordinator.StatusMessage);

        // Execution failed rollback -> retries Confirm
        coordinator.NotifyActionExecutionFailed(confirmAction);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // SkipReward arrives -> closes reward popup
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.SkipReward), 0.2f).Kind);
    }

    [Fact]
    public void FreeGems_ClaimsDailyAndWeeklyAndSkipsClaimedMonthly_WithSingleSubmitLock()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(freeGems: true, cooldown: 0.1f)));

        // 1. On Home -> clicks Header.AddGold
        Assert.Equal(AutomationActionKind.ClickHeaderAddGold, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasHeaderAddGoldButton: true), 0.2f).Kind);

        // 2. PaymentShop on SubTab 0 (Daily) with 1 free item
        var dailyTabs = new[]
        {
            new PaymentSubTabState(0, 1, IsSelected: true, IsActive: true, IsClickable: true, HasPurchasableFreeItem: true),
            new PaymentSubTabState(1, 2, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: true),
            new PaymentSubTabState(4, 5, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false)
        };
        var dailyItems = new[]
        {
            new PaymentFreeItemCandidate(0, 1001, 1, IsFree: true, Cost: 0, IsRemainingStock: true, IsClickable: true),
            new PaymentFreeItemCandidate(1, 1002, 1, IsFree: false, Cost: 12800, IsRemainingStock: true, IsClickable: true)
        };

        var clickDaily = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentShopCurrentSubCategory: 1,
            PaymentSubTabs: dailyTabs,
            PaymentFreeItems: dailyItems), 0.2f);
        Assert.Equal(AutomationActionKind.ClickPaymentFreeItem, clickDaily.Kind);
        Assert.Equal(0, clickDaily.TargetIndex);

        // 3. PaymentConfirm safe free -> Confirm once, then wait on pending submit
        var safeConfirm = new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PaymentConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupPaymentIsSafeFree: true);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(safeConfirm, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(safeConfirm, 0.2f).Kind);

        // 4. ItemReceived -> Confirm ("OK")
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // 5. Stacked PaymentConfirm exposed -> must Cancel, never re-confirm
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(safeConfirm, 0.2f).Kind);

        // 6. Daily cleared -> switches to Weekly (TabIndex 1)
        var dailyDoneTabs = new[]
        {
            new PaymentSubTabState(0, 1, IsSelected: true, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false),
            new PaymentSubTabState(1, 2, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: true),
            new PaymentSubTabState(4, 5, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false)
        };
        var switchWeekly = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentShopCurrentSubCategory: 1,
            PaymentSubTabs: dailyDoneTabs,
            PaymentFreeItems: Array.Empty<PaymentFreeItemCandidate>()), 0.2f);
        Assert.Equal(AutomationActionKind.ClickPaymentSubTab, switchWeekly.Kind);
        Assert.Equal(1, switchWeekly.TargetIndex);

        // 7. Claim Weekly free item
        var weeklyTabs = new[]
        {
            new PaymentSubTabState(0, 1, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false),
            new PaymentSubTabState(1, 2, IsSelected: true, IsActive: true, IsClickable: true, HasPurchasableFreeItem: true),
            new PaymentSubTabState(4, 5, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false)
        };
        var weeklyItems = new[]
        {
            new PaymentFreeItemCandidate(0, 2001, 2, IsFree: true, Cost: 0, IsRemainingStock: true, IsClickable: true)
        };
        Assert.Equal(AutomationActionKind.ClickPaymentFreeItem, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentShopCurrentSubCategory: 2,
            PaymentSubTabs: weeklyTabs,
            PaymentFreeItems: weeklyItems), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(safeConfirm, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // 8. Weekly done, Monthly has no free items -> returns Home & completes
        var allDoneTabs = new[]
        {
            new PaymentSubTabState(0, 1, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false),
            new PaymentSubTabState(1, 2, IsSelected: true, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false),
            new PaymentSubTabState(4, 5, IsSelected: false, IsActive: true, IsClickable: true, HasPurchasableFreeItem: false)
        };
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentShopCurrentSubCategory: 2,
            PaymentSubTabs: allDoneTabs,
            PaymentFreeItems: Array.Empty<PaymentFreeItemCandidate>()), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("已领取 2 项"));
    }

    [Fact]
    public void FreeGems_SafetyGuardCancelsNonFreePaymentConfirm_AndHandlesShopTopFallback()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(freeGems: true, cooldown: 0.1f)));

        // If landed on ShopTop instead of PaymentShop directly -> clicks ShopTop payment entry
        Assert.Equal(AutomationActionKind.ClickShopTopPaymentEntry, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.ShopTop,
            RawSceneName: "Shop",
            HasGlobalFooter: true), 0.2f).Kind);

        var items = new[]
        {
            new PaymentFreeItemCandidate(0, 9999, 1, IsFree: true, Cost: 0, IsRemainingStock: true, IsClickable: true)
        };
        var tabs = new[]
        {
            new PaymentSubTabState(0, 1, IsSelected: true, IsActive: true, IsClickable: true, HasPurchasableFreeItem: true)
        };
        Assert.Equal(AutomationActionKind.ClickPaymentFreeItem, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentSubTabs: tabs,
            PaymentFreeItems: items), 0.2f).Kind);

        // Defense-in-depth: popup says NOT safe free -> MUST CANCEL and block item 9999
        var unsafeConfirm = new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PaymentConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupPaymentIsSafeFree: false);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(unsafeConfirm, 0.2f).Kind);

        // Back on PaymentShop: item 9999 is blocked -> completes without clicking 9999 again
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentSubTabs: tabs,
            PaymentFreeItems: items), 0.2f).Kind);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("非免费"));
    }

    [Fact]
    public void Mission_SkipsWhenNoRedBadge_AndHandlesTwoWavesPlayerLvUpAndHeaderBackReturn()
    {
        // Case 1: HomeHasClearMission == false -> skips without entering HomeMission
        var skipCoord = new DailyRoutineCoordinator();
        Assert.True(StartRewards(skipCoord, SingleTask(mission: true, cooldown: 0.1f)));
        Assert.Equal(AutomationActionKind.None, skipCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: false,
            HomeMissionButtonClickable: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, skipCoord.Status);
        Assert.Contains(skipCoord.SummaryNotes, n => n.Contains("无红点"));

        // Case 2: Wave 1 unlocks meta-mission Wave 2, triggers PlayerLvUp, exits via HeaderBack
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartRewards(coordinator, SingleTask(mission: true, cooldown: 0.1f)));

        Assert.Equal(AutomationActionKind.ClickHomeMissionButton, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: true,
            HomeMissionButtonClickable: true), 0.2f).Kind);

        // Wave 1: 3 unreceived
        Assert.Equal(AutomationActionKind.ClickMissionBulkReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 3, IsBulkReceiveClickable: true)), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // PlayerLvUp arrives
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.PlayerLvUp), 0.2f).Kind);

        // Wave 2: 1 meta-mission unreceived (< 3)
        Assert.Equal(AutomationActionKind.ClickMissionBulkReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 1, IsBulkReceiveClickable: true)), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // No more unreceived -> waits brief 0.8s settle window for possible async PlayerLvUp, then returns via HeaderBack
        var doneMissionState = new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 0, IsBulkReceiveClickable: false));

        Assert.Equal(AutomationActionKind.None, coordinator.Tick(doneMissionState, 0.3f).Kind);
        Assert.Equal(AutomationActionKind.ClickHeaderBack, coordinator.Tick(doneMissionState, 0.6f).Kind);

        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(TaskKind.Mission, coordinator.CompletedTasks);
    }

    [Fact]
    public void PresentBox_ClaimsBothDeadlineAndNonDeadlineTabs_AndHandlesOverflowSingleNoteSafely()
    {
        // Case 1: HomePresentCount == 0 -> skips
        var skipCoord = new DailyRoutineCoordinator();
        Assert.True(StartRewards(skipCoord, SingleTask(presentBox: true, cooldown: 0.1f)));
        Assert.Equal(AutomationActionKind.None, skipCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomePresentCount: 0,
            HomePresentBoxButtonClickable: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, skipCoord.Status);
        Assert.Contains(skipCoord.SummaryNotes, n => n.Contains("数量为0"));

        // Case 2: Claim Deadline (0), then switch to NonDeadline (1) where SingleNote triggers -> abort tab 1 safely and close
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartRewards(coordinator, SingleTask(presentBox: true, cooldown: 0.1f)));

        Assert.Equal(AutomationActionKind.ClickHomePresentBoxButton, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomePresentCount: 6,
            HomePresentBoxButtonClickable: true), 0.2f).Kind);

        // Tab 0 (Deadline) has 6 items
        Assert.Equal(AutomationActionKind.ClickPresentBoxBatchReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(0, IsBatchReceiveClickable: true, IsEmpty: false, DisplayedUnclaimedCount: 6, DeadlineTabClickable: false, NonDeadlineTabClickable: true)), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // Tab 0 now empty -> switches to Tab 1 (NonDeadline)
        var switchNonDeadline = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(0, IsBatchReceiveClickable: false, IsEmpty: true, DisplayedUnclaimedCount: 0, DeadlineTabClickable: false, NonDeadlineTabClickable: true)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickPresentBoxTab, switchNonDeadline.Kind);
        Assert.Equal(1, switchNonDeadline.TargetIndex);

        // Tab 1 (NonDeadline) has items -> batch receive
        Assert.Equal(AutomationActionKind.ClickPresentBoxBatchReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(1, IsBatchReceiveClickable: true, IsEmpty: false, DisplayedUnclaimedCount: 2, DeadlineTabClickable: true, NonDeadlineTabClickable: false)), 0.2f).Kind);

        // Overflow warning PresentBoxSingleNote arrives -> closes note and marks Tab 1 exhausted
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBoxSingleNote), 0.2f).Kind);

        // Back on PresentBox Tab 1 -> both tabs exhausted -> cancels/closes PresentBox
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(1, IsBatchReceiveClickable: true, IsEmpty: false, DisplayedUnclaimedCount: 2, DeadlineTabClickable: true, NonDeadlineTabClickable: false)), 0.2f).Kind);

        // PresentBox closed on Home -> Completed
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomePresentCount: 2), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("上限"));
    }

    [Fact]
    public void DailyRoutineFlow_ExecutesSixDailyTasksInOrderAndExcludesRewardTasks()
    {
        var coordinator = new DailyRoutineCoordinator();
        // Even with all 8 flags true, DailyRoutine flow only executes the 6 daily tasks.
        Assert.True(StartDaily(coordinator, new RunOptions(ActionCooldownSeconds: 0.1f)));

        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.CurrentFlow);
        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.LastFlow);
        Assert.Equal(TaskKind.HomeGifts, coordinator.CurrentTask);

        // 1. On Home: HomeGifts empty -> IdleRewards empty -> FreeGems clicks HeaderAddGold
        var a1 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasHeaderAddGoldButton: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty), 0.2f);
        Assert.Equal(AutomationActionKind.ClickHeaderAddGold, a1.Kind);
        Assert.Equal(TaskKind.FreeGems, coordinator.CurrentTask);
        Assert.Equal(new[] { TaskKind.HomeGifts, TaskKind.IdleRewards }, coordinator.CompletedTasks);

        // 2. PaymentShop has no free items -> FreeGems completes -> UnionRequest clicks FooterQuestSelect
        var a2 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentSubTabs: new[] { new PaymentSubTabState(0, 1, true, true, true, false) },
            PaymentFreeItems: Array.Empty<PaymentFreeItemCandidate>()), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, a2.Kind);
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);

        // 3. QuestSelect has 0 Union -> UnionRequest skips -> EncounterQuest clicks FooterExploration
        var a3 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0,
            QuestSelectDisasterRemaining: 0), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterExploration, a3.Kind);
        Assert.Equal(TaskKind.EncounterQuest, coordinator.CurrentTask);

        // 4. IdleExplorationTop has 0 encounter quests -> EncounterQuest skips -> Disaster clicks FooterQuestSelect
        var a4 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            IdleExplorationTop: new IdleExplorationTopState(IsLoaded: true, EncounterCount: 0, RemainingChallengeCount: 6, IsEncounterListButtonClickable: false)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, a4.Kind);
        Assert.Equal(TaskKind.Disaster, coordinator.CurrentTask);

        // 5. QuestSelect has 0 Disaster -> Disaster skips -> returns Home (does NOT enter Mission/PresentBox)
        var a5 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0,
            QuestSelectDisasterRemaining: 0), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, a5.Kind);
        Assert.Null(coordinator.CurrentTask);

        // 6. Home arrives (even with unreceived mission/presents!) -> DailyRoutine finishes without claiming Mission or PresentBox
        var a6 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: true,
            HomePresentCount: 5), 0.2f);
        Assert.Equal(AutomationActionKind.None, a6.Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Null(coordinator.CurrentFlow);
        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.LastFlow);
        Assert.Equal("日常清理已完成", coordinator.StatusMessage);
        Assert.Equal(
            new[]
            {
                TaskKind.HomeGifts,
                TaskKind.IdleRewards,
                TaskKind.FreeGems,
                TaskKind.UnionRequest,
                TaskKind.EncounterQuest,
                TaskKind.Disaster
            },
            coordinator.CompletedTasks);
    }

    [Fact]
    public void RewardClaimFlow_ExecutesMissionAndPresentBoxInOrderAndExcludesDailyTasks()
    {
        var coordinator = new DailyRoutineCoordinator();
        // Even with all 8 flags true, RewardClaim flow only executes Mission and PresentBox.
        Assert.True(StartRewards(coordinator, new RunOptions(ActionCooldownSeconds: 0.1f)));

        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.CurrentFlow);
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.LastFlow);
        Assert.Equal(TaskKind.Mission, coordinator.CurrentTask);

        // Starting from QuestSelect (e.g. after manual play) -> returns Home first without touching Union/Disaster
        var navHome = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 3,
            QuestSelectDisasterRemaining: 2), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, navHome.Kind);
        Assert.Equal(TaskKind.Mission, coordinator.CurrentTask);

        // Home has no Mission red badge & 0 presents -> completes RewardClaim without touching IdleRewards/HomeGifts
        var done = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable,
            HomeHasClearMission: false,
            HomePresentCount: 0), 0.2f);
        Assert.Equal(AutomationActionKind.None, done.Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Null(coordinator.CurrentFlow);
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.LastFlow);
        Assert.Equal("奖励领取已完成", coordinator.StatusMessage);
        Assert.Equal(new[] { TaskKind.Mission, TaskKind.PresentBox }, coordinator.CompletedTasks);
    }

    [Fact]
    public void FlowMutualExclusion_BlocksStartingAnyFlowWhileAnotherFlowIsRunning_AndUnblocksAfterFinishOrStop()
    {
        var coordinator = new DailyRoutineCoordinator();
        var allOptions = new RunOptions(ActionCooldownSeconds: 0.1f);

        Assert.True(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.RewardClaim));

        // 1. Start DailyRoutine -> blocks both RewardClaim and another DailyRoutine start
        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, allOptions));
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.CurrentFlow);
        Assert.False(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.False(coordinator.CanStartFlow(TaskFlowKind.RewardClaim));

        Assert.False(coordinator.TryStart(TaskFlowKind.RewardClaim, allOptions));
        Assert.False(coordinator.TryStart(TaskFlowKind.DailyRoutine, allOptions));
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.CurrentFlow);
        Assert.Equal(TaskKind.HomeGifts, coordinator.CurrentTask);

        // 2. Stop DailyRoutine -> unblocks and allows starting RewardClaim
        coordinator.Stop("手动停止");
        Assert.Equal(AutomationRunStatus.Stopped, coordinator.Status);
        Assert.Null(coordinator.CurrentFlow);
        Assert.Equal(TaskFlowKind.DailyRoutine, coordinator.LastFlow);
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.RewardClaim));

        // 3. Start RewardClaim -> blocks DailyRoutine and another RewardClaim start
        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, allOptions));
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.CurrentFlow);
        Assert.False(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.False(coordinator.CanStartFlow(TaskFlowKind.RewardClaim));

        Assert.False(coordinator.TryStart(TaskFlowKind.DailyRoutine, allOptions));
        Assert.False(coordinator.TryStart(TaskFlowKind.RewardClaim, allOptions));
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.CurrentFlow);
        Assert.Equal(TaskKind.Mission, coordinator.CurrentTask);

        // 4. Halted flow also unblocks entry points
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.Unknown,
            TopPopupTypeName: "UnexpectedPopup"), 0.2f);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Null(coordinator.CurrentFlow);
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.RewardClaim));

        // 5. Completed flow unblocks starting the next flow
        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, allOptions));
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: false,
            HomePresentCount: 0), 0.2f);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.True(coordinator.CanStartFlow(TaskFlowKind.DailyRoutine));
        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, allOptions));
    }

    [Fact]
    public void SequentialWorkflow_DailyRoutineThenManualPlayThenRewardClaim_ResetsPreviousNotesAndCompletes()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = new RunOptions(ActionCooldownSeconds: 0.1f);

        Assert.Equal("做日常", DailyRoutineCoordinator.FormatFlowName(TaskFlowKind.DailyRoutine));
        Assert.Equal("领奖励", DailyRoutineCoordinator.FormatFlowName(TaskFlowKind.RewardClaim));

        // 1. Run DailyRoutine (only IdleRewards has reward, rest skip cleanly)
        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, options));
        Assert.Equal(AutomationActionKind.ClickHeaderAddGold, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasHeaderAddGoldButton: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.PaymentShop,
            RawSceneName: "Shop",
            HasGlobalFooter: true,
            PaymentShopLoaded: true,
            PaymentSubTabs: new[] { new PaymentSubTabState(0, 1, true, true, true, false) }), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterExploration, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0,
            QuestSelectDisasterRemaining: 0), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            IdleExplorationTop: new IdleExplorationTopState(IsLoaded: true, EncounterCount: 0, RemainingChallengeCount: 0, IsEncounterListButtonClickable: false)), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0,
            QuestSelectDisasterRemaining: 0), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Equal(6, coordinator.CompletedTasks.Count);

        // 2. Player manually clears unsupported content (e.g. ends up on QuestSelect), then starts RewardClaim
        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, options));
        Assert.Empty(coordinator.CompletedTasks);
        Assert.Empty(coordinator.SummaryNotes);
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.CurrentFlow);
        Assert.Equal(TaskKind.Mission, coordinator.CurrentTask);

        // Navigates from manual screen back to Home, claims Mission and PresentBox
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickHomeMissionButton, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: true,
            HomeMissionButtonClickable: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickMissionBulkReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 2, IsBulkReceiveClickable: true)), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // Mission finishes after settle -> HeaderBack -> Home -> PresentBox opens
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 0, IsBulkReceiveClickable: false)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickHeaderBack, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 0, IsBulkReceiveClickable: false)), 0.9f).Kind);

        Assert.Equal(AutomationActionKind.ClickHomePresentBoxButton, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomePresentCount: 3,
            HomePresentBoxButtonClickable: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickPresentBoxBatchReceive, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(0, IsBatchReceiveClickable: true, IsEmpty: false, DisplayedUnclaimedCount: 3, DeadlineTabClickable: false, NonDeadlineTabClickable: true)), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickPresentBoxTab, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(0, IsBatchReceiveClickable: false, IsEmpty: true, DisplayedUnclaimedCount: 0, DeadlineTabClickable: false, NonDeadlineTabClickable: true)), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(1, IsBatchReceiveClickable: false, IsEmpty: true, DisplayedUnclaimedCount: 0, DeadlineTabClickable: true, NonDeadlineTabClickable: false)), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomePresentCount: 0), 0.2f).Kind);

        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Equal(new[] { TaskKind.Mission, TaskKind.PresentBox }, coordinator.CompletedTasks);
        Assert.Equal("奖励领取已完成", coordinator.StatusMessage);
    }

    [Fact]
    public void MissionAndPresentBox_NonDecreasingCountGuards_PreventInfiniteLoops_AndRollbackOnFailure()
    {
        // 1. Mission: rollback on failed ClickMissionBulkReceive, and exhausts if count never decreases after claim
        var missionCoord = new DailyRoutineCoordinator();
        Assert.True(StartRewards(missionCoord, SingleTask(mission: true, cooldown: 0.1f)));

        var missionState = new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            HomeMission: new HomeMissionState(IsLoaded: true, UnreceivedCount: 2, IsBulkReceiveClickable: true));

        var bulkAction = missionCoord.Tick(missionState, 0.2f);
        Assert.Equal(AutomationActionKind.ClickMissionBulkReceive, bulkAction.Kind);
        // Pending -> wait
        Assert.Equal(AutomationActionKind.None, missionCoord.Tick(missionState, 0.2f).Kind);
        // Failed -> rollback allows retry
        missionCoord.NotifyActionExecutionFailed(bulkAction);
        Assert.Equal(AutomationActionKind.ClickMissionBulkReceive, missionCoord.Tick(missionState, 0.2f).Kind);

        // Claim succeeds -> ItemReceived -> Confirm
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, missionCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.HomeMission,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasGlobalBackButton: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // Back on HomeMission, count still 2 (>= 2) -> waits settle window, then exits via HeaderBack
        Assert.Equal(AutomationActionKind.None, missionCoord.Tick(missionState, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickHeaderBack, missionCoord.Tick(missionState, 0.9f).Kind);

        // 2. PresentBox: rollback on failed ClickPresentBoxBatchReceive, and non-decreasing count exhausts Tab 0 -> moves to Tab 1
        var presentCoord = new DailyRoutineCoordinator();
        Assert.True(StartRewards(presentCoord, SingleTask(presentBox: true, cooldown: 0.1f)));

        var tab0State = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.PresentBox,
            PresentBox: new PresentBoxPopupState(0, IsBatchReceiveClickable: true, IsEmpty: false, DisplayedUnclaimedCount: 5, DeadlineTabClickable: false, NonDeadlineTabClickable: true));

        var batchAction = presentCoord.Tick(tab0State, 0.2f);
        Assert.Equal(AutomationActionKind.ClickPresentBoxBatchReceive, batchAction.Kind);
        Assert.Equal(AutomationActionKind.None, presentCoord.Tick(tab0State, 0.2f).Kind);
        presentCoord.NotifyActionExecutionFailed(batchAction);
        Assert.Equal(AutomationActionKind.ClickPresentBoxBatchReceive, presentCoord.Tick(tab0State, 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, presentCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.ItemReceived,
            TopPopupHasConfirmButton: true), 0.2f).Kind);

        // Count stayed at 5 -> exhausts Tab 0 and switches to Tab 1 (NonDeadline)
        var switchTab1 = presentCoord.Tick(tab0State, 0.2f);
        Assert.Equal(AutomationActionKind.ClickPresentBoxTab, switchTab1.Kind);
        Assert.Equal(1, switchTab1.TargetIndex);
    }

    [Fact]
    public void EncounterQuest_SweepFlow_ScrollsSelectsBestAndHandlesStackedPopupsWithoutDoubleSubmit()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(encounterQuest: true, cooldown: 0.1f)));

        // 1. From Home -> FooterExploration
        var a1 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterExploration, a1.Kind);

        // 2. IdleExplorationTop has encounters & remaining count -> enters list
        var a2 = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            IdleExplorationTop: new IdleExplorationTopState(IsLoaded: true, EncounterCount: 3, RemainingChallengeCount: 2, IsEncounterListButtonClickable: true)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickIdleExplorationEncounterEntry, a2.Kind);

        // 3. List has best quest #2 offscreen -> scrolls first
        var offscreenQuests = new[]
        {
            new EncounterQuestItemState(0, 10, 20, EncounterQuestCategory.Default, IsExpReward: false, PrimaryRewardAmount: 3, TotalRewardAmount: 3, CanSkip: true, IsTimeOver: false, IsChallengeButtonClickable: true),
            new EncounterQuestItemState(1, 11, 21, EncounterQuestCategory.Default, IsExpReward: true, PrimaryRewardAmount: 2, TotalRewardAmount: 2, CanSkip: true, IsTimeOver: false, IsChallengeButtonClickable: true),
            new EncounterQuestItemState(2, 12, 22, EncounterQuestCategory.Default, IsExpReward: true, PrimaryRewardAmount: 3, TotalRewardAmount: 3, CanSkip: true, IsTimeOver: false, IsChallengeButtonClickable: false)
        };
        var scrollAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(IsLoaded: true, RemainingChallengeCount: 2, MaxChallengeCount: 6, Quests: offscreenQuests)), 0.2f);
        Assert.Equal(AutomationActionKind.ScrollEncounterQuestIntoView, scrollAction.Kind);
        Assert.Equal(2, scrollAction.TargetIndex);

        // 4. Now #2 is clickable -> clicks Challenge #2
        var visibleQuests = new[]
        {
            offscreenQuests[0],
            offscreenQuests[1],
            offscreenQuests[2] with { IsChallengeButtonClickable = true }
        };
        var challengeAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(IsLoaded: true, RemainingChallengeCount: 2, MaxChallengeCount: 6, Quests: visibleQuests)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickEncounterQuestChallenge, challengeAction.Kind);
        Assert.Equal(2, challengeAction.TargetIndex);

        // 5. ExplorationQuestDetail -> clicks Skip
        var detailState = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: true,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(detailState, 0.2f).Kind);

        // 6. SimpleSkipConfirm -> clicks Confirm once, then waits for response (submit lock)
        var skipConfirmState = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(skipConfirmState, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(skipConfirmState, 0.2f).Kind);

        // 7. SkipReward -> clicks Close twice (animation skip + dismiss)
        var skipRewardState = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.SkipReward);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(skipRewardState, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(skipRewardState, 0.2f).Kind);

        // 8. Stacked SimpleSkipConfirm & ExplorationQuestDetail -> both cancelled cleanly without re-skipping
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(skipConfirmState, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(detailState, 0.2f).Kind);

        // 9. RemainingChallengeCount == 0 -> finishes EncounterQuest and returns Home
        var exhaustedList = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(IsLoaded: true, RemainingChallengeCount: 0, MaxChallengeCount: 6, Quests: visibleQuests)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, exhaustedList.Kind);
        Assert.Contains(TaskKind.EncounterQuest, coordinator.CompletedTasks);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("完成1次"));
    }

    [Fact]
    public void EncounterQuest_WhenCannotSkip_FallsBackToManualBattle_WinContinuesAndLoseHalts()
    {
        // 1. Win path: uses BattleTimeoutSeconds and returns via Next button
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(encounterQuest: true, cooldown: 0.1f, stepTimeout: 5f, battleTimeout: 300f)));

        var detailNoSkip = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: false,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        // While transitioning into battle, does not re-click Confirm
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(detailNoSkip, 0.2f).Kind);

        // In ExplorationBattle for 60s (> stepTimeout 5s, < battleTimeout 300s) -> stays Running
        var battleState = new GameScreenState(
            Scene: GameSceneKind.ExplorationBattle,
            RawSceneName: "Exploration");
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(battleState, 60f).Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);

        // ExplorationResult Win with Next button not yet clickable -> waits
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.ExplorationResult,
            RawSceneName: "ExplorationResult",
            ExplorationResult: new ExplorationResultState(IsLoaded: true, Outcome: BattleOutcomeKind.Win, IsNextButtonClickable: false)), 0.2f).Kind);

        // ExplorationResult Win with Next clickable -> clicks Next
        var nextAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.ExplorationResult,
            RawSceneName: "ExplorationResult",
            ExplorationResult: new ExplorationResultState(IsLoaded: true, Outcome: BattleOutcomeKind.Win, IsNextButtonClickable: true)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickExplorationResultNext, nextAction.Kind);

        // Back to IdleExplorationTop with 0 encounters -> completes and heads Home
        var afterResult = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            IdleExplorationTop: new IdleExplorationTopState(IsLoaded: true, EncounterCount: 0, RemainingChallengeCount: 5, IsEncounterListButtonClickable: false)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, afterResult.Kind);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("完成1次"));

        // 2. Lose path: halts immediately without clicking Next
        var loseCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(loseCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));
        var loseAction = loseCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.ExplorationResult,
            RawSceneName: "ExplorationResult",
            ExplorationResult: new ExplorationResultState(IsLoaded: true, Outcome: BattleOutcomeKind.Lose, IsNextButtonClickable: true)), 0.2f);
        Assert.Equal(AutomationActionKind.None, loseAction.Kind);
        Assert.Equal(AutomationRunStatus.Halted, loseCoord.Status);
        Assert.Contains("失败", loseCoord.StatusMessage);
    }

    [Fact]
    public void EncounterQuest_TopZeroChecks_NoticePopups_UsePurchaseGuard_AndRollbackOnFailure()
    {
        // 1. IdleExplorationTop RemainingChallengeCount == 0 skips immediately
        var skipCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(skipCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));
        var skipAction = skipCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            IdleExplorationTop: new IdleExplorationTopState(IsLoaded: true, EncounterCount: 12, RemainingChallengeCount: 0, IsEncounterListButtonClickable: true)), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, skipAction.Kind);
        Assert.Contains(TaskKind.EncounterQuest, skipCoord.CompletedTasks);

        // 2. Entry notice popups and text popups close cleanly without halting
        var noticeCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(noticeCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, noticeCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationTop,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationInfoNotice), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, noticeCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EncounterNoticeText), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Running, noticeCoord.Status);

        // 3. UsePurchasePointPopup is strictly cancelled and finishes task safely
        var purchaseGuardCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(purchaseGuardCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));
        var cancelPurchase = purchaseGuardCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.UsePurchasePoint,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true), 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, cancelPurchase.Kind);

        var finishAfterGuard = purchaseGuardCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(IsLoaded: true, RemainingChallengeCount: 1, MaxChallengeCount: 6, Quests: Array.Empty<EncounterQuestItemState>())), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, finishAfterGuard.Kind);
        Assert.Contains(TaskKind.EncounterQuest, purchaseGuardCoord.CompletedTasks);
        Assert.Contains(purchaseGuardCoord.SummaryNotes, n => n.Contains("付费恢复次数"));

        // 4. NotifyActionExecutionFailed rolls back SimpleSkipConfirm submit lock and ResultNext count
        var rollbackCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(rollbackCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));
        var skipConfirmState = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true);
        var confirmAct = rollbackCoord.Tick(skipConfirmState, 0.2f);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, confirmAct.Kind);
        Assert.Equal(AutomationActionKind.None, rollbackCoord.Tick(skipConfirmState, 0.2f).Kind);
        rollbackCoord.NotifyActionExecutionFailed(confirmAct);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, rollbackCoord.Tick(skipConfirmState, 0.2f).Kind);

        var resultWinState = new GameScreenState(
            Scene: GameSceneKind.ExplorationResult,
            RawSceneName: "ExplorationResult",
            ExplorationResult: new ExplorationResultState(IsLoaded: true, Outcome: BattleOutcomeKind.Win, IsNextButtonClickable: true));
        var nextAct = rollbackCoord.Tick(resultWinState, 0.2f);
        Assert.Equal(AutomationActionKind.ClickExplorationResultNext, nextAct.Kind);
        rollbackCoord.NotifyActionExecutionFailed(nextAct);
        Assert.Equal(AutomationActionKind.ClickExplorationResultNext, rollbackCoord.Tick(resultWinState, 0.2f).Kind);
    }

    [Fact]
    public void EncounterQuest_EquipmentDisassemblyResult_ClosesAndRetriesAttack_ResetsAfterBattle_AndHaltsIfAppearsAgain()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(encounterQuest: true, cooldown: 0.1f)));

        var detailNoSkip = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: false,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        // 1. Click Confirm -> pending battle transition
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);

        // 2. MileageResultPopup appears (first animating, then close clickable) -> closes
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyResult,
            TopPopupCloseButtonClickable: false), 0.2f).Kind);

        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyResult,
            TopPopupCloseButtonClickable: true), 0.2f).Kind);

        // 3. MileageLevelUpPopup follows in same cycle -> closes without counting as retry
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentMileageLevelUp,
            TopPopupCloseButtonClickable: true), 0.2f).Kind);

        // 4. Back on ExplorationQuestDetail -> lock cleared, retries ClickTopPopupConfirm
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);

        // 5. Enters battle -> retry counter resets
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.ExplorationBattle,
            RawSceneName: "Exploration"), 0.2f).Kind);

        // 6. Next quest also triggers disassembly once -> allowed after battle reset!
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyResult,
            TopPopupCloseButtonClickable: true), 0.2f).Kind);

        // 7. Retries Confirm again, but disassembly appears AGAIN without entering battle -> Halts!
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        var haltAction = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyResult,
            TopPopupCloseButtonClickable: true), 0.2f);
        Assert.Equal(AutomationActionKind.None, haltAction.Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Contains("再次出现", coordinator.StatusMessage);
    }

    [Fact]
    public void EquipmentDisassemblyConfirm_NeverConfirms_CancelsOnceAndHaltsOnRepeat_AndWorksInDisaster()
    {
        // 1. ConfirmMaxEquipmentPopup / ConfirmAutoDisassemblyPopup cancels once on EncounterQuest, halts on repeat
        var encCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(encCoord, SingleTask(encounterQuest: true, cooldown: 0.1f)));

        var detailNoSkip = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: false,
            TopPopupHasConfirmButton: true);

        var disConfirmState = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, encCoord.Tick(detailNoSkip, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, encCoord.Tick(disConfirmState, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, encCoord.Tick(detailNoSkip, 0.2f).Kind);

        Assert.Equal(AutomationActionKind.None, encCoord.Tick(disConfirmState, 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, encCoord.Status);
        Assert.Contains("再次出现", encCoord.StatusMessage);

        // 2. Same protection works in Disaster (both retry and halt on second popup, plus reset after SkipReward)
        var disCoord = new DailyRoutineCoordinator();
        Assert.True(StartDaily(disCoord, SingleTask(disaster: true, cooldown: 0.1f)));

        var disasterDetail = new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            TopPopup: TopPopupKind.DisasterDetail,
            TopPopupSkipButtonReady: true,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        var skipConfirm = new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            TopPopup: TopPopupKind.SimpleSkipConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, disCoord.Tick(disasterDetail, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, disCoord.Tick(skipConfirm, 0.2f).Kind);

        // First disassembly popup closes and clears skip submit lock
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, disCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            TopPopup: TopPopupKind.EquipmentDisassemblyResult,
            TopPopupCloseButtonClickable: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, disCoord.Tick(skipConfirm, 0.2f).Kind);

        // SkipReward resets retry counter
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, disCoord.Tick(new GameScreenState(
            Scene: GameSceneKind.DisasterTop,
            RawSceneName: "DisasterTop",
            TopPopup: TopPopupKind.SkipReward), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Running, disCoord.Status);
    }

    [Fact]
    public void DailyCheckpoint_OnHalt_CapturesSnapshot_ResumesRemaining_AndClearsOnComplete()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
        var coordinator = new DailyRoutineCoordinator(() => t0);
        var options = SingleTask(home: true, idle: true, union: true, cooldown: 0.1f);
        Assert.True(StartDaily(coordinator, options));

        // On Home with empty idle box and no gifts -> HomeGifts + IdleRewards complete, transitions to UnionRequest
        var homeState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty);
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(homeState, 0.2f).Kind);
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);

        // External halt mid-UnionRequest
        coordinator.HaltExternal("网络重试超限");

        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.True(coordinator.HasDailyCheckpoint);
        Assert.True(coordinator.CanResumeDailyRoutine);
        Assert.True(coordinator.CanDiscardDailyCheckpoint);
        DailyRoutineCheckpoint cp = coordinator.DailyCheckpoint!;
        Assert.Equal(TaskFlowKind.DailyRoutine, cp.Flow);
        Assert.Equal(TaskKind.UnionRequest, cp.CurrentTask);
        Assert.False(cp.ReturningHomeAtEnd);
        Assert.Equal(new[] { TaskKind.UnionRequest }, cp.RemainingTasks);
        Assert.Equal(new[] { TaskKind.HomeGifts, TaskKind.IdleRewards }, cp.CompletedTasks);
        Assert.Equal(2, cp.SummaryNotes.Count);
        Assert.Equal(AutomationRunStatus.Halted, cp.InterruptedStatus);
        Assert.Equal("网络重试超限", cp.Reason);
        Assert.Equal(t0, cp.InterruptedAtUtc);

        // Resume skips already-completed tasks and completes UnionRequest -> Home -> clears checkpoint
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);
        Assert.False(coordinator.HasDailyCheckpoint);
        Assert.Equal(new[] { TaskKind.HomeGifts, TaskKind.IdleRewards }, coordinator.CompletedTasks);

        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(homeState, 0.2f).Kind);

        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.False(coordinator.HasDailyCheckpoint);
        Assert.Equal(new[] { TaskKind.HomeGifts, TaskKind.IdleRewards, TaskKind.UnionRequest }, coordinator.CompletedTasks);
        Assert.Equal(3, coordinator.SummaryNotes.Count);
    }

    [Fact]
    public void DailyCheckpoint_OnInternalTimeoutAndUnknownPopup_SavesCheckpoint()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = SingleTask(idle: true, disaster: true, cooldown: 0.1f, stepTimeout: 2f);
        Assert.True(StartDaily(coordinator, options));

        // Unknown popup halt
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.Unknown,
            TopPopupTypeName: "MysteryPopup"), 0.2f);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Equal(TaskKind.IdleRewards, coordinator.DailyCheckpoint!.CurrentTask);
        Assert.Equal(new[] { TaskKind.IdleRewards, TaskKind.Disaster }, coordinator.DailyCheckpoint.RemainingTasks);

        // Resume and hit timeout
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        var stuck = new GameScreenState(Scene: GameSceneKind.Home, RawSceneName: "Home", IsInputBlocked: true);
        coordinator.Tick(stuck, 2.5f);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.DailyCheckpoint!.InterruptedStatus);
        Assert.Contains("超时", coordinator.DailyCheckpoint.Reason);
    }

    [Fact]
    public void DailyCheckpoint_OnManualStop_SavesCheckpoint_AndRepeatedStopDoesNotOverwrite()
    {
        var t1 = new DateTimeOffset(2026, 12, 27, 9, 5, 0, TimeSpan.Zero);
        var coordinator = new DailyRoutineCoordinator(() => t1);
        var options = SingleTask(idle: true, union: true, cooldown: 0.1f);
        Assert.True(StartDaily(coordinator, options));

        coordinator.Stop("手动暂停");
        Assert.Equal(AutomationRunStatus.Stopped, coordinator.Status);
        Assert.Null(coordinator.CurrentTask);
        Assert.True(coordinator.HasDailyCheckpoint);
        DailyRoutineCheckpoint first = coordinator.DailyCheckpoint!;
        Assert.Equal(AutomationRunStatus.Stopped, first.InterruptedStatus);
        Assert.Equal("手动暂停", first.Reason);
        Assert.Equal(TaskKind.IdleRewards, first.CurrentTask);
        Assert.Equal(new[] { TaskKind.IdleRewards, TaskKind.UnionRequest }, first.RemainingTasks);

        // Calling Stop again while already Stopped must NOT overwrite or clear checkpoint
        coordinator.Stop("第二次停止");
        Assert.Same(first, coordinator.DailyCheckpoint);
        Assert.Equal("手动暂停", coordinator.DailyCheckpoint!.Reason);

        // Resume continues from IdleRewards
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        Assert.Equal(TaskKind.IdleRewards, coordinator.CurrentTask);
        Assert.False(coordinator.HasDailyCheckpoint);
    }

    [Fact]
    public void DailyCheckpoint_MultipleInterruptionsAccumulateAndResetDisassemblyRetryCount()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = SingleTask(encounterQuest: true, disaster: true, cooldown: 0.1f);
        Assert.True(StartDaily(coordinator, options));

        var detailNoSkip = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: false,
            TopPopupHasConfirmButton: true);
        var disConfirm = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.EquipmentDisassemblyConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);

        // Trigger disassembly-twice halt
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(disConfirm, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(disConfirm, 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        Assert.True(coordinator.HasDailyCheckpoint);

        // Resuming resets _disassemblyRetryCount so a single disassembly popup cancels cleanly again
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(detailNoSkip, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupCancel, coordinator.Tick(disConfirm, 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Running, coordinator.Status);

        // Stop manually and resume a second time into Disaster
        coordinator.Stop("临时停止");
        Assert.True(coordinator.HasDailyCheckpoint);
        Assert.Equal(new[] { TaskKind.EncounterQuest, TaskKind.Disaster }, coordinator.DailyCheckpoint!.RemainingTasks);
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(true, 0, 3, Array.Empty<EncounterQuestItemState>())), 0.2f).Kind);
        Assert.Contains(TaskKind.EncounterQuest, coordinator.CompletedTasks);
        Assert.Equal(TaskKind.Disaster, coordinator.CurrentTask);
    }

    [Fact]
    public void DailyCheckpoint_DuringReturningHomeAtEnd_SavesAndResumesReturnHome()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = SingleTask(union: true, cooldown: 0.1f);
        Assert.True(StartDaily(coordinator, options));

        // QuestSelect with 0 remaining completes UnionRequest and enters _returningHomeAtEnd
        var goHome = coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            QuestSelectUnionRemaining: 0), 0.2f);
        Assert.Equal(AutomationActionKind.ClickFooterHome, goHome.Kind);
        Assert.Null(coordinator.CurrentTask);

        // Halt during return-home phase
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true,
            TopPopup: TopPopupKind.Unknown,
            TopPopupTypeName: "ReturnHomePopup"), 0.2f);
        Assert.Equal(AutomationRunStatus.Halted, coordinator.Status);
        DailyRoutineCheckpoint cp = coordinator.DailyCheckpoint!;
        Assert.True(cp.HasRemainingWork);
        Assert.True(cp.ReturningHomeAtEnd);
        Assert.Null(cp.CurrentTask);
        Assert.Empty(cp.RemainingTasks);
        Assert.Equal(new[] { TaskKind.UnionRequest }, cp.CompletedTasks);

        // Resume finishes returning Home and clears checkpoint
        Assert.True(coordinator.TryResumeDailyRoutine(options));
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.QuestSelect,
            RawSceneName: "QuestSelect",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.False(coordinator.HasDailyCheckpoint);
    }

    [Fact]
    public void DailyCheckpoint_ResumeSkipsUncheckedTasks_AndCompletesIfAllRemainingUnchecked()
    {
        var coordinator = new DailyRoutineCoordinator();
        Assert.True(StartDaily(coordinator, SingleTask(idle: true, union: true, disaster: true, cooldown: 0.1f)));
        coordinator.Stop("中断");

        // Uncheck IdleRewards and Disaster on resume -> skips both with notes, runs UnionRequest
        Assert.True(coordinator.TryResumeDailyRoutine(SingleTask(idle: false, union: true, disaster: false, cooldown: 0.1f)));
        Assert.Equal(TaskKind.UnionRequest, coordinator.CurrentTask);
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("挂机收益") && n.Contains("已跳过"));
        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("灾厄") && n.Contains("已跳过"));

        coordinator.Stop("再次中断");
        Assert.True(coordinator.TryResumeDailyRoutine(SingleTask(idle: false, union: false, disaster: false, cooldown: 0.1f)));
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Equal("断点剩余任务均未勾选", coordinator.StatusMessage);
        Assert.False(coordinator.HasDailyCheckpoint);
    }

    [Fact]
    public void DailyCheckpoint_DiscardAndFreshDailyStartBehavior()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = SingleTask(idle: true, union: true, cooldown: 0.1f);
        Assert.False(coordinator.DiscardDailyCheckpoint());

        Assert.True(StartDaily(coordinator, options));
        Assert.False(coordinator.DiscardDailyCheckpoint()); // cannot discard while running

        coordinator.Stop("停下");
        Assert.True(coordinator.HasDailyCheckpoint);
        Assert.True(coordinator.DiscardDailyCheckpoint("放弃了"));
        Assert.False(coordinator.HasDailyCheckpoint);
        Assert.Equal(AutomationRunStatus.Idle, coordinator.Status);
        Assert.Equal("放弃了", coordinator.StatusMessage);
        Assert.False(coordinator.TryResumeDailyRoutine(options));

        // Fresh DailyRoutine start supersedes old checkpoint
        Assert.True(StartDaily(coordinator, SingleTask(home: true, idle: true, union: true, cooldown: 0.1f)));
        Assert.Equal(AutomationActionKind.ClickFooterQuestSelect, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty), 0.2f).Kind);
        coordinator.Stop("停在势力塔");
        Assert.Equal(TaskKind.UnionRequest, coordinator.DailyCheckpoint!.CurrentTask);

        Assert.True(StartDaily(coordinator, SingleTask(idle: true, cooldown: 0.1f)));
        Assert.False(coordinator.HasDailyCheckpoint);
        Assert.Equal(TaskKind.IdleRewards, coordinator.CurrentTask);
        Assert.Empty(coordinator.CompletedTasks);
    }

    [Fact]
    public void DailyCheckpoint_IsolatedFromRewardClaimFlow()
    {
        var coordinator = new DailyRoutineCoordinator();
        var dailyOpts = SingleTask(idle: true, union: true, cooldown: 0.1f);
        var rewardOpts = SingleTask(mission: true, presentBox: true, cooldown: 0.1f);

        // RewardClaim itself never creates a checkpoint on halt or stop
        Assert.True(StartRewards(coordinator, rewardOpts));
        coordinator.Stop("停领奖");
        Assert.False(coordinator.HasDailyCheckpoint);

        // DailyRoutine halt creates checkpoint
        Assert.True(StartDaily(coordinator, dailyOpts));
        coordinator.HaltExternal("日常异常");
        DailyRoutineCheckpoint saved = coordinator.DailyCheckpoint!;
        Assert.Equal(TaskKind.IdleRewards, saved.CurrentTask);

        // Run & halt RewardClaim -> DailyCheckpoint untouched
        Assert.True(StartRewards(coordinator, rewardOpts));
        coordinator.HaltExternal("领奖异常");
        Assert.Same(saved, coordinator.DailyCheckpoint);

        // Run & stop RewardClaim -> DailyCheckpoint untouched
        Assert.True(StartRewards(coordinator, rewardOpts));
        coordinator.Stop("停领奖2");
        Assert.Same(saved, coordinator.DailyCheckpoint);

        // Run & complete RewardClaim -> DailyCheckpoint untouched
        Assert.True(StartRewards(coordinator, SingleTask(mission: true, cooldown: 0.1f)));
        Assert.Equal(AutomationActionKind.None, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: false), 0.2f).Kind);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Same(saved, coordinator.DailyCheckpoint);

        // Discarding daily checkpoint after RewardClaim completed preserves RewardClaim's Completed status
        Assert.True(coordinator.DiscardDailyCheckpoint("清理日常断点"));
        Assert.False(coordinator.HasDailyCheckpoint);
        Assert.Equal(AutomationRunStatus.Completed, coordinator.Status);
        Assert.Equal(TaskFlowKind.RewardClaim, coordinator.LastFlow);
    }

    [Fact]
    public void DailyCheckpoint_PreservesEncounterCompletedCountAcrossResume()
    {
        var coordinator = new DailyRoutineCoordinator();
        var options = SingleTask(encounterQuest: true, cooldown: 0.1f);
        Assert.True(StartDaily(coordinator, options));

        var detail = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.ExplorationQuestDetail,
            TopPopupSkipButtonReady: true);
        var skipConfirm = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.SimpleSkipConfirm);
        var skipReward = new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            TopPopup: TopPopupKind.SkipReward);

        // Complete 1 encounter
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(detail, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(skipConfirm, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(skipReward, 0.2f).Kind);

        // Interrupt and resume
        coordinator.Stop("中途停止");
        Assert.True(coordinator.TryResumeDailyRoutine(options));

        // Complete 1 more encounter, then exhaust
        Assert.Equal(AutomationActionKind.ClickTopPopupSkip, coordinator.Tick(detail, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupConfirm, coordinator.Tick(skipConfirm, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, coordinator.Tick(skipReward, 0.2f).Kind);
        Assert.Equal(AutomationActionKind.ClickFooterHome, coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            RawSceneName: "IdleExploration",
            HasGlobalFooter: true,
            EncounterQuestList: new EncounterQuestListState(true, 0, 3, Array.Empty<EncounterQuestItemState>())), 0.2f).Kind);

        Assert.Contains(coordinator.SummaryNotes, n => n.Contains("已完成2次"));
    }
}
