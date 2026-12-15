using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public static class EncounterQuestSelector
{
    public const int ExpItemTypeCode = 62;

    public const int CharacterExpContentTypeCode = 110;

    public static (bool IsExpReward, int PrimaryRewardAmount, int TotalRewardAmount) EvaluateRewards(
        IReadOnlyList<EncounterRewardEntry>? rewards)
    {
        if (rewards == null || rewards.Count == 0)
        {
            return (false, 0, 0);
        }

        bool isExpReward = false;
        int expAmount = 0;
        int totalAmount = 0;

        for (int i = 0; i < rewards.Count; i++)
        {
            EncounterRewardEntry entry = rewards[i];
            if (entry == null)
            {
                continue;
            }

            int amount = Math.Max(0, entry.Amount);
            totalAmount += amount;

            if (entry.ItemTypeCode == ExpItemTypeCode || entry.ContentTypeCode == CharacterExpContentTypeCode)
            {
                isExpReward = true;
                expAmount += amount;
            }
        }

        int primaryAmount = isExpReward ? expAmount : totalAmount;
        return (isExpReward, primaryAmount, totalAmount);
    }

    public static EncounterQuestItemState? SelectBestCandidate(IReadOnlyList<EncounterQuestItemState>? quests)
    {
        if (quests == null || quests.Count == 0)
        {
            return null;
        }

        EncounterQuestItemState? best = null;
        for (int i = 0; i < quests.Count; i++)
        {
            EncounterQuestItemState candidate = quests[i];
            if (candidate == null || candidate.IsTimeOver)
            {
                continue;
            }

            if (best == null || IsBetterCandidate(candidate, best))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static bool IsBetterCandidate(EncounterQuestItemState candidate, EncounterQuestItemState currentBest)
    {
        int candidateCategory = GetCategoryPriority(candidate.Category);
        int bestCategory = GetCategoryPriority(currentBest.Category);
        if (candidateCategory != bestCategory)
        {
            return candidateCategory > bestCategory;
        }

        if (candidate.IsExpReward != currentBest.IsExpReward)
        {
            return candidate.IsExpReward;
        }

        if (candidate.PrimaryRewardAmount != currentBest.PrimaryRewardAmount)
        {
            return candidate.PrimaryRewardAmount > currentBest.PrimaryRewardAmount;
        }

        if (candidate.TotalRewardAmount != currentBest.TotalRewardAmount)
        {
            return candidate.TotalRewardAmount > currentBest.TotalRewardAmount;
        }

        return candidate.Index < currentBest.Index;
    }

    private static int GetCategoryPriority(EncounterQuestCategory category) => category switch
    {
        EncounterQuestCategory.CampaignBonus => 2,
        EncounterQuestCategory.Campaign => 1,
        EncounterQuestCategory.Default => 0,
        _ => -1
    };
}
