using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class PopupRecoveryControllerTests
{
    // ui-dumps_0008.log: the system message covers an unrelated, still active equipment selector.
    private static readonly RecoveryPopup Timeout = new(
        RecoveryPopupKind.SystemMessage,
        ButtonReady: true,
        Body: "通信がタイムアウトしました。\n通信環境の良いところで再度お試しください。",
        ConfirmText: "リトライ");

    private static readonly RecoveryPopup Offer = new(RecoveryPopupKind.Recommendation, ButtonReady: true);

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(TaskFlowKind.RewardClaim, false, false)]
    [InlineData(TaskFlowKind.DailyRoutine, false, true)]
    [InlineData(null, true, true)]
    [InlineData(TaskFlowKind.DailyRoutine, true, true)]
    public void OnlyMonitorsDailyOrActiveNavigation(TaskFlowKind? flow, bool navigating, bool expected)
    {
        Assert.Equal(expected, PopupRecoveryController.ShouldMonitor(flow, navigating));
    }

    [Fact]
    public void Recommendation_WaitsForItsCloseButton_AndDoesNotPassThroughDuringCooldownOrClosing()
    {
        var controller = new PopupRecoveryController();
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer with { ButtonReady = false }, 1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer with { InputBlocked = true }, 1f));
        Assert.Equal(RecoveryDecision.CloseRecommendation, controller.Tick(Offer, 1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer, 0.2f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer with { IsClosing = true }, 1f));
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 1f));
        Assert.Null(controller.StatusMessage);
    }

    [Theory]
    [InlineData("通信がタイムアウトしました。\n通信環境の良いところで再度お試しください。", "リトライ")]
    [InlineData("通信エラーが発生しました。", "重试")]
    [InlineData("网络连接超时，请稍后再试。", " リトライ ")]
    [InlineData("通信超时", "重试")]
    public void NetworkError_RequiresKnownBodyAndExplicitRetry(string body, string label)
    {
        var controller = new PopupRecoveryController();
        var popup = Timeout with { Body = body, ConfirmText = label };
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(popup, 0.01f));
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(popup, 0.7f));
    }

    [Theory]
    [InlineData("認証に失敗しました。", "リトライ", false)]
    [InlineData("战斗失败，是否再次挑战？", "重试", false)]
    [InlineData("通信がタイムアウトしました。", "タイトルへ", false)]
    [InlineData("通信がタイムアウトしました。", "OK", false)]
    [InlineData("通信がタイムアウトしました。", "リトライ", true)]
    [InlineData("通信超时", "付费重试", false)]
    public void OtherMessages_AreLeftToTheExistingUnknownPopupGuard(string body, string label, bool hasAlternative)
    {
        var controller = new PopupRecoveryController();
        var popup = Timeout with { Body = body, ConfirmText = label, HasOtherAction = hasAlternative };
        controller.Tick(popup, 0.01f);
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(popup, 1f));
    }

    [Fact]
    public void NetworkError_WaitsForLabelsButtonAndClosingAnimations_ThenForRequestToFinish()
    {
        var controller = new PopupRecoveryController();
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Timeout with { Body = null, ConfirmText = null }, 0.1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Timeout with { ButtonReady = false }, 1f));
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 0.1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Timeout with { IsClosing = true }, 0.1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(default, 0.1f));
        var loading = new RecoveryPopup(RecoveryPopupKind.None, InputBlocked: true);
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(loading, 12f));
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 1f));
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(loading, 1f));
    }

    [Fact]
    public void RecognizedTimeout_HoldsTheFrameEvenWhenTheRetryLabelIsNotVisibleYet()
    {
        var controller = new PopupRecoveryController();
        var pending = Timeout with { ButtonReady = false, ConfirmText = null };
        controller.Tick(pending, 0.01f);
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(pending, 3f));
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 0.1f));
    }

    [Fact]
    public void NetworkError_ReturningAfterBriefRecovery_KeepsItsAttemptCount()
    {
        var controller = new PopupRecoveryController();
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            controller.Tick(Timeout, 0.01f);
            Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 1f));
            Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 10f));
        }
        controller.Tick(Timeout, 0.01f);
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(Timeout, 1f));
    }

    [Fact]
    public void RecreatedNetworkError_BacksOffAcrossLoading_AndStopsAfterThreeAttempts()
    {
        var controller = new PopupRecoveryController();
        controller.Tick(Timeout, 0.01f);
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Timeout, 0.8f));
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 1.3f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(default, 0.1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Timeout, 2.1f));
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 2f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(new(RecoveryPopupKind.None, InputBlocked: true), 35f));
        controller.Tick(Timeout, 0.01f);
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(Timeout, 10f));
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(Timeout, 40f));
        Assert.Contains("手动", controller.StatusMessage);

        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 1f));
        controller.Tick(default, 31f);
        controller.Tick(Timeout, 0.01f);
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 1f));
    }

    [Fact]
    public void StuckOffer_StopsClickingAndResetClearsThePreviousRun()
    {
        var controller = new PopupRecoveryController();
        controller.Tick(Offer, 0.01f);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(RecoveryDecision.CloseRecommendation, controller.Tick(Offer, 1f));
        }
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(Offer, 2f));
        controller.Reset();
        Assert.Null(controller.StatusMessage);
        controller.Tick(Offer, 0.01f);
        Assert.Equal(RecoveryDecision.CloseRecommendation, controller.Tick(Offer, 1f));
    }

    [Fact]
    public void StackedPopups_DoNotShareClickTargets_AndRespectConfiguredCooldown()
    {
        var controller = new PopupRecoveryController();
        controller.Tick(Timeout, 0.01f);
        Assert.Equal(RecoveryDecision.RetryNetwork, controller.Tick(Timeout, 1f, cooldownSeconds: 2f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer, 0.01f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(Offer, 1f));
        Assert.Equal(RecoveryDecision.CloseRecommendation, controller.Tick(Offer, 1f));
    }

    [Theory]
    [InlineData(RecoveryDecision.RetryNetwork)]
    [InlineData(RecoveryDecision.CloseRecommendation)]
    public void FailedTopHit_DoesNotConsumeClickBudgetOrSpinEveryFrame(RecoveryDecision expected)
    {
        var controller = new PopupRecoveryController();
        RecoveryPopup popup = expected == RecoveryDecision.RetryNetwork ? Timeout : Offer;
        controller.Tick(popup, 0.01f);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(expected, controller.Tick(popup, 1f));
            controller.NotifyClickSkipped(expected);
            Assert.Equal(RecoveryDecision.Wait, controller.Tick(popup, 0.1f));
        }
        Assert.Equal(expected, controller.Tick(popup, 1f));
        Assert.Contains("1/3", controller.StatusMessage);
    }

    [Fact]
    public void UnavailableButton_ShowsManualPromptAfterTimeout_ThenResumesOnDismissal()
    {
        var controller = new PopupRecoveryController();
        var disabled = Offer with { ButtonReady = false };
        controller.Tick(disabled, 0.01f);
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(disabled, 21f));
        Assert.Equal(RecoveryDecision.WaitForUser, controller.Tick(Offer, 1f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(default, 0.01f));
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 1f));
    }

    [Fact]
    public void BriefGapAfterClosing_DoesNotResumeUnderlyingFlowBeforeLoadingMaskAppears()
    {
        var controller = new PopupRecoveryController();
        controller.Tick(Timeout, 0.01f);
        controller.Tick(Timeout, 1f);
        controller.Tick(Timeout with { IsClosing = true }, 1f);
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(default, 0.05f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(new(RecoveryPopupKind.None, InputBlocked: true), 5f));
        Assert.Equal(RecoveryDecision.Wait, controller.Tick(default, 0.2f));
        Assert.Equal(RecoveryDecision.Proceed, controller.Tick(default, 0.5f));
    }
}
