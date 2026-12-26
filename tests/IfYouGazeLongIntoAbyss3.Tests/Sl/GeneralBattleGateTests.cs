using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class GeneralBattleGateTests
{
    [Theory]
    [InlineData(5, 1, true)]   // EncounterQuest
    [InlineData(4, 2, true)]   // DisasterQuest
    [InlineData(102, 2, true)] // EventDisasterQuest
    [InlineData(2, 1, true)]   // ChapterQuest
    [InlineData(3, 1, true)]   // ChapterRepeatQuest
    [InlineData(6, 1, true)]   // UnionRequest
    [InlineData(103, 1, true)] // EventHuntQuest
    [InlineData(110, 4, false)] // Nether1
    [InlineData(111, 4, false)] // Nether2
    [InlineData(99, 4, false)]  // Nether stageType
    [InlineData(0, 1, false)]
    [InlineData(1, 1, false)]   // None
    [InlineData(7, 1, false)]   // TutorialQuest
    [InlineData(9, 1, false)]   // CoachingQuest
    [InlineData(11, 1, false)]  // TryoutQuest
    public void IsEligibleQuest_FiltersExcludedAndNetherQuests(int questType, int stageType, bool expected)
    {
        Assert.Equal(expected, GeneralBattleGate.IsEligibleQuest(questType, stageType));
    }

    [Fact]
    public void BeginBattle_ActivatesExplorationAndDisaster_HandlesDuplicatesAndEngineSwitch()
    {
        var gate = new GeneralBattleGate();

        Assert.Equal(
            GeneralBattleBeginResult.Activated,
            gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken expToken));
        Assert.True(expToken.IsValid);
        Assert.Equal(GeneralBattleEngineKind.Exploration, expToken.Engine);
        Assert.Equal(5, expToken.QuestType);
        Assert.Equal(501, expToken.QuestId);
        Assert.True(gate.IsActive);

        Assert.Equal(
            GeneralBattleBeginResult.RejectedDuplicateStage,
            gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken dupToken));
        Assert.Equal(expToken, dupToken);

        // Same pointer with different engine refreshes generation.
        Assert.Equal(
            GeneralBattleBeginResult.Activated,
            gate.BeginBattle(0x1001, GeneralBattleEngineKind.Disaster, 4, 401, 2, out GeneralBattleToken disSamePtr));
        Assert.NotEqual(expToken.Generation, disSamePtr.Generation);
        Assert.False(gate.IsCurrent(expToken));
        Assert.True(gate.IsCurrent(disSamePtr));

        // New pointer refreshes generation.
        Assert.Equal(
            GeneralBattleBeginResult.Activated,
            gate.BeginBattle(0x2002, GeneralBattleEngineKind.Disaster, 102, 402, 2, out GeneralBattleToken disNext));
        Assert.False(gate.IsCurrent(disSamePtr));
        Assert.True(gate.IsCurrent(disNext));
    }

    [Theory]
    [InlineData(110, 4)]
    [InlineData(111, 4)]
    [InlineData(999, 4)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(7, 1)]
    [InlineData(9, 1)]
    [InlineData(11, 1)]
    public void ExcludedQuest_InvalidatesPreviousActiveToken(int questType, int stageType)
    {
        var gate = new GeneralBattleGate();
        gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken token);
        Assert.True(gate.TryArmReroll(token));
        Assert.True(gate.IsRerollAuthorized(token));

        Assert.Equal(
            GeneralBattleBeginResult.RejectedExcludedQuest,
            gate.BeginBattle(0x2002, GeneralBattleEngineKind.Exploration, questType, 1, stageType, out GeneralBattleToken rejected));
        Assert.False(rejected.IsValid);
        Assert.False(gate.IsActive);
        Assert.False(gate.IsRerollAuthorized(token));
    }

    [Fact]
    public void InvalidStagePointer_InvalidatesActiveGate()
    {
        var gate = new GeneralBattleGate();
        gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken token);
        Assert.True(gate.TryArmReroll(token));

        Assert.Equal(
            GeneralBattleBeginResult.RejectedInvalidStage,
            gate.BeginBattle(0, GeneralBattleEngineKind.Exploration, 5, 501, 1, out _));
        Assert.False(gate.IsActive);
        Assert.False(gate.IsRerollAuthorized(token));
    }

    [Fact]
    public void EndBattleAndCancelReroll_PreventCrossBattleAuthorization()
    {
        var gate = new GeneralBattleGate();
        gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken token1);
        Assert.True(gate.TryArmReroll(token1));
        Assert.True(gate.IsRerollAuthorized(token1));

        // Wrong pointer does nothing.
        Assert.False(gate.EndBattle(0x9999));
        Assert.True(gate.IsRerollAuthorized(token1));

        gate.CancelReroll();
        Assert.False(gate.IsRerollAuthorized(token1));
        Assert.True(gate.IsCurrent(token1));

        Assert.True(gate.TryArmReroll(token1));
        Assert.True(gate.EndBattle(0x1001));
        Assert.False(gate.IsActive);
        Assert.False(gate.IsRerollAuthorized(token1));

        // Old token cannot arm after battle ended or new battle started.
        gate.BeginBattle(0x1001, GeneralBattleEngineKind.Exploration, 5, 501, 1, out GeneralBattleToken token2);
        Assert.False(gate.TryArmReroll(token1));
        Assert.True(gate.TryArmReroll(token2));
        Assert.False(gate.IsRerollAuthorized(token1));
        Assert.True(gate.IsRerollAuthorized(token2));
    }
}
