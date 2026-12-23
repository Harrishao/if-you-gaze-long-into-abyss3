using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum SlDecisionKind
{
    PassThrough,
    Keep,
    Reroll
}

public sealed class SlEvaluationResult
{
    public SlDecisionKind Decision { get; set; } = SlDecisionKind.PassThrough;
    public AbyssMode? Mode { get; set; }
    public long CaptureId { get; set; }
    public int? FloorLevel { get; set; }
    public string BattleCategory { get; set; } = nameof(LootBattleCategory.Unknown);
    public string Reason { get; set; } = string.Empty;
    public List<string> ApplicableRuleIds { get; set; } = new();
    public List<string> MatchedRuleIds { get; set; } = new();
    public List<string> MatchedRuleNames { get; set; } = new();
    public List<int> MatchedDropIndices { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public static class AbyssSlRuleEvaluator
{
    public static SlEvaluationResult Evaluate(LootCaptureRecord? record, AbyssSlRulesDocument? document)
    {
        var result = new SlEvaluationResult();
        if (record == null)
        {
            result.Reason = "Capture record is null.";
            return result;
        }

        result.CaptureId = record.CaptureId;
        result.FloorLevel = record.FloorLevel;
        result.BattleCategory = string.IsNullOrWhiteSpace(record.BattleCategory)
            ? nameof(LootBattleCategory.Unknown)
            : record.BattleCategory;

        if (!AbyssModeExtensions.TryFromLootSource(record.Source, out AbyssMode mode))
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"Non-Nether source '{record.Source}'; pass through.";
            return result;
        }

        result.Mode = mode;

        if (!Enum.TryParse(record.BattleCategory, ignoreCase: true, out LootBattleCategory category))
        {
            category = LootBattleCategory.Unknown;
        }

        List<SlRule> rules = document?.GetRules(mode) ?? new List<SlRule>();
        IReadOnlyList<LootDropEntry> drops = record.Drops ?? new List<LootDropEntry>();
        var matchedDropSet = new SortedSet<int>();

        for (int i = 0; i < rules.Count; i++)
        {
            SlRule? rule = rules[i];
            if (rule == null || !rule.Enabled)
            {
                continue;
            }

            List<string> validationErrors = SlRuleValidator.ValidateRule(rule);
            if (validationErrors.Count > 0)
            {
                result.Warnings.Add($"规则 '{rule.Name}' ({rule.Id}) 无效已跳过: {validationErrors[0]}");
                continue;
            }

            SlRuleScope scope = rule.Scope ?? new SlRuleScope();
            bool hasFloorConstraint = scope.FloorMin.HasValue || scope.FloorMax.HasValue;
            if (hasFloorConstraint)
            {
                if (!record.FloorLevel.HasValue)
                {
                    result.Warnings.Add($"规则 '{rule.Name}' 需要楼层条件，但当前楼层未知，已保守跳过。");
                    continue;
                }

                int floor = record.FloorLevel.Value;
                if ((scope.FloorMin.HasValue && floor < scope.FloorMin.Value) ||
                    (scope.FloorMax.HasValue && floor > scope.FloorMax.Value))
                {
                    continue;
                }
            }

            if (scope.BattleScope != SlBattleScope.Any)
            {
                if (category == LootBattleCategory.Unknown)
                {
                    result.Warnings.Add($"规则 '{rule.Name}' 需要战斗类型条件，但当前战斗类型未知，已保守跳过。");
                    continue;
                }

                if (!MatchesBattleScope(scope.BattleScope, category))
                {
                    continue;
                }
            }

            result.ApplicableRuleIds.Add(rule.Id);

            SlConditionMatchResult match = SlConditionEvaluator.Evaluate(rule.Condition, drops);
            if (match.IsMatched)
            {
                result.MatchedRuleIds.Add(rule.Id);
                result.MatchedRuleNames.Add(rule.Name);
                for (int j = 0; j < match.MatchedDropIndices.Count; j++)
                {
                    matchedDropSet.Add(match.MatchedDropIndices[j]);
                }
            }
        }

        if (result.ApplicableRuleIds.Count == 0)
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = "无适用规则，默认放行。";
            return result;
        }

        if (result.MatchedRuleIds.Count > 0)
        {
            result.Decision = SlDecisionKind.Keep;
            result.MatchedDropIndices.AddRange(matchedDropSet);
            result.Reason = $"命中规则: {string.Join(" / ", result.MatchedRuleNames)}";
            return result;
        }

        result.Decision = SlDecisionKind.Reroll;
        result.Reason = $"未命中任何适用规则（共 {result.ApplicableRuleIds.Count} 条），准备返回地图重刷。";
        return result;
    }

    public static bool MatchesBattleScope(SlBattleScope scope, LootBattleCategory category) => scope switch
    {
        SlBattleScope.Any => true,
        SlBattleScope.Normal => category == LootBattleCategory.Normal,
        SlBattleScope.Strong => category is LootBattleCategory.MiniBoss or LootBattleCategory.Boss or LootBattleCategory.Event,
        SlBattleScope.MiniBoss => category == LootBattleCategory.MiniBoss,
        SlBattleScope.Boss => category == LootBattleCategory.Boss,
        SlBattleScope.Event => category == LootBattleCategory.Event,
        _ => false
    };
}
