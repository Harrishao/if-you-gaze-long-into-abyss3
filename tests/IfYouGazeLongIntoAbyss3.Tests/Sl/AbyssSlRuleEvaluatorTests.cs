using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class AbyssSlRuleEvaluatorTests
{
    private static LootCaptureRecord MakeRecord(
        string source,
        int? floorLevel,
        LootBattleCategory category,
        params LootDropEntry[] drops) => new()
    {
        CaptureId = 42,
        Source = source,
        FloorLevel = floorLevel,
        BattleCategory = category.ToString(),
        Drops = new List<LootDropEntry>(drops)
    };

    private static LootDropEntry Lens(int amount = 1) => new()
    {
        ContentType = 31,
        ContentId = 110001,
        Amount = amount,
        Rarity = (int)LootRarity.SSR,
        IsAppraisalLens = true,
        Name = "鉴定透镜"
    };

    private static LootDropEntry Bag(LootRarity rarity, LootEquipmentType type) => new()
    {
        ContentType = 31,
        ContentId = 210221,
        Amount = 1,
        Rarity = (int)rarity,
        IsEquipmentBag = true,
        EquipmentType = (int)type,
        BagRank = 2
    };

    [Fact]
    public void NonNetherSource_PassesThrough()
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "r1",
            Name = "Lens",
            Enabled = true,
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });

        SlEvaluationResult result = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("EncounterQuest", 10, LootBattleCategory.Normal),
            doc);

        Assert.Equal(SlDecisionKind.PassThrough, result.Decision);
        Assert.Null(result.Mode);
    }

    [Fact]
    public void Nether1AndNether2_UseIndependentRuleSets()
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "n1",
            Name = "N1 Lens",
            Enabled = true,
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });
        doc.Nether2.Add(new SlRule
        {
            Id = "n2",
            Name = "N2 LE Bag",
            Enabled = true,
            Condition = new SlConditionNode { Type = SlConditionTypes.EquipmentBag, Rarity = (int)LootRarity.LE }
        });

        SlEvaluationResult n1 = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether1", 95, LootBattleCategory.Normal, Lens()),
            doc);
        SlEvaluationResult n2 = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether2", 95, LootBattleCategory.Normal, Lens()),
            doc);

        Assert.Equal(SlDecisionKind.Keep, n1.Decision);
        Assert.Equal(AbyssMode.Nether1, n1.Mode);
        Assert.Equal(new[] { "n1" }, n1.MatchedRuleIds);

        Assert.Equal(SlDecisionKind.Reroll, n2.Decision);
        Assert.Equal(AbyssMode.Nether2, n2.Mode);
        Assert.Empty(n2.MatchedRuleIds);
    }

    [Fact]
    public void MultipleApplicableRules_OrSemantics_AndDisabledRuleIgnored()
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "disabled",
            Name = "Disabled Lens",
            Enabled = false,
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });
        doc.Nether1.Add(new SlRule
        {
            Id = "r1",
            Name = "LE Sword",
            Enabled = true,
            Condition = new SlConditionNode
            {
                Type = SlConditionTypes.EquipmentBag,
                Rarity = (int)LootRarity.LE,
                EquipmentTypes = new List<int> { (int)LootEquipmentType.OneHandSword }
            }
        });
        doc.Nether1.Add(new SlRule
        {
            Id = "r2",
            Name = "SSR Bow",
            Enabled = true,
            Condition = new SlConditionNode
            {
                Type = SlConditionTypes.EquipmentBag,
                Rarity = (int)LootRarity.SSR,
                EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow }
            }
        });

        SlEvaluationResult result = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether1", 50, LootBattleCategory.Normal, Bag(LootRarity.SSR, LootEquipmentType.Bow)),
            doc);

        Assert.Equal(SlDecisionKind.Keep, result.Decision);
        Assert.Equal(new[] { "r1", "r2" }, result.ApplicableRuleIds);
        Assert.Equal(new[] { "r2" }, result.MatchedRuleIds);
        Assert.Equal(new[] { 0 }, result.MatchedDropIndices);
    }

    [Fact]
    public void NoApplicableOrAllDisabledRules_PassesThrough()
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "high-floor",
            Name = "High Floor",
            Enabled = true,
            Scope = new SlRuleScope { FloorMin = 91 },
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });

        SlEvaluationResult result = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether1", 50, LootBattleCategory.Normal),
            doc);

        Assert.Equal(SlDecisionKind.PassThrough, result.Decision);
        Assert.Empty(result.ApplicableRuleIds);
    }

    [Fact]
    public void UnknownFloorOrBattleCategory_SkipsConstrainedRuleWithWarningAndFailsSafe()
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "floor-rule",
            Name = "Floor Rule",
            Enabled = true,
            Scope = new SlRuleScope { FloorMin = 91 },
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });
        doc.Nether1.Add(new SlRule
        {
            Id = "battle-rule",
            Name = "Strong Rule",
            Enabled = true,
            Scope = new SlRuleScope { BattleScope = SlBattleScope.Strong },
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });

        SlEvaluationResult result = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether1", null, LootBattleCategory.Unknown),
            doc);

        Assert.Equal(SlDecisionKind.PassThrough, result.Decision);
        Assert.Equal(2, result.Warnings.Count);
    }

    [Theory]
    [InlineData(LootBattleCategory.MiniBoss, true)]
    [InlineData(LootBattleCategory.Boss, true)]
    [InlineData(LootBattleCategory.Event, true)]
    [InlineData(LootBattleCategory.Normal, false)]
    public void StrongBattleScope_MatchesMiniBossBossAndEventOnly(LootBattleCategory category, bool shouldApply)
    {
        var doc = new AbyssSlRulesDocument();
        doc.Nether1.Add(new SlRule
        {
            Id = "strong",
            Name = "Strong Only",
            Enabled = true,
            Scope = new SlRuleScope { BattleScope = SlBattleScope.Strong },
            Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long> { 110001 } }
        });

        SlEvaluationResult result = AbyssSlRuleEvaluator.Evaluate(
            MakeRecord("Nether1", 100, category),
            doc);

        Assert.Equal(shouldApply ? SlDecisionKind.Reroll : SlDecisionKind.PassThrough, result.Decision);
    }
}
