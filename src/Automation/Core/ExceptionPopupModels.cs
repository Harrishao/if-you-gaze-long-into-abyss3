using System;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public enum ErrorPopupOriginKind
{
    Unknown,
    ClientTimeoutRetryOnly,
    AsyncRequest,
    FatalExceptionWithRetry,
    FatalExceptionNoRetry,
    VoidRebootRequest
}

public enum ErrorCodeCategory
{
    None,
    RetryableTransient,
    FatalNonRetryable,
    Unknown
}

public sealed record ErrorPopupHookMetadata(
    ErrorPopupOriginKind Origin,
    ErrorCodeCategory CodeCategory,
    int ErrorCode,
    bool HasRetryCallback,
    string? OriginalTitle,
    string? OriginalMessage);

public enum GlobalPopupKind
{
    None,
    ErrorPopup,
    RecommendPack,
    RecommendInfo,
    WafCaptcha,
    BattleSessionConfirm,
    ExitConfirm,
    SoundCaution,
    TitleMovie,
    TitleStart,
    LoginBonus,
    SimpleReward,
    ImageBanner,
    ConfirmButtonTwo,
    FriendPointGet,
    LoginLimitedDaysBonus,
    ExpiresSoonLimitedItem,
    SubscriptionUpdate,
    ConvertItem,
    VipRankUp,
    PlayerLvUp,
    EventBonusQuest,
    ExplorationInfoNotice,
    HintBox,
    TextNotice,
    TextWithNote,
    UnsafePurchaseConfirm,
    OtherManagedOrUnknown
}

public enum GlobalPopupDisposition
{
    PassThrough,
    RetrySystemError,
    DismissCloseOnly,
    DismissCancelOnly,
    DismissSafeNotice,
    DismissStartup,
    HardPauseRequired
}

public enum GlobalPopupActionKind
{
    None,
    ClickErrorPopupRetry,
    ClickRecommendPopupClose,
    ClickTopPopupClose,
    ClickTopPopupCancel,
    ClickTopPopupPagerRight,
    ClickTopPopupLoginSkip,
    ClickSoundCautionConfirm,
    ClickTitleMovieSkip,
    ClickTitleStart
}

public sealed record GlobalPopupSnapshot(
    GameSceneKind Scene = GameSceneKind.Unknown,
    string RawSceneName = "",
    bool IsInputBlocked = false,
    GlobalPopupKind Kind = GlobalPopupKind.None,
    string? TypeName = null,
    bool IsClosing = false,
    bool IsSystemUiLayer = false,
    string? LiveTitle = null,
    string? LiveBody = null,
    string? ConfirmButtonText = null,
    string? CancelButtonText = null,
    bool ConfirmButtonClickable = false,
    bool CancelButtonClickable = false,
    bool CloseButtonClickable = false,
    bool PagerRightClickable = false,
    bool SkipClickable = false,
    bool? IsSystemNotify = null,
    ErrorPopupHookMetadata? ErrorMetadata = null,
    string? HookedOriginalTitle = null,
    string? HookedOriginalBody = null);

public sealed record GlobalPopupGuardContext(
    bool AutoDismissPopupsEnabled = false,
    bool DailyRoutineRunning = false,
    bool AbyssNavActive = false,
    bool AbyssSlActive = false,
    bool GeneralSlActive = false,
    bool ReappraisalActive = false,
    bool EventClearingActive = false,
    bool TitleStartConsumed = false)
{
    public bool AnyAutomationActive =>
        DailyRoutineRunning || AbyssNavActive || AbyssSlActive || GeneralSlActive || EventClearingActive;
}

public sealed record GlobalPopupDecision(
    GlobalPopupDisposition Disposition,
    GlobalPopupActionKind Action = GlobalPopupActionKind.None,
    bool InterceptFrame = false,
    bool TriggerHardPause = false,
    string Description = "",
    string? PauseReason = null)
{
    public static GlobalPopupDecision PassThrough(string description = "待机") =>
        new(GlobalPopupDisposition.PassThrough, GlobalPopupActionKind.None, InterceptFrame: false, TriggerHardPause: false, Description: description);
}
