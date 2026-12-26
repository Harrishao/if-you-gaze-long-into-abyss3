using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum GeneralBattleEngineKind
{
    Exploration = 1,
    Disaster = 2
}

public static class GeneralBattleEngineKindExtensions
{
    public static string ToKey(this GeneralBattleEngineKind engine) => engine switch
    {
        GeneralBattleEngineKind.Exploration => "exploration",
        GeneralBattleEngineKind.Disaster => "disaster",
        _ => "exploration"
    };
}

public enum GeneralBattleBeginResult
{
    Activated,
    RejectedDuplicateStage,
    RejectedExcludedQuest,
    RejectedInvalidStage
}

public readonly record struct GeneralBattleToken(
    long StagePointer,
    long Generation,
    GeneralBattleEngineKind Engine,
    int QuestType,
    long QuestId)
{
    public bool IsValid => StagePointer != 0 && Generation > 0;
}

public sealed class GeneralSlConditionDocument
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public SlConditionNode? Condition { get; set; }

    public GeneralSlConditionDocument Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        UpdatedAtUtc = UpdatedAtUtc,
        Condition = Condition?.Clone()
    };
}

public sealed class GeneralSlEvaluationResult
{
    public SlDecisionKind Decision { get; set; } = SlDecisionKind.PassThrough;
    public long CaptureId { get; set; }
    public string Source { get; set; } = string.Empty;
    public int QuestType { get; set; }
    public long QuestId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<int> MatchedDropIndices { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}
