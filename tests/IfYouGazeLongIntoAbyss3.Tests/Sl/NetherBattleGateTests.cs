using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class NetherBattleGateTests
{
    [Fact]
    public void BeginBattle_ActivatesNether1AndNether2_AndRejectsDuplicateStage()
    {
        var gate = new NetherBattleGate();

        Assert.Equal(NetherBattleBeginResult.Activated, gate.BeginBattle(0x1001, 110, 4, out NetherBattleToken n1Token));
        Assert.True(n1Token.IsValid);
        Assert.Equal(AbyssMode.Nether1, n1Token.Mode);
        Assert.True(gate.IsActive);

        Assert.Equal(NetherBattleBeginResult.RejectedDuplicateStage, gate.BeginBattle(0x1001, 110, 4, out NetherBattleToken dupToken));
        Assert.Equal(n1Token, dupToken);

        Assert.Equal(NetherBattleBeginResult.Activated, gate.BeginBattle(0x2002, 111, 4, out NetherBattleToken n2Token));
        Assert.Equal(AbyssMode.Nether2, n2Token.Mode);
        Assert.False(gate.IsCurrent(n1Token));
        Assert.True(gate.IsCurrent(n2Token));
    }

    [Fact]
    public void NonNetherBattle_InvalidatesActiveGateAndReturnToken()
    {
        var gate = new NetherBattleGate();
        gate.BeginBattle(0x1001, 110, 4, out NetherBattleToken token);
        Assert.True(gate.TryArmReturn(token));
        Assert.True(gate.IsReturnAuthorized(token));

        Assert.Equal(NetherBattleBeginResult.RejectedNonNether, gate.BeginBattle(0x3003, 5, 1, out _));
        Assert.False(gate.IsActive);
        Assert.False(gate.IsReturnAuthorized(token));
    }

    [Fact]
    public void EndBattle_InvalidatesOnlyMatchingStage()
    {
        var gate = new NetherBattleGate();
        gate.BeginBattle(0x1001, 110, 4, out NetherBattleToken token);
        Assert.True(gate.TryArmReturn(token));

        Assert.False(gate.EndBattle(0x9999));
        Assert.True(gate.IsReturnAuthorized(token));

        Assert.True(gate.EndBattle(0x1001));
        Assert.False(gate.IsActive);
        Assert.False(gate.IsReturnAuthorized(token));
    }

    [Fact]
    public void TryConsumeDefeatInterception_FiresOncePerGeneration()
    {
        var gate = new NetherBattleGate();
        Assert.False(gate.TryConsumeDefeatInterception());

        gate.BeginBattle(0x1001, 110, 4, out _);
        Assert.True(gate.TryConsumeDefeatInterception());
        Assert.False(gate.TryConsumeDefeatInterception());

        gate.BeginBattle(0x2002, 111, 4, out _);
        Assert.True(gate.TryConsumeDefeatInterception());
        Assert.False(gate.TryConsumeDefeatInterception());
    }
}
