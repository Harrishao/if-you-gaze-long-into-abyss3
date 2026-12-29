using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Core;

public static class StoryEventStagePlanner
{
    public static StoryEventPlanResult PlanNext(
        StoryEventScreenSnapshot screen,
        bool skipStory,
        IReadOnlySet<long> skippedStageIds)
    {
        var stories = screen.SafeStories;
        var allStages = screen.SafeAllStages;

        StoryEventStoryItemSnapshot? firstPlayableStory = null;
        bool hasAnyPlayableStory = false;
        bool hasAnyUnclearedStory = false;

        for (int i = 0; i < stories.Count; i++)
        {
            StoryEventStoryItemSnapshot s = stories[i];
            if (s.Status != EventStageStatusCode.Cleared)
            {
                hasAnyUnclearedStory = true;
            }

            if (s.Status is EventStageStatusCode.Unseen or EventStageStatusCode.UnCleared &&
                !skippedStageIds.Contains(s.StageId))
            {
                hasAnyPlayableStory = true;
                firstPlayableStory ??= s;
            }
        }

        if (skipStory && firstPlayableStory != null)
        {
            return new StoryEventPlanResult(
                StoryEventPlanOutcome.PlayStory,
                StoryTarget: firstPlayableStory,
                Reason: $"跳过剧情: {firstPlayableStory.Title}");
        }

        var orderedPlayableBattles = new List<StoryEventStageItemSnapshot>();
        bool hasAnyUnclearedBattle = false;
        bool hasUnreleasedBattle = false;

        for (int i = 0; i < allStages.Count; i++)
        {
            StoryEventStageItemSnapshot st = allStages[i];
            if (st.Status != EventStageStatusCode.Cleared)
            {
                hasAnyUnclearedBattle = true;
            }

            if (st.Status == EventStageStatusCode.Unreleased)
            {
                hasUnreleasedBattle = true;
                continue;
            }

            if (st.Status is EventStageStatusCode.Unseen or EventStageStatusCode.UnCleared &&
                !skippedStageIds.Contains(st.StageId))
            {
                orderedPlayableBattles.Add(st);
            }
        }

        orderedPlayableBattles.Sort(CompareBattlePriority);

        int insufficientTicketCount = 0;
        for (int i = 0; i < orderedPlayableBattles.Count; i++)
        {
            StoryEventStageItemSnapshot candidate = orderedPlayableBattles[i];
            if (candidate.CostType == StoryStageCostKind.Ticket &&
                screen.BossTicketAmount.HasValue &&
                screen.BossTicketAmount.Value < candidate.CostAmount)
            {
                insufficientTicketCount++;
                continue;
            }

            return new StoryEventPlanResult(
                StoryEventPlanOutcome.ChallengeBattle,
                StageTarget: candidate,
                Reason: $"首通关卡: {candidate.Title}");
        }

        bool allRelevantCleared = skipStory
            ? !hasAnyUnclearedBattle && !hasAnyUnclearedStory
            : !hasAnyUnclearedBattle;

        if (allRelevantCleared)
        {
            return new StoryEventPlanResult(
                StoryEventPlanOutcome.AllCleared,
                Reason: skipStory
                    ? "活动剧情与战斗关卡已全部首通完成"
                    : "活动战斗关卡已全部首通完成");
        }

        if (!skipStory && hasUnreleasedBattle && hasAnyPlayableStory)
        {
            return new StoryEventPlanResult(
                StoryEventPlanOutcome.BlockedByUnreadStory,
                Reason: "当前可挑战战斗关已首通完成，剩余关卡需先观看剧情解锁");
        }

        if (insufficientTicketCount > 0)
        {
            return new StoryEventPlanResult(
                StoryEventPlanOutcome.BlockedByInsufficientTickets,
                Reason: "当前可挑战关卡已清空（剩余门票关门票不足）");
        }

        return new StoryEventPlanResult(
            StoryEventPlanOutcome.NoPlayableStage,
            Reason: "当前已开放关卡已全部首通完成");
    }

    private static int CompareBattlePriority(StoryEventStageItemSnapshot a, StoryEventStageItemSnapshot b)
    {
        int typeOrderA = GetStageTypePriority(a.StageType);
        int typeOrderB = GetStageTypePriority(b.StageType);
        if (typeOrderA != typeOrderB)
        {
            return typeOrderA.CompareTo(typeOrderB);
        }

        int diffA = GetDifficultyPriority(a.Difficulty);
        int diffB = GetDifficultyPriority(b.Difficulty);
        if (diffA != diffB)
        {
            return diffA.CompareTo(diffB);
        }

        int indexCmp = a.Index.CompareTo(b.Index);
        if (indexCmp != 0)
        {
            return indexCmp;
        }

        return a.StageId.CompareTo(b.StageId);
    }

    private static int GetStageTypePriority(StoryStageKind kind) => kind switch
    {
        StoryStageKind.Quest => 1,
        StoryStageKind.Boss => 2,
        StoryStageKind.Challenge => 3,
        StoryStageKind.Disaster => 4,
        _ => 9
    };

    private static int GetDifficultyPriority(StoryDifficultyKind diff) => diff switch
    {
        StoryDifficultyKind.Normal => 1,
        StoryDifficultyKind.Hard => 2,
        StoryDifficultyKind.Nightmare => 3,
        _ => 9
    };
}
