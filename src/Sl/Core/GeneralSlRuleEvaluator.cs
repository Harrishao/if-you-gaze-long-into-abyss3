using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public static class GeneralSlRuleEvaluator
{
    public static GeneralSlEvaluationResult Evaluate(LootCaptureRecord? record, SlConditionNode? condition)
    {
        var result = new GeneralSlEvaluationResult();
        if (record == null)
        {
            result.Reason = "Capture record is null.";
            return result;
        }

        result.CaptureId = record.CaptureId;
        result.Source = record.Source ?? string.Empty;
        result.QuestType = record.QuestType;
        result.QuestId = record.QuestId;

        if (LootSourceClassifier.IsNetherSource(record.Source))
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"深渊来源 '{record.Source}'，由深渊 SL 处理，通用 SL 放行。";
            return result;
        }

        if (!GeneralBattleGate.IsEligibleQuest(record.QuestType, record.StageType))
        {
            result.Decision = SlDecisionKind.PassThrough;
            result.Reason = $"关卡类型不受通用 SL 管理（questType={record.QuestType}, stageType={record.StageType}），放行。";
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

        IReadOnlyList<LootDropEntry> drops = record.Drops ?? new List<LootDropEntry>();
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
}
