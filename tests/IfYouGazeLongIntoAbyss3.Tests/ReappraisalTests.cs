using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests;

public class ReappraisalTests
{
    private readonly WashPlan plan = new("side#1", new[] { 111, 161 }, 2, 3, 1);
    private readonly WashItem item = new("side#1", "候选", "枪", 5, "攻击", 994, 3,
        new[] { "防御" }, new[] { new Choice(111, "攻击", "常驻", new[]{1,2,3}), new Choice(161,"攻击","暴击",new[]{1,2,3}) });
    private readonly Roll hit = new(161, 2, "暴击后攻击", "A");
    private readonly WashSession run = new();
    private WashFrame Frame(Screen screen, int tickets, Roll? roll = null, int epoch = 1)
        => new(screen, tickets, 1, tickets, tickets-1, new WashReceipt(epoch, roll?.Fingerprint ?? ""), roll);
    private WashAction Step(WashFrame frame) => run.Tick(frame, 1);
    private void Draw(WashPlan? custom = null, int tickets = 5)
    {
        Assert.Null(run.Start(custom ?? plan, item, tickets, 1));
        Assert.Equal(WashAction.Open, Step(Frame(Screen.Detail, tickets, epoch:0)));
        Assert.Equal(WashAction.Draw, Step(Frame(Screen.Ticket, tickets, epoch:0)));
    }

    [Fact]
    public void DebitedResultWaitsForMatchingPoolUpdateAndStableView()
    {
        Draw();
        var frame = Frame(Screen.Result, 4, hit);
        Assert.Equal(WashAction.None, Step(frame with { Receipt = null }));
        Assert.Equal(WashAction.None, Step(frame with { Receipt = new WashReceipt(1, "other") }));
        Assert.Empty(run.History);
        Assert.True(run.Active);
        Assert.Equal(WashAction.None, run.Tick(frame, 0.3f));
        Assert.Empty(run.History);
        Assert.Equal(WashAction.None, run.Tick(frame, 0.4f));
        Assert.True(Assert.Single(run.History).Hit);
        Assert.False(run.Active);
    }

    [Fact]
    public void FirstPoolUpdateAfterEmptyTicketCanCompleteWithoutDisplayCallback()
    {
        Assert.Null(run.Start(plan, item, 412, 1));
        Assert.Equal(WashAction.Open, Step(Frame(Screen.Detail, 412) with { Receipt = null }));
        Assert.Equal(WashAction.Draw, Step(Frame(Screen.Ticket, 412) with { Receipt = null }));
        var result = Frame(Screen.Result, 411, hit with { Quality = 1 });
        Assert.Equal(WashAction.None, Step(result with { Screen = Screen.Wait }));
        Assert.Equal(WashAction.Retry, Step(result));
        Assert.Single(run.History);
        Assert.Equal(1, run.Spent);
    }

    [Theory]
    [InlineData(Screen.Wait, 4, 1, "A", "结果界面")]
    [InlineData(Screen.Result, 5, 1, "A", "扣费")]
    [InlineData(Screen.Result, 4, 0, "A", "结果池更新")]
    [InlineData(Screen.Result, 4, 1, "B", "不一致")]
    public void ResultTimeoutExplainsUnverifiedStateWithoutClicking(Screen screen, int tickets,
        int epoch, string fingerprint, string reason)
    {
        Draw();
        var frame = Frame(screen, tickets, hit) with { Receipt = new WashReceipt(epoch, fingerprint) };
        Assert.Equal(WashAction.None, Step(frame));
        Assert.Equal(WashAction.None, run.Tick(frame, 25f));
        Assert.False(run.Active);
        Assert.Contains(reason, run.Message);
        Assert.Empty(run.History);
    }

    [Fact]
    public void ReceiptMatchesAllEffectsRegardlessOfOrderButNotAnotherEquipmentOrSlot()
    {
        var a = new WashEffect(70, 10, 20, 30, 161, 40, 50, 2);
        var b = a with { Ability = 41, Effect = 51 };
        var expected = WashEffect.Fingerprint(new[] { a, b });
        Assert.Equal(expected, WashEffect.Fingerprint(new[] { b, a }));
        Assert.NotEqual(expected, WashEffect.Fingerprint(new[] { a }));
        Assert.NotEqual(expected, WashEffect.Fingerprint(new[] { a, b with { EquipmentId = 11 } }));
        Assert.NotEqual(expected, WashEffect.Fingerprint(new[] { a, b with { GroupRow = 21 } }));
        Assert.NotEqual(expected, WashEffect.Fingerprint(new[] { a, b with { Level = 3 } }));
    }

    [Fact]
    public void OnlyMatchesSelectedIdAndMinimumQuality()
    {
        Draw();
        Assert.Equal(WashAction.Retry, Step(Frame(Screen.Result,4,hit with { Quality=1 })));
        Assert.Equal(WashAction.Draw, Step(Frame(Screen.Ticket,4,hit with { Quality=1 })));
        Assert.Equal(WashAction.Retry, Step(Frame(Screen.Result,3,hit with { No=121 },2)));
        Assert.Equal(WashAction.Draw, Step(Frame(Screen.Ticket,3,hit with { No=121 },2)));
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result,2,hit,3)));
        Assert.False(run.Active);
        Assert.Equal(3,run.History.Count);
        Assert.Equal(3,run.Spent);
        Assert.Contains("命中",run.Message);
    }

    [Fact]
    public void HitLeavesConfirmationToPlayer()
    {
        Draw();
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result, 4, hit)));
        Assert.False(run.Active);
        Assert.Contains("游戏中确认", run.Message);
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result, 4, hit)));
        Assert.Single(run.History);
    }

    [Theory]
    [InlineData(1,0)]
    [InlineData(4,4)]
    public void LeavesLastResultWhenBudgetExhausted(int limit,int reserve)
    {
        Draw(plan with { MaxAttempts=limit, Reserve=reserve });
        Assert.Equal(WashAction.None,Step(Frame(Screen.Result,4,hit with { Quality=1 })));
        Assert.False(run.Active);
    }

    [Fact]
    public void NoSecondClickOnPreviousFrameOrStaleResult()
    {
        Draw();
        Assert.Equal(WashAction.None,Step(Frame(Screen.Ticket,5)));
        Assert.Equal(WashAction.None,Step(Frame(Screen.Result,5,hit)));
        Assert.Equal(WashAction.Retry,Step(Frame(Screen.Result,4,hit with { Quality=1 })));
        Assert.Equal(WashAction.Draw,Step(Frame(Screen.Ticket,4,hit with { Quality=1 })));
        Assert.Equal(WashAction.None,Step(Frame(Screen.Result,3,hit,1)));
        Assert.Single(run.History);
        run.Tick(Frame(Screen.Wait,3),30);
        Assert.False(run.Active);
    }

    [Fact]
    public void InvalidRequestOrInconsistentTicketPreviewDoesNotAuthorizeDraw()
    {
        foreach(var bad in new[]{plan with {Key="stale"}, plan with {Targets=new[]{999}}, plan with {MinQuality=4},
            plan with {Reserve=5}, plan with {MaxAttempts=0}, plan with {Targets=Array.Empty<int>()}})
            Assert.NotNull(run.Start(bad,item,5,1));
        Assert.Null(run.Start(plan,item,5,1));
        Step(Frame(Screen.Detail,5));
        Assert.Equal(WashAction.None,Step(Frame(Screen.Ticket,5) with { After=3 }));
        Assert.False(run.Active);
    }

    [Fact]
    public void ExplicitStopAndWrongDebitCannotContinue()
    {
        Draw();
        run.Stop("手动停止");
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result,4,hit)));
        Draw();
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result,3,hit)));
        Assert.False(run.Active);
        Assert.Empty(run.History);
    }

    [Fact]
    public void SameResultTwiceRequiresTwoReceiptsAndConsumesTwoAttempts()
    {
        var miss = hit with { Quality=1 };
        Draw(plan with {MaxAttempts=2});
        Assert.Equal(WashAction.Retry, Step(Frame(Screen.Result,4,miss)));
        Assert.Equal(WashAction.Draw, Step(Frame(Screen.Ticket,4,miss)));
        Assert.Equal(WashAction.None, Step(Frame(Screen.Result,3,miss,2)));
        Assert.False(run.Active);
        Assert.Equal(2,run.History.Count);
        Assert.Equal(2,run.Spent);
    }

    [Fact]
    public void ForeignPopupOrStopPreventsAnyFurtherInput()
    {
        Draw();
        Assert.Equal(WashAction.None,Step(Frame(Screen.Unsafe,4)));
        Assert.False(run.Active);
        Assert.Equal(WashAction.None,Step(Frame(Screen.Result,4,hit)));
    }

    [Fact]
    public void GuardWaitPausesPhaseTimeoutClearsStabilityAndRecoversCleanly()
    {
        Draw();
        // Approach the normal 25s phase timeout before the network popup arrives.
        Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Wait, 5), 20f));
        Assert.Equal(WashAction.None, run.PauseForGuard("异常恢复: 自动重试通信 (1/5)", 15f));
        Assert.True(run.Active);
        Assert.Equal("异常恢复: 自动重试通信 (1/5)", run.Message);

        // After recovery, the retried phase gets a fresh 25s budget and restores the phase message.
        Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Result, 4, hit), 0.3f));
        Assert.Equal("等待本次鉴定结果", run.Message);
        Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Result, 4, hit), 0.4f));
        Assert.False(run.Active);
        Assert.Single(run.History);
        Assert.True(run.History[0].Hit);
    }

    [Fact]
    public void GuardWaitStillRequiresFreshStabilityWindowAfterPopupClears()
    {
        Assert.Null(run.Start(plan, item, 5, 1));
        Assert.Equal(WashAction.Open, Step(Frame(Screen.Detail, 5, epoch: 0)));
        Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Ticket, 5, epoch: 0), 0.5f));
        Assert.Equal(WashAction.None, run.PauseForGuard("通信异常重试冷却中(1/5)...", 2f));
        // Previously accumulated 0.5s stability must be cleared after popup recovery.
        Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Ticket, 5, epoch: 0), 0.3f));
        Assert.Equal(WashAction.Draw, run.Tick(Frame(Screen.Ticket, 5, epoch: 0), 0.4f));
    }

    [Fact]
    public void RepeatedGuardWaitsCannotHangPhaseForever()
    {
        Draw();
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(WashAction.None, run.PauseForGuard("异常恢复: 自动重试通信", 25f));
            Assert.Equal(WashAction.None, run.Tick(Frame(Screen.Wait, 5), 5f));
        }

        Assert.Equal(WashAction.None, run.PauseForGuard("异常恢复: 自动重试通信", 1f));
        Assert.False(run.Active);
        Assert.Contains("超时", run.Message);
    }

    [Fact]
    public void PauseForGuardIsNoOpWhenInactive()
    {
        Assert.Equal(WashAction.None, run.PauseForGuard("ignored", 500f));
        Assert.False(run.Active);
        Assert.Equal("", run.Message);
    }
}
