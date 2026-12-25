using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class SlShopTargetMatcherTests
{
    [Fact]
    public void ExtractPositiveLeaves_RespectsEnabledFloorScopeAndSkipsNot()
    {
        var doc = new AbyssSlRulesDocument
        {
            Nether1 =
            {
                new SlRule
                {
                    Id = "r-enabled",
                    Name = "SSR+ Bag or Lens",
                    Enabled = true,
                    Scope = new SlRuleScope
                    {
                        FloorMin = 90,
                        FloorMax = 100,
                        BattleScope = SlBattleScope.Boss // Must be ignored for shop matching!
                    },
                    Condition = new SlConditionNode
                    {
                        Type = SlConditionTypes.And,
                        Children = new List<SlConditionNode>
                        {
                            new SlConditionNode
                            {
                                Type = SlConditionTypes.Or,
                                Children = new List<SlConditionNode>
                                {
                                    new SlConditionNode
                                    {
                                        Type = SlConditionTypes.EquipmentBag,
                                        Rarity = (int)LootRarity.SSR,
                                        RarityOp = SlRarityOperator.AtLeast
                                    },
                                    new SlConditionNode
                                    {
                                        Type = SlConditionTypes.Item,
                                        ContentType = LootItemClassifier.NetherItemContentType,
                                        ContentIds = new List<long> { LootItemClassifier.AppraisalLensContentId }
                                    }
                                }
                            },
                            new SlConditionNode
                            {
                                Type = SlConditionTypes.Not,
                                Child = new SlConditionNode
                                {
                                    Type = SlConditionTypes.Item,
                                    ContentType = LootItemClassifier.NetherItemContentType,
                                    ContentIds = new List<long> { 999999 }
                                }
                            }
                        }
                    }
                },
                new SlRule
                {
                    Id = "r-disabled",
                    Enabled = false,
                    Scope = new SlRuleScope { FloorMin = 1, FloorMax = 200 },
                    Condition = new SlConditionNode
                    {
                        Type = SlConditionTypes.Item,
                        ContentIds = new List<long> { 12345 }
                    }
                },
                new SlRule
                {
                    Id = "r-out-of-floor",
                    Enabled = true,
                    Scope = new SlRuleScope { FloorMin = 101, FloorMax = 120 },
                    Condition = new SlConditionNode
                    {
                        Type = SlConditionTypes.Item,
                        ContentIds = new List<long> { 54321 }
                    }
                }
            }
        };

        List<SlConditionNode> leaves = SlShopTargetMatcher.ExtractPositiveLeaves(doc, AbyssMode.Nether1, 95);
        Assert.Equal(2, leaves.Count);
        Assert.Contains(leaves, l => l.Type == SlConditionTypes.EquipmentBag);
        Assert.Contains(leaves, l => l.Type == SlConditionTypes.Item && l.ContentIds!.Contains(LootItemClassifier.AppraisalLensContentId));
        Assert.DoesNotContain(leaves, l => l.ContentIds != null && l.ContentIds.Contains(999999));
        Assert.DoesNotContain(leaves, l => l.ContentIds != null && l.ContentIds.Contains(12345));
        Assert.DoesNotContain(leaves, l => l.ContentIds != null && l.ContentIds.Contains(54321));

        // Outside floor range -> empty
        Assert.Empty(SlShopTargetMatcher.ExtractPositiveLeaves(doc, AbyssMode.Nether1, 89));
    }

    [Fact]
    public void IsShopItemMatched_IgnoresNetherCodeContentType160()
    {
        var leaves = new List<SlConditionNode>
        {
            new()
            {
                Type = SlConditionTypes.Item,
                ContentIds = new List<long> { 30024 }
            }
        };

        var codeItem = new AbyssShopItemSnapshot
        {
            ShopContentId = 1,
            ContentType = 160,
            ContentId = 30024,
            Name = "Code 30024",
            Price = 50,
            Amount = 1
        };

        Assert.False(SlShopTargetMatcher.IsShopItemMatched(codeItem, leaves));
    }

    [Fact]
    public void SelectShopPurchases_SortsByPriceDescThenSlotAscAndDeductsGold()
    {
        var leaves = new List<SlConditionNode>
        {
            new()
            {
                Type = SlConditionTypes.EquipmentBag,
                Rarity = (int)LootRarity.SSR,
                RarityOp = SlRarityOperator.AtLeast
            },
            new()
            {
                Type = SlConditionTypes.Item,
                ContentType = LootItemClassifier.NetherItemContentType,
                ContentIds = new List<long> { LootItemClassifier.AppraisalLensContentId }
            }
        };

        var items = new List<AbyssShopItemSnapshot>
        {
            new() { ShopContentId = 10, SlotIndex = 2, ContentType = 31, ContentId = 210221, Rarity = (int)LootRarity.SSR, IsEquipmentBag = true, Price = 100, Amount = 1 },
            new() { ShopContentId = 20, SlotIndex = 1, ContentType = 31, ContentId = 210231, Rarity = (int)LootRarity.LE, IsEquipmentBag = true, Price = 200, Amount = 1 },
            new() { ShopContentId = 30, SlotIndex = 0, ContentType = 31, ContentId = 110001, Rarity = (int)LootRarity.SSR, IsAppraisalLens = true, Price = 100, Amount = 1 },
            new() { ShopContentId = 40, SlotIndex = 3, ContentType = 31, ContentId = 210232, Rarity = (int)LootRarity.LE, IsEquipmentBag = true, Price = 250, SoldOut = true, Amount = 1 },
            new() { ShopContentId = 50, SlotIndex = 4, ContentType = 160, ContentId = 110001, Rarity = (int)LootRarity.SSR, Price = 10, Amount = 1 },
            new() { ShopContentId = 60, SlotIndex = 5, ContentType = 31, ContentId = 210201, Rarity = (int)LootRarity.R, IsEquipmentBag = true, Price = 50, Amount = 1 }
        };

        List<AbyssShopItemSnapshot> picked = SlShopTargetMatcher.SelectShopPurchases(items, leaves, availableGold: 320, out int remainingGold);

        // Order: 20 (200), 30 (100, slot 0 before slot 2), then 10 (100) skipped because only 20 gold left.
        Assert.Equal(new long[] { 20, 30 }, picked.Select(x => x.ShopContentId).ToArray());
        Assert.Equal(20, remainingGold);
    }
}
