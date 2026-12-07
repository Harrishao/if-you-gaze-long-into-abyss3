using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public enum Mvp1TaskKind
{
    IdleRewards,
    HomeGifts,
    UnionRequest,
    Disaster
}

public enum AutomationRunStatus
{
    Idle,
    Running,
    Completed,
    Halted,
    Stopped
}

public enum GameSceneKind
{
    Unknown,
    Home,
    QuestSelect,
    UnionRequest,
    DisasterTop,
    DisasterBattle,
    DisasterResult
}

public enum TopPopupKind
{
    None,
    SimpleReward,
    IdleReward,
    ClearReward,
    SkipReward,
    UnionRequestDetail,
    UnionRequestSkipConfirm,
    DisasterDetail,
    SimpleSkipConfirm,
    ConfirmNoteButton2,
    Unknown
}

public enum IdleRewardsBoxState
{
    Unknown,
    Empty,
    Claimable
}

public sealed record Mvp1RunOptions(
    bool RunIdleRewards = true,
    bool RunHomeGifts = true,
    bool RunUnionRequest = true,
    bool RunDisaster = true,
    float ActionCooldownSeconds = 0.65f,
    float StepTimeoutSeconds = 20f,
    float BattleTimeoutSeconds = 360f,
    int MaxConsecutiveSameAction = 8);

public sealed record HomeGiftCandidate(
    long CharacterId,
    long VisitorId,
    bool IsFixedCharacter,
    int EventTypeCode,
    bool HasEvent,
    bool HasStoryEventBubble)
{
    public bool IsSafeDailyGift =>
        HasEvent &&
        !HasStoryEventBubble &&
        (EventTypeCode == 2 || EventTypeCode == 3);
}

public sealed record UnionTowerState(
    int Index,
    string UnionKey,
    bool IsOpen,
    int RemainingCount,
    int MaxCount,
    bool CanChallenge,
    bool CanSkip,
    bool IsEntryButtonClickable = true);

public sealed record DisasterSlotState(
    int SlotIndex,
    bool IsDisasterSet,
    bool IsSpecialBoss,
    bool IsNormalAreaUiActive,
    bool IsSpecialLvBadgeActive)
{
    public bool IsSafeNormalDisaster =>
        IsDisasterSet &&
        !IsSpecialBoss &&
        IsNormalAreaUiActive &&
        !IsSpecialLvBadgeActive;
}

public sealed record GameScreenState(
    GameSceneKind Scene = GameSceneKind.Unknown,
    string RawSceneName = "",
    bool IsInputBlocked = false,
    bool HasGlobalFooter = false,
    bool HasGlobalBackButton = false,
    TopPopupKind TopPopup = TopPopupKind.None,
    string? TopPopupTypeName = null,
    bool TopPopupIsClosing = false,
    bool TopPopupHasConfirmButton = false,
    bool TopPopupHasCancelButton = false,
    bool TopPopupSkipButtonReady = false,
    bool TopPopupSkipMaxReady = false,
    bool TopPopupDisasterIsSpecialBoss = false,
    IdleRewardsBoxState IdleRewardsBox = IdleRewardsBoxState.Unknown,
    IReadOnlyList<HomeGiftCandidate>? HomeGiftCandidates = null,
    int? QuestSelectUnionRemaining = null,
    int? QuestSelectDisasterRemaining = null,
    IReadOnlyList<UnionTowerState>? UnionTowers = null,
    IReadOnlyList<DisasterSlotState>? DisasterSlots = null,
    bool DisasterTopHasPlayingAnimation = false)
{
    public IReadOnlyList<HomeGiftCandidate> SafeHomeGiftCandidates =>
        HomeGiftCandidates ?? Array.Empty<HomeGiftCandidate>();

    public IReadOnlyList<UnionTowerState> SafeUnionTowers =>
        UnionTowers ?? Array.Empty<UnionTowerState>();

    public IReadOnlyList<DisasterSlotState> SafeDisasterSlots =>
        DisasterSlots ?? Array.Empty<DisasterSlotState>();
}

public enum AutomationActionKind
{
    None,
    ClickFooterHome,
    ClickFooterQuestSelect,
    ClickHeaderBack,
    ClickIdleRewardsBox,
    TriggerHomeGift,
    ClickQuestSelectUnionRequest,
    ClickQuestSelectDisaster,
    ClickUnionTowerChallenge,
    ClickDisasterSlot,
    ClickTopPopupClose,
    ClickTopPopupCancel,
    ClickTopPopupConfirm,
    ClickTopPopupSkip,
    ClickTopPopupSkipMax,
    ClickDisasterResultNext
}

public sealed record AutomationAction(
    AutomationActionKind Kind,
    int TargetIndex = -1,
    long TargetCharacterId = 0,
    long TargetVisitorId = 0,
    bool TargetIsFixedCharacter = false,
    string Description = "")
{
    public static AutomationAction Wait(string reason) =>
        new(AutomationActionKind.None, Description: reason);
}
