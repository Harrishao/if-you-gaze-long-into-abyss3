using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class AbyssSlCoordinatorTests
{
    [Fact]
    public void FullFlow_WithSettleBuffer_FreezesWhileWaitingAndUnfreezesOnReturn()
    {
        var coordinator = new AbyssSlCoordinator { ReadySettleSeconds = 0.35f, TimeoutSeconds = 30f };
        var token = new NetherBattleToken(0x1001, 1, AbyssMode.Nether2);

        coordinator.ArmReturn(token, "未命中");
        Assert.Equal(AbyssSlState.WaitingForBattleScene, coordinator.State);

        // Still on map scene
        AbyssSlFrameOutput o1 = coordinator.Tick(new AbyssSlFrameInput(0.1f, "Nether", false, true, true));
        Assert.Equal(AbyssSlStepCommand.None, o1.Command);
        Assert.False(o1.ShouldFreezeCombatTime);

        // Entered battle scene, area not ready yet -> freeze
        AbyssSlFrameOutput o2 = coordinator.Tick(new AbyssSlFrameInput(0.016f, "ExplorationBattle", false, true, true));
        Assert.Equal(AbyssSlState.WaitingForBattleReady, coordinator.State);
        Assert.Equal(AbyssSlStepCommand.None, o2.Command);
        Assert.True(o2.ShouldFreezeCombatTime);

        // Ready, buffer not elapsed yet -> stay frozen
        AbyssSlFrameOutput o3 = coordinator.Tick(new AbyssSlFrameInput(0.2f, "ExplorationBattle", true, true, true));
        Assert.Equal(AbyssSlStepCommand.None, o3.Command);
        Assert.True(o3.ShouldFreezeCombatTime);

        // Ready, buffer elapsed -> execute return and unfreeze
        AbyssSlFrameOutput o4 = coordinator.Tick(new AbyssSlFrameInput(0.2f, "ExplorationBattle", true, true, true));
        Assert.Equal(AbyssSlStepCommand.ExecuteReturnToMap, o4.Command);
        Assert.Equal(AbyssMode.Nether2, o4.ReturnMode);
        Assert.False(o4.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.Idle, coordinator.State);
    }

    [Fact]
    public void ZeroBuffer_ReturnsImmediatelyOnceBattleReady()
    {
        var coordinator = new AbyssSlCoordinator { ReadySettleSeconds = 0f, TimeoutSeconds = 30f };
        var token = new NetherBattleToken(0x1001, 1, AbyssMode.Nether1);
        coordinator.ArmReturn(token, "未命中");

        AbyssSlFrameOutput output = coordinator.Tick(new AbyssSlFrameInput(0.016f, "ExplorationBattle", true, true, true));
        Assert.Equal(AbyssSlStepCommand.ExecuteReturnToMap, output.Command);
        Assert.Equal(AbyssMode.Nether1, output.ReturnMode);
        Assert.False(output.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.Idle, coordinator.State);
    }

    [Fact]
    public void ResultScene_ReturnsImmediatelyWithoutFreeze()
    {
        var coordinator = new AbyssSlCoordinator { ReadySettleSeconds = 0.5f };
        var token = new NetherBattleToken(0x1001, 1, AbyssMode.Nether1);
        coordinator.ArmReturn(token, "未命中");

        AbyssSlFrameOutput output = coordinator.Tick(new AbyssSlFrameInput(0.016f, "ExplorarionNetherResult", false, true, true));
        Assert.Equal(AbyssSlStepCommand.ExecuteReturnToMap, output.Command);
        Assert.Equal(AbyssMode.Nether1, output.ReturnMode);
        Assert.False(output.ShouldFreezeCombatTime);
    }

    [Fact]
    public void AbortConditions_DisableTokenInvalidSceneLeaveAndTimeout()
    {
        var token = new NetherBattleToken(0x1001, 1, AbyssMode.Nether1);

        var c1 = new AbyssSlCoordinator();
        c1.ArmReturn(token, "r");
        Assert.Equal(AbyssSlStepCommand.None, c1.Tick(new AbyssSlFrameInput(0.1f, "ExplorationBattle", true, false, true)).Command);
        Assert.Equal(AbyssSlState.Idle, c1.State);

        var c2 = new AbyssSlCoordinator();
        c2.ArmReturn(token, "r");
        Assert.Equal(AbyssSlStepCommand.None, c2.Tick(new AbyssSlFrameInput(0.1f, "ExplorationBattle", true, true, false)).Command);
        Assert.Equal(AbyssSlState.Idle, c2.State);

        var c3 = new AbyssSlCoordinator();
        c3.ArmReturn(token, "r");
        c3.Tick(new AbyssSlFrameInput(0.1f, "ExplorationBattle", false, true, true));
        AbyssSlFrameOutput left = c3.Tick(new AbyssSlFrameInput(0.1f, "Home", false, true, true));
        Assert.Equal(AbyssSlStepCommand.None, left.Command);
        Assert.False(left.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.Idle, c3.State);

        var c4 = new AbyssSlCoordinator { TimeoutSeconds = 5f };
        c4.ArmReturn(token, "r");
        AbyssSlFrameOutput timeout = c4.Tick(new AbyssSlFrameInput(6f, "Nether", false, true, true));
        Assert.Equal(AbyssSlStepCommand.None, timeout.Command);
        Assert.False(timeout.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.Idle, c4.State);
    }

    [Fact]
    public void GlobalGuardHandling_FreezesTimeoutAndUnfreezes_ThenResumesCleanly()
    {
        var coordinator = new AbyssSlCoordinator { ReadySettleSeconds = 0.2f, TimeoutSeconds = 5f };
        var token = new NetherBattleToken(0x1001, 1, AbyssMode.Nether1);
        coordinator.ArmReturn(token, "未命中");

        // Enter battle and freeze.
        AbyssSlFrameOutput entered = coordinator.Tick(new AbyssSlFrameInput(0.1f, "ExplorationBattle", false, true, true));
        Assert.Equal(AbyssSlState.WaitingForBattleReady, coordinator.State);
        Assert.True(entered.ShouldFreezeCombatTime);

        // Guard handles ErrorPopup for longer than TimeoutSeconds -> must NOT time out and MUST unfreeze.
        AbyssSlFrameOutput guarded = coordinator.Tick(new AbyssSlFrameInput(10f, "ExplorationBattle", false, true, true, IsGlobalGuardHandling: true));
        Assert.Equal(AbyssSlStepCommand.None, guarded.Command);
        Assert.False(guarded.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.WaitingForBattleReady, coordinator.State);

        // Guard finishes -> settle and return cleanly.
        AbyssSlFrameOutput ready = coordinator.Tick(new AbyssSlFrameInput(0.1f, "ExplorationBattle", true, true, true));
        Assert.Equal(AbyssSlStepCommand.None, ready.Command);
        Assert.True(ready.ShouldFreezeCombatTime);

        AbyssSlFrameOutput ret = coordinator.Tick(new AbyssSlFrameInput(0.2f, "ExplorationBattle", true, true, true));
        Assert.Equal(AbyssSlStepCommand.ExecuteReturnToMap, ret.Command);
        Assert.Equal(AbyssMode.Nether1, ret.ReturnMode);
        Assert.False(ret.ShouldFreezeCombatTime);
        Assert.Equal(AbyssSlState.Idle, coordinator.State);
    }
}
