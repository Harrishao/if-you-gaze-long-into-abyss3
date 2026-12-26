using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class GeneralSlRuleEvaluatorTests
{
    private static LootCaptureRecord MakeRecord(
        string source = "EncounterQuest",
        int questType = 5,
        long questId = 1001,
        int stageType = 1,
        params LootDropEntry[] drops) => new()
    {
        CaptureId = 77,
        Source = source,
        QuestType = questType,
        QuestId = questId,
        StageType = stageType,
        Drops = new List<LootDropEntry>(drops)
    };

    private static LootDropEntry Drop(long contentId, int contentType, int amount = 1) => new()
    {
        ContentId = contentId,
        ContentType = contentType,
        Amount = amount,
        Name = $"Item {contentId}"
    };

    [Theory]
    [InlineData("Nether1", 110, 4)]
    [InlineData("Nether2", 111, 4)]
    [InlineData("Other", 110, 1)]
    [InlineData("Other", 111, 1)]
    [InlineData("Other", 99, 4)]
    [InlineData("Other", 1, 1)]
    [InlineData("TutorialQuest", 7, 1)]
    [InlineData("CoachingQuest", 9, 1)]
    [InlineData("TryoutQuest", 11, 1)]
    public void ExcludedOrNetherRecords_AlwaysPassThrough(string source, int questType, int stageType)
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 14000500 },
            MinCount = 1
        };

        GeneralSlEvaluationResult result = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(source, questType, 10, stageType),
            condition);

        Assert.Equal(SlDecisionKind.PassThrough, result.Decision);
    }

    [Fact]
    public void NullOrInvalidCondition_PassesThroughSafely()
    {
        GeneralSlEvaluationResult nullResult = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(14000500, 70)),
            (SlConditionNode?)null);
        Assert.Equal(SlDecisionKind.PassThrough, nullResult.Decision);

        GeneralSlEvaluationResult invalidResult = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(14000500, 70)),
            new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long>(), MinCount = 1 });
        Assert.Equal(SlDecisionKind.PassThrough, invalidResult.Decision);
        Assert.NotEmpty(invalidResult.Warnings);
    }

    [Fact]
    public void ItemCrossContentType_AndExplicitContentType_EvaluateCorrectly()
    {
        var anyType = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 14000500 },
            ContentType = null,
            MinCount = 1
        };

        GeneralSlEvaluationResult hitWeapon = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(14000500, 70)), anyType);
        Assert.Equal(SlDecisionKind.Keep, hitWeapon.Decision);
        Assert.Equal(new[] { 0 }, hitWeapon.MatchedDropIndices);

        GeneralSlEvaluationResult hitArmor = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(source: "DisasterQuest", questType: 4, stageType: 2, drops: Drop(14000500, 80)), anyType);
        Assert.Equal(SlDecisionKind.Keep, hitArmor.Decision);

        GeneralSlEvaluationResult hitItem = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(14000500, 30)), anyType);
        Assert.Equal(SlDecisionKind.Keep, hitItem.Decision);

        var onlyArmor = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 14000500 },
            ContentType = 80,
            MinCount = 1
        };
        GeneralSlEvaluationResult wrongType = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(14000500, 70)), onlyArmor);
        Assert.Equal(SlDecisionKind.Reroll, wrongType.Decision);
    }

    [Fact]
    public void AndOrNotAndInlineEquipmentBag_WorkThroughSharedEvaluator()
    {
        var condition = new SlConditionNode
        {
            Type = SlConditionTypes.Or,
            Children = new List<SlConditionNode>
            {
                new()
                {
                    Type = SlConditionTypes.And,
                    Children = new List<SlConditionNode>
                    {
                        new() { Type = SlConditionTypes.Item, ContentIds = new List<long> { 14000500 }, MinCount = 1 },
                        new() { Type = SlConditionTypes.Item, ContentIds = new List<long> { 14000500, 30001 }, MinCount = 1 },
                        new()
                        {
                            Type = SlConditionTypes.Not,
                            Child = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 9999 }, MinCount = 1 }
                        }
                    }
                },
                new()
                {
                    Type = SlConditionTypes.EquipmentBag,
                    Rarity = (int)LootRarity.SSR,
                    MinCount = 1
                }
            }
        };

        // Single drop of 14000500 cannot satisfy both AND leaves (semantic A).
        Assert.Equal(
            SlDecisionKind.Reroll,
            GeneralSlRuleEvaluator.Evaluate(MakeRecord(drops: Drop(14000500, 70, amount: 1)), condition).Decision);

        // Two distinct matching drops satisfy AND.
        GeneralSlEvaluationResult matchedAnd = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: new[] { Drop(14000500, 70), Drop(30001, 30) }), condition);
        Assert.Equal(SlDecisionKind.Keep, matchedAnd.Decision);
        Assert.Equal(new[] { 0, 1 }, matchedAnd.MatchedDropIndices);

        // Excluded item blocks AND branch.
        Assert.Equal(
            SlDecisionKind.Reroll,
            GeneralSlRuleEvaluator.Evaluate(
                MakeRecord(drops: new[] { Drop(14000500, 70), Drop(30001, 30), Drop(9999, 30) }),
                condition).Decision);

        // Inline equipment_bag branch still works if user configures it.
        var bagDrop = new LootDropEntry
        {
            ContentId = 210224,
            ContentType = 31,
            Amount = 1,
            Rarity = (int)LootRarity.SSR,
            IsEquipmentBag = true,
            EquipmentType = (int)LootEquipmentType.Bow
        };
        Assert.Equal(
            SlDecisionKind.Keep,
            GeneralSlRuleEvaluator.Evaluate(MakeRecord(drops: bagDrop), condition).Decision);
    }

    [Fact]
    public void MultipleRules_OrSemantics_MergesMatches_SkipsInvalid_AndPassesWhenNoneEnabled()
    {
        var rules = new List<GeneralSlRule>
        {
            new()
            {
                Id = "r-disabled",
                Name = "已禁用",
                Enabled = false,
                Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 111 }, MinCount = 1 }
            },
            new()
            {
                Id = "r-invalid",
                Name = "无效规则",
                Enabled = true,
                Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long>(), MinCount = 0 }
            },
            new()
            {
                Id = "r1",
                Name = "炎之弓",
                Enabled = true,
                Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 14000500 }, MinCount = 1 }
            },
            new()
            {
                Id = "r2",
                Name = "魔石",
                Enabled = true,
                Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 30001 }, MinCount = 1 }
            }
        };

        GeneralSlEvaluationResult bothHit = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: new[] { Drop(30001, 30), Drop(14000500, 70) }),
            new GeneralSlRulesDocument { Rules = rules });
        Assert.Equal(SlDecisionKind.Keep, bothHit.Decision);
        Assert.Equal(new[] { "r1", "r2" }, bothHit.ApplicableRuleIds);
        Assert.Equal(new[] { "r1", "r2" }, bothHit.MatchedRuleIds);
        Assert.Equal(new[] { "炎之弓", "魔石" }, bothHit.MatchedRuleNames);
        Assert.Equal(new[] { 0, 1 }, bothHit.MatchedDropIndices);
        Assert.NotEmpty(bothHit.Warnings);

        GeneralSlEvaluationResult miss = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(111, 30)),
            new GeneralSlRulesDocument { Rules = rules });
        Assert.Equal(SlDecisionKind.Reroll, miss.Decision);
        Assert.Equal(new[] { "r1", "r2" }, miss.ApplicableRuleIds);
        Assert.Empty(miss.MatchedRuleIds);

        GeneralSlEvaluationResult noneEnabled = GeneralSlRuleEvaluator.Evaluate(
            MakeRecord(drops: Drop(111, 30)),
            new GeneralSlRulesDocument
            {
                Rules = new List<GeneralSlRule> { rules[0] }
            });
        Assert.Equal(SlDecisionKind.PassThrough, noneEnabled.Decision);
        Assert.Empty(noneEnabled.ApplicableRuleIds);
    }
}
