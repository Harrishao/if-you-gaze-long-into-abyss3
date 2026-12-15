using System;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class EncounterQuestSelectorTests
{
    private static EncounterQuestItemState Quest(
        int index,
        EncounterQuestCategory category = EncounterQuestCategory.Default,
        bool isExp = false,
        int primaryAmount = 1,
        int? totalAmount = null,
        bool canSkip = true,
        bool isTimeOver = false,
        bool clickable = true) =>
        new(
            Index: index,
            TEncounterQuestId: 1000 + index,
            MEncounterQuestId: 2000 + index,
            Category: category,
            IsExpReward: isExp,
            PrimaryRewardAmount: primaryAmount,
            TotalRewardAmount: totalAmount ?? primaryAmount,
            CanSkip: canSkip,
            IsTimeOver: isTimeOver,
            IsChallengeButtonClickable: clickable);

    [Fact]
    public void EvaluateRewards_RecognizesExpItemTypeAndContentType_AndClampsNegativeAmounts()
    {
        var expItem = EncounterQuestSelector.EvaluateRewards(new[]
        {
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 62, Amount: 3)
        });
        Assert.Equal((true, 3, 3), expItem);

        var directExp = EncounterQuestSelector.EvaluateRewards(new[]
        {
            new EncounterRewardEntry(ContentTypeCode: 110, ItemTypeCode: -1, Amount: 5)
        });
        Assert.Equal((true, 5, 5), directExp);

        var goldAndLevelUp = EncounterQuestSelector.EvaluateRewards(new[]
        {
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 61, Amount: 4),
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 63, Amount: 2)
        });
        Assert.Equal((false, 6, 6), goldAndLevelUp);

        var mixedExpAndGold = EncounterQuestSelector.EvaluateRewards(new[]
        {
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 61, Amount: 5),
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 62, Amount: 2),
            new EncounterRewardEntry(ContentTypeCode: 30, ItemTypeCode: 62, Amount: -3)
        });
        Assert.Equal((true, 2, 7), mixedExpAndGold);

        Assert.Equal((false, 0, 0), EncounterQuestSelector.EvaluateRewards(null));
        Assert.Equal((false, 0, 0), EncounterQuestSelector.EvaluateRewards(Array.Empty<EncounterRewardEntry>()));
    }

    [Fact]
    public void SelectBestCandidate_PrioritizesCategory_CampaignBonusGreaterThanCampaignGreaterThanDefault()
    {
        var quests = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: true, primaryAmount: 99),
            Quest(1, EncounterQuestCategory.Campaign, isExp: true, primaryAmount: 10),
            Quest(2, EncounterQuestCategory.CampaignBonus, isExp: false, primaryAmount: 1)
        };

        var selected = EncounterQuestSelector.SelectBestCandidate(quests);
        Assert.NotNull(selected);
        Assert.Equal(2, selected!.Index);
        Assert.Equal(EncounterQuestCategory.CampaignBonus, selected.Category);

        var withoutBonus = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: true, primaryAmount: 99),
            Quest(1, EncounterQuestCategory.Campaign, isExp: false, primaryAmount: 1)
        };
        var selectedCampaign = EncounterQuestSelector.SelectBestCandidate(withoutBonus);
        Assert.NotNull(selectedCampaign);
        Assert.Equal(1, selectedCampaign!.Index);
    }

    [Fact]
    public void SelectBestCandidate_WithinSameCategory_PrefersExpRewardOverHigherNonExpQuantity()
    {
        var quests = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: false, primaryAmount: 10),
            Quest(1, EncounterQuestCategory.Default, isExp: true, primaryAmount: 2)
        };

        var selected = EncounterQuestSelector.SelectBestCandidate(quests);
        Assert.NotNull(selected);
        Assert.Equal(1, selected!.Index);
    }

    [Fact]
    public void SelectBestCandidate_WithinSameCategoryAndExpStatus_PrefersHigherAmountThenLeftToRight()
    {
        var expQuests = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: true, primaryAmount: 2),
            Quest(1, EncounterQuestCategory.Default, isExp: true, primaryAmount: 3),
            Quest(2, EncounterQuestCategory.Default, isExp: true, primaryAmount: 3)
        };

        var selectedExp = EncounterQuestSelector.SelectBestCandidate(expQuests);
        Assert.NotNull(selectedExp);
        Assert.Equal(1, selectedExp!.Index);

        var nonExpQuests = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: false, primaryAmount: 2),
            Quest(1, EncounterQuestCategory.Default, isExp: false, primaryAmount: 3),
            Quest(2, EncounterQuestCategory.Default, isExp: false, primaryAmount: 3)
        };

        var selectedNonExp = EncounterQuestSelector.SelectBestCandidate(nonExpQuests);
        Assert.NotNull(selectedNonExp);
        Assert.Equal(1, selectedNonExp!.Index);
    }

    [Fact]
    public void SelectBestCandidate_IgnoresCanSkipAndClickability_FiltersExpired()
    {
        var quests = new[]
        {
            Quest(0, EncounterQuestCategory.Default, isExp: true, primaryAmount: 5, canSkip: true, isTimeOver: true),
            Quest(1, EncounterQuestCategory.Default, isExp: true, primaryAmount: 3, canSkip: false, clickable: false),
            Quest(2, EncounterQuestCategory.Default, isExp: true, primaryAmount: 3, canSkip: true, clickable: true),
            Quest(3, EncounterQuestCategory.Default, isExp: true, primaryAmount: 2, canSkip: true, clickable: true)
        };

        var selected = EncounterQuestSelector.SelectBestCandidate(quests);
        Assert.NotNull(selected);
        Assert.Equal(1, selected!.Index);
        Assert.False(selected.CanSkip);
        Assert.False(selected.IsChallengeButtonClickable);

        Assert.Null(EncounterQuestSelector.SelectBestCandidate(new[]
        {
            Quest(0, isTimeOver: true),
            Quest(1, isTimeOver: true)
        }));
        Assert.Null(EncounterQuestSelector.SelectBestCandidate(null));
    }
}
