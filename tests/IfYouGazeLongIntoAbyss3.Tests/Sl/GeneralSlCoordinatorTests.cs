using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class GeneralSlCoordinatorTests
{
    private static GeneralBattleToken ExpToken() =>
        new(0x1001, 1, GeneralBattleEngineKind.Exploration, 5, 501);

    private static GeneralBattleToken DisToken() =>
        new(0x2002, 2, GeneralBattleEngineKind.Disaster, 4, 401);

    private static GeneralSlFrameInput Frame(
        float dt,
        string scene,
        bool isInBattleScene = false,
        bool isBattleReady = false,
        bool isResultScene = false,
        bool isRetryButtonReady = false,
        bool isRetryBlocked = false,
        string retryBlockedReason = "",
        bool isInOutgameHub = false,
        bool isSlEnabled = true,
        bool isTokenAuthorized = true,
        bool isGlobalGuardHandling = false) =>
        new(
            UnscaledDeltaTime: dt,
            ActiveSceneName: scene,
            IsInBattleScene: isInBattleScene,
            IsBattleReady: isBattleReady,
            IsResultScene: isResultScene,
            IsRetryButtonReady: isRetryButtonReady,
            IsRetryBlocked: isRetryBlocked,
            RetryBlockedReason: retryBlockedReason,
            IsInOutgameHub: isInOutgameHub,
            IsSlEnabled: isSlEnabled,
            IsTokenAuthorized: isTokenAuthorized,
            IsGlobalGuardHandling: isGlobalGuardHandling);

    [Fact]
    public void ExplorationFullFlow_FreezesWhileLoading_Defeats_ThenClicksRetryOnce()
    {
        var coordinator = new GeneralSlCoordinator
        {
            ReadySettleSeconds = 0.5f,
            BattleTimeoutSeconds = 30f,
            RetrySettleSeconds = 1.2f,
            RetryTimeoutSeconds = 40f
        };

        coordinator.ArmReroll(ExpToken(), "未命中");
        Assert.Equal(GeneralSlState.WaitingForBattleScene, coordinator.State);

        // Still outside battle scene
        GeneralSlFrameOutput o1 = coordinator.Tick(Frame(0.1f, "IdleExploration", isInOutgameHub: true));
        Assert.Equal(GeneralSlStepCommand.None, o1.Command);
        Assert.False(o1.ShouldFreezeCombatTime);

        // Entered ExplorationBattle, not ready yet -> freeze
        GeneralSlFrameOutput o2 = coordinator.Tick(Frame(0.016f, "ExplorationBattle", isInBattleScene: true, isBattleReady: false));
        Assert.Equal(GeneralSlState.WaitingForBattleReady, coordinator.State);
        Assert.Equal(GeneralSlStepCommand.None, o2.Command);
        Assert.True(o2.ShouldFreezeCombatTime);

        // Ready, buffer not elapsed yet -> stay frozen
        GeneralSlFrameOutput o3 = coordinator.Tick(Frame(0.3f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.None, o3.Command);
        Assert.True(o3.ShouldFreezeCombatTime);

        // Ready, buffer elapsed -> unfreeze, execute defeat, enter WaitingForRetry
        GeneralSlFrameOutput o4 = coordinator.Tick(Frame(0.3f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.ExecuteDefeat, o4.Command);
        Assert.Equal(GeneralBattleEngineKind.Exploration, o4.Engine);
        Assert.False(o4.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);

        // Waiting for result screen; old stage is already terminated (isTokenAuthorized = false) -> MUST keep waiting
        GeneralSlFrameOutput o5 = coordinator.Tick(Frame(0.5f, "ExplorationBattle", isInBattleScene: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.None, o5.Command);
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);

        // Result screen arrived with retry button clickable; settle timer starts
        GeneralSlFrameOutput o6 = coordinator.Tick(Frame(0.1f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.None, o6.Command);

        GeneralSlFrameOutput o7 = coordinator.Tick(Frame(0.8f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.None, o7.Command);

        // Settle elapsed -> emit single ExecuteClickRetry and reset to Idle
        GeneralSlFrameOutput o8 = coordinator.Tick(Frame(0.5f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.ExecuteClickRetry, o8.Command);
        Assert.Equal(GeneralBattleEngineKind.Exploration, o8.Engine);
        Assert.False(o8.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.Idle, coordinator.State);
    }

    [Fact]
    public void DisasterFullFlow_NeverFreezesCombatTime()
    {
        var coordinator = new GeneralSlCoordinator
        {
            ReadySettleSeconds = 0.4f,
            RetrySettleSeconds = 0.5f
        };

        coordinator.ArmReroll(DisToken(), "未命中");

        GeneralSlFrameOutput o1 = coordinator.Tick(Frame(0.016f, "DisasterBattle", isInBattleScene: true, isBattleReady: false));
        Assert.Equal(GeneralSlState.WaitingForBattleReady, coordinator.State);
        Assert.False(o1.ShouldFreezeCombatTime);

        GeneralSlFrameOutput o2 = coordinator.Tick(Frame(0.2f, "DisasterBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.None, o2.Command);
        Assert.False(o2.ShouldFreezeCombatTime);

        GeneralSlFrameOutput o3 = coordinator.Tick(Frame(0.3f, "DisasterBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.ExecuteDefeat, o3.Command);
        Assert.Equal(GeneralBattleEngineKind.Disaster, o3.Engine);
        Assert.False(o3.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);

        GeneralSlFrameOutput o4 = coordinator.Tick(Frame(0.1f, "DisasterResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.None, o4.Command);

        GeneralSlFrameOutput o5 = coordinator.Tick(Frame(0.6f, "DisasterResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.ExecuteClickRetry, o5.Command);
        Assert.Equal(GeneralBattleEngineKind.Disaster, o5.Engine);
        Assert.Equal(GeneralSlState.Idle, coordinator.State);
    }

    [Fact]
    public void ZeroSettleBuffers_DefeatAndRetryImmediatelyWhenReady()
    {
        var coordinator = new GeneralSlCoordinator
        {
            ReadySettleSeconds = 0f,
            RetrySettleSeconds = 0f
        };

        coordinator.ArmReroll(ExpToken(), "未命中");

        GeneralSlFrameOutput defeat = coordinator.Tick(Frame(0.016f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.ExecuteDefeat, defeat.Command);
        Assert.False(defeat.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);

        GeneralSlFrameOutput retry = coordinator.Tick(Frame(0.016f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.ExecuteClickRetry, retry.Command);
        Assert.Equal(GeneralSlState.Idle, coordinator.State);
    }

    [Fact]
    public void AbortConditions_DisableTokenSceneLeaveTimeoutHubAndRetryBlocked()
    {
        // Disable in WaitingForBattleReady unfreezes and aborts.
        var c1 = new GeneralSlCoordinator();
        c1.ArmReroll(ExpToken(), "r");
        Assert.True(c1.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: false)).ShouldFreezeCombatTime);
        GeneralSlFrameOutput disabledBattle = c1.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true, isSlEnabled: false));
        Assert.Equal(GeneralSlStepCommand.None, disabledBattle.Command);
        Assert.False(disabledBattle.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.Idle, c1.State);

        // Disable in WaitingForRetry aborts.
        var c2 = new GeneralSlCoordinator { ReadySettleSeconds = 0f };
        c2.ArmReroll(ExpToken(), "r");
        c2.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlState.WaitingForRetry, c2.State);
        Assert.Equal(GeneralSlStepCommand.None, c2.Tick(Frame(0.1f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isSlEnabled: false, isTokenAuthorized: false)).Command);
        Assert.Equal(GeneralSlState.Idle, c2.State);

        // Token invalidation in battle phase aborts.
        var c3 = new GeneralSlCoordinator();
        c3.ArmReroll(ExpToken(), "r");
        Assert.Equal(GeneralSlStepCommand.None, c3.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true, isTokenAuthorized: false)).Command);
        Assert.Equal(GeneralSlState.Idle, c3.State);

        // Leaving battle scene unexpectedly while WaitingForBattleReady aborts.
        var c4 = new GeneralSlCoordinator();
        c4.ArmReroll(ExpToken(), "r");
        c4.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: false));
        GeneralSlFrameOutput left = c4.Tick(Frame(0.1f, "Home", isInOutgameHub: true));
        Assert.Equal(GeneralSlStepCommand.None, left.Command);
        Assert.False(left.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.Idle, c4.State);

        // Battle wait timeout.
        var c5 = new GeneralSlCoordinator { BattleTimeoutSeconds = 5f };
        c5.ArmReroll(ExpToken(), "r");
        Assert.Equal(GeneralSlStepCommand.None, c5.Tick(Frame(6f, "IdleExploration", isInOutgameHub: true)).Command);
        Assert.Equal(GeneralSlState.Idle, c5.State);

        // Retry wait timeout.
        var c6 = new GeneralSlCoordinator { ReadySettleSeconds = 0f, RetryTimeoutSeconds = 5f };
        c6.ArmReroll(ExpToken(), "r");
        c6.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.None, c6.Tick(Frame(6f, "ExplorationBattle", isInBattleScene: true, isTokenAuthorized: false)).Command);
        Assert.Equal(GeneralSlState.Idle, c6.State);

        // Entering outgame hub during WaitingForRetry aborts.
        var c7 = new GeneralSlCoordinator { ReadySettleSeconds = 0f };
        c7.ArmReroll(ExpToken(), "r");
        c7.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlStepCommand.None, c7.Tick(Frame(0.1f, "Home", isInOutgameHub: true, isTokenAuthorized: false)).Command);
        Assert.Equal(GeneralSlState.Idle, c7.State);

        // Retry blocked (win / insufficient stamina / purchase popup / hidden button) aborts.
        var c8 = new GeneralSlCoordinator { ReadySettleSeconds = 0f };
        c8.ArmReroll(ExpToken(), "r");
        c8.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        GeneralSlFrameOutput blocked = c8.Tick(Frame(0.1f, "ExplorationResult", isResultScene: true, isRetryBlocked: true, retryBlockedReason: "体力不足", isTokenAuthorized: false));
        Assert.Equal(GeneralSlStepCommand.None, blocked.Command);
        Assert.Equal(GeneralSlState.Idle, c8.State);
        Assert.Contains("体力不足", blocked.StatusMessage);
    }

    [Fact]
    public void RetrySettleTimerResetsWhenRetryButtonTemporarilyUnavailable()
    {
        var coordinator = new GeneralSlCoordinator
        {
            ReadySettleSeconds = 0f,
            RetrySettleSeconds = 1.0f
        };

        coordinator.ArmReroll(ExpToken(), "r");
        coordinator.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));

        // Button ready for 0.6s
        Assert.Equal(GeneralSlStepCommand.None, coordinator.Tick(Frame(0.6f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false)).Command);
        // Temporary popup hides/disables button -> timer resets
        Assert.Equal(GeneralSlStepCommand.None, coordinator.Tick(Frame(0.2f, "ExplorationResult", isResultScene: true, isRetryButtonReady: false, isTokenAuthorized: false)).Command);
        // Ready again for 0.6s -> not yet elapsed
        Assert.Equal(GeneralSlStepCommand.None, coordinator.Tick(Frame(0.6f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false)).Command);
        // Another 0.5s -> now elapsed
        Assert.Equal(GeneralSlStepCommand.ExecuteClickRetry, coordinator.Tick(Frame(0.5f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false)).Command);
    }

    [Fact]
    public void GlobalGuardHandling_PausesAllTimersAndPreservesState()
    {
        var coordinator = new GeneralSlCoordinator
        {
            ReadySettleSeconds = 0.2f,
            BattleTimeoutSeconds = 5f,
            RetrySettleSeconds = 0.2f,
            RetryTimeoutSeconds = 5f
        };

        coordinator.ArmReroll(ExpToken(), "r");

        // WaitingForBattleScene guarded past timeout.
        var g1 = coordinator.Tick(Frame(10f, "IdleExploration", isInOutgameHub: true, isGlobalGuardHandling: true));
        Assert.Equal(GeneralSlStepCommand.None, g1.Command);
        Assert.False(g1.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.WaitingForBattleScene, coordinator.State);

        // WaitingForBattleReady guarded past timeout.
        coordinator.Tick(Frame(0.1f, "ExplorationBattle", isInBattleScene: true, isBattleReady: false));
        Assert.Equal(GeneralSlState.WaitingForBattleReady, coordinator.State);
        var g2 = coordinator.Tick(Frame(10f, "ExplorationBattle", isInBattleScene: true, isBattleReady: false, isGlobalGuardHandling: true));
        Assert.Equal(GeneralSlStepCommand.None, g2.Command);
        Assert.False(g2.ShouldFreezeCombatTime);
        Assert.Equal(GeneralSlState.WaitingForBattleReady, coordinator.State);

        // Advance to WaitingForRetry, guard past RetryTimeoutSeconds.
        coordinator.Tick(Frame(0.3f, "ExplorationBattle", isInBattleScene: true, isBattleReady: true));
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);
        var g3 = coordinator.Tick(Frame(10f, "ExplorationResult", isResultScene: true, isRetryButtonReady: false, isTokenAuthorized: false, isGlobalGuardHandling: true));
        Assert.Equal(GeneralSlStepCommand.None, g3.Command);
        Assert.Equal(GeneralSlState.WaitingForRetry, coordinator.State);

        // Resume and click retry.
        Assert.Equal(GeneralSlStepCommand.ExecuteClickRetry, coordinator.Tick(Frame(0.3f, "ExplorationResult", isResultScene: true, isRetryButtonReady: true, isTokenAuthorized: false)).Command);
    }
}
