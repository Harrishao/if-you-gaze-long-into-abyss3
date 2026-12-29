using System;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public sealed class GlobalPopupGuardController
{
    private static readonly float[] DefaultRetryBackoffSchedule = { 1.5f, 2.5f, 4.0f };

    private float _cooldownRemaining;
    private string? _lastPopupKey;
    private int _samePopupStreak;
    private string? _errorRetryKey;
    private int _errorRetryStreak;
    private string? _lastHardPauseKey;
    // Process-lifetime latch: intentionally preserved across Reset()/ResetPauseLatch()
    // so toggling EnableAutoDismissPopups off/on never re-arms cover auto-login.
    private bool _titleStartConsumed;

    public string StatusMessage { get; private set; } = "待机";
    public int DismissedCount { get; private set; }
    public int RetriedCount { get; private set; }
    public int TotalHandledCount => DismissedCount + RetriedCount;
    public bool IsBackingOff { get; private set; }
    public bool TitleStartConsumed => _titleStartConsumed;
    public int MaxErrorRetries { get; set; } = 5;
    public float[] RetryBackoffSchedule { get; set; } = (float[])DefaultRetryBackoffSchedule.Clone();

    public void MarkTitleStartConsumed() => _titleStartConsumed = true;

    private static bool IsPostTitleScene(GameSceneKind scene) =>
        scene is not GameSceneKind.Unknown and not GameSceneKind.Title;

    public void Reset()
    {
        _cooldownRemaining = 0f;
        _lastPopupKey = null;
        _samePopupStreak = 0;
        _errorRetryKey = null;
        _errorRetryStreak = 0;
        _lastHardPauseKey = null;
        IsBackingOff = false;
        DismissedCount = 0;
        RetriedCount = 0;
        StatusMessage = "待机";
    }

    public void ResetPauseLatch()
    {
        _lastHardPauseKey = null;
        _lastPopupKey = null;
        _samePopupStreak = 0;
        _errorRetryKey = null;
        _errorRetryStreak = 0;
        _cooldownRemaining = 0f;
        IsBackingOff = false;
    }

    public GlobalPopupDecision Tick(
        GlobalPopupSnapshot snapshot,
        GlobalPopupGuardContext context,
        float unscaledDeltaTime,
        float normalCooldownSeconds = 0.65f,
        int maxConsecutiveNormalActions = 8)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(context);

        float dt = Math.Max(0f, unscaledDeltaTime);
        if (_cooldownRemaining > 0f)
        {
            _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);
        }

        if (IsPostTitleScene(snapshot.Scene))
        {
            _titleStartConsumed = true;
        }

        GlobalPopupGuardContext effectiveContext = _titleStartConsumed && !context.TitleStartConsumed
            ? context with { TitleStartConsumed = true }
            : context;

        var (disposition, reason) = ExceptionPopupClassifier.Classify(snapshot, effectiveContext);
        if (disposition == GlobalPopupDisposition.PassThrough)
        {
            _lastPopupKey = null;
            _samePopupStreak = 0;
            _errorRetryKey = null;
            _errorRetryStreak = 0;
            _lastHardPauseKey = null;
            IsBackingOff = false;
            StatusMessage = "待机";
            return GlobalPopupDecision.PassThrough(StatusMessage);
        }

        if (disposition == GlobalPopupDisposition.HardPauseRequired)
        {
            string pauseKey = $"hard|{snapshot.Kind}|{snapshot.TypeName}|{snapshot.ErrorMetadata?.ErrorCode}|{snapshot.HookedOriginalBody ?? snapshot.LiveBody}";
            bool shouldTrigger = !string.Equals(pauseKey, _lastHardPauseKey, StringComparison.Ordinal);
            _lastHardPauseKey = pauseKey;
            StatusMessage = reason;
            return new GlobalPopupDecision(
                Disposition: GlobalPopupDisposition.HardPauseRequired,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: shouldTrigger,
                Description: reason,
                PauseReason: reason);
        }

        if (disposition == GlobalPopupDisposition.RetrySystemError)
        {
            _lastPopupKey = null;
            _samePopupStreak = 0;
            return HandleRetrySystemError(snapshot);
        }

        _errorRetryKey = null;
        _errorRetryStreak = 0;
        return HandleDismissDisposition(
            snapshot,
            effectiveContext,
            disposition,
            reason,
            normalCooldownSeconds,
            maxConsecutiveNormalActions);
    }

    private GlobalPopupDecision HandleRetrySystemError(GlobalPopupSnapshot snapshot)
    {
        // Intentionally DO NOT wait on snapshot.IsInputBlocked:
        // Absf.Loading / RaycastMask / Transition stay active while ErrorPopup waits for retry.
        if (snapshot.IsClosing || !snapshot.ConfirmButtonClickable)
        {
            StatusMessage = "等待系统异常弹窗重试按钮就绪...";
            return new GlobalPopupDecision(
                Disposition: GlobalPopupDisposition.RetrySystemError,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        string errorKey =
            $"{snapshot.TypeName}|{snapshot.ErrorMetadata?.ErrorCode}|{snapshot.HookedOriginalBody ?? snapshot.LiveBody}";
        if (!string.Equals(errorKey, _errorRetryKey, StringComparison.Ordinal))
        {
            _errorRetryKey = errorKey;
            _errorRetryStreak = 0;
            _lastHardPauseKey = null;
            IsBackingOff = false;
        }

        int safeMaxRetries = Math.Max(1, MaxErrorRetries);
        if (_errorRetryStreak >= safeMaxRetries)
        {
            IsBackingOff = true;
            string pauseReason = $"网络/通信重试超过上限({safeMaxRetries}次)，已安全暂停";
            string pauseKey = $"retry_exhausted|{errorKey}";
            bool shouldTrigger = !string.Equals(pauseKey, _lastHardPauseKey, StringComparison.Ordinal);
            _lastHardPauseKey = pauseKey;
            StatusMessage = pauseReason;
            return new GlobalPopupDecision(
                Disposition: GlobalPopupDisposition.HardPauseRequired,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: shouldTrigger,
                Description: pauseReason,
                PauseReason: pauseReason);
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = $"通信异常重试冷却中({_errorRetryStreak}/{safeMaxRetries})...";
            return new GlobalPopupDecision(
                Disposition: GlobalPopupDisposition.RetrySystemError,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        _errorRetryStreak++;
        RetriedCount++;
        _cooldownRemaining = GetRetryBackoffSeconds(_errorRetryStreak);
        StatusMessage = $"异常恢复: 自动重试通信 ({_errorRetryStreak}/{safeMaxRetries})";
        return new GlobalPopupDecision(
            Disposition: GlobalPopupDisposition.RetrySystemError,
            Action: GlobalPopupActionKind.ClickErrorPopupRetry,
            InterceptFrame: true,
            TriggerHardPause: false,
            Description: StatusMessage);
    }

    private GlobalPopupDecision HandleDismissDisposition(
        GlobalPopupSnapshot snapshot,
        GlobalPopupGuardContext context,
        GlobalPopupDisposition disposition,
        string reason,
        float normalCooldownSeconds,
        int maxConsecutiveNormalActions)
    {
        if (snapshot.IsInputBlocked || snapshot.IsClosing)
        {
            StatusMessage = "等待弹窗过渡/关闭...";
            return new GlobalPopupDecision(
                Disposition: disposition,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        string popupKey =
            $"{snapshot.Scene}|{snapshot.Kind}|{snapshot.TypeName}|{snapshot.ConfirmButtonClickable}|{snapshot.CloseButtonClickable}|{snapshot.CancelButtonClickable}|{snapshot.PagerRightClickable}|{snapshot.SkipClickable}";
        if (!string.Equals(popupKey, _lastPopupKey, StringComparison.Ordinal))
        {
            _lastPopupKey = popupKey;
            _samePopupStreak = 0;
            _lastHardPauseKey = null;
            IsBackingOff = false;
        }

        int safeMaxStreak = Math.Max(1, maxConsecutiveNormalActions);
        if (_samePopupStreak >= safeMaxStreak)
        {
            if (context.AnyAutomationActive)
            {
                string pauseReason = $"弹窗连续关闭无响应({snapshot.TypeName ?? snapshot.Kind.ToString()})，已安全暂停";
                string pauseKey = $"dismiss_stuck|{popupKey}";
                bool shouldTrigger = !string.Equals(pauseKey, _lastHardPauseKey, StringComparison.Ordinal);
                _lastHardPauseKey = pauseKey;
                IsBackingOff = true;
                StatusMessage = pauseReason;
                return new GlobalPopupDecision(
                    Disposition: GlobalPopupDisposition.HardPauseRequired,
                    Action: GlobalPopupActionKind.None,
                    InterceptFrame: true,
                    TriggerHardPause: shouldTrigger,
                    Description: pauseReason,
                    PauseReason: pauseReason);
            }

            IsBackingOff = true;
            StatusMessage = $"自动关弹窗退避({snapshot.Kind})";
            return new GlobalPopupDecision(
                Disposition: disposition,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: false,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        if (_cooldownRemaining > 0f)
        {
            return new GlobalPopupDecision(
                Disposition: disposition,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        var (action, actionDesc) = ResolveDismissAction(snapshot, disposition, reason);
        if (action == GlobalPopupActionKind.None)
        {
            StatusMessage = actionDesc;
            return new GlobalPopupDecision(
                Disposition: disposition,
                Action: GlobalPopupActionKind.None,
                InterceptFrame: true,
                TriggerHardPause: false,
                Description: StatusMessage);
        }

        if (action == GlobalPopupActionKind.ClickTitleStart)
        {
            _titleStartConsumed = true;
        }

        _samePopupStreak++;
        DismissedCount++;
        _cooldownRemaining = Math.Max(0.55f, normalCooldownSeconds);
        StatusMessage = actionDesc;
        return new GlobalPopupDecision(
            Disposition: disposition,
            Action: action,
            InterceptFrame: true,
            TriggerHardPause: false,
            Description: StatusMessage);
    }

    private (GlobalPopupActionKind Action, string Description) ResolveDismissAction(
        GlobalPopupSnapshot snapshot,
        GlobalPopupDisposition disposition,
        string reason)
    {
        switch (disposition)
        {
            case GlobalPopupDisposition.DismissCloseOnly:
                return (snapshot.CloseButtonClickable || snapshot.CancelButtonClickable)
                    ? (GlobalPopupActionKind.ClickRecommendPopupClose, reason)
                    : (GlobalPopupActionKind.None, "等待推荐礼包弹窗关闭按钮就绪...");

            case GlobalPopupDisposition.DismissCancelOnly:
                return snapshot.CancelButtonClickable
                    ? (GlobalPopupActionKind.ClickTopPopupCancel, reason)
                    : (GlobalPopupActionKind.None, "等待弹窗取消按钮就绪...");

            case GlobalPopupDisposition.DismissStartup:
                return ResolveStartupAction(snapshot, reason);

            case GlobalPopupDisposition.DismissSafeNotice:
                if (snapshot.Kind == GlobalPopupKind.EventBonusQuest &&
                    _samePopupStreak < 2 &&
                    snapshot.SkipClickable)
                {
                    return (GlobalPopupActionKind.ClickTopPopupLoginSkip, "跳过奖励关卡出现演出");
                }

                return (GlobalPopupActionKind.ClickTopPopupClose, reason);

            default:
                return (GlobalPopupActionKind.None, "待机");
        }
    }

    private (GlobalPopupActionKind Action, string Description) ResolveStartupAction(
        GlobalPopupSnapshot snapshot,
        string reason)
    {
        if (snapshot.Kind == GlobalPopupKind.SoundCaution)
        {
            return snapshot.ConfirmButtonClickable
                ? (GlobalPopupActionKind.ClickSoundCautionConfirm, reason)
                : (GlobalPopupActionKind.None, "自动关弹窗: 等待音量提醒确认按钮就绪...");
        }

        if (snapshot.Kind == GlobalPopupKind.TitleMovie)
        {
            return snapshot.SkipClickable
                ? (GlobalPopupActionKind.ClickTitleMovieSkip, reason)
                : (GlobalPopupActionKind.None, "自动关弹窗: 等待开屏PV跳过按钮就绪...");
        }

        if (snapshot.Kind == GlobalPopupKind.TitleStart)
        {
            return snapshot.ConfirmButtonClickable
                ? (GlobalPopupActionKind.ClickTitleStart, reason)
                : (GlobalPopupActionKind.None, "自动关弹窗: 等待封面登入按钮就绪...");
        }

        if (snapshot.Scene == GameSceneKind.LoginBonus)
        {
            return snapshot.Kind switch
            {
                GlobalPopupKind.SimpleReward => _samePopupStreak < 2 && snapshot.SkipClickable
                    ? (GlobalPopupActionKind.ClickTopPopupLoginSkip, "自动关弹窗: 跳过登录奖励演出")
                    : (GlobalPopupActionKind.ClickTopPopupClose, "自动关弹窗: 关闭登录奖励结算"),
                GlobalPopupKind.LoginBonus => _samePopupStreak < 2 && snapshot.SkipClickable
                    ? (GlobalPopupActionKind.ClickTopPopupLoginSkip, "自动关弹窗: 跳过登录奖励")
                    : (GlobalPopupActionKind.ClickTopPopupClose, "自动关弹窗: 关闭登录奖励页"),
                _ => (GlobalPopupActionKind.None, "待机")
            };
        }

        return snapshot.Kind switch
        {
            GlobalPopupKind.ImageBanner => snapshot.CloseButtonClickable
                ? (GlobalPopupActionKind.ClickTopPopupClose, reason)
                : snapshot.PagerRightClickable
                    ? (GlobalPopupActionKind.ClickTopPopupPagerRight, "自动关弹窗: 翻页查看公告横幅")
                    : (GlobalPopupActionKind.None, "自动关弹窗: 等待公告横幅关闭按钮就绪..."),
            GlobalPopupKind.ExpiresSoonLimitedItem => (GlobalPopupActionKind.ClickTopPopupCancel, reason),
            GlobalPopupKind.FriendPointGet
                or GlobalPopupKind.LoginLimitedDaysBonus
                or GlobalPopupKind.SubscriptionUpdate
                or GlobalPopupKind.ConvertItem => (GlobalPopupActionKind.ClickTopPopupClose, reason),
            _ => (GlobalPopupActionKind.None, "待机")
        };
    }

    private float GetRetryBackoffSeconds(int attemptNumber)
    {
        float[] schedule = RetryBackoffSchedule;
        if (schedule == null || schedule.Length == 0)
        {
            return 1.5f;
        }

        int index = Math.Clamp(attemptNumber - 1, 0, schedule.Length - 1);
        return Math.Max(0.55f, schedule[index]);
    }
}
