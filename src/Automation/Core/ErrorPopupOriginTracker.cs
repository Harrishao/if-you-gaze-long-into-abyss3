using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public enum ApiResultErrorKind
{
    None,
    ClientTimeoutError,
    WafCaptchaRequired,
    OtherApiError
}

public sealed class ErrorPopupOriginTracker
{
    public const int DefaultMaxTrackedEntries = 32;
    public static readonly TimeSpan ApiResultOriginTtl = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan VoidRebootOriginTtl = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan VoidRebootProtectWindow = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan BoundOriginTtl = TimeSpan.FromMinutes(10);

    private sealed record PendingOriginRecord(
        ErrorPopupOriginKind Origin,
        ErrorCodeCategory CodeCategory,
        int ErrorCode,
        bool HasRetryCallback,
        bool FromApiResult,
        TimeSpan Ttl,
        DateTimeOffset CapturedAtUtc);

    private readonly int _maxTrackedEntries;
    private readonly Dictionary<long, PendingOriginRecord> _originByPopupId = new();
    private readonly Queue<long> _originOrder = new();
    private PendingOriginRecord? _pending;

    public ErrorPopupOriginTracker(int maxTrackedEntries = DefaultMaxTrackedEntries)
    {
        _maxTrackedEntries = Math.Max(1, maxTrackedEntries);
    }

    public void RecordApiResult(
        ApiResultErrorKind errorKind,
        ErrorCodeCategory codeCategory,
        int errorCode,
        DateTimeOffset nowUtc)
    {
        ClearPendingIfExpired(nowUtc);

        if (errorKind == ApiResultErrorKind.None)
        {
            if (_pending is { FromApiResult: true })
            {
                _pending = null;
            }

            return;
        }

        if (IsProtectedVoidReboot(nowUtc))
        {
            return;
        }

        if (codeCategory == ErrorCodeCategory.FatalNonRetryable)
        {
            _pending = new PendingOriginRecord(
                Origin: ErrorPopupOriginKind.FatalExceptionNoRetry,
                CodeCategory: ErrorCodeCategory.FatalNonRetryable,
                ErrorCode: errorCode,
                HasRetryCallback: false,
                FromApiResult: true,
                Ttl: ApiResultOriginTtl,
                CapturedAtUtc: nowUtc);
            return;
        }

        if (errorKind == ApiResultErrorKind.ClientTimeoutError)
        {
            _pending = new PendingOriginRecord(
                Origin: ErrorPopupOriginKind.ClientTimeoutRetryOnly,
                CodeCategory: ErrorCodeCategory.RetryableTransient,
                ErrorCode: errorCode,
                HasRetryCallback: true,
                FromApiResult: true,
                Ttl: ApiResultOriginTtl,
                CapturedAtUtc: nowUtc);
            return;
        }

        if (_pending is { FromApiResult: true })
        {
            _pending = null;
        }
    }

    public void RecordVoidRebootRequest(DateTimeOffset nowUtc)
    {
        _pending = new PendingOriginRecord(
            Origin: ErrorPopupOriginKind.VoidRebootRequest,
            CodeCategory: ErrorCodeCategory.FatalNonRetryable,
            ErrorCode: 0,
            HasRetryCallback: false,
            FromApiResult: false,
            Ttl: VoidRebootOriginTtl,
            CapturedAtUtc: nowUtc);
    }

    public void BindPendingToPopup(long popupId, DateTimeOffset nowUtc)
    {
        if (popupId == 0)
        {
            return;
        }

        ClearPendingIfExpired(nowUtc);
        if (_pending == null)
        {
            return;
        }

        SetBounded(popupId, _pending);
        _pending = null;
    }

    public ErrorPopupHookMetadata? TryGetMetadata(
        long popupId,
        string? originalTitle,
        string? originalBody,
        DateTimeOffset nowUtc)
    {
        if (popupId == 0)
        {
            return null;
        }

        ClearPendingIfExpired(nowUtc);

        PendingOriginRecord? origin = null;
        if (_originByPopupId.TryGetValue(popupId, out PendingOriginRecord? bound) &&
            nowUtc - bound.CapturedAtUtc <= BoundOriginTtl)
        {
            origin = bound;
        }
        else if (_pending != null)
        {
            origin = _pending;
            SetBounded(popupId, origin);
            _pending = null;
        }

        if (origin == null && originalTitle == null && originalBody == null)
        {
            return null;
        }

        return new ErrorPopupHookMetadata(
            Origin: origin?.Origin ?? ErrorPopupOriginKind.Unknown,
            CodeCategory: origin?.CodeCategory ?? ErrorCodeCategory.None,
            ErrorCode: origin?.ErrorCode ?? 0,
            HasRetryCallback: origin?.HasRetryCallback ?? false,
            OriginalTitle: originalTitle,
            OriginalMessage: originalBody);
    }

    private bool IsProtectedVoidReboot(DateTimeOffset nowUtc) =>
        _pending is { Origin: ErrorPopupOriginKind.VoidRebootRequest } &&
        nowUtc - _pending.CapturedAtUtc <= VoidRebootProtectWindow;

    private void ClearPendingIfExpired(DateTimeOffset nowUtc)
    {
        if (_pending != null && nowUtc - _pending.CapturedAtUtc > _pending.Ttl)
        {
            _pending = null;
        }
    }

    private void SetBounded(long key, PendingOriginRecord value)
    {
        if (!_originByPopupId.ContainsKey(key))
        {
            _originOrder.Enqueue(key);
        }

        _originByPopupId[key] = value;

        while (_originOrder.Count > _maxTrackedEntries)
        {
            long oldest = _originOrder.Dequeue();
            _originByPopupId.Remove(oldest);
        }
    }
}
