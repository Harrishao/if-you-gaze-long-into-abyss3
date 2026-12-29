using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public enum TaskFlowKind
{
    DailyRoutine,
    RewardClaim
}

public enum TaskKind
{
    IdleRewards,
    HomeGifts,
    FreeGems,
    UnionRequest,
    Disaster,
    EncounterQuest,
    Mission,
    PresentBox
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
    Title,
    LoginBonus,
    Home,
    HomeMission,
    ShopTop,
    PaymentShop,
    QuestSelect,
    UnionRequest,
    DisasterTop,
    DisasterBattle,
    DisasterResult,
    IdleExplorationTop,
    IdleExplorationEncounterList,
    ExplorationBattle,
    ExplorationResult,
    StoryEvent,
    Novel
}

public enum TopPopupKind
{
    None,
    SimpleReward,
    IdleReward,
    ClearReward,
    SkipReward,
    ItemReceived,
    PlayerLvUp,
    LoginBonus,
    ImageBanner,
    BrowserNewsConfirm,
    FriendPointGet,
    LoginLimitedDaysBonus,
    ExpiresSoonLimitedItem,
    SubscriptionUpdate,
    ConvertItem,
    PaymentConfirm,
    PresentBox,
    PresentBoxSingleNote,
    UnionRequestDetail,
    UnionRequestSkipConfirm,
    DisasterDetail,
    ExplorationQuestDetail,
    SimpleSkipConfirm,
    ConfirmNoteButton2,
    UsePurchasePoint,
    EncounterNoticeText,
    ExplorationInfoNotice,
    EquipmentDisassemblyResult,
    EquipmentMileageLevelUp,
    EquipmentDisassemblyConfirm,
    RecommendPack,
    RecommendInfo,
    ErrorPopupRetryable,
    ErrorPopupFatal,
    VipRankUp,
    EventBonusQuest,
    SafeNoticeText,
    WafCaptcha,
    BattleSessionConfirm,
    ExitConfirm,
    Unknown
}

public enum IdleRewardsBoxState
{
    Unknown,
    Empty,
    Claimable
}

public enum EncounterQuestCategory
{
    Default = 0,
    Campaign = 1,
    CampaignBonus = 2
}

public enum BattleOutcomeKind
{
    Unknown = 0,
    Win = 1,
    Lose = 2
}

public sealed record RunOptions(
    bool RunIdleRewards = true,
    bool RunHomeGifts = true,
    bool RunFreeGems = true,
    bool RunUnionRequest = true,
    bool RunDisaster = true,
    bool RunEncounterQuest = true,
    bool RunMission = true,
    bool RunPresentBox = true,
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
        IsFixedCharacter &&
        HasEvent &&
        !HasStoryEventBubble &&
        EventTypeCode == 2;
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

public sealed record PaymentSubTabState(
    int TabIndex,
    int CategoryType,
    bool IsSelected,
    bool IsActive,
    bool IsClickable,
    bool HasPurchasableFreeItem);

public sealed record PaymentFreeItemCandidate(
    int ItemIndex,
    long PaymentMasterId,
    int SubCategoryType,
    bool IsFree,
    int Cost,
    bool IsRemainingStock,
    bool IsClickable)
{
    public bool IsSafeClaimableFreeItem =>
        IsFree && Cost == 0 && IsRemainingStock && IsClickable;
}

public sealed record PresentBoxPopupState(
    int CurrentTabIndex,
    bool IsBatchReceiveClickable,
    bool IsEmpty,
    int DisplayedUnclaimedCount,
    bool DeadlineTabClickable,
    bool NonDeadlineTabClickable);

public sealed record HomeMissionState(
    bool IsLoaded,
    int UnreceivedCount,
    bool IsBulkReceiveClickable);

public sealed record EncounterRewardEntry(
    int ContentTypeCode,
    int ItemTypeCode,
    int Amount);

public sealed record EncounterQuestItemState(
    int Index,
    long TEncounterQuestId,
    long MEncounterQuestId,
    EncounterQuestCategory Category,
    bool IsExpReward,
    int PrimaryRewardAmount,
    int TotalRewardAmount,
    bool CanSkip,
    bool IsTimeOver,
    bool IsChallengeButtonClickable);

public sealed record IdleExplorationTopState(
    bool IsLoaded,
    int EncounterCount,
    int? RemainingChallengeCount,
    bool IsEncounterListButtonClickable);

public sealed record EncounterQuestListState(
    bool IsLoaded,
    int RemainingChallengeCount,
    int MaxChallengeCount,
    IReadOnlyList<EncounterQuestItemState> Quests);

public sealed record ExplorationResultState(
    bool IsLoaded,
    BattleOutcomeKind Outcome,
    bool IsNextButtonClickable);

public sealed record GameScreenState(
    GameSceneKind Scene = GameSceneKind.Unknown,
    string RawSceneName = "",
    bool IsInputBlocked = false,
    bool HasGlobalFooter = false,
    bool HasGlobalBackButton = false,
    bool HasHeaderAddGoldButton = false,
    TopPopupKind TopPopup = TopPopupKind.None,
    string? TopPopupTypeName = null,
    bool TopPopupIsClosing = false,
    bool TopPopupHasConfirmButton = false,
    bool TopPopupHasCancelButton = false,
    bool TopPopupSkipButtonReady = false,
    bool TopPopupSkipMaxReady = false,
    bool TopPopupDisasterIsSpecialBoss = false,
    bool TopPopupPaymentIsSafeFree = false,
    bool TopPopupCloseButtonClickable = false,
    bool TopPopupPagerRightClickable = false,
    bool TopPopupSkipClickable = false,
    IdleRewardsBoxState IdleRewardsBox = IdleRewardsBoxState.Unknown,
    IReadOnlyList<HomeGiftCandidate>? HomeGiftCandidates = null,
    bool? HomeHasClearMission = null,
    int? HomePresentCount = null,
    bool HomeMissionButtonClickable = false,
    bool HomePresentBoxButtonClickable = false,
    int? QuestSelectUnionRemaining = null,
    int? QuestSelectDisasterRemaining = null,
    IReadOnlyList<UnionTowerState>? UnionTowers = null,
    IReadOnlyList<DisasterSlotState>? DisasterSlots = null,
    bool DisasterTopHasPlayingAnimation = false,
    bool PaymentShopLoaded = false,
    int PaymentShopCurrentSubCategory = -1,
    IReadOnlyList<PaymentSubTabState>? PaymentSubTabs = null,
    IReadOnlyList<PaymentFreeItemCandidate>? PaymentFreeItems = null,
    PresentBoxPopupState? PresentBox = null,
    HomeMissionState? HomeMission = null,
    IdleExplorationTopState? IdleExplorationTop = null,
    EncounterQuestListState? EncounterQuestList = null,
    ExplorationResultState? ExplorationResult = null)
{
    public IReadOnlyList<HomeGiftCandidate> SafeHomeGiftCandidates =>
        HomeGiftCandidates ?? Array.Empty<HomeGiftCandidate>();

    public IReadOnlyList<UnionTowerState> SafeUnionTowers =>
        UnionTowers ?? Array.Empty<UnionTowerState>();

    public IReadOnlyList<DisasterSlotState> SafeDisasterSlots =>
        DisasterSlots ?? Array.Empty<DisasterSlotState>();

    public IReadOnlyList<PaymentSubTabState> SafePaymentSubTabs =>
        PaymentSubTabs ?? Array.Empty<PaymentSubTabState>();

    public IReadOnlyList<PaymentFreeItemCandidate> SafePaymentFreeItems =>
        PaymentFreeItems ?? Array.Empty<PaymentFreeItemCandidate>();
}

public enum AutomationActionKind
{
    None,
    ClickFooterHome,
    ClickFooterQuestSelect,
    ClickHeaderBack,
    ClickHeaderAddGold,
    ClickShopTopPaymentEntry,
    ClickPaymentSubTab,
    ClickPaymentFreeItem,
    ClickHomeMissionButton,
    ClickMissionBulkReceive,
    ClickHomePresentBoxButton,
    ClickPresentBoxTab,
    ClickPresentBoxBatchReceive,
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
    ClickTopPopupPagerRight,
    ClickTopPopupLoginSkip,
    ClickRecommendPopupClose,
    ClickErrorPopupRetry,
    ClickDisasterResultNext,
    ClickFooterExploration,
    ClickIdleExplorationEncounterEntry,
    ScrollEncounterQuestIntoView,
    ClickEncounterQuestChallenge,
    ClickExplorationResultNext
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

public sealed record DailyRoutineCheckpoint(
    TaskFlowKind Flow,
    TaskKind? CurrentTask,
    bool ReturningHomeAtEnd,
    IReadOnlyList<TaskKind> RemainingTasks,
    IReadOnlyList<TaskKind> CompletedTasks,
    IReadOnlyList<string> SummaryNotes,
    AutomationRunStatus InterruptedStatus,
    string Reason,
    DateTimeOffset InterruptedAtUtc)
{
    public bool HasRemainingWork =>
        CurrentTask.HasValue || RemainingTasks.Count > 0 || ReturningHomeAtEnd;
}
