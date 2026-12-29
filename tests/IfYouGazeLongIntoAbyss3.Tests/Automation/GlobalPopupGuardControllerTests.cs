using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class GlobalPopupGuardControllerTests
{
    private static GlobalPopupGuardContext ActiveDaily() =>
        new(AutoDismissPopupsEnabled: false, DailyRoutineRunning: true);

    private static GlobalPopupGuardContext IdleAuto() =>
        new(AutoDismissPopupsEnabled: true);

    [Fact]
    public void BossSettlement_ClosingRetryPopupBlocksWithoutClicking()
    {
        var guard = new GlobalPopupGuardController();
        var context = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, AbyssSlActive: true);
        var closing = new GlobalPopupSnapshot(
            RawSceneName: "ExplorarionNetherResult", IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup, TypeName: "Project.ErrorPopup",
            IsClosing: true, ConfirmButtonClickable: true,
            ErrorMetadata: new ErrorPopupHookMetadata(
                ErrorPopupOriginKind.ClientTimeoutRetryOnly, ErrorCodeCategory.RetryableTransient,
                -101, true, null, "通信がタイムアウトしました。"));

        for (int i = 0; i < 16; i++)
        {
            var result = guard.Tick(closing, context, 0.016f);
            Assert.True(result.InterceptFrame);
            Assert.Equal(GlobalPopupActionKind.None, result.Action);
        }

        var gone = guard.Tick(new GlobalPopupSnapshot(
            RawSceneName: closing.RawSceneName, IsInputBlocked: true), context, 0.016f);
        Assert.False(gone.InterceptFrame);
        Assert.Equal(0, guard.RetriedCount);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry,
            guard.Tick(closing with { IsClosing = false }, context, 0.016f).Action);
    }

    [Theory]
    [InlineData("リトライ", GlobalPopupActionKind.ClickErrorPopupRetry, false)]
    [InlineData("重试", GlobalPopupActionKind.ClickErrorPopupRetry, false)]
    [InlineData("タイトルへ", GlobalPopupActionKind.None, true)]
    [InlineData("", GlobalPopupActionKind.None, true)]
    public void BossSettlement_NoAsyncOrigin_RequiresRecognizedRetryButton(
        string label, GlobalPopupActionKind action, bool paused)
    {
        var guard = new GlobalPopupGuardController();
        var context = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, AbyssSlActive: true);
        var snapshot = new GlobalPopupSnapshot(
            RawSceneName: "ExplorarionNetherResult", IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup, TypeName: "Project.ErrorPopup",
            ConfirmButtonText: label, ConfirmButtonClickable: true,
            HookedOriginalBody: "通信がタイムアウトしました。",
            ErrorMetadata: new ErrorPopupHookMetadata(ErrorPopupOriginKind.Unknown,
                ErrorCodeCategory.None, 0, false, null, "通信がタイムアウトしました。"));

        var decision = guard.Tick(snapshot, context, 0.016f);
        Assert.Equal(action, decision.Action);
        Assert.Equal(paused, decision.TriggerHardPause);
    }

    [Fact]
    public void RetrySystemError_BypassesInputBlocked_UsesBackoff_AndEscalatesAfterMaxRetries()
    {
        var guard = new GlobalPopupGuardController { MaxErrorRetries = 5 };
        var ctx = ActiveDaily();
        var error = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup,
            TypeName: "Project.ErrorPopup",
            IsSystemUiLayer: true,
            LiveTitle: "System Message",
            LiveBody: "通信がタイムアウトしました。",
            ConfirmButtonText: "リトライ",
            ConfirmButtonClickable: true,
            CancelButtonClickable: false,
            ErrorMetadata: new ErrorPopupHookMetadata(
                ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                ErrorCodeCategory.RetryableTransient,
                0,
                true,
                "System Message",
                "通信がタイムアウトしました。"));

        // #1 clicks immediately despite IsInputBlocked=true.
        var d1 = guard.Tick(error, ctx, 0.016f);
        Assert.True(d1.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d1.Action);
        Assert.Equal(1, guard.RetriedCount);

        // Cooldown is 1.5s after 1st retry.
        Assert.Equal(GlobalPopupActionKind.None, guard.Tick(error, ctx, 1.0f).Action);
        var d2 = guard.Tick(error, ctx, 0.6f);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d2.Action);
        Assert.Equal(2, guard.RetriedCount);

        // Cooldown is 2.5s after 2nd retry.
        Assert.Equal(GlobalPopupActionKind.None, guard.Tick(error, ctx, 2.0f).Action);
        var d3 = guard.Tick(error, ctx, 0.6f);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d3.Action);

        // Cooldown is 4.0s after 3rd retry.
        Assert.Equal(GlobalPopupActionKind.None, guard.Tick(error, ctx, 3.5f).Action);
        var d4 = guard.Tick(error, ctx, 0.6f);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d4.Action);

        // Cooldown is 4.0s after 4th retry.
        var d5 = guard.Tick(error, ctx, 4.1f);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d5.Action);
        Assert.Equal(5, guard.RetriedCount);

        // Exceeding MaxErrorRetries escalates to HardPause (fires TriggerHardPause once).
        var exhaust1 = guard.Tick(error, ctx, 4.1f);
        Assert.True(exhaust1.InterceptFrame);
        Assert.True(exhaust1.TriggerHardPause);
        Assert.Equal(GlobalPopupActionKind.None, exhaust1.Action);
        Assert.Contains("上限", exhaust1.PauseReason);

        var exhaust2 = guard.Tick(error, ctx, 1.0f);
        Assert.True(exhaust2.InterceptFrame);
        Assert.False(exhaust2.TriggerHardPause);
    }

    [Fact]
    public void RecommendPack_EmitsCloseOnly_RespectsClosingAndInputBlocked()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = ActiveDaily();
        var pack = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.RecommendPack,
            TypeName: "Project.Shop.Recommend.NormalRecommendPopup",
            ConfirmButtonText: "DMM点数 1,500",
            ConfirmButtonClickable: true,
            CloseButtonClickable: true,
            IsSystemNotify: true);

        // Waits while input blocked.
        var blocked = guard.Tick(pack, ctx, 0.7f);
        Assert.True(blocked.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, blocked.Action);

        // Waits while closing.
        var closing = guard.Tick(pack with { IsInputBlocked = false, IsClosing = true }, ctx, 0.7f);
        Assert.True(closing.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, closing.Action);

        // Emits Recommend Close-Only action, never Confirm.
        var close = guard.Tick(pack with { IsInputBlocked = false }, ctx, 0.7f);
        Assert.True(close.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, close.Action);
        Assert.Equal(1, guard.DismissedCount);
    }

    [Fact]
    public void NormalPopupStuck_EscalatesToHardPauseWhenActive_OrBacksOffWhenIdle()
    {
        var activeGuard = new GlobalPopupGuardController();
        var pack = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.RecommendPack,
            TypeName: "Project.Shop.Recommend.NormalRecommendPopup",
            IsSystemNotify: true,
            CloseButtonClickable: true);

        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, activeGuard.Tick(pack, ActiveDaily(), 0.7f, 0.6f, 2).Action);
        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, activeGuard.Tick(pack, ActiveDaily(), 0.7f, 0.6f, 2).Action);
        var escalated = activeGuard.Tick(pack, ActiveDaily(), 0.7f, 0.6f, 2);
        Assert.True(escalated.InterceptFrame);
        Assert.True(escalated.TriggerHardPause);
        Assert.Equal(GlobalPopupActionKind.None, escalated.Action);

        // Idle mode backs off without halting or intercepting forever.
        var idleGuard = new GlobalPopupGuardController();
        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, idleGuard.Tick(pack, IdleAuto(), 0.7f, 0.6f, 2).Action);
        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, idleGuard.Tick(pack, IdleAuto(), 0.7f, 0.6f, 2).Action);
        var backoff = idleGuard.Tick(pack, IdleAuto(), 0.7f, 0.6f, 2);
        Assert.False(backoff.InterceptFrame);
        Assert.False(backoff.TriggerHardPause);
        Assert.True(idleGuard.IsBackingOff);
    }

    [Fact]
    public void HardPause_FiresTriggerOncePerOccurrence_AndResetsAfterPopupClears()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = ActiveDaily();
        var captcha = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.WafCaptcha,
            TypeName: "Project.WafCaptcha.WafCaptchaPopup");

        var first = guard.Tick(captcha, ctx, 0.1f);
        Assert.True(first.InterceptFrame);
        Assert.True(first.TriggerHardPause);

        var second = guard.Tick(captcha, ctx, 0.1f);
        Assert.True(second.InterceptFrame);
        Assert.False(second.TriggerHardPause);

        var cleared = guard.Tick(new GlobalPopupSnapshot(Scene: GameSceneKind.Home, Kind: GlobalPopupKind.None), ctx, 0.1f);
        Assert.False(cleared.InterceptFrame);
        Assert.False(cleared.TriggerHardPause);

        // Appearing again triggers hard pause again.
        var again = guard.Tick(captcha, ctx, 0.1f);
        Assert.True(again.TriggerHardPause);
    }

    [Fact]
    public void StartupPopups_MaintainParityOnLoginBonusAndHome()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = IdleAuto();

        var loginSkip = new GlobalPopupSnapshot(
            Scene: GameSceneKind.LoginBonus,
            Kind: GlobalPopupKind.LoginBonus,
            SkipClickable: true,
            CloseButtonClickable: true);
        Assert.Equal(GlobalPopupActionKind.ClickTopPopupLoginSkip, guard.Tick(loginSkip, ctx, 0.7f).Action);
        Assert.Equal(GlobalPopupActionKind.ClickTopPopupLoginSkip, guard.Tick(loginSkip, ctx, 0.7f).Action);
        Assert.Equal(GlobalPopupActionKind.ClickTopPopupClose, guard.Tick(loginSkip, ctx, 0.7f).Action);

        var bannerNeedsPage = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ImageBanner,
            CloseButtonClickable: false,
            PagerRightClickable: true);
        Assert.Equal(GlobalPopupActionKind.ClickTopPopupPagerRight, guard.Tick(bannerNeedsPage, ctx, 0.7f).Action);

        var expiresSoon = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ExpiresSoonLimitedItem,
            CancelButtonClickable: true);
        Assert.Equal(GlobalPopupActionKind.ClickTopPopupCancel, guard.Tick(expiresSoon, ctx, 0.7f).Action);
    }

    [Fact]
    public void ResetPauseLatch_RearmsHardPauseWithoutClearingCounters()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = ActiveDaily();

        // Increment DismissedCount first
        var pack = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.RecommendPack,
            TypeName: "Project.Shop.Recommend.NormalRecommendPopup",
            IsSystemNotify: true,
            CloseButtonClickable: true);
        Assert.Equal(GlobalPopupActionKind.ClickRecommendPopupClose, guard.Tick(pack, ctx, 0.7f).Action);
        Assert.Equal(1, guard.DismissedCount);

        // Persistent hard pause fires once, then suppresses repeats
        var captcha = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.WafCaptcha,
            TypeName: "Project.WafCaptcha.WafCaptchaPopup");
        Assert.True(guard.Tick(captcha, ctx, 0.1f).TriggerHardPause);
        Assert.False(guard.Tick(captcha, ctx, 0.1f).TriggerHardPause);

        // ResetPauseLatch re-arms TriggerHardPause while preserving counters
        guard.ResetPauseLatch();
        Assert.Equal(1, guard.DismissedCount);
        Assert.True(guard.Tick(captcha, ctx, 0.1f).TriggerHardPause);
    }

    [Fact]
    public void ReappraisalOnly_RetriesTransientErrorAndHardPausesFatalErrorOrCaptcha()
    {
        var guard = new GlobalPopupGuardController { MaxErrorRetries = 2 };
        var ctx = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, ReappraisalActive: true);

        var retryable = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Unknown,
            RawSceneName: "Party",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup,
            TypeName: "Project.ErrorPopup",
            ConfirmButtonText: "リトライ",
            ConfirmButtonClickable: true,
            ErrorMetadata: new ErrorPopupHookMetadata(
                ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                ErrorCodeCategory.RetryableTransient,
                -101,
                true,
                "System Message",
                "通信がタイムアウトしました。"));

        var d1 = guard.Tick(retryable, ctx, 0.016f);
        Assert.True(d1.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d1.Action);
        Assert.False(d1.TriggerHardPause);

        var d2 = guard.Tick(retryable, ctx, 2.0f);
        Assert.Equal(GlobalPopupActionKind.ClickErrorPopupRetry, d2.Action);

        var exhausted = guard.Tick(retryable, ctx, 3.0f);
        Assert.True(exhausted.InterceptFrame);
        Assert.True(exhausted.TriggerHardPause);
        Assert.Contains("上限", exhausted.PauseReason);

        var fatal = retryable with
        {
            ConfirmButtonText = "タイトルへ",
            ErrorMetadata = new ErrorPopupHookMetadata(
                ErrorPopupOriginKind.VoidRebootRequest,
                ErrorCodeCategory.FatalNonRetryable,
                0,
                false,
                "System Message",
                "メンテナンス中です。")
        };
        var fatalDecision = guard.Tick(fatal, ctx, 0.1f);
        Assert.True(fatalDecision.InterceptFrame);
        Assert.True(fatalDecision.TriggerHardPause);
        Assert.Equal(GlobalPopupActionKind.None, fatalDecision.Action);

        var captcha = new GlobalPopupSnapshot(
            RawSceneName: "Party",
            Kind: GlobalPopupKind.WafCaptcha,
            TypeName: "Project.WafCaptcha.WafCaptchaPopup");
        var captchaDecision = guard.Tick(captcha, ctx, 0.1f);
        Assert.True(captchaDecision.InterceptFrame);
        Assert.True(captchaDecision.TriggerHardPause);
    }

    [Theory]
    [InlineData(GlobalPopupKind.UnsafePurchaseConfirm)]
    [InlineData(GlobalPopupKind.RecommendPack)]
    [InlineData(GlobalPopupKind.RecommendInfo)]
    [InlineData(GlobalPopupKind.ConfirmButtonTwo)]
    [InlineData(GlobalPopupKind.TextNotice)]
    [InlineData(GlobalPopupKind.TextWithNote)]
    [InlineData(GlobalPopupKind.HintBox)]
    [InlineData(GlobalPopupKind.ImageBanner)]
    [InlineData(GlobalPopupKind.VipRankUp)]
    [InlineData(GlobalPopupKind.PlayerLvUp)]
    [InlineData(GlobalPopupKind.SoundCaution)]
    [InlineData(GlobalPopupKind.TitleMovie)]
    [InlineData(GlobalPopupKind.TitleStart)]
    public void ReappraisalOnly_PassesThroughNonErrorPopupsEvenWhenAutoDismissEnabled(GlobalPopupKind kind)
    {
        var guard = new GlobalPopupGuardController();
        var ctx = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, ReappraisalActive: true);
        var snapshot = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            RawSceneName: "Party",
            Kind: kind,
            TypeName: $"Mock.{kind}",
            IsSystemNotify: true,
            CloseButtonClickable: true,
            CancelButtonClickable: true,
            ConfirmButtonClickable: true,
            LiveBody: "お知らせを開く");

        var decision = guard.Tick(snapshot, ctx, 1.0f);
        Assert.False(decision.InterceptFrame);
        Assert.False(decision.TriggerHardPause);
        Assert.Equal(GlobalPopupActionKind.None, decision.Action);
    }

    [Fact]
    public void StartupSequence_SoundCaution_TitleMovie_ThenSingleUseTitleStart()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = IdleAuto();

        // SoundCaution waits until confirm is clickable, then clicks Confirm only.
        var soundNotReady = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.SoundCaution,
            TypeName: "Project.Notice.SoundCautionPopup",
            ConfirmButtonClickable: false);
        var waitSound = guard.Tick(soundNotReady, ctx, 0.7f);
        Assert.True(waitSound.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, waitSound.Action);

        var clickSound = guard.Tick(soundNotReady with { ConfirmButtonClickable = true }, ctx, 0.7f);
        Assert.True(clickSound.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.ClickSoundCautionConfirm, clickSound.Action);
        Assert.False(guard.TitleStartConsumed);

        // TitleMovie skips PV after cooldown.
        var movie = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleMovie,
            TypeName: "Project.Title.TopView",
            SkipClickable: true);
        Assert.Equal(GlobalPopupActionKind.None, guard.Tick(movie, ctx, 0.1f).Action);
        Assert.Equal(GlobalPopupActionKind.ClickTitleMovieSkip, guard.Tick(movie, ctx, 0.7f).Action);
        Assert.False(guard.TitleStartConsumed);

        // TitleStart waits during cooldown after PV skip, then clicks once and consumes latch.
        var cover = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleStart,
            TypeName: "Project.Title.TopView",
            ConfirmButtonClickable: true);
        var cooling = guard.Tick(cover, ctx, 0.1f);
        Assert.True(cooling.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, cooling.Action);
        Assert.False(guard.TitleStartConsumed);

        var start = guard.Tick(cover, ctx, 0.7f);
        Assert.True(start.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.ClickTitleStart, start.Action);
        Assert.True(guard.TitleStartConsumed);

        // Subsequent TitleStart ticks pass through and never click again.
        var repeat = guard.Tick(cover, ctx, 1.0f);
        Assert.False(repeat.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, repeat.Action);
    }

    [Fact]
    public void TitleStart_DoesNotConsumeWhileInputBlocked_AndConsumesOnceAfterCleared()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = IdleAuto();
        var coverBlocked = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.TitleStart,
            TypeName: "Project.Title.TopView",
            ConfirmButtonClickable: true);

        var waiting = guard.Tick(coverBlocked, ctx, 0.7f);
        Assert.True(waiting.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, waiting.Action);
        Assert.False(guard.TitleStartConsumed);

        var ready = guard.Tick(coverBlocked with { IsInputBlocked = false }, ctx, 0.7f);
        Assert.Equal(GlobalPopupActionKind.ClickTitleStart, ready.Action);
        Assert.True(guard.TitleStartConsumed);
    }

    [Fact]
    public void TitleStartLatch_SurvivesResetAndResetPauseLatch()
    {
        var guard = new GlobalPopupGuardController();
        var ctx = IdleAuto();
        var cover = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleStart,
            TypeName: "Project.Title.TopView",
            ConfirmButtonClickable: true);

        Assert.Equal(GlobalPopupActionKind.ClickTitleStart, guard.Tick(cover, ctx, 0.7f).Action);
        Assert.True(guard.TitleStartConsumed);

        // Simulate toggling AutoDismissPopups off and back on, or resetting pause latch.
        guard.Reset();
        guard.ResetPauseLatch();
        Assert.True(guard.TitleStartConsumed);

        var afterToggle = guard.Tick(cover, ctx, 1.0f);
        Assert.False(afterToggle.InterceptFrame);
        Assert.Equal(GlobalPopupActionKind.None, afterToggle.Action);
    }

    [Theory]
    [InlineData(GameSceneKind.LoginBonus)]
    [InlineData(GameSceneKind.Home)]
    public void PostTitleScene_OrMarkConsumed_LatchesTitleStart_WhileStillAllowingTitleMovieSkip(GameSceneKind postScene)
    {
        var guard = new GlobalPopupGuardController();
        var ctx = IdleAuto();

        guard.Tick(new GlobalPopupSnapshot(Scene: postScene, Kind: GlobalPopupKind.None), ctx, 0.1f);
        Assert.True(guard.TitleStartConsumed);

        var cover = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleStart,
            TypeName: "Project.Title.TopView",
            ConfirmButtonClickable: true);
        Assert.Equal(GlobalPopupActionKind.None, guard.Tick(cover, ctx, 1.0f).Action);
        Assert.False(guard.Tick(cover, ctx, 1.0f).InterceptFrame);

        var movie = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleMovie,
            TypeName: "Project.Title.TopView",
            SkipClickable: true);
        Assert.Equal(GlobalPopupActionKind.ClickTitleMovieSkip, guard.Tick(movie, ctx, 1.0f).Action);

        var manualGuard = new GlobalPopupGuardController();
        manualGuard.MarkTitleStartConsumed();
        Assert.True(manualGuard.TitleStartConsumed);
        Assert.Equal(GlobalPopupActionKind.None, manualGuard.Tick(cover, ctx, 1.0f).Action);
    }
}
