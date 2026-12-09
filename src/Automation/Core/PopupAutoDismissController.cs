using System;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public sealed class PopupAutoDismissController
{
    private float _cooldownRemaining;
    private string? _lastPopupKey;
    private int _samePopupStreak;

    public string StatusMessage { get; private set; } = "待机";
    public int DismissedCount { get; private set; }
    public bool IsBackingOff { get; private set; }

    public void Reset()
    {
        _cooldownRemaining = 0f;
        _lastPopupKey = null;
        _samePopupStreak = 0;
        IsBackingOff = false;
        DismissedCount = 0;
        StatusMessage = "待机";
    }

    public static bool IsManagedStartupPopup(GameScreenState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.Scene == GameSceneKind.LoginBonus)
        {
            return state.TopPopup is TopPopupKind.LoginBonus or TopPopupKind.SimpleReward;
        }

        if (state.Scene == GameSceneKind.Home)
        {
            return state.TopPopup is TopPopupKind.ImageBanner
                or TopPopupKind.BrowserNewsConfirm
                or TopPopupKind.FriendPointGet
                or TopPopupKind.LoginLimitedDaysBonus
                or TopPopupKind.ExpiresSoonLimitedItem
                or TopPopupKind.SubscriptionUpdate
                or TopPopupKind.ConvertItem;
        }

        return false;
    }

    public AutomationAction Tick(
        GameScreenState state,
        float unscaledDeltaTime,
        float cooldownSeconds = 0.65f,
        int maxConsecutiveSameAction = 8)
    {
        ArgumentNullException.ThrowIfNull(state);

        float dt = Math.Max(0f, unscaledDeltaTime);
        if (_cooldownRemaining > 0f)
        {
            _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);
        }

        if (!IsManagedStartupPopup(state))
        {
            _lastPopupKey = null;
            _samePopupStreak = 0;
            IsBackingOff = false;
            StatusMessage = "待机";
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.IsInputBlocked || state.TopPopupIsClosing)
        {
            StatusMessage = "等待弹窗过渡/关闭...";
            return AutomationAction.Wait(StatusMessage);
        }

        string popupKey =
            $"{state.Scene}|{state.TopPopup}|{state.TopPopupTypeName}|{state.TopPopupCloseButtonClickable}|{state.TopPopupPagerRightClickable}|{state.TopPopupSkipClickable}";
        if (!string.Equals(popupKey, _lastPopupKey, StringComparison.Ordinal))
        {
            _lastPopupKey = popupKey;
            _samePopupStreak = 0;
            IsBackingOff = false;
        }

        int safeMaxStreak = Math.Max(1, maxConsecutiveSameAction);
        if (_samePopupStreak >= safeMaxStreak)
        {
            IsBackingOff = true;
            StatusMessage = $"自动关弹窗退避({state.TopPopup})";
            return AutomationAction.Wait(StatusMessage);
        }

        if (_cooldownRemaining > 0f)
        {
            return AutomationAction.Wait(StatusMessage);
        }

        AutomationAction action = ResolveDismissAction(state);
        if (action.Kind != AutomationActionKind.None)
        {
            _samePopupStreak++;
            _cooldownRemaining = Math.Max(0f, cooldownSeconds);
            DismissedCount++;
            if (!string.IsNullOrEmpty(action.Description))
            {
                StatusMessage = action.Description;
            }
        }
        else if (!string.IsNullOrEmpty(action.Description))
        {
            StatusMessage = action.Description;
        }

        return action;
    }

    private AutomationAction ResolveDismissAction(GameScreenState state)
    {
        if (state.Scene == GameSceneKind.LoginBonus)
        {
            return state.TopPopup switch
            {
                TopPopupKind.SimpleReward => _samePopupStreak < 2 && state.TopPopupSkipClickable
                    ? new AutomationAction(AutomationActionKind.ClickTopPopupLoginSkip, Description: "自动关弹窗: 跳过登录奖励演出")
                    : new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭登录奖励结算"),
                TopPopupKind.LoginBonus => _samePopupStreak < 2 && state.TopPopupSkipClickable
                    ? new AutomationAction(AutomationActionKind.ClickTopPopupLoginSkip, Description: "自动关弹窗: 跳过登录奖励")
                    : new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭登录奖励页"),
                _ => AutomationAction.Wait("待机")
            };
        }

        if (state.Scene == GameSceneKind.Home)
        {
            return state.TopPopup switch
            {
                TopPopupKind.ImageBanner => state.TopPopupCloseButtonClickable
                    ? new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭活动横幅")
                    : state.TopPopupPagerRightClickable
                        ? new AutomationAction(AutomationActionKind.ClickTopPopupPagerRight, Description: "自动关弹窗: 翻页查看公告横幅")
                        : AutomationAction.Wait("自动关弹窗: 等待公告横幅关闭按钮就绪..."),
                TopPopupKind.BrowserNewsConfirm =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "自动关弹窗: 取消公告外链跳转"),
                TopPopupKind.FriendPointGet =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭友情点弹窗"),
                TopPopupKind.LoginLimitedDaysBonus =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭限定登录奖励弹窗"),
                TopPopupKind.ExpiresSoonLimitedItem =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "自动关弹窗: 忽略临期道具提示"),
                TopPopupKind.SubscriptionUpdate =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭订阅更新提示"),
                TopPopupKind.ConvertItem =>
                    new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "自动关弹窗: 关闭过期道具转换弹窗"),
                _ => AutomationAction.Wait("待机")
            };
        }

        return AutomationAction.Wait("待机");
    }
}
