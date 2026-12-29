using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Core;

public enum EventLifecyclePhase
{
    Upcoming,
    Opening,
    ReceivingPeriod,
    Closed
}

public enum StoryStageKind
{
    Unknown = 0,
    Novel = 1,
    Quest = 2,
    Challenge = 3,
    Boss = 4,
    Disaster = 5
}

public enum StoryDifficultyKind
{
    Unknown = 0,
    Normal = 1,
    Hard = 2,
    Nightmare = 3
}

public enum StoryStageCostKind
{
    None = 0,
    Stamina = 1,
    Ticket = 2
}

public enum EventStageStatusCode
{
    Unreleased = 0,
    Unseen = 1,
    UnCleared = 2,
    Cleared = 99
}

public enum EventClearingPopupKind
{
    None,
    ImageBanner,
    StoryPlayConfirm,
    NovelSkipConfirm,
    StoryEventQuestDetail,
    StaminaRecovery,
    ClearReward,
    RewardPopup,
    EquipmentDisassemblyResult,
    EquipmentMileageLevelUp,
    EquipmentDisassemblyConfirm,
    UnsafePurchaseConfirm,
    SafeNoticeText,
    Unknown
}

public enum EventClearingActionKind
{
    None,
    ClickFooterQuestSelect,
    ClickHeaderBack,
    ClickQuestSelectBannerLeft,
    ClickQuestSelectBannerRight,
    ClickQuestSelectEventBanner,
    ClickStoryEventMainTab,
    ClickStoryEventDifficultyTab,
    ScrollStoryListToIndex,
    ClickStoryPlayButton,
    ScrollStageListToIndex,
    ClickStageChallengeButton,
    ClickNovelSkip,
    ClickTopPopupConfirm,
    ClickTopPopupCancel,
    ClickTopPopupClose,
    ClickTopPopupPagerRight,
    ClickExplorationResultNext,
    ClickDisasterResultNext
}

public enum EventClearingStartResultKind
{
    Started,
    BlockedByGeneralSl,
    AlreadyRunning,
    NotReady,
    InvalidEvent
}

public enum StoryEventPlanOutcome
{
    PlayStory,
    ChallengeBattle,
    AllCleared,
    BlockedByUnreadStory,
    BlockedByInsufficientTickets,
    NoPlayableStage
}

public sealed record QuestSelectEventBannerState(
    bool IsLoaded,
    bool IsPlayingAnimation,
    int FocusPageIndex,
    int PageCount,
    int? TargetEventPageIndex,
    bool TargetBannerVisibleOnFocusPage,
    bool TargetBannerClickable,
    bool TargetBannerLocked,
    bool TargetBannerReceivingPeriod,
    bool LeftButtonClickable,
    bool RightButtonClickable);

public sealed record StoryEventTabSnapshot(
    StoryStageKind StageType,
    int TabIndex,
    bool IsSelected,
    bool IsLocked,
    bool IsClickable);

public sealed record StoryEventDifficultyTabSnapshot(
    StoryDifficultyKind Difficulty,
    int TabIndex,
    bool IsSelected,
    bool IsLocked,
    bool IsClickable);

public sealed record StoryEventStoryItemSnapshot(
    int Index,
    long StageId,
    string Title,
    EventStageStatusCode Status,
    bool IsPlayButtonVisible,
    bool IsPlayButtonClickable);

public sealed record StoryEventStageItemSnapshot(
    int Index,
    long StageId,
    StoryStageKind StageType,
    StoryDifficultyKind Difficulty,
    string Title,
    EventStageStatusCode Status,
    StoryStageCostKind CostType,
    int CostAmount,
    bool IsChallengeButtonVisible,
    bool IsChallengeButtonClickable);

public sealed record StoryEventScreenSnapshot(
    bool IsLoaded,
    long ActiveEventId,
    bool IsStageOpen,
    bool IsReceivingPeriod,
    StoryStageKind ActiveMainTab,
    StoryDifficultyKind ActiveDifficultyTab,
    IReadOnlyList<StoryEventTabSnapshot> MainTabs,
    IReadOnlyList<StoryEventDifficultyTabSnapshot> DifficultyTabs,
    IReadOnlyList<StoryEventStoryItemSnapshot> Stories,
    IReadOnlyList<StoryEventStageItemSnapshot> CurrentTabStages,
    IReadOnlyList<StoryEventStageItemSnapshot> AllStages,
    int? BossTicketAmount)
{
    public IReadOnlyList<StoryEventTabSnapshot> SafeMainTabs => MainTabs ?? Array.Empty<StoryEventTabSnapshot>();
    public IReadOnlyList<StoryEventDifficultyTabSnapshot> SafeDifficultyTabs => DifficultyTabs ?? Array.Empty<StoryEventDifficultyTabSnapshot>();
    public IReadOnlyList<StoryEventStoryItemSnapshot> SafeStories => Stories ?? Array.Empty<StoryEventStoryItemSnapshot>();
    public IReadOnlyList<StoryEventStageItemSnapshot> SafeCurrentTabStages => CurrentTabStages ?? Array.Empty<StoryEventStageItemSnapshot>();
    public IReadOnlyList<StoryEventStageItemSnapshot> SafeAllStages => AllStages ?? Array.Empty<StoryEventStageItemSnapshot>();
}

public sealed record NovelScreenSnapshot(
    bool IsLoaded,
    bool IsEnd,
    bool IsButtonEnable,
    bool IsSkipButtonClickable);

public sealed record BattleResultSnapshot(
    bool IsLoaded,
    BattleOutcomeKind Outcome,
    bool IsNextButtonClickable);

public sealed record EventClearingScreenState(
    GameSceneKind Scene = GameSceneKind.Unknown,
    string RawSceneName = "",
    bool IsInputBlocked = false,
    bool HasGlobalFooter = false,
    bool HasGlobalBackButton = false,
    EventClearingPopupKind TopPopup = EventClearingPopupKind.None,
    string? TopPopupTypeName = null,
    bool TopPopupIsClosing = false,
    bool TopPopupConfirmClickable = false,
    bool TopPopupCancelClickable = false,
    bool TopPopupCloseClickable = false,
    bool TopPopupPagerRightClickable = false,
    QuestSelectEventBannerState? QuestSelectBanner = null,
    StoryEventScreenSnapshot? StoryEvent = null,
    NovelScreenSnapshot? Novel = null,
    BattleResultSnapshot? ExplorationResult = null,
    BattleResultSnapshot? DisasterResult = null);

public sealed record EventClearingAction(
    EventClearingActionKind Kind,
    int TargetIndex = -1,
    long TargetId = 0,
    string Description = "")
{
    public static EventClearingAction None(string description = "") =>
        new(EventClearingActionKind.None, -1, 0, description);
}

public sealed record StoryEventPlanResult(
    StoryEventPlanOutcome Outcome,
    StoryEventStoryItemSnapshot? StoryTarget = null,
    StoryEventStageItemSnapshot? StageTarget = null,
    string Reason = "");

public sealed record EventClearingOptions(
    bool SkipStory = false,
    float ActionCooldownSeconds = 0.65f,
    float StepTimeoutSeconds = 25f,
    float BattleTimeoutSeconds = 360f,
    int MaxConsecutiveSameAction = 8);

public sealed class EventProgressDto
{
    public int Total { get; set; }
    public int Cleared { get; set; }
    public int UnCleared { get; set; }
    public int Unseen { get; set; }
    public int Unreleased { get; set; }
    public int StoryTotal { get; set; }
    public int StoryCleared { get; set; }
    public int BattleTotal { get; set; }
    public int BattleCleared { get; set; }
    public int PendingUnlockedBattles { get; set; }
    public int PendingUnlockedStories { get; set; }
}

public sealed class EventCatalogItemDto
{
    public long EventId { get; set; }
    public int Type { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Phase { get; set; } = "closed";
    public string OpenAt { get; set; } = string.Empty;
    public string EndAt { get; set; } = string.Empty;
    public string CloseAt { get; set; } = string.Empty;
    public bool Supported { get; set; }
    public bool? IsFeatureUnlocked { get; set; }
    public bool? IsJoined { get; set; }
    public bool CanStart { get; set; }
    public string? UnavailableReason { get; set; }
    public EventProgressDto Progress { get; set; } = new();
}

public sealed class EventClearingCatalogResponse
{
    public bool Ready { get; set; }
    public string? ServerTimeText { get; set; }
    public List<EventCatalogItemDto> Events { get; set; } = new();
}

public sealed class EventClearingStatusDto
{
    public string Status { get; set; } = AutomationRunStatus.Idle.ToString();
    public long RunSeq { get; set; }
    public string StatusMessage { get; set; } = "就绪";
    public bool SkipStory { get; set; }
    public long? TargetEventId { get; set; }
    public string? TargetEventName { get; set; }
    public string? TargetEventType { get; set; }
    public string? CurrentStageName { get; set; }
    public int ClearedBattlesThisRun { get; set; }
    public int ClearedStoriesThisRun { get; set; }
    public bool BlockedByGeneralSl { get; set; }
    public string? StopReason { get; set; }
    public List<AutomationActivityEntry> RecentActivities { get; set; } = new();
}

public sealed record EventClearingStartOutcome(
    EventClearingStartResultKind Result,
    string? ErrorMessage,
    EventClearingStatusDto Status);
