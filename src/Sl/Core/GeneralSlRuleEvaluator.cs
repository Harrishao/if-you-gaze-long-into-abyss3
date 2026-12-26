using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public static class GeneralSlRuleEvaluator
{
    public static GeneralSlEvaluationResult Evaluate(LootCaptureRecord? record, GeneralSlRulesDocument? document) =>
        Evaluate(record, document?.Rules);

    public static GeneralSlEvaluationResult Evaluate(LootCaptureRecord? record, IReadOnlyList<GeneralSlRule>? rules)
    {
        var result = new GeneralSlEvaluationResult();
        if (!TryInitEligibleRecord(record, result))
        {
            return result;
        }

        IReadOnlyList<LootDropEntry> drops = record!.Drops ?? new List<LootDropEntry>();
        var matchedDropSet = new SortedSet<int>();

        if (rules != null)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                GeneralSlRule? rule = rules[i];
                if (rule == null || !rule.Enabled)
                {
                    continue;
                }

                List<string> validationErrors = SlRuleValidator.ValidateGeneralRule(rule);
                if (validationErrors.Count > 0)
                {
                    result.Warnings.Add($"规则 '{rule.Name}' ({rule.Id}) 无效已跳过: {validationErrors[0]}");
                    continue;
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
        }

        if (result.ApplicableRuleIds.Count == 0)
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = "无启用的通用 SL 规则，默认放行。";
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
        result.Reason = $"未命中任何启用规则（共 {result.ApplicableRuleIds.Count} 条），准备触发战败并再挑战。";
        return result;
    }

    public static GeneralSlEvaluationResult Evaluate(LootCaptureRecord? record, SlConditionNode? condition)
    {
        var result = new GeneralSlEvaluationResult();
        if (!TryInitEligibleRecord(record, result))
        {
            return result;
        }

        if (condition == null)
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = "未配置通用 SL 放行条件，默认放行。";
            return result;
        }

        SlConditionNode normalized = SlRuleValidator.NormalizeNode(condition);
        var errors = new List<string>();
        SlRuleValidator.ValidateCondition(normalized, errors, depth: 0);
        if (errors.Count > 0)
        {
            for (int i = 0; i < errors.Count; i++)
            {
                result.Warnings.Add(errors[i]);
            }

            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"放行条件无效，已保守放行: {errors[0]}";
            return result;
        }

        IReadOnlyList<LootDropEntry> drops = record!.Drops ?? new List<LootDropEntry>();
        SlConditionMatchResult match = SlConditionEvaluator.Evaluate(normalized, drops);
        if (match.IsMatched)
        {
            result.Decision = SlDecisionKind.Keep;
            result.MatchedDropIndices.AddRange(match.MatchedDropIndices);
            result.Reason = "命中通用 SL 放行条件，正常完成本场战斗。";
            return result;
        }

        result.Decision = SlDecisionKind.Reroll;
        result.Reason = "未命中通用 SL 放行条件，准备触发战败并再挑战。";
        return result;
    }

    private static bool TryInitEligibleRecord(LootCaptureRecord? record, GeneralSlEvaluationResult result)
    {
        if (record == null)
        {
            result.Reason = "Capture record is null.";
            return false;
        }

        result.CaptureId = record.CaptureId;
        result.Source = record.Source ?? string.Empty;
        result.QuestType = record.QuestType;
        result.QuestId = record.QuestId;

        if (LootSourceClassifier.IsNetherSource(record.Source))
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"深渊来源 '{record.Source}'，由深渊 SL 处理，通用 SL 放行。";
            return false;
        }

        if (!GeneralBattleGate.IsEligibleQuest(record.QuestType, record.StageType))
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"关卡类型不受通用 SL 管理（questType={record.QuestType}, stageType={record.StageType}），放行。";
            return false;
        }

        return true;
    }
}
