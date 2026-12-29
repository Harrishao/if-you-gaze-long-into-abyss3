using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class ExceptionPopupClassifierTests
{
    private static GlobalPopupGuardContext ActiveDaily() =>
        new(AutoDismissPopupsEnabled: false, DailyRoutineRunning: true);

    private static GlobalPopupGuardContext ActiveAbyssNav() =>
        new(AutoDismissPopupsEnabled: false, AbyssNavActive: true);

    private static GlobalPopupGuardContext ActiveAbyssSl() =>
        new(AutoDismissPopupsEnabled: false, AbyssSlActive: true);

    private static GlobalPopupGuardContext ActiveGeneralSl() =>
        new(AutoDismissPopupsEnabled: false, GeneralSlActive: true);

    private static GlobalPopupGuardContext IdleWithAutoDismiss() =>
        new(AutoDismissPopupsEnabled: true);

    private static GlobalPopupGuardContext IdleNoAutoDismiss() =>
        new(AutoDismissPopupsEnabled: false);

    [Fact]
    public void ErrorPopup_ClientTimeoutRetryOnly_RetriesEvenIfTranslatedAndInputBlocked()
    {
        var snapshot = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup,
            TypeName: "Project.ErrorPopup",
            IsSystemUiLayer: true,
            LiveTitle: "系统消息",
            LiveBody: "请求超时，请检查网络",
            ConfirmButtonText: "再试一次",
            ConfirmButtonClickable: true,
            CancelButtonClickable: false,
            ErrorMetadata: new ErrorPopupHookMetadata(
                Origin: ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                CodeCategory: ErrorCodeCategory.RetryableTransient,
                ErrorCode: 0,
                HasRetryCallback: true,
                OriginalTitle: "System Message",
                OriginalMessage: "通信がタイムアウトしました。"));

        var (disposition, _) = ExceptionPopupClassifier.Classify(snapshot, ActiveDaily());
        Assert.Equal(GlobalPopupDisposition.RetrySystemError, disposition);

        // Idle must not auto-retry ErrorPopup.
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(snapshot, IdleWithAutoDismiss()).Disposition);
    }

    [Fact]
    public void ErrorPopup_FatalExceptionWithRetry_OnlyRetriesWhenTransientAndHasCallback()
    {
        var retryable = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            ConfirmButtonText: "OK",
            ConfirmButtonClickable: true,
            ErrorMetadata: new ErrorPopupHookMetadata(
                Origin: ErrorPopupOriginKind.FatalExceptionWithRetry,
                CodeCategory: ErrorCodeCategory.RetryableTransient,
                ErrorCode: 1001,
                HasRetryCallback: true,
                OriginalTitle: "Error",
                OriginalMessage: "接続エラー"));
        Assert.Equal(
            GlobalPopupDisposition.RetrySystemError,
            ExceptionPopupClassifier.Classify(retryable, ActiveAbyssSl()).Disposition);

        var noCallback = retryable with
        {
            ErrorMetadata = retryable.ErrorMetadata! with { HasRetryCallback = false }
        };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(noCallback, ActiveAbyssSl()).Disposition);

        var fatalCode = retryable with
        {
            ErrorMetadata = retryable.ErrorMetadata! with { CodeCategory = ErrorCodeCategory.FatalNonRetryable }
        };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(fatalCode, ActiveAbyssSl()).Disposition);
    }

    [Fact]
    public void ErrorPopup_VoidRebootPath_AlwaysHardPausesEvenIfButtonSaysRetry()
    {
        var snapshot = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveBody: "通信がタイムアウトしました。",
            ConfirmButtonText: "リトライ",
            ConfirmButtonClickable: true,
            CancelButtonClickable: false,
            ErrorMetadata: new ErrorPopupHookMetadata(
                Origin: ErrorPopupOriginKind.VoidRebootRequest,
                CodeCategory: ErrorCodeCategory.None,
                ErrorCode: 0,
                HasRetryCallback: false,
                OriginalTitle: "System Message",
                OriginalMessage: "通信がタイムアウトしました。"));

        var (disposition, reason) = ExceptionPopupClassifier.Classify(snapshot, ActiveDaily());
        Assert.Equal(GlobalPopupDisposition.HardPauseRequired, disposition);
        Assert.Contains("致命", reason);
    }

    [Theory]
    [InlineData("現在メンテナンス対応中です。", "リトライ")]
    [InlineData("日付が更新されました。\nタイトルに戻ります。", "OK")]
    [InlineData("他端末からのログインを確認しました。", "タイトルへ")]
    [InlineData("ログインの有効期限が切れました。", "再起動")]
    [InlineData("データが更新されました。", "OK")]
    [InlineData("服务器正在维护中", "重试")]
    [InlineData("检测到其他设备登录", "确定")]
    [InlineData("日期更新，即将返回标题", "确定")]
    [InlineData("通信エラー", "タイトルへ")]
    [InlineData("通信エラー", "重启")]
    public void ErrorPopup_FatalKeywordsOrButtons_HardPause(string body, string confirmText)
    {
        var snapshot = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveTitle: "System Message",
            LiveBody: body,
            ConfirmButtonText: confirmText,
            ConfirmButtonClickable: true,
            CancelButtonClickable: false);

        var (disposition, _) = ExceptionPopupClassifier.Classify(snapshot, ActiveAbyssNav());
        Assert.Equal(GlobalPopupDisposition.HardPauseRequired, disposition);
    }

    [Fact]
    public void ErrorPopup_FallbackRetryLabel_SupportsChineseAndEnglishTransientErrors()
    {
        var zhRetry = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveBody: "通信超时，请稍后再试",
            ConfirmButtonText: "重试",
            ConfirmButtonClickable: true,
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.RetrySystemError,
            ExceptionPopupClassifier.Classify(zhRetry, ActiveDaily()).Disposition);

        var singleBtnRetry = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveBody: "未知翻译文案",
            ConfirmButtonText: "Retry",
            ConfirmButtonClickable: true,
            CancelButtonClickable: false);
        Assert.Equal(
            GlobalPopupDisposition.RetrySystemError,
            ExceptionPopupClassifier.Classify(singleBtnRetry, ActiveDaily()).Disposition);

        // Dual button with unknown body and non-retry confirm label -> fail closed!
        var unknown = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveBody: "Unexpected system error",
            ConfirmButtonText: "OK",
            ConfirmButtonClickable: true,
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(unknown, ActiveDaily()).Disposition);
    }

    [Fact]
    public void RecommendPopups_RespectActiveVsIdleIsNotifyBoundary()
    {
        var notifyPack = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.RecommendPack,
            TypeName: "Project.Shop.Recommend.NormalRecommendPopup",
            IsSystemNotify: true,
            CloseButtonClickable: true);

        var manualPack = notifyPack with { IsSystemNotify = false };
        var unknownSourcePack = notifyPack with { IsSystemNotify = null };
        var infoPopup = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.RecommendInfo,
            TypeName: "Project.RecommendInfoPopup.RecommendInfoPopup",
            IsSystemNotify: true,
            CloseButtonClickable: true);

        // Active automation closes unconditionally.
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(notifyPack, ActiveDaily()).Disposition);
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(manualPack, ActiveAbyssNav()).Disposition);
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(unknownSourcePack, ActiveAbyssSl()).Disposition);
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(infoPopup, ActiveGeneralSl()).Disposition);

        // Idle with auto-dismiss enabled: only system-pushed packs and RecommendInfo.
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(notifyPack, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(GlobalPopupDisposition.DismissCloseOnly, ExceptionPopupClassifier.Classify(infoPopup, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(manualPack, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(unknownSourcePack, IdleWithAutoDismiss()).Disposition);

        // Idle with auto-dismiss disabled: never closes.
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(notifyPack, IdleNoAutoDismiss()).Disposition);
    }

    [Fact]
    public void TextNotice_And_TextWithNote_DistinguishBenignVsFatalAndDualChoice()
    {
        var benign = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.TextNotice,
            LiveBody: "新しい災厄が解放されました",
            CancelButtonClickable: false,
            ConfirmButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(benign, ActiveDaily()).Disposition);

        var versionUpdateOriginal = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.TextNotice,
            LiveBody: "翻译后的无害提示",
            HookedOriginalBody: "データが更新されました。\nデータ更新のためゲームを再起動します。",
            CancelButtonClickable: false,
            ConfirmButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(versionUpdateOriginal, ActiveDaily()).Disposition);

        var dualButton = benign with { CancelButtonClickable = true };
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(dualButton, ActiveDaily()).Disposition);

        var limitNote = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.TextWithNote,
            LiveBody: "所持上限を超えたためプレゼントボックスに送られました",
            CancelButtonClickable: false,
            ConfirmButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(limitNote, ActiveDaily()).Disposition);
    }

    [Fact]
    public void TextNotice_And_TextWithNote_CloseOnlySingleButton_HandledSafely()
    {
        var eventCtx = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: false, EventClearingActive: true);
        var singleCloseUnlock = new GlobalPopupSnapshot(
            Scene: GameSceneKind.StoryEvent,
            Kind: GlobalPopupKind.TextNotice,
            TypeName: "Project.Outgame.TextPopup",
            LiveTitle: "確認",
            LiveBody: "新しい難易度が解放されました。",
            ConfirmButtonClickable: false,
            CancelButtonClickable: true,
            CloseButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(singleCloseUnlock, eventCtx).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(singleCloseUnlock, ActiveDaily()).Disposition);

        var singleCloseWithNote = singleCloseUnlock with
        {
            Kind = GlobalPopupKind.TextWithNote,
            TypeName = "Project.Outgame.TextWithNotePopup"
        };
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(singleCloseWithNote, eventCtx).Disposition);

        var singleCloseFatal = singleCloseUnlock with
        {
            LiveBody = "データが更新されました。"
        };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(singleCloseFatal, eventCtx).Disposition);

        var trueDualButton = singleCloseUnlock with
        {
            ConfirmButtonClickable = true,
            CancelButtonClickable = true
        };
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(trueDualButton, eventCtx).Disposition);
    }

    [Fact]
    public void ConfirmButtonTwo_OnlyCancelsWhitelistedPrompts()
    {
        var browserNews = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ConfirmButtonTwo,
            LiveBody: "ウェブブラウザでお知らせを開きますか？",
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissCancelOnly,
            ExceptionPopupClassifier.Classify(browserNews, IdleWithAutoDismiss()).Disposition);

        var review = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ConfirmButtonTwo,
            LiveBody: "アプリのレビューにご協力ください",
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissCancelOnly,
            ExceptionPopupClassifier.Classify(review, ActiveDaily()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(review, IdleWithAutoDismiss()).Disposition);

        var tree = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ConfirmButtonTwo,
            LiveBody: "新しい研究ツリーが解放されました",
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.DismissCancelOnly,
            ExceptionPopupClassifier.Classify(tree, ActiveDaily()).Disposition);

        var unknown = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Home,
            Kind: GlobalPopupKind.ConfirmButtonTwo,
            LiveBody: "アイテムを消費して実行しますか？",
            CancelButtonClickable: true);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(unknown, ActiveDaily()).Disposition);
    }

    [Theory]
    [InlineData(GlobalPopupKind.WafCaptcha)]
    [InlineData(GlobalPopupKind.BattleSessionConfirm)]
    [InlineData(GlobalPopupKind.ExitConfirm)]
    public void HighRiskSystemPopups_HardPauseWhenActive_PassThroughWhenIdle(GlobalPopupKind kind)
    {
        var snapshot = new GlobalPopupSnapshot(Kind: kind);
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(snapshot, ActiveDaily()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(snapshot, ActiveAbyssSl()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(snapshot, IdleWithAutoDismiss()).Disposition);
    }

    [Fact]
    public void UnsafePurchaseConfirm_PreservesEncounterAndGeneralSlSemantics()
    {
        var inEncounter = new GlobalPopupSnapshot(
            Scene: GameSceneKind.IdleExplorationEncounterList,
            Kind: GlobalPopupKind.UnsafePurchaseConfirm,
            CancelButtonClickable: true);

        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(inEncounter, ActiveDaily()).Disposition);

        var inHome = inEncounter with { Scene = GameSceneKind.Home };
        Assert.Equal(
            GlobalPopupDisposition.DismissCancelOnly,
            ExceptionPopupClassifier.Classify(inHome, ActiveDaily()).Disposition);

        // GeneralSL alone passes through so InspectBattleResultRetry sets its exact abort reason.
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(inHome, ActiveGeneralSl()).Disposition);

        // AbyssNav cancels unexpected purchase popups.
        Assert.Equal(
            GlobalPopupDisposition.DismissCancelOnly,
            ExceptionPopupClassifier.Classify(inHome, ActiveAbyssNav()).Disposition);
    }

    [Fact]
    public void AbyssErosionAndHintBox_PreserveAbyssNavCommit040d6cdOwnership()
    {
        var erosionOther = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Unknown,
            Kind: GlobalPopupKind.OtherManagedOrUnknown,
            TypeName: "Project.Nether.ErosionPointNotificationPopup");
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(erosionOther, ActiveAbyssNav()).Disposition);

        var hintBox = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Unknown,
            Kind: GlobalPopupKind.HintBox,
            LiveBody: "フロア効果のヒント");
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(hintBox, ActiveAbyssNav()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.DismissSafeNotice,
            ExceptionPopupClassifier.Classify(hintBox, ActiveDaily()).Disposition);

        var fatalHintBox = hintBox with { LiveBody = "メンテナンスのためタイトルに戻ります" };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(fatalHintBox, ActiveAbyssNav()).Disposition);
    }

    [Fact]
    public void EventClearingActive_InheritsGuardAndPassesThroughManagedPopups()
    {
        var ctx = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: false, EventClearingActive: true);
        Assert.True(ctx.AnyAutomationActive);

        var captcha = new GlobalPopupSnapshot(Kind: GlobalPopupKind.WafCaptcha);
        Assert.Equal(GlobalPopupDisposition.HardPauseRequired, ExceptionPopupClassifier.Classify(captcha, ctx).Disposition);

        var errorRetry = new GlobalPopupSnapshot(
            Kind: GlobalPopupKind.ErrorPopup,
            LiveBody: "通信エラー",
            ConfirmButtonText: "リトライ",
            ConfirmButtonClickable: true,
            ErrorMetadata: new ErrorPopupHookMetadata(
                ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                ErrorCodeCategory.RetryableTransient,
                0,
                true,
                "Error",
                "通信エラー"));
        Assert.Equal(GlobalPopupDisposition.RetrySystemError, ExceptionPopupClassifier.Classify(errorRetry, ctx).Disposition);

        var storyPlayConfirm = new GlobalPopupSnapshot(
            Scene: GameSceneKind.StoryEvent,
            Kind: GlobalPopupKind.ConfirmButtonTwo,
            LiveBody: "ストーリーを再生しますか？",
            ConfirmButtonClickable: true,
            CancelButtonClickable: true);
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(storyPlayConfirm, ctx).Disposition);

        var guideBanner = new GlobalPopupSnapshot(
            Scene: GameSceneKind.StoryEvent,
            Kind: GlobalPopupKind.ImageBanner,
            CloseButtonClickable: true);
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(guideBanner, ctx).Disposition);

        var unsafePurchase = new GlobalPopupSnapshot(
            Scene: GameSceneKind.StoryEvent,
            Kind: GlobalPopupKind.UnsafePurchaseConfirm,
            CancelButtonClickable: true);
        Assert.Equal(GlobalPopupDisposition.PassThrough, ExceptionPopupClassifier.Classify(unsafePurchase, ctx).Disposition);
    }

    [Fact]
    public void SoundCaution_DismissesOnlyWhenAutoDismissEnabled()
    {
        var onTitle = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            Kind: GlobalPopupKind.SoundCaution,
            TypeName: "Project.Notice.SoundCautionPopup",
            ConfirmButtonClickable: true);
        var onUnknown = onTitle with { Scene = GameSceneKind.Unknown, RawSceneName = "Notice" };

        Assert.Equal(
            GlobalPopupDisposition.DismissStartup,
            ExceptionPopupClassifier.Classify(onTitle, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.DismissStartup,
            ExceptionPopupClassifier.Classify(onUnknown, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, ActiveDaily()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, IdleNoAutoDismiss()).Disposition);

        var reappraisalOnly = new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, ReappraisalActive: true);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, reappraisalOnly).Disposition);
    }

    [Fact]
    public void TitleMovie_DismissesOnlyOnTitleWhenAutoDismissEnabled()
    {
        var onTitle = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleMovie,
            TypeName: "Project.Title.TopView",
            SkipClickable: true);
        var onHome = onTitle with { Scene = GameSceneKind.Home, RawSceneName = "Home" };

        Assert.Equal(
            GlobalPopupDisposition.DismissStartup,
            ExceptionPopupClassifier.Classify(onTitle, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onHome, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, ActiveDaily()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, IdleNoAutoDismiss()).Disposition);
    }

    [Fact]
    public void TitleStart_DismissesOnlyOnTitleWhenEnabledAndNotConsumed()
    {
        var onTitle = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Title,
            RawSceneName: "Title",
            Kind: GlobalPopupKind.TitleStart,
            TypeName: "Project.Title.TopView",
            ConfirmButtonClickable: true);
        var onHome = onTitle with { Scene = GameSceneKind.Home, RawSceneName = "Home" };

        Assert.Equal(
            GlobalPopupDisposition.DismissStartup,
            ExceptionPopupClassifier.Classify(onTitle, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, new GlobalPopupGuardContext(AutoDismissPopupsEnabled: true, TitleStartConsumed: true)).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onHome, IdleWithAutoDismiss()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, ActiveDaily()).Disposition);
        Assert.Equal(
            GlobalPopupDisposition.PassThrough,
            ExceptionPopupClassifier.Classify(onTitle, IdleNoAutoDismiss()).Disposition);
    }
}
