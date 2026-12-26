using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public static class SlRuleValidator
{
    public const int MaxDepth = 16;

    public static string GenerateRuleId() => Guid.NewGuid().ToString("N").Substring(0, 12);

    public static AbyssSlRulesDocument NormalizeDocument(AbyssSlRulesDocument? doc)
    {
        var normalized = doc ?? new AbyssSlRulesDocument();
        normalized.SchemaVersion = normalized.SchemaVersion <= 0 ? 1 : normalized.SchemaVersion;
        normalized.Nether1 = NormalizeRuleList(normalized.Nether1);
        normalized.Nether2 = NormalizeRuleList(normalized.Nether2);
        return normalized;
    }

    public static List<SlRule> NormalizeRuleList(List<SlRule>? rules)
    {
        var result = new List<SlRule>();
        if (rules == null)
        {
            return result;
        }

        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rules.Count; i++)
        {
            SlRule? raw = rules[i];
            if (raw == null)
            {
                continue;
            }

            SlRule normalized = NormalizeRule(raw, assignNewIdIfEmpty: true);
            if (!usedIds.Add(normalized.Id))
            {
                normalized.Id = GenerateRuleId();
                while (!usedIds.Add(normalized.Id))
                {
                    normalized.Id = GenerateRuleId();
                }
            }

            result.Add(normalized);
        }

        return result;
    }

    public static GeneralSlRulesDocument NormalizeGeneralDocument(GeneralSlRulesDocument? doc)
    {
        var normalized = doc ?? new GeneralSlRulesDocument();
        normalized.SchemaVersion = normalized.SchemaVersion <= 0 ? 2 : normalized.SchemaVersion;
        normalized.Rules = NormalizeGeneralRuleList(normalized.Rules);
        return normalized;
    }

    public static List<GeneralSlRule> NormalizeGeneralRuleList(List<GeneralSlRule>? rules)
    {
        var result = new List<GeneralSlRule>();
        if (rules == null)
        {
            return result;
        }

        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rules.Count; i++)
        {
            GeneralSlRule? raw = rules[i];
            if (raw == null)
            {
                continue;
            }

            GeneralSlRule normalized = NormalizeGeneralRule(raw, assignNewIdIfEmpty: true);
            if (!usedIds.Add(normalized.Id))
            {
                normalized.Id = GenerateRuleId();
                while (!usedIds.Add(normalized.Id))
                {
                    normalized.Id = GenerateRuleId();
                }
            }

            result.Add(normalized);
        }

        return result;
    }

    public static GeneralSlRule NormalizeGeneralRule(GeneralSlRule rule, bool assignNewIdIfEmpty = true)
    {
        if (rule == null)
        {
            throw new ArgumentNullException(nameof(rule));
        }

        string id = rule.Id?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(id) && assignNewIdIfEmpty)
        {
            id = GenerateRuleId();
        }

        string name = rule.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            name = "未命名规则";
        }

        return new GeneralSlRule
        {
            Id = id,
            Name = name,
            Enabled = rule.Enabled,
            Condition = rule.Condition != null ? NormalizeNode(rule.Condition) : null
        };
    }

    public static List<string> ValidateGeneralRule(GeneralSlRule? rule)
    {
        var errors = new List<string>();
        if (rule == null)
        {
            errors.Add("Rule must not be null.");
            return errors;
        }

        ValidateCondition(rule.Condition, errors, depth: 0);
        return errors;
    }

    public static SlRule NormalizeRule(SlRule rule, bool assignNewIdIfEmpty = true)
    {
        if (rule == null)
        {
            throw new ArgumentNullException(nameof(rule));
        }

        string id = rule.Id?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(id) && assignNewIdIfEmpty)
        {
            id = GenerateRuleId();
        }

        string name = rule.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            name = "未命名规则";
        }

        return new SlRule
        {
            Id = id,
            Name = name,
            Enabled = rule.Enabled,
            Scope = (rule.Scope ?? new SlRuleScope()).Clone(),
            Condition = rule.Condition != null ? NormalizeNode(rule.Condition) : null
        };
    }

    public static SlConditionNode NormalizeNode(SlConditionNode node)
    {
        if (node == null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        string type = (node.Type ?? string.Empty).Trim().ToLowerInvariant();
        var normalized = new SlConditionNode
        {
            Type = type,
            Rarity = node.Rarity,
            RarityOp = node.RarityOp,
            MinBagRank = node.MinBagRank,
            MaxBagRank = node.MaxBagRank,
            ContentType = node.ContentType,
            Label = node.Label?.Trim(),
            MinCount = node.MinCount
        };

        if (type == SlConditionTypes.Not)
        {
            SlConditionNode? inner = node.Child;
            if (inner == null && node.Children != null && node.Children.Count > 0)
            {
                inner = node.Children[0];
            }

            normalized.Child = inner != null ? NormalizeNode(inner) : null;
            normalized.Children = null;
            return normalized;
        }

        if (type is SlConditionTypes.And or SlConditionTypes.Or)
        {
            var children = new List<SlConditionNode>();
            if (node.Children != null)
            {
                for (int i = 0; i < node.Children.Count; i++)
                {
                    if (node.Children[i] != null)
                    {
                        children.Add(NormalizeNode(node.Children[i]));
                    }
                }
            }

            normalized.Children = children;
            normalized.Child = null;
            return normalized;
        }

        if (type == SlConditionTypes.EquipmentBag)
        {
            normalized.EquipmentTypes = DeduplicatePositiveInts(node.EquipmentTypes);
            normalized.ContentIds = null;
            normalized.ContentType = null;
            normalized.Child = null;
            normalized.Children = null;
            return normalized;
        }

        if (type == SlConditionTypes.Item)
        {
            normalized.ContentIds = DeduplicatePositiveLongs(node.ContentIds);
            normalized.ContentType = node.ContentType is > 0 ? node.ContentType : null;
            normalized.EquipmentTypes = null;
            normalized.MinBagRank = null;
            normalized.MaxBagRank = null;
            normalized.Child = null;
            normalized.Children = null;
            return normalized;
        }

        // Unknown type preserved so validator can emit an explicit error.
        normalized.Child = node.Child != null ? NormalizeNode(node.Child) : null;
        if (node.Children != null)
        {
            normalized.Children = new List<SlConditionNode>();
            for (int i = 0; i < node.Children.Count; i++)
            {
                if (node.Children[i] != null)
                {
                    normalized.Children.Add(NormalizeNode(node.Children[i]));
                }
            }
        }

        return normalized;
    }

    public static List<string> ValidateRule(SlRule? rule)
    {
        var errors = new List<string>();
        if (rule == null)
        {
            errors.Add("Rule must not be null.");
            return errors;
        }

        SlRuleScope? scope = rule.Scope;
        if (scope != null)
        {
            if (scope.FloorMin.HasValue && scope.FloorMin.Value <= 0)
            {
                errors.Add("Scope.floorMin must be greater than 0.");
            }

            if (scope.FloorMax.HasValue && scope.FloorMax.Value <= 0)
            {
                errors.Add("Scope.floorMax must be greater than 0.");
            }

            if (scope.FloorMin.HasValue && scope.FloorMax.HasValue && scope.FloorMin.Value > scope.FloorMax.Value)
            {
                errors.Add("Scope.floorMin must be <= Scope.floorMax.");
            }

            if (!Enum.IsDefined(typeof(SlBattleScope), scope.BattleScope))
            {
                errors.Add($"Unknown Scope.battleScope: {scope.BattleScope}.");
            }
        }

        ValidateCondition(rule.Condition, errors, depth: 0);
        return errors;
    }

    public static void ValidateCondition(SlConditionNode? node, List<string> errors, int depth = 0)
    {
        if (errors == null)
        {
            throw new ArgumentNullException(nameof(errors));
        }

        if (node == null)
        {
            errors.Add($"Condition node at depth {depth} must not be null.");
            return;
        }

        if (depth > MaxDepth)
        {
            errors.Add($"Condition nesting depth exceeded maximum of {MaxDepth}.");
            return;
        }

        string type = (node.Type ?? string.Empty).Trim().ToLowerInvariant();
        switch (type)
        {
            case SlConditionTypes.And:
            case SlConditionTypes.Or:
                if (node.Children == null || node.Children.Count == 0)
                {
                    errors.Add($"'{type}' node at depth {depth} must contain at least one child.");
                    return;
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    ValidateCondition(node.Children[i], errors, depth + 1);
                }

                break;

            case SlConditionTypes.Not:
                if (node.Child == null)
                {
                    errors.Add($"'not' node at depth {depth} must specify a child node.");
                    return;
                }

                ValidateCondition(node.Child, errors, depth + 1);
                break;

            case SlConditionTypes.EquipmentBag:
                if (node.Rarity < (int)LootRarity.R || node.Rarity > (int)LootRarity.Unique)
                {
                    errors.Add($"'equipment_bag' rarity {node.Rarity} must be between {(int)LootRarity.R} and {(int)LootRarity.Unique}.");
                }

                if (!Enum.IsDefined(typeof(SlRarityOperator), node.RarityOp))
                {
                    errors.Add($"Unknown 'equipment_bag' rarityOp: {node.RarityOp}.");
                }

                if (node.MinCount < 1)
                {
                    errors.Add("'equipment_bag' minCount must be >= 1.");
                }

                if (node.MinBagRank.HasValue && node.MaxBagRank.HasValue && node.MinBagRank.Value > node.MaxBagRank.Value)
                {
                    errors.Add("'equipment_bag' minBagRank must be <= maxBagRank.");
                }

                break;

            case SlConditionTypes.Item:
                if (node.ContentIds == null || node.ContentIds.Count == 0)
                {
                    errors.Add("'item' node must contain at least one positive contentId.");
                }
                else
                {
                    for (int i = 0; i < node.ContentIds.Count; i++)
                    {
                        if (node.ContentIds[i] <= 0)
                        {
                            errors.Add($"'item' contentId {node.ContentIds[i]} must be positive.");
                        }
                    }
                }

                if (node.MinCount < 1)
                {
                    errors.Add("'item' minCount must be >= 1.");
                }

                break;

            default:
                errors.Add($"Unknown condition node type '{node.Type}' at depth {depth}.");
                break;
        }
    }

    private static List<int>? DeduplicatePositiveInts(List<int>? values)
    {
        if (values == null || values.Count == 0)
        {
            return null;
        }

        var result = new List<int>(values.Count);
        var seen = new HashSet<int>();
        for (int i = 0; i < values.Count; i++)
        {
            int v = values[i];
            if (v > 0 && seen.Add(v))
            {
                result.Add(v);
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static List<long>? DeduplicatePositiveLongs(List<long>? values)
    {
        if (values == null || values.Count == 0)
        {
            return null;
        }

        var result = new List<long>(values.Count);
        var seen = new HashSet<long>();
        for (int i = 0; i < values.Count; i++)
        {
            long v = values[i];
            if (v > 0 && seen.Add(v))
            {
                result.Add(v);
            }
        }

        return result.Count > 0 ? result : null;
    }
}
