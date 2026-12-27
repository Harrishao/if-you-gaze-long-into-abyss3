using System;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class ErrorPopupOriginTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ClientTimeoutApiResult_BindsToNextPopup_AndEnablesRetryEvenIfButtonTranslated()
    {
        var tracker = new ErrorPopupOriginTracker();

        tracker.RecordApiResult(
            ApiResultErrorKind.ClientTimeoutError,
            ErrorCodeCategory.None,
            errorCode: -101,
            nowUtc: T0);
        tracker.BindPendingToPopup(popupId: 1001, nowUtc: T0.AddMilliseconds(11));

        ErrorPopupHookMetadata? meta = tracker.TryGetMetadata(
            popupId: 1001,
            originalTitle: "System Message",
            originalBody: "通信がタイムアウトしました。",
            nowUtc: T0.AddMilliseconds(16));

        Assert.NotNull(meta);
        Assert.Equal(ErrorPopupOriginKind.ClientTimeoutRetryOnly, meta!.Origin);
        Assert.Equal(ErrorCodeCategory.RetryableTransient, meta.CodeCategory);
        Assert.Equal(-101, meta.ErrorCode);
        Assert.True(meta.HasRetryCallback);

        // Second popup does not reuse the consumed origin.
        Assert.Null(tracker.TryGetMetadata(popupId: 1002, originalTitle: null, originalBody: null, nowUtc: T0.AddMilliseconds(20)));

        // Translated button label outside RetryConfirmButtonLabels still retries when origin is ClientTimeoutRetryOnly.
        var snapshot = new GlobalPopupSnapshot(
            Scene: GameSceneKind.Unknown,
            RawSceneName: "ExplorarionNetherResult",
            IsInputBlocked: true,
            Kind: GlobalPopupKind.ErrorPopup,
            TypeName: "Project.ErrorPopup",
            LiveBody: "请求超时，请稍后再试",
            ConfirmButtonText: "再试一次",
            ConfirmButtonClickable: true,
            ErrorMetadata: meta);
        Assert.Equal(
            GlobalPopupDisposition.RetrySystemError,
            ExceptionPopupClassifier.Classify(snapshot, new GlobalPopupGuardContext(AbyssSlActive: true)).Disposition);

        // Fatal keyword or fatal button label still hard-pauses despite ClientTimeoutRetryOnly.
        var maintenance = snapshot with { LiveBody = "現在メンテナンス対応中です。" };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(maintenance, new GlobalPopupGuardContext(AbyssSlActive: true)).Disposition);

        var titleButton = snapshot with { ConfirmButtonText = "タイトルへ" };
        Assert.Equal(
            GlobalPopupDisposition.HardPauseRequired,
            ExceptionPopupClassifier.Classify(titleButton, new GlobalPopupGuardContext(AbyssSlActive: true)).Disposition);
    }

    [Fact]
    public void ClientTimeoutApiResult_WithFatalCode_MarksNonRetryable()
    {
        var tracker = new ErrorPopupOriginTracker();

        tracker.RecordApiResult(
            ApiResultErrorKind.ClientTimeoutError,
            ErrorCodeCategory.FatalNonRetryable,
            errorCode: 9001,
            nowUtc: T0);

        ErrorPopupHookMetadata? meta = tracker.TryGetMetadata(
            popupId: 1001,
            originalTitle: null,
            originalBody: "error",
            nowUtc: T0.AddMilliseconds(50));

        Assert.NotNull(meta);
        Assert.Equal(ErrorPopupOriginKind.FatalExceptionNoRetry, meta!.Origin);
        Assert.Equal(ErrorCodeCategory.FatalNonRetryable, meta.CodeCategory);
        Assert.Equal(9001, meta.ErrorCode);
        Assert.False(meta.HasRetryCallback);
    }

    [Fact]
    public void SubsequentSuccessOrNonTimeoutApiResult_ClearsStaleTimeoutOrigin()
    {
        var tracker = new ErrorPopupOriginTracker();

        tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0);
        tracker.RecordApiResult(ApiResultErrorKind.None, ErrorCodeCategory.None, 0, T0.AddMilliseconds(100));
        Assert.Null(tracker.TryGetMetadata(1001, null, null, T0.AddMilliseconds(120)));

        tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0.AddSeconds(1));
        tracker.RecordApiResult(ApiResultErrorKind.OtherApiError, ErrorCodeCategory.Unknown, 500, T0.AddSeconds(1.1));
        Assert.Null(tracker.TryGetMetadata(1002, null, null, T0.AddSeconds(1.2)));

        tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0.AddSeconds(2));
        tracker.RecordApiResult(ApiResultErrorKind.WafCaptchaRequired, ErrorCodeCategory.Unknown, 403, T0.AddSeconds(2.1));
        Assert.Null(tracker.TryGetMetadata(1003, null, null, T0.AddSeconds(2.2)));
    }

    [Fact]
    public void NonTimeoutFatalApiResult_RecordsFatalOrigin()
    {
        var tracker = new ErrorPopupOriginTracker();

        tracker.RecordApiResult(
            ApiResultErrorKind.OtherApiError,
            ErrorCodeCategory.FatalNonRetryable,
            errorCode: 10001,
            nowUtc: T0);

        ErrorPopupHookMetadata? meta = tracker.TryGetMetadata(1001, null, "msg", T0.AddMilliseconds(20));
        Assert.NotNull(meta);
        Assert.Equal(ErrorPopupOriginKind.FatalExceptionNoRetry, meta!.Origin);
        Assert.Equal(ErrorCodeCategory.FatalNonRetryable, meta.CodeCategory);
        Assert.Equal(10001, meta.ErrorCode);
    }

    [Fact]
    public void VoidRebootRequest_IsPreservedAcrossSuccessAndRecentTimeoutApiResults()
    {
        var tracker = new ErrorPopupOriginTracker();

        tracker.RecordVoidRebootRequest(T0);
        tracker.RecordApiResult(ApiResultErrorKind.None, ErrorCodeCategory.None, 0, T0.AddMilliseconds(50));
        tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0.AddMilliseconds(500));

        ErrorPopupHookMetadata? meta = tracker.TryGetMetadata(1001, null, null, T0.AddSeconds(1));
        Assert.NotNull(meta);
        Assert.Equal(ErrorPopupOriginKind.VoidRebootRequest, meta!.Origin);
        Assert.Equal(ErrorCodeCategory.FatalNonRetryable, meta.CodeCategory);
        Assert.False(meta.HasRetryCallback);
    }

    [Fact]
    public void PendingOrigins_RespectDifferentTtls_AndEvictOldestBoundPopups()
    {
        var tracker = new ErrorPopupOriginTracker();

        // API result TTL is 5s.
        tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0);
        Assert.Null(tracker.TryGetMetadata(1, null, null, T0.AddSeconds(5.1)));

        // VoidRebootRequest TTL is 15s.
        tracker.RecordVoidRebootRequest(T0.AddSeconds(10));
        ErrorPopupHookMetadata? reboot = tracker.TryGetMetadata(2, null, null, T0.AddSeconds(20));
        Assert.NotNull(reboot);
        Assert.Equal(ErrorPopupOriginKind.VoidRebootRequest, reboot!.Origin);

        // Bound entry limit is 32.
        for (int i = 1; i <= 33; i++)
        {
            tracker.RecordApiResult(ApiResultErrorKind.ClientTimeoutError, ErrorCodeCategory.None, -101, T0.AddSeconds(30 + i));
            tracker.BindPendingToPopup(popupId: 2000 + i, nowUtc: T0.AddSeconds(30 + i).AddMilliseconds(10));
        }

        Assert.Null(tracker.TryGetMetadata(2001, null, null, T0.AddSeconds(65)));
        Assert.NotNull(tracker.TryGetMetadata(2033, null, null, T0.AddSeconds(65)));
    }
}
