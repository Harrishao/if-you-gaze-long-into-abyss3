using System;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public enum RecoveryPopupKind { None, Recommendation, SystemMessage }

public readonly record struct RecoveryPopup(
    RecoveryPopupKind Kind,
    bool ButtonReady = false,
    bool InputBlocked = false,
    bool IsClosing = false,
    string? Body = null,
    string? ConfirmText = null,
    bool HasOtherAction = false)
{
    public bool IsNetworkRetry =>
        Kind == RecoveryPopupKind.SystemMessage && !HasOtherAction &&
        ConfirmText?.Trim() is "リトライ" or "重试" or "重試" &&
        Body?.TrimStart() is string text &&
        (text.StartsWith("通信がタイムアウトしました", StringComparison.Ordinal) ||
         text.StartsWith("通信エラーが発生しました", StringComparison.Ordinal) ||
         text.StartsWith("通信超时", StringComparison.Ordinal) ||
         text.StartsWith("网络连接超时", StringComparison.Ordinal) ||
         text.StartsWith("网络超时", StringComparison.Ordinal) ||
         text.StartsWith("网络连接错误", StringComparison.Ordinal));
}

public enum RecoveryDecision { Proceed, Wait, CloseRecommendation, RetryNetwork, WaitForUser }

// Only Proceed hands the frame back to navigation, the startup helper and the daily flow.
public sealed class PopupRecoveryController
{
    private const int MaxAttempts = 3;
    private const float SettleSeconds = 0.55f;
    private const float PopupTimeoutSeconds = 20f;
    private const float HealthySecondsToReset = 30f;

    private RecoveryPopupKind _visibleKind;
    private float _visibleSeconds;
    private float _cooldown;
    private float _retryDelay;
    private float _healthySeconds;
    private int _networkAttempts;
    private int _closeAttempts;

    public string? StatusMessage { get; private set; }

    public static bool ShouldMonitor(TaskFlowKind? flow, bool navigating) =>
        flow == TaskFlowKind.DailyRoutine || navigating;

    public void Reset()
    {
        _visibleKind = RecoveryPopupKind.None;
        _visibleSeconds = _cooldown = _retryDelay = _healthySeconds = 0f;
        _networkAttempts = _closeAttempts = 0;
        StatusMessage = null;
    }

    public void NotifyClickSkipped(RecoveryDecision decision)
    {
        // Revalidation or the top raycast failed before dispatch. Keep the input cooldown.
        if (decision == RecoveryDecision.RetryNetwork)
        {
            _networkAttempts = Math.Max(0, _networkAttempts - 1);
            _retryDelay = 0f;
        }
        else if (decision == RecoveryDecision.CloseRecommendation)
        {
            _closeAttempts = Math.Max(0, _closeAttempts - 1);
        }
        StatusMessage = "弹窗按钮暂不可点，等待再次检查";
    }

    public RecoveryDecision Tick(RecoveryPopup popup, float unscaledDeltaTime, float cooldownSeconds = 0.65f)
    {
        float dt = Math.Max(0f, unscaledDeltaTime);
        _cooldown = Math.Max(0f, _cooldown - dt);
        _retryDelay = Math.Max(0f, _retryDelay - dt);
        _visibleSeconds = _visibleKind == popup.Kind ? _visibleSeconds + dt : 0f;
        _visibleKind = popup.Kind;

        if (popup.Kind == RecoveryPopupKind.None)
        {
            _healthySeconds = popup.InputBlocked ? 0f : _healthySeconds + dt;
            if (StatusMessage != null && (_healthySeconds < SettleSeconds || _cooldown > 0f))
            {
                return Wait("等待弹窗关闭及加载完成");
            }

            // A failed request can recreate the modal after a long loading screen.
            if (_healthySeconds >= HealthySecondsToReset)
            {
                _networkAttempts = 0;
            }
            _closeAttempts = 0;
            StatusMessage = null;
            return RecoveryDecision.Proceed;
        }

        _healthySeconds = 0f;
        if (popup.IsClosing || _visibleSeconds < SettleSeconds || _cooldown > 0f)
        {
            return Wait("等待弹窗过渡");
        }

        bool network = popup.Kind == RecoveryPopupKind.SystemMessage;
        bool pendingText = network && !popup.HasOtherAction &&
            (string.IsNullOrWhiteSpace(popup.Body) || string.IsNullOrWhiteSpace(popup.ConfirmText));
        if (network && !pendingText && !popup.IsNetworkRetry)
        {
            // Other errors stay subject to the existing unknown-popup guard.
            StatusMessage = null;
            return RecoveryDecision.Proceed;
        }

        if ((network ? _networkAttempts : _closeAttempts) >= MaxAttempts)
        {
            StatusMessage = network ? "通信重试已达上限，请手动处理" : "礼包未能关闭，请手动处理";
            return RecoveryDecision.WaitForUser;
        }

        if (_visibleSeconds >= PopupTimeoutSeconds)
        {
            StatusMessage = "等待弹窗响应超时，请手动处理";
            return RecoveryDecision.WaitForUser;
        }

        if (pendingText)
        {
            return Wait("等待系统提示内容");
        }
        if (popup.InputBlocked || !popup.ButtonReady)
        {
            return Wait(network ? "等待通信重试按钮" : "等待礼包关闭按钮");
        }
        if (network && _retryDelay > 0f)
        {
            return Wait("等待下一次通信重试");
        }

        _cooldown = Math.Max(SettleSeconds, cooldownSeconds);
        if (network)
        {
            _networkAttempts++;
            _retryDelay = _networkAttempts == 1 ? 2f : 4f;
            StatusMessage = $"通信异常，重试 {_networkAttempts}/{MaxAttempts}";
            return RecoveryDecision.RetryNetwork;
        }

        _closeAttempts++;
        StatusMessage = $"关闭推荐礼包 {_closeAttempts}/{MaxAttempts}";
        return RecoveryDecision.CloseRecommendation;
    }

    private RecoveryDecision Wait(string message)
    {
        StatusMessage = message;
        return RecoveryDecision.Wait;
    }
}
