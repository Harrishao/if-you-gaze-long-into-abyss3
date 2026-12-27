using IfYouGazeLongIntoAbyss3.Diagnostics;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Diagnostics;

public class SettlementTimelineTests
{
    private static readonly SettlementFrame Waiting = new("ExplorarionNetherResult", 3, 1, 0, 0, false, false, 1f);

    [Fact]
    public void Floor110_ReportsLostRetryOnceEvenWhenPopupNeverReachedUpdate()
    {
        var trace = new SettlementTimeline();
        trace.OnTimeout();
        Assert.Equal(SettlementEvent.Changed, trace.Observe(Waiting, 0));
        Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 14.9f));
        Assert.Equal(SettlementEvent.Stalled, trace.Observe(Waiting, 0.2f));
        Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 60));
    }

    [Fact]
    public void HealthyTransitionOrOtherSceneDoesNotReportTimeout()
    {
        var trace = new SettlementTimeline();
        trace.Observe(Waiting, 0);
        Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 60));
        trace.OnTimeout();
        trace.Observe(Waiting with { Scene = "Home" }, 1);
        trace.Observe(Waiting, 0);
        Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 60));
    }

    [Fact]
    public void PopupOrLoadingInterruptsWaitAndRecoveryClearsTimeout()
    {
        var trace = new SettlementTimeline();
        trace.OnTimeout();
        trace.Observe(Waiting, 0);
        trace.Observe(Waiting, 14);
        foreach (var state in new[]{ Waiting with { ErrorVisible = true }, Waiting with { Loading = 1 } })
        {
            Assert.Equal(SettlementEvent.Changed, trace.Observe(state, 20));
            Assert.Equal(SettlementEvent.Changed, trace.Observe(Waiting, 1));
            Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 14));
        }
        trace.Observe(Waiting with { TransitionCount = 0 }, 1);
        trace.Observe(Waiting, 1);
        Assert.Equal(SettlementEvent.None, trace.Observe(Waiting, 20));
    }

    [Fact]
    public void MissingTransitionDataCannotEstablishAStall()
    {
        var trace = new SettlementTimeline();
        trace.OnTimeout();
        var unknown = Waiting with { TransitionCount = -1, TransitionId = -1 };
        trace.Observe(unknown, 0);
        Assert.Equal(SettlementEvent.None, trace.Observe(unknown, 60));
        trace.Observe(Waiting, 1);
        Assert.Equal(SettlementEvent.Stalled, trace.Observe(Waiting, 15));
    }

    [Fact]
    public void AnotherTimeoutStartsAnotherWindowInCorrectlySpelledScene()
    {
        var trace = new SettlementTimeline();
        var result = Waiting with { Scene = "ExplorationNetherResult" };
        trace.Observe(result, 1);
        trace.OnTimeout();
        Assert.Equal(SettlementEvent.None, trace.Observe(result, 12));
        trace.OnTimeout();
        Assert.Equal(SettlementEvent.None, trace.Observe(result, 4));
        Assert.Equal(SettlementEvent.Stalled, trace.Observe(result, 11));
    }
}
