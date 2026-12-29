using System;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public static class ExceptionPopupClassifier
{
    private static readonly string[] FatalKeywords =
    {
        // Maintenance
        "メンテナンス", "维护", "維護", "maintenance",
        // Date change
        "日付が更新", "日付が変わ", "日期更新", "日期变更", "日期變更",
        // Other device login
        "他端末からのログイン", "他の端末", "其他设备", "其他設備", "异地登录",
        // Login/session expired or DMM restart
        "ログインの有効期限", "セッション", "DMM GAMES PLAYER", "再起動してください", "ゲームを終了",
        "登录已过期", "登入已過期", "重新启动", "重新啟動",
        // Version / data update / return to title
        "バージョンが更新", "データが更新", "データの更新", "タイトルに戻", "ゲームを再起動",
        "アプリケーションを再起動", "版本更新", "数据更新", "返回标题", "回到标题",
        // Storage full
        "空き容量", "ストレージ", "存储空间", "儲存空間",
        // Account / ban / terms
        "利用規約", "アカウントが", "封禁", "账号"
    };

    private static readonly string[] FatalConfirmButtonLabels =
    {
        "タイトルへ", "タイトル", "再起動", "アプリ終了", "終了",
        "返回标题", "回到标题", "重启", "退出",
        "Title", "Reboot", "Exit", "Quit"
    };

    private static readonly string[] RetryConfirmButtonLabels =
    {
        "リトライ", "再試行",
        "重试", "重試", "重新连接", "重新連線", "再试",
        "Retry"
    };

    private static readonly string[] TransientRetryBodyKeywords =
    {
        "通信がタイムアウト", "接続がタイムアウト", "タイムアウトエラー", "接続エラー", "通信エラー",
        "アセットのダウンロードに失敗", "アセットの読み込みに失敗",
        "通信超时", "连接超时", "连接错误", "网络超时",
        "timeout"
    };

    private static readonly string[] StoreReviewKeywords =
    {
        "レビュー", "ご満足", "評価", "评价", "好评"
    };

    private static readonly string[] BuildingTreeKeywords =
    {
        "研究ツリー", "強化ツリー", "研究树"
    };

    public static (GlobalPopupDisposition Disposition, string Reason) Classify(
        GlobalPopupSnapshot snapshot,
        GlobalPopupGuardContext context)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(context);

        if (snapshot.Kind is GlobalPopupKind.None or GlobalPopupKind.OtherManagedOrUnknown)
        {
            return (GlobalPopupDisposition.PassThrough, "待机");
        }

        // Reappraisal spends limited lenses: only reuse error retry and hard-pause checks,
        // leaving UsePurchasePointPopup and all other popups to WashHost's strict stop guard.
        if (context.ReappraisalActive && !context.AnyAutomationActive)
        {
            return snapshot.Kind switch
            {
                GlobalPopupKind.ErrorPopup => ClassifyErrorPopup(snapshot),
                GlobalPopupKind.WafCaptcha => (GlobalPopupDisposition.HardPauseRequired, "检测到人机验证(WAF Captcha)弹窗，请手动完成验证"),
                GlobalPopupKind.BattleSessionConfirm => (GlobalPopupDisposition.HardPauseRequired, "检测到中断战斗恢复确认弹窗，已安全暂停等待人工决定"),
                GlobalPopupKind.ExitConfirm => (GlobalPopupDisposition.HardPauseRequired, "检测到退出游戏确认弹窗，已安全暂停"),
                _ => (GlobalPopupDisposition.PassThrough, "待机")
            };
        }

        bool anyActive = context.AnyAutomationActive;

        switch (snapshot.Kind)
        {
            case GlobalPopupKind.ErrorPopup:
                return anyActive
                    ? ClassifyErrorPopup(snapshot)
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.RecommendPack:
                if (anyActive)
                {
                    return (GlobalPopupDisposition.DismissCloseOnly, "关闭推荐礼包弹窗");
                }

                if (context.AutoDismissPopupsEnabled && snapshot.IsSystemNotify == true)
                {
                    return (GlobalPopupDisposition.DismissCloseOnly, "自动关弹窗: 关闭推荐礼包弹窗");
                }

                return (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.RecommendInfo:
                if (anyActive)
                {
                    return (GlobalPopupDisposition.DismissCloseOnly, "关闭推荐礼包总览弹窗");
                }

                if (context.AutoDismissPopupsEnabled)
                {
                    return (GlobalPopupDisposition.DismissCloseOnly, "自动关弹窗: 关闭推荐礼包总览弹窗");
                }

                return (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.WafCaptcha:
                return anyActive
                    ? (GlobalPopupDisposition.HardPauseRequired, "检测到人机验证(WAF Captcha)弹窗，请手动完成验证")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.BattleSessionConfirm:
                return anyActive
                    ? (GlobalPopupDisposition.HardPauseRequired, "检测到中断战斗恢复确认弹窗，已安全暂停等待人工决定")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.ExitConfirm:
                return anyActive
                    ? (GlobalPopupDisposition.HardPauseRequired, "检测到退出游戏确认弹窗，已安全暂停")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.ConfirmButtonTwo:
                return ClassifyConfirmButtonTwo(snapshot, context);

            case GlobalPopupKind.TextNotice:
            case GlobalPopupKind.TextWithNote:
                return ClassifyTextNotice(snapshot, anyActive);

            case GlobalPopupKind.HintBox:
                if (!anyActive)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                if (ContainsAnyFatalKeyword(
                        snapshot.HookedOriginalTitle,
                        snapshot.HookedOriginalBody,
                        snapshot.LiveTitle,
                        snapshot.LiveBody))
                {
                    return (
                        GlobalPopupDisposition.HardPauseRequired,
                        BuildPauseMessage("检测到异常提示弹窗，已安全暂停", snapshot.LiveTitle, snapshot.LiveBody, snapshot.HookedOriginalTitle, snapshot.HookedOriginalBody, 0));
                }

                if (context.AbyssNavActive && !context.DailyRoutineRunning)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                return (GlobalPopupDisposition.DismissSafeNotice, "关闭提示弹窗");

            case GlobalPopupKind.VipRankUp:
                return anyActive
                    ? (GlobalPopupDisposition.DismissSafeNotice, "关闭VIP等级提升弹窗")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.PlayerLvUp:
                return anyActive
                    ? (GlobalPopupDisposition.DismissSafeNotice, "关闭玩家升级弹窗")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.EventBonusQuest:
                return anyActive
                    ? (GlobalPopupDisposition.DismissSafeNotice, "关闭奖励关卡出现提示弹窗")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.ExplorationInfoNotice:
                return anyActive
                    ? (GlobalPopupDisposition.DismissSafeNotice, "关闭探索提示弹窗")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.UnsafePurchaseConfirm:
                if (!anyActive)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                // Preserve DailyRoutineCoordinator.StepEncounterQuest exhaustion latching.
                if (context.DailyRoutineRunning &&
                    snapshot.Scene is GameSceneKind.IdleExplorationTop
                        or GameSceneKind.IdleExplorationEncounterList
                        or GameSceneKind.ExplorationResult)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                // Preserve GeneralSlRuntimeHost.InspectBattleResultRetry abort messaging.
                if (context.GeneralSlActive &&
                    !context.DailyRoutineRunning &&
                    !context.AbyssNavActive &&
                    !context.AbyssSlActive)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                // Preserve EventClearingCoordinator cancel-and-halt handling.
                if (context.EventClearingActive &&
                    !context.DailyRoutineRunning &&
                    !context.AbyssNavActive &&
                    !context.AbyssSlActive)
                {
                    return (GlobalPopupDisposition.PassThrough, "待机");
                }

                return (GlobalPopupDisposition.DismissCancelOnly, "取消非预期的付费/恢复确认弹窗");

            case GlobalPopupKind.SoundCaution:
                return context.AutoDismissPopupsEnabled
                    ? (GlobalPopupDisposition.DismissStartup, "自动关弹窗: 确认音量提醒")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.TitleMovie:
                return context.AutoDismissPopupsEnabled && snapshot.Scene == GameSceneKind.Title
                    ? (GlobalPopupDisposition.DismissStartup, "自动关弹窗: 跳过开屏PV")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.TitleStart:
                return context.AutoDismissPopupsEnabled &&
                       snapshot.Scene == GameSceneKind.Title &&
                       !context.TitleStartConsumed
                    ? (GlobalPopupDisposition.DismissStartup, "自动关弹窗: 点击封面登入")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.LoginBonus:
                return (context.AutoDismissPopupsEnabled || anyActive) && snapshot.Scene == GameSceneKind.LoginBonus
                    ? (GlobalPopupDisposition.DismissStartup, "自动关弹窗: 处理登录奖励")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.SimpleReward:
                // Only handle SimpleReward on LoginBonus; Home SimpleReward belongs to StepHomeGifts/StepIdleRewards.
                return (context.AutoDismissPopupsEnabled || anyActive) && snapshot.Scene == GameSceneKind.LoginBonus
                    ? (GlobalPopupDisposition.DismissStartup, "自动关弹窗: 处理登录奖励结算")
                    : (GlobalPopupDisposition.PassThrough, "待机");

            case GlobalPopupKind.ImageBanner:
            case GlobalPopupKind.FriendPointGet:
            case GlobalPopupKind.LoginLimitedDaysBonus:
            case GlobalPopupKind.ExpiresSoonLimitedItem:
            case GlobalPopupKind.SubscriptionUpdate:
            case GlobalPopupKind.ConvertItem:
                return (context.AutoDismissPopupsEnabled || anyActive) && snapshot.Scene == GameSceneKind.Home
                    ? (GlobalPopupDisposition.DismissStartup, FormatStartupReason(snapshot.Kind))
                    : (GlobalPopupDisposition.PassThrough, "待机");

            default:
                return (GlobalPopupDisposition.PassThrough, "待机");
        }
    }

    public static bool IsErrorConfirmSafeToRetry(
        string? confirmButtonText,
        string? liveTitle,
        string? liveBody,
        string? hookedOriginalTitle,
        string? hookedOriginalBody,
        ErrorPopupHookMetadata? metadata,
        bool cancelButtonClickable = false)
    {
        if (metadata != null)
        {
            if (metadata.Origin == ErrorPopupOriginKind.VoidRebootRequest ||
                metadata.CodeCategory == ErrorCodeCategory.FatalNonRetryable)
            {
                return false;
            }
        }

        if (ContainsAnyKeyword(confirmButtonText, FatalConfirmButtonLabels))
        {
            return false;
        }

        if (ContainsAnyFatalKeyword(
                metadata?.OriginalTitle,
                metadata?.OriginalMessage,
                hookedOriginalTitle,
                hookedOriginalBody,
                liveTitle,
                liveBody))
        {
            return false;
        }

        if (metadata != null)
        {
            if (metadata.Origin == ErrorPopupOriginKind.ClientTimeoutRetryOnly)
            {
                return true;
            }

            if (metadata.Origin == ErrorPopupOriginKind.FatalExceptionWithRetry &&
                metadata.CodeCategory == ErrorCodeCategory.RetryableTransient &&
                metadata.HasRetryCallback)
            {
                return true;
            }
        }

        bool isRetryLabel = ContainsAnyKeyword(confirmButtonText, RetryConfirmButtonLabels);
        if (!isRetryLabel)
        {
            return false;
        }

        bool isTransientBody =
            ContainsAnyKeyword(metadata?.OriginalMessage, TransientRetryBodyKeywords) ||
            ContainsAnyKeyword(hookedOriginalBody, TransientRetryBodyKeywords) ||
            ContainsAnyKeyword(liveBody, TransientRetryBodyKeywords);

        return isTransientBody || !cancelButtonClickable;
    }

    private static (GlobalPopupDisposition, string) ClassifyErrorPopup(GlobalPopupSnapshot snapshot)
    {
        ErrorPopupHookMetadata? meta = snapshot.ErrorMetadata;
        int errorCode = meta?.ErrorCode ?? 0;

        if (IsErrorConfirmSafeToRetry(
                snapshot.ConfirmButtonText,
                snapshot.LiveTitle,
                snapshot.LiveBody,
                snapshot.HookedOriginalTitle,
                snapshot.HookedOriginalBody,
                meta,
                snapshot.CancelButtonClickable))
        {
            return (GlobalPopupDisposition.RetrySystemError, "检测到可重试通信/资源异常弹窗");
        }

        string prefix = meta?.Origin == ErrorPopupOriginKind.VoidRebootRequest ||
                        meta?.CodeCategory == ErrorCodeCategory.FatalNonRetryable ||
                        ContainsAnyKeyword(snapshot.ConfirmButtonText, FatalConfirmButtonLabels) ||
                        ContainsAnyFatalKeyword(meta?.OriginalTitle, meta?.OriginalMessage, snapshot.HookedOriginalTitle, snapshot.HookedOriginalBody, snapshot.LiveTitle, snapshot.LiveBody)
            ? "检测到致命系统异常弹窗，已安全暂停"
            : "检测到未知系统异常弹窗，已安全暂停";

        string reason = BuildPauseMessage(
            prefix,
            snapshot.LiveTitle,
            snapshot.LiveBody,
            meta?.OriginalTitle ?? snapshot.HookedOriginalTitle,
            meta?.OriginalMessage ?? snapshot.HookedOriginalBody,
            errorCode);
        return (GlobalPopupDisposition.HardPauseRequired, reason);
    }

    private static (GlobalPopupDisposition, string) ClassifyConfirmButtonTwo(
        GlobalPopupSnapshot snapshot,
        GlobalPopupGuardContext context)
    {
        bool isBrowserNews =
            AutomationParsers.IsBrowserNewsConfirmText(snapshot.HookedOriginalBody) ||
            AutomationParsers.IsBrowserNewsConfirmText(snapshot.LiveBody);

        if (isBrowserNews &&
            (context.AnyAutomationActive || (context.AutoDismissPopupsEnabled && snapshot.Scene == GameSceneKind.Home)))
        {
            return (GlobalPopupDisposition.DismissCancelOnly, "取消公告外链跳转");
        }

        if (!context.AnyAutomationActive)
        {
            return (GlobalPopupDisposition.PassThrough, "待机");
        }

        if (ContainsAnyKeyword(snapshot.HookedOriginalBody, StoreReviewKeywords) ||
            ContainsAnyKeyword(snapshot.LiveBody, StoreReviewKeywords))
        {
            return (GlobalPopupDisposition.DismissCancelOnly, "取消商店评价弹窗");
        }

        if (ContainsAnyKeyword(snapshot.HookedOriginalBody, BuildingTreeKeywords) ||
            ContainsAnyKeyword(snapshot.LiveBody, BuildingTreeKeywords))
        {
            return (GlobalPopupDisposition.DismissCancelOnly, "取消研究树解锁跳转提示");
        }

        return (GlobalPopupDisposition.PassThrough, "待机");
    }

    private static (GlobalPopupDisposition, string) ClassifyTextNotice(
        GlobalPopupSnapshot snapshot,
        bool anyActive)
    {
        if (!anyActive)
        {
            return (GlobalPopupDisposition.PassThrough, "待机");
        }

        if (ContainsAnyFatalKeyword(
                snapshot.HookedOriginalTitle,
                snapshot.HookedOriginalBody,
                snapshot.LiveTitle,
                snapshot.LiveBody))
        {
            string reason = BuildPauseMessage(
                "检测到系统更新/重启提示弹窗，已安全暂停",
                snapshot.LiveTitle,
                snapshot.LiveBody,
                snapshot.HookedOriginalTitle,
                snapshot.HookedOriginalBody,
                0);
            return (GlobalPopupDisposition.HardPauseRequired, reason);
        }

        if (!(snapshot.ConfirmButtonClickable && snapshot.CancelButtonClickable))
        {
            return (GlobalPopupDisposition.DismissSafeNotice, "关闭常规提示弹窗");
        }

        return (GlobalPopupDisposition.PassThrough, "待机");
    }

    private static string FormatStartupReason(GlobalPopupKind kind) => kind switch
    {
        GlobalPopupKind.ImageBanner => "自动关弹窗: 关闭活动横幅",
        GlobalPopupKind.FriendPointGet => "自动关弹窗: 关闭友情点弹窗",
        GlobalPopupKind.LoginLimitedDaysBonus => "自动关弹窗: 关闭限定登录奖励弹窗",
        GlobalPopupKind.ExpiresSoonLimitedItem => "自动关弹窗: 忽略临期道具提示",
        GlobalPopupKind.SubscriptionUpdate => "自动关弹窗: 关闭订阅更新提示",
        GlobalPopupKind.ConvertItem => "自动关弹窗: 关闭过期道具转换弹窗",
        _ => "自动关弹窗: 关闭首登弹窗"
    };

    private static bool ContainsAnyFatalKeyword(params string?[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (ContainsAnyKeyword(values[i], FatalKeywords))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyKeyword(string? text, string[] keywords)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        for (int i = 0; i < keywords.Length; i++)
        {
            if (text.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildPauseMessage(
        string prefix,
        string? liveTitle,
        string? liveBody,
        string? originalTitle,
        string? originalBody,
        int errorCode)
    {
        string? title = FirstNonBlank(liveTitle, originalTitle);
        string? bodyLine = FirstLine(FirstNonBlank(liveBody, originalBody));

        string detail = string.Empty;
        if (!string.IsNullOrEmpty(bodyLine))
        {
            detail = bodyLine;
        }
        else if (!string.IsNullOrEmpty(title))
        {
            detail = title;
        }

        if (detail.Length > 60)
        {
            detail = detail.Substring(0, 60) + "...";
        }

        string codePart = errorCode != 0 ? $" [代码:{errorCode}]" : string.Empty;
        return string.IsNullOrEmpty(detail)
            ? $"{prefix}{codePart}"
            : $"{prefix}: {detail}{codePart}";
    }

    private static string? FirstNonBlank(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) ? first.Trim() : (!string.IsNullOrWhiteSpace(second) ? second.Trim() : null);

    private static string? FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        int nl = normalized.IndexOf('\n');
        return (nl >= 0 ? normalized.Substring(0, nl) : normalized).Trim();
    }
}
