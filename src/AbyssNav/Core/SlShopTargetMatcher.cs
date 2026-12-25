using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public static class SlShopTargetMatcher
{
    public const int NetherCodeContentType = 160;

    public static List<SlConditionNode> ExtractPositiveLeaves(
        AbyssSlRulesDocument? doc,
        AbyssMode mode,
        int floorLevel)
    {
        var leaves = new List<SlConditionNode>();
        if (doc == null)
        {
            return leaves;
        }

        List<SlRule>? rules = doc.GetRules(mode);
        if (rules == null || rules.Count == 0)
        {
            return leaves;
        }

        for (int i = 0; i < rules.Count; i++)
        {
            SlRule? rule = rules[i];
            if (rule == null || !rule.Enabled || rule.Condition == null)
            {
                continue;
            }

            SlRuleScope scope = rule.Scope ?? new SlRuleScope();
            if (scope.FloorMin.HasValue && floorLevel < scope.FloorMin.Value)
            {
                continue;
            }

            if (scope.FloorMax.HasValue && floorLevel > scope.FloorMax.Value)
            {
                continue;
            }

            // BattleScope is intentionally ignored for shop target matching.
            CollectPositiveLeaves(rule.Condition, leaves, depth: 0);
        }

        return leaves;
    }

    public static bool IsShopItemMatched(
        AbyssShopItemSnapshot? item,
        IReadOnlyList<SlConditionNode>? positiveLeaves)
    {
        if (item == null || positiveLeaves == null || positiveLeaves.Count == 0)
        {
            return false;
        }

        if (item.ContentType == NetherCodeContentType)
        {
            return false;
        }

        var drop = new LootDropEntry
        {
            ContentType = item.ContentType,
            ContentId = item.ContentId,
            Amount = Math.Max(1, item.Amount),
            Rarity = item.Rarity,
            IsEquipmentBag = item.IsEquipmentBag,
            EquipmentType = item.EquipmentType,
            BagRank = item.BagRank,
            IsAppraisalLens = item.IsAppraisalLens,
            Name = item.Name
        };

        for (int i = 0; i < positiveLeaves.Count; i++)
        {
            if (SlConditionEvaluator.MatchesLeaf(positiveLeaves[i], drop))
            {
                return true;
            }
        }

        return false;
    }

    public static List<AbyssShopItemSnapshot> SelectShopPurchases(
        IReadOnlyList<AbyssShopItemSnapshot>? items,
        IReadOnlyList<SlConditionNode>? positiveLeaves,
        int availableGold,
        out int remainingGold)
    {
        remainingGold = Math.Max(0, availableGold);
        var chosen = new List<AbyssShopItemSnapshot>();
        if (items == null || items.Count == 0 || positiveLeaves == null || positiveLeaves.Count == 0)
        {
            return chosen;
        }

        var candidates = new List<AbyssShopItemSnapshot>();
        for (int i = 0; i < items.Count; i++)
        {
            AbyssShopItemSnapshot? item = items[i];
            if (item == null || item.SoldOut || item.Price <= 0)
            {
                continue;
            }

            if (IsShopItemMatched(item, positiveLeaves))
            {
                candidates.Add(item);
            }
        }

        candidates.Sort((a, b) =>
        {
            int priceCmp = b.Price.CompareTo(a.Price);
            if (priceCmp != 0)
            {
                return priceCmp;
            }

            int slotCmp = a.SlotIndex.CompareTo(b.SlotIndex);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            return a.ShopContentId.CompareTo(b.ShopContentId);
        });

        for (int i = 0; i < candidates.Count; i++)
        {
            AbyssShopItemSnapshot candidate = candidates[i];
            if (candidate.Price <= remainingGold)
            {
                chosen.Add(candidate);
                remainingGold -= candidate.Price;
            }
        }

        return chosen;
    }

    private static void CollectPositiveLeaves(SlConditionNode? node, List<SlConditionNode> leaves, int depth)
    {
        if (node == null || depth > SlRuleValidator.MaxDepth)
        {
            return;
        }

        string type = (node.Type ?? string.Empty).Trim().ToLowerInvariant();
        switch (type)
        {
            case SlConditionTypes.EquipmentBag:
            case SlConditionTypes.Item:
                if (node.MinCount >= 1)
                {
                    leaves.Add(node);
                }
                break;

            case SlConditionTypes.And:
            case SlConditionTypes.Or:
                if (node.Children != null)
                {
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        CollectPositiveLeaves(node.Children[i], leaves, depth + 1);
                    }
                }
                break;

            case SlConditionTypes.Not:
            default:
                // Never descend into negated subtrees for shop targets.
                break;
        }
    }
}
