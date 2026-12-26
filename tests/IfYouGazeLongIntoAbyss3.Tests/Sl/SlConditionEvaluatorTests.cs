using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class SlConditionEvaluatorTests
{
    private static LootDropEntry MakeBag(
        LootRarity rarity,
        LootEquipmentType equipType,
        int amount = 1,
        int? bagRank = 2,
        long contentId = 210224) => new()
    {
        ContentType = 31,
        ContentId = contentId,
        Amount = amount,
        Rarity = (int)rarity,
        IsEquipmentBag = true,
        EquipmentType = (int)equipType,
        BagRank = bagRank,
        Name = $"{rarity} {equipType} Bag"
    };

    private static LootDropEntry MakeItem(
        long contentId,
        int amount = 1,
        int contentType = 31,
        string name = "Item") => new()
    {
        ContentType = contentType,
        ContentId = contentId,
        Amount = amount,
        IsEquipmentBag = false,
        Name = name
    };

    [Fact]
    public void And_OverlappingEquipmentBags_SemanticA_SingleDropFails()
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.And,
            Children = new List<SlConditionNode>
            {
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow },
                    MinCount = 1
                },
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    MinCount = 1
                }
            }
        };

        var drops = new List<LootDropEntry> { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, amount: 1) };

        SlConditionMatchResult result = SlConditionEvaluator.Evaluate(condition, drops);

        Assert.False(result.IsMatched);
        Assert.Empty(result.MatchedDropIndices);
    }

    [Fact]
    public void And_OverlappingEquipmentBags_SemanticA_SingleEntryAmountTwoPasses()
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.And,
            Children = new List<SlConditionNode>
            {
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow },
                    MinCount = 1
                },
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    MinCount = 1
                }
            }
        };

        var drops = new List<LootDropEntry> { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, amount: 2) };

        SlConditionMatchResult result = SlConditionEvaluator.Evaluate(condition, drops);

        Assert.True(result.IsMatched);
        Assert.Equal(new[] { 0 }, result.MatchedDropIndices);
    }

    [Fact]
    public void And_OverlappingEquipmentBags_SemanticA_TwoDistinctDropsPasses()
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.And,
            Children = new List<SlConditionNode>
            {
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow },
                    MinCount = 1
                },
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    MinCount = 1
                }
            }
        };

        var drops = new List<LootDropEntry>
        {
            MakeBag(LootRarity.SSR, LootEquipmentType.Bow, amount: 1),
            MakeBag(LootRarity.LE, LootEquipmentType.OneHandSword, amount: 1)
        };

        SlConditionMatchResult result = SlConditionEvaluator.Evaluate(condition, drops);

        Assert.True(result.IsMatched);
        Assert.Equal(new[] { 0, 1 }, result.MatchedDropIndices);
    }

    [Fact]
    public void And_WithNestedOr_MatchesValidBranchAndTracksMatchedDrops()
    {
        // (Lens >= 1) AND ((Item 110002 >= 1) OR (SSR Staff/Grimoire >= 1))
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.And,
            Children = new List<SlConditionNode>
            {
                new() { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 }, MinCount = 1 },
                new()
                {
                    Type = SlConditionTypes.Or,
                    Children = new List<SlConditionNode>
                    {
                        new() { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110002 }, MinCount = 1 },
                        new()
                        {
                            Type = SlConditionTypes.EquipmentBag,
                            Rarity = (int)LootRarity.SSR,
                            EquipmentTypes = new List<int> { (int)LootEquipmentType.Staff, (int)LootEquipmentType.Grimoire },
                            MinCount = 1
                        }
                    }
                }
            }
        };

        var drops = new List<LootDropEntry>
        {
            MakeItem(999999, amount: 3),
            MakeItem(110001, amount: 1),
            MakeBag(LootRarity.LE, LootEquipmentType.Grimoire, amount: 1)
        };

        SlConditionMatchResult result = SlConditionEvaluator.Evaluate(condition, drops);

        Assert.True(result.IsMatched);
        Assert.Equal(new[] { 1, 2 }, result.MatchedDropIndices);
    }

    [Fact]
    public void Not_ExcludesMatchingDrops()
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.And,
            Children = new List<SlConditionNode>
            {
                new() { Type = SlConditionTypes.EquipmentBag, Rarity = (int)LootRarity.SSR, MinCount = 1 },
                new()
                {
                    Type = SlConditionTypes.Not,
                    Child = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 }, MinCount = 1 }
                }
            }
        };

        var withLens = new List<LootDropEntry>
        {
            MakeBag(LootRarity.SSR, LootEquipmentType.Bow),
            MakeItem(110001)
        };
        var withoutLens = new List<LootDropEntry>
        {
            MakeBag(LootRarity.SSR, LootEquipmentType.Bow)
        };

        Assert.False(SlConditionEvaluator.Evaluate(condition, withLens).IsMatched);
        Assert.True(SlConditionEvaluator.Evaluate(condition, withoutLens).IsMatched);
    }

    [Fact]
    public void EquipmentBag_RarityOperator_ExactVsAtLeast()
    {
        var drops = new List<LootDropEntry> { MakeBag(LootRarity.LE, LootEquipmentType.Bow) };

        var atLeastSsr = new SlConditionNode
        {
            Type = SlConditionTypes.EquipmentBag,
            Rarity = (int)LootRarity.SSR,
            RarityOp = SlRarityOperator.AtLeast,
            MinCount = 1
        };
        var exactSsr = new SlConditionNode
        {
            Type = SlConditionTypes.EquipmentBag,
            Rarity = (int)LootRarity.SSR,
            RarityOp = SlRarityOperator.Exact,
            MinCount = 1
        };

        Assert.True(SlConditionEvaluator.Evaluate(atLeastSsr, drops).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(exactSsr, drops).IsMatched);
    }

    [Fact]
    public void EquipmentBag_RankBounds_EnforcedAndNullRankFailsWhenBounded()
    {
        var bounded = new SlConditionNode
        {
            Type = SlConditionTypes.EquipmentBag,
            Rarity = (int)LootRarity.SSR,
            MinBagRank = 2,
            MaxBagRank = 4,
            MinCount = 1
        };

        Assert.False(SlConditionEvaluator.Evaluate(bounded, new[] { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, bagRank: 1) }).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(bounded, new[] { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, bagRank: null) }).IsMatched);
        Assert.True(SlConditionEvaluator.Evaluate(bounded, new[] { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, bagRank: 2) }).IsMatched);
        Assert.True(SlConditionEvaluator.Evaluate(bounded, new[] { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, bagRank: 4) }).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(bounded, new[] { MakeBag(LootRarity.SSR, LootEquipmentType.Bow, bagRank: 5) }).IsMatched);
    }

    [Fact]
    public void ItemLeaf_MultipleIdsAndOptionalContentType()
    {
        var leaf = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 110001, 110002 },
            ContentType = 31,
            MinCount = 3
        };

        var matching = new List<LootDropEntry>
        {
            MakeItem(110001, amount: 1, contentType: 31),
            MakeItem(110002, amount: 2, contentType: 31)
        };
        var wrongType = new List<LootDropEntry>
        {
            MakeItem(110001, amount: 3, contentType: 99)
        };

        Assert.True(SlConditionEvaluator.Evaluate(leaf, matching).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(leaf, wrongType).IsMatched);
    }

    [Fact]
    public void InvalidOrEmptyNodes_ReturnFalse()
    {
        var drops = new List<LootDropEntry> { MakeItem(110001, amount: 2) };

        Assert.False(SlConditionEvaluator.Evaluate(null, drops).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(new SlConditionNode { Type = "unknown" }, drops).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(new SlConditionNode { Type = SlConditionTypes.And, Children = new List<SlConditionNode>() }, drops).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(new SlConditionNode { Type = SlConditionTypes.Or, Children = new List<SlConditionNode>() }, drops).IsMatched);
        Assert.False(SlConditionEvaluator.Evaluate(new SlConditionNode { Type = SlConditionTypes.Not, Child = null }, drops).IsMatched);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(null)]
    public void ItemLeaf_NonPositiveContentTypeNormalizesToNull_AndMatchesAcrossTypes(int? rawContentType)
    {
        var raw = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 14000500 },
            ContentType = rawContentType,
            MinCount = 1
        };

        SlConditionNode normalized = SlRuleValidator.NormalizeNode(raw);
        Assert.Null(normalized.ContentType);

        Assert.True(SlConditionEvaluator.Evaluate(normalized, new[] { MakeItem(14000500, amount: 1, contentType: 70) }).IsMatched);
        Assert.True(SlConditionEvaluator.Evaluate(normalized, new[] { MakeItem(14000500, amount: 1, contentType: 30) }).IsMatched);
        Assert.True(SlConditionEvaluator.Evaluate(normalized, new[] { MakeItem(14000500, amount: 1, contentType: 31) }).IsMatched);
    }
}
