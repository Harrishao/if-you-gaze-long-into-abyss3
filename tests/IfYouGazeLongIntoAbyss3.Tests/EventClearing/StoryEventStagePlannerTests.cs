using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.EventClearing;

public class StoryEventStagePlannerTests
{
    private static StoryEventScreenSnapshot BuildScreen(
        IReadOnlyList<StoryEventStoryItemSnapshot>? stories = null,
        IReadOnlyList<StoryEventStageItemSnapshot>? stages = null,
        int? bossTicketAmount = null) =>
        new(
            IsLoaded: true,
            ActiveEventId: 300008,
            IsStageOpen: true,
            IsReceivingPeriod: false,
            ActiveMainTab: StoryStageKind.Quest,
            ActiveDifficultyTab: StoryDifficultyKind.Normal,
            MainTabs: new[]
            {
                new StoryEventTabSnapshot(StoryStageKind.Novel, 0, false, false, true),
                new StoryEventTabSnapshot(StoryStageKind.Quest, 1, true, false, true),
                new StoryEventTabSnapshot(StoryStageKind.Boss, 2, false, false, true)
            },
            DifficultyTabs: new[]
            {
                new StoryEventDifficultyTabSnapshot(StoryDifficultyKind.Normal, 0, true, false, true),
                new StoryEventDifficultyTabSnapshot(StoryDifficultyKind.Hard, 1, false, false, true),
                new StoryEventDifficultyTabSnapshot(StoryDifficultyKind.Nightmare, 2, false, false, true)
            },
            Stories: stories ?? new StoryEventStoryItemSnapshot[0],
            CurrentTabStages: stages ?? new StoryEventStageItemSnapshot[0],
            AllStages: stages ?? new StoryEventStageItemSnapshot[0],
            BossTicketAmount: bossTicketAmount);

    [Fact]
    public void PlanNext_SkipStoryTrue_PrioritizesUnreadStoryBeforeBattles()
    {
        var screen = BuildScreen(
            stories: new[]
            {
                new StoryEventStoryItemSnapshot(0, 1001, "序章", EventStageStatusCode.Cleared, true, true),
                new StoryEventStoryItemSnapshot(1, 1002, "第1话", EventStageStatusCode.Unseen, true, true)
            },
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Stamina, 40, true, true)
            });

        StoryEventPlanResult plan = StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.PlayStory, plan.Outcome);
        Assert.Equal(1002, plan.StoryTarget!.StageId);
    }

    [Fact]
    public void PlanNext_SkipStoryTrue_OrdersQuestDifficultiesThenBossChallengeDisaster()
    {
        var screen = BuildScreen(
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 5001, StoryStageKind.Disaster, StoryDifficultyKind.Normal, "D-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Ticket, 1, true, true),
                new StoryEventStageItemSnapshot(0, 4001, StoryStageKind.Challenge, StoryDifficultyKind.Normal, "C-1", EventStageStatusCode.UnCleared, StoryStageCostKind.None, 0, true, true),
                new StoryEventStageItemSnapshot(0, 3001, StoryStageKind.Boss, StoryDifficultyKind.Normal, "B-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Ticket, 1, true, true),
                new StoryEventStageItemSnapshot(0, 2003, StoryStageKind.Quest, StoryDifficultyKind.Nightmare, "NM-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Stamina, 40, true, true),
                new StoryEventStageItemSnapshot(0, 2002, StoryStageKind.Quest, StoryDifficultyKind.Hard, "H-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Stamina, 40, true, true),
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.Unseen, StoryStageCostKind.Stamina, 40, true, true)
            },
            bossTicketAmount: 10);

        Assert.Equal(2001, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long>()).StageTarget!.StageId);
        Assert.Equal(2002, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long> { 2001 }).StageTarget!.StageId);
        Assert.Equal(2003, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long> { 2001, 2002 }).StageTarget!.StageId);
        Assert.Equal(3001, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long> { 2001, 2002, 2003 }).StageTarget!.StageId);
        Assert.Equal(4001, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long> { 2001, 2002, 2003, 3001 }).StageTarget!.StageId);
        Assert.Equal(5001, StoryEventStagePlanner.PlanNext(screen, skipStory: true, new HashSet<long> { 2001, 2002, 2003, 3001, 4001 }).StageTarget!.StageId);
    }

    [Fact]
    public void PlanNext_SkipStoryFalse_IgnoresUnreadStoriesWhenBattleUnlocked()
    {
        var screen = BuildScreen(
            stories: new[]
            {
                new StoryEventStoryItemSnapshot(0, 1002, "第1话", EventStageStatusCode.UnCleared, true, true)
            },
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Stamina, 40, true, true)
            });

        StoryEventPlanResult plan = StoryEventStagePlanner.PlanNext(screen, skipStory: false, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.ChallengeBattle, plan.Outcome);
        Assert.Equal(2001, plan.StageTarget!.StageId);
    }

    [Fact]
    public void PlanNext_SkipStoryFalse_ReturnsBlockedByUnreadStoryWhenOnlyLockedBattlesRemain()
    {
        var screen = BuildScreen(
            stories: new[]
            {
                new StoryEventStoryItemSnapshot(0, 1002, "第1话", EventStageStatusCode.UnCleared, true, true)
            },
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.Cleared, StoryStageCostKind.Stamina, 40, true, true),
                new StoryEventStageItemSnapshot(1, 2002, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-2", EventStageStatusCode.Unreleased, StoryStageCostKind.Stamina, 40, false, false)
            });

        StoryEventPlanResult plan = StoryEventStagePlanner.PlanNext(screen, skipStory: false, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.BlockedByUnreadStory, plan.Outcome);
        Assert.Contains("剧情", plan.Reason);
    }

    [Fact]
    public void PlanNext_SkipStoryFalse_ReturnsAllClearedWhenAllBattlesClearedEvenWithUnreadStory()
    {
        var screen = BuildScreen(
            stories: new[]
            {
                new StoryEventStoryItemSnapshot(0, 1002, "尾声", EventStageStatusCode.Unseen, true, true)
            },
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.Cleared, StoryStageCostKind.Stamina, 40, true, true)
            });

        StoryEventPlanResult plan = StoryEventStagePlanner.PlanNext(screen, skipStory: false, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.AllCleared, plan.Outcome);
    }

    [Fact]
    public void PlanNext_TicketInsufficient_SkipsTicketStageAndReportsWhenNothingElseLeft()
    {
        var onlyTicket = BuildScreen(
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 3001, StoryStageKind.Boss, StoryDifficultyKind.Normal, "B-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Ticket, 20, true, true)
            },
            bossTicketAmount: 5);

        StoryEventPlanResult blocked = StoryEventStagePlanner.PlanNext(onlyTicket, skipStory: true, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.BlockedByInsufficientTickets, blocked.Outcome);
        Assert.Contains("门票", blocked.Reason);

        var mixed = BuildScreen(
            stages: new[]
            {
                new StoryEventStageItemSnapshot(0, 3001, StoryStageKind.Boss, StoryDifficultyKind.Normal, "B-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Ticket, 20, true, true),
                new StoryEventStageItemSnapshot(0, 2001, StoryStageKind.Quest, StoryDifficultyKind.Normal, "N-1", EventStageStatusCode.UnCleared, StoryStageCostKind.Stamina, 40, true, true)
            },
            bossTicketAmount: 5);

        StoryEventPlanResult stamina = StoryEventStagePlanner.PlanNext(mixed, skipStory: true, new HashSet<long>());
        Assert.Equal(StoryEventPlanOutcome.ChallengeBattle, stamina.Outcome);
        Assert.Equal(2001, stamina.StageTarget!.StageId);
    }
}
