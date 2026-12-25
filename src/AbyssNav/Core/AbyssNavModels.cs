using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public enum AbyssNavState
{
    Idle,
    Running,
    YieldingToSl,
    PausedNoRoute,
    PausedNeedCodePicker,
    PausedWaitingBoost,
    PausedOutOfTickets,
    PausedTargetFloorReached,
    PausedUnsupportedMode,
    PausedError
}

public enum AbyssNodeType
{
    Unknown = 0,
    Battle = 1,
    BattleBoss = 2,
    BattleMiniBoss = 3,
    Event = 4,
    Recovery = 5,
    Shop = 6,
    Treasure = 7,
    Default = 8,
    Roulette = 9,
    GreedAltar = 10
}

public enum AbyssNavPopupKind
{
    None,
    RecoverPopup,
    EventPopup,
    TreasurePopup,
    ShopPopup,
    ShopConfirmPopup,
    CodeSelectPopup,
    SkipPopup,
    ContinueConfirmPopup,
    BoostConfirmPopup,
    CodeReceivedPopup,
    HintBoxPopup,
    ContentAcquiredPopup
}

public enum AbyssNavCommandKind
{
    None,
    ClickMapNode,
    SelectRecoveryChoice,
    SelectEventOption,
    SelectTreasureOption,
    SelectCodeOption,
    BuyShopItem,
    ConfirmShopPurchase,
    CloseShop,
    CancelSkipPopup,
    ConfirmContinue,
    CancelContinue,
    ConfirmBoost,
    DismissPopup
}

public sealed class AbyssPartyMemberSnapshot
{
    public int PartyIndex { get; set; }
    public long CharacterId { get; set; }
    public int PartyPosition { get; set; }
    public bool IsAlive { get; set; }
    public double? HpPercent { get; set; }
    public int Power { get; set; }
}

public sealed class AbyssTelemetrySnapshot
{
    public int? FloorLevel { get; set; }
    public int? FloorIndex { get; set; }
    public int? ErosionPoint { get; set; }
    public int? MaxErosionPoint { get; set; }
    public int? PeakErosionPoint { get; set; }
    public bool IsErosionAnomalous { get; set; }
    public string ErosionSource { get; set; } = string.Empty;
    public List<AbyssPartyMemberSnapshot> PartyMembers { get; set; } = new();
    public int AliveCount { get; set; }
    public double? MinAliveHpPercent { get; set; }
    public double? MaxAliveHpPercent { get; set; }
    public double? AvgAliveHpPercent { get; set; }
    public int? NetherGold { get; set; }
    public int? TreasureKey { get; set; }
    public int? TicketCount { get; set; }
    public int? FreeStack { get; set; }
    public int? AvailablePlayCount { get; set; }
    public int? UsedTicket { get; set; }
    public int EffectiveMultiplier { get; set; } = 1;
    public bool? CanNetherBoost { get; set; }
    public bool HasErosionReduceCode30024 { get; set; }
    public bool HasErosionEnhanceCode40024 { get; set; }
    public List<string> Diagnostics { get; set; } = new();
}

public sealed class AbyssEventOptionSnapshot
{
    public long PartId { get; set; }
    public int SlotIndex { get; set; }
    public string SelectText { get; set; } = string.Empty;
    public string EffectText { get; set; } = string.Empty;
    public string OfficialSummaryText { get; set; } = string.Empty;
    public int TargetType1 { get; set; }
    public int TargetType2 { get; set; }
    public int TargetType3 { get; set; }
    public long Param1 { get; set; }
    public long Param2 { get; set; }
    public long Param3 { get; set; }
    public int ContentType { get; set; }
    public long ContentId { get; set; }
    public int Amount { get; set; }
    public bool IsRoulette { get; set; }
    public string RouletteSuccessRateText { get; set; } = string.Empty;
    public bool IsSelectable { get; set; } = true;
    public string NotEnoughText { get; set; } = string.Empty;
}

public sealed class AbyssShopItemSnapshot
{
    public long ShopContentId { get; set; }
    public int SlotIndex { get; set; }
    public int ContentType { get; set; }
    public long ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Price { get; set; }
    public int CurrencyType { get; set; }
    public int Rarity { get; set; }
    public int Amount { get; set; } = 1;
    public bool IsEquipmentBag { get; set; }
    public int? EquipmentType { get; set; }
    public int? BagRank { get; set; }
    public bool IsAppraisalLens { get; set; }
    public bool SoldOut { get; set; }
    public bool MatchesSlRule { get; set; }
}

public sealed class AbyssMapNodeSnapshot
{
    public string NodeKey { get; set; } = string.Empty;
    public long MapFloorId { get; set; }
    public long ExtendId { get; set; }
    public int FloorLevel { get; set; }
    public int FloorIndex { get; set; }
    public int FloorPosition { get; set; }
    public int RawFloorType { get; set; }
    public AbyssNodeType NodeType { get; set; }
    public bool IsUnlocked { get; set; }
    public bool IsVisited { get; set; }
    public bool IsCurrent { get; set; }
    public int CodeDropRatio { get; set; }
    public List<string> NextKeys { get; set; } = new();
    public string DetailSummary { get; set; } = string.Empty;
    public long? EventId { get; set; }
    public List<AbyssEventOptionSnapshot> EventOptions { get; set; } = new();
    public List<AbyssShopItemSnapshot> ShopItems { get; set; } = new();
}

public sealed class AbyssNodeChoicePlan
{
    public string NodeKey { get; set; } = string.Empty;
    public AbyssNodeType NodeType { get; set; }
    public string ChosenKind { get; set; } = string.Empty;
    public long? OptionPartId { get; set; }
    public int? OptionSlotIndex { get; set; }
    public List<long> ShopPurchaseIds { get; set; } = new();
    public string Reason { get; set; } = string.Empty;
    public int ProjectedErosion { get; set; }
    public int ProjectedAliveCount { get; set; }
    public double ProjectedRisk { get; set; }
}

public sealed class AbyssRoutePlan
{
    public bool Available { get; set; }
    public AbyssMode Mode { get; set; } = AbyssMode.Nether1;
    public bool IsFeasible { get; set; }
    public string? FailureReason { get; set; }
    public int StrongScore { get; set; }
    public int NormalScore { get; set; }
    public int StrongEnemyCount { get; set; }
    public int NormalBattleCount { get; set; }
    public int ShopMatchedBuyCount { get; set; }
    public int KeyedTreasureCount { get; set; }
    public int EffectiveMultiplier { get; set; } = 1;
    public int EndErosion { get; set; }
    public int EndAliveCount { get; set; }
    public double? EndMinAliveHp { get; set; }
    public double PathRisk { get; set; }
    public List<string> PathNodeKeys { get; set; } = new();
    public List<AbyssNodeChoicePlan> NodeChoices { get; set; } = new();
    public List<string> Diagnostics { get; set; } = new();
}

public sealed class AbyssMapSnapshot
{
    public bool Available { get; set; }
    public AbyssMode Mode { get; set; } = AbyssMode.Nether1;
    public int? FloorLevel { get; set; }
    public string? CurrentNodeKey { get; set; }
    public int? StartFloorLevel { get; set; }
    public int? MaxTotalFloorSize { get; set; }
    public List<string> VisitedNodeKeys { get; set; } = new();
    public AbyssTelemetrySnapshot? Telemetry { get; set; }
    public List<AbyssMapNodeSnapshot> Nodes { get; set; } = new();
    public AbyssRoutePlan? Plan { get; set; }
    public string? Error { get; set; }
}

public sealed class AbyssNavStatusSnapshot
{
    public bool Enabled { get; set; }
    public AbyssNavState State { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public AbyssMode? ActiveMode { get; set; }
    public int TripleTicketStartFloor { get; set; } = 90;
    public bool EnableSmartTripleTicket { get; set; } = true;
    public int? TargetFloorLimit { get; set; }
    public int? FloorLevel { get; set; }
    public int? ErosionPoint { get; set; }
    public int? MaxErosionPoint { get; set; }
    public bool IsErosionAnomalous { get; set; }
    public int AliveCount { get; set; }
    public int PartyMemberCount { get; set; }
    public double? MinAliveHpPercent { get; set; }
    public double? MaxAliveHpPercent { get; set; }
    public int? UsedTicket { get; set; }
    public int EffectiveMultiplier { get; set; } = 1;
    public bool? CanNetherBoost { get; set; }
    public int? TicketCount { get; set; }
    public int? AvailablePlayCount { get; set; }
    public int? NetherGold { get; set; }
    public int? TreasureKey { get; set; }
    public bool HasFeasiblePlan { get; set; }
    public string? PlanSummary { get; set; }
}

public sealed class AbyssNavSettings
{
    public bool Enabled { get; set; }
    public int TripleTicketStartFloor { get; set; } = 90;
    public bool EnableSmartTripleTicket { get; set; } = true;
    public int? TargetFloorLimit { get; set; }

    public AbyssNavSettings Clone() => new()
    {
        Enabled = Enabled,
        TripleTicketStartFloor = TripleTicketStartFloor,
        EnableSmartTripleTicket = EnableSmartTripleTicket,
        TargetFloorLimit = TargetFloorLimit
    };
}

public sealed class AbyssNavSettingsPatch
{
    public bool? Enabled { get; set; }
    public int? TripleTicketStartFloor { get; set; }
    public bool? EnableSmartTripleTicket { get; set; }
    public int? TargetFloorLimit { get; set; }
    public bool HasTargetFloorLimit { get; set; }
}

public sealed class AbyssCodePickContext
{
    public AbyssMode Mode { get; set; } = AbyssMode.Nether1;
    public int? FloorLevel { get; set; }
    public string? CurrentNodeKey { get; set; }
    public AbyssTelemetrySnapshot? Telemetry { get; set; }
    public int CandidateCount { get; set; }
    public List<string> CandidateSummaries { get; set; } = new();
}

public sealed class AbyssCodePickDecision
{
    public bool ShouldPause { get; set; }
    public int? SelectedIndex { get; set; }
    public string Reason { get; set; } = string.Empty;

    public static AbyssCodePickDecision Pause(string reason) => new()
    {
        ShouldPause = true,
        SelectedIndex = null,
        Reason = reason
    };

    public static AbyssCodePickDecision Select(int index, string reason) => new()
    {
        ShouldPause = false,
        SelectedIndex = index,
        Reason = reason
    };
}

public interface IAbyssCodePicker
{
    AbyssCodePickDecision PickCode(AbyssCodePickContext context);
}

public sealed class PauseForManualCodePicker : IAbyssCodePicker
{
    public AbyssCodePickDecision PickCode(AbyssCodePickContext context)
    {
        int count = context?.CandidateCount ?? 0;
        string reason = count > 0
            ? $"检测到代码选择弹窗（{count} 项），已暂停等待手动选择"
            : "检测到代码选择弹窗，已暂停等待手动选择";
        return AbyssCodePickDecision.Pause(reason);
    }
}

public sealed class AbyssContinueTicketDecision
{
    public bool CanProceed { get; set; }
    public int TargetTickets { get; set; }
    public AbyssNavState? PauseState { get; set; }
    public string Reason { get; set; } = string.Empty;

    public static AbyssContinueTicketDecision Proceed(int targetTickets, string reason) => new()
    {
        CanProceed = true,
        TargetTickets = targetTickets,
        PauseState = null,
        Reason = reason
    };

    public static AbyssContinueTicketDecision Pause(AbyssNavState state, string reason) => new()
    {
        CanProceed = false,
        TargetTickets = 0,
        PauseState = state,
        Reason = reason
    };
}

public sealed class AbyssNavFrameInput
{
    public float UnscaledDeltaTime { get; set; }
    public bool IsInNetherMapScene { get; set; }
    public bool IsInExplorationScene { get; set; }
    public bool IsBattleActive { get; set; }
    public bool IsAbyssSlBusy { get; set; }
    public AbyssNavPopupKind ActivePopup { get; set; }
    public List<AbyssEventOptionSnapshot>? ActivePopupEventOptions { get; set; }
    public List<AbyssShopItemSnapshot>? ActivePopupShopItems { get; set; }
    public int CodeCandidateCount { get; set; }
    public List<string>? CodeCandidateSummaries { get; set; }
    public AbyssMapSnapshot? MapSnapshot { get; set; }
    public AbyssSlRulesDocument? SlRules { get; set; }
}

public sealed class AbyssNavCommand
{
    public AbyssNavCommandKind Kind { get; set; }
    public string? TargetNodeKey { get; set; }
    public string? ChoiceKind { get; set; }
    public long? OptionPartId { get; set; }
    public int? OptionSlotIndex { get; set; }
    public long? ShopContentId { get; set; }
    public int? TargetTicketCount { get; set; }
    public string Reason { get; set; } = string.Empty;

    public static AbyssNavCommand None(string reason = "") => new()
    {
        Kind = AbyssNavCommandKind.None,
        Reason = reason
    };
}

public static class AbyssNavHelpers
{
    public const int Nether1MaxErosionPoint = 100;

    public static int? ResolveMaxErosionPoint(AbyssMode mode) =>
        mode == AbyssMode.Nether1 ? Nether1MaxErosionPoint : null;

    public static bool IsErosionAnomalous(AbyssMode mode, int? erosionPoint, int? maxErosionPoint)
    {
        if (!erosionPoint.HasValue)
        {
            return false;
        }

        if (erosionPoint.Value < 0)
        {
            return true;
        }

        if (mode == AbyssMode.Nether1)
        {
            int limit = maxErosionPoint is > 0 ? maxErosionPoint.Value : Nether1MaxErosionPoint;
            return erosionPoint.Value > limit;
        }

        return false;
    }

    public static string MakeNodeKey(int floorLevel, long mapFloorId) => $"{floorLevel}:{mapFloorId}";

    public static (int RiseDelta, int FallDelta) ComputeErosionDeltas(bool has30024, bool has40024)
    {
        if (has30024 && !has40024)
        {
            return (-5, 5);
        }

        if (has40024 && !has30024)
        {
            return (5, -5);
        }

        return (0, 0);
    }

    public static AbyssNodeType MapNodeType(int rawFloorType) =>
        Enum.IsDefined(typeof(AbyssNodeType), rawFloorType)
            ? (AbyssNodeType)rawFloorType
            : AbyssNodeType.Unknown;

    public static int ComputeEffectiveMultiplier(AbyssTelemetrySnapshot? telemetry)
    {
        if (telemetry == null)
        {
            return 1;
        }

        int fromUsed = telemetry.UsedTicket.HasValue ? Math.Max(1, telemetry.UsedTicket.Value) : 1;
        return telemetry.EffectiveMultiplier > 1 ? telemetry.EffectiveMultiplier : fromUsed;
    }

    public static string FormatPlanSummary(AbyssRoutePlan? plan)
    {
        if (plan == null || !plan.Available)
        {
            return string.Empty;
        }

        if (!plan.IsFeasible)
        {
            return plan.FailureReason ?? "无可行路径";
        }

        return $"强敌分 {plan.StrongScore} · 普通分 {plan.NormalScore} · 风险 {plan.PathRisk:0.00} · 终点侵蚀 {plan.EndErosion}";
    }
}
