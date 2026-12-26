using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public enum AbyssCodeTransactionState
{
    Idle,
    WaitingForSelectionReady,
    SelectingCard,
    WaitingForCardSelected,
    ReceivingCard,
    WaitingForGrantResult,
    WaitingForReplaceList,
    SwitchingReplaceTab,
    SelectingReplaceTarget,
    ClickingReplace,
    WaitingForReplaceConfirm,
    ConfirmingReplacement,
    Rerolling,
    WaitingForRerollResult,
    Declining,
    DismissingResult,
    WaitingForInventoryRefresh,
    Paused
}

public sealed class RerollFingerprint
{
    public RerollFingerprint(
        long popupInstanceId,
        int remainingReroll,
        int rerollSequence,
        IEnumerable<long>? candidateIds)
    {
        PopupInstanceId = popupInstanceId;
        RemainingReroll = remainingReroll;
        RerollSequence = rerollSequence;
        CandidateIds = candidateIds != null ? new List<long>(candidateIds) : new List<long>();
    }

    public long PopupInstanceId { get; }
    public int RemainingReroll { get; }
    public int RerollSequence { get; }
    public List<long> CandidateIds { get; }
}

public sealed class AbyssCodeTransactionInput
{
    public float UnscaledDeltaTime { get; set; }
    public AbyssMode Mode { get; set; } = AbyssMode.Nether1;
    public int? FloorLevel { get; set; }
    public string? CurrentNodeKey { get; set; }
    public AbyssTelemetrySnapshot? Telemetry { get; set; }
    public AbyssNavPopupKind ActivePopup { get; set; }
    public int CodeCandidateCount { get; set; }
    public List<string>? CodeCandidateSummaries { get; set; }
    public AbyssCodeSelectPopupSnapshot? SelectSnapshot { get; set; }
    public AbyssCodeReplaceListPopupSnapshot? ReplaceListSnapshot { get; set; }
    public AbyssCodeReplaceConfirmPopupSnapshot? ReplaceConfirmSnapshot { get; set; }
    public string? InventorySignature { get; set; }
}

public sealed class AbyssCodeTransactionResult
{
    public AbyssNavCommand Command { get; set; } = AbyssNavCommand.None();
    public bool InventoryMutated { get; set; }
    public bool IsPaused { get; set; }
    public string PauseReason { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public sealed class AbyssCodeTransactionStateMachine
{
    private readonly IAbyssCodePicker _codePicker;
    private float _cooldownRemaining;
    private bool _declineCommandSent;
    private long? _plannedPopupInstanceId;
    private int? _plannedRemainingReroll;
    private int? _plannedRerollSequence;

    public AbyssCodeTransactionStateMachine(IAbyssCodePicker codePicker)
    {
        _codePicker = codePicker ?? throw new ArgumentNullException(nameof(codePicker));
    }

    public AbyssCodeTransactionState State { get; private set; } = AbyssCodeTransactionState.Idle;
    public string StatusMessage { get; private set; } = string.Empty;
    public string LastDecisionSummary { get; private set; } = string.Empty;
    public long? PlannedCodeId { get; private set; }
    public int? PlannedSlotIndex { get; private set; }
    public long? PlannedRemoveCodeId { get; private set; }
    public int? PlannedRemoveTabIndex { get; private set; }
    public int? PlannedRemoveModelIndex { get; private set; }
    public AbyssMode? PlannedMode { get; private set; }
    public bool RequiresReplace { get; private set; }
    public int RetryCount { get; private set; }
    public int MaxRetries { get; set; } = 3;
    public float ActionCooldownSeconds { get; set; } = 0.55f;
    public RerollFingerprint? PendingRerollFingerprint { get; private set; }
    public string? BaselineInventorySignature { get; private set; }

    public bool IsActive =>
        State != AbyssCodeTransactionState.Idle &&
        State != AbyssCodeTransactionState.Paused;

    public static bool IsCodePopup(AbyssNavPopupKind popup) =>
        popup is AbyssNavPopupKind.CodeSelectPopup
            or AbyssNavPopupKind.CodeReplaceListPopup
            or AbyssNavPopupKind.CodeReplacePopup
            or AbyssNavPopupKind.CodeReceivedPopup
            or AbyssNavPopupKind.CodeReplaceCompletePopup
            or AbyssNavPopupKind.CodeLevelUpPopup;

    public static bool IsResultPopup(AbyssNavPopupKind popup) =>
        popup is AbyssNavPopupKind.CodeReceivedPopup
            or AbyssNavPopupKind.CodeReplaceCompletePopup
            or AbyssNavPopupKind.CodeLevelUpPopup;

    public static bool IsCodeTransactionCommandKind(AbyssNavCommandKind kind) =>
        kind is AbyssNavCommandKind.SelectCodeOption
            or AbyssNavCommandKind.ConfirmCodeReceive
            or AbyssNavCommandKind.RerollCodeOptions
            or AbyssNavCommandKind.DeclineCodeSelect
            or AbyssNavCommandKind.SwitchReplaceTab
            or AbyssNavCommandKind.SelectReplaceThumbnail
            or AbyssNavCommandKind.ClickReplaceOnList
            or AbyssNavCommandKind.ConfirmCodeReplace;

    public void Reset()
    {
        ClearPlan();
        RetryCount = 0;
        _cooldownRemaining = 0f;
        _declineCommandSent = false;
        State = AbyssCodeTransactionState.Idle;
        StatusMessage = string.Empty;
    }

    public void Resume()
    {
        if (State == AbyssCodeTransactionState.Paused)
        {
            Reset();
        }
        else
        {
            RetryCount = 0;
        }
    }

    public void NotifyCommandExecutionFailed(AbyssNavCommand? command)
    {
        if (command == null ||
            State == AbyssCodeTransactionState.Idle ||
            State == AbyssCodeTransactionState.Paused)
        {
            return;
        }

        RetryCount++;
        if (RetryCount >= Math.Max(1, MaxRetries))
        {
            State = AbyssCodeTransactionState.Paused;
            StatusMessage = $"代码操作重试次数耗尽（{RetryCount}/{MaxRetries}）：{command.Kind}";
            return;
        }

        switch (command.Kind)
        {
            case AbyssNavCommandKind.SelectCodeOption:
                State = AbyssCodeTransactionState.SelectingCard;
                break;

            case AbyssNavCommandKind.ConfirmCodeReceive:
                State = AbyssCodeTransactionState.ReceivingCard;
                break;

            case AbyssNavCommandKind.RerollCodeOptions:
                PendingRerollFingerprint = null;
                State = AbyssCodeTransactionState.WaitingForSelectionReady;
                break;

            case AbyssNavCommandKind.DeclineCodeSelect:
                _declineCommandSent = false;
                State = AbyssCodeTransactionState.Declining;
                break;

            case AbyssNavCommandKind.SwitchReplaceTab:
                State = AbyssCodeTransactionState.SwitchingReplaceTab;
                break;

            case AbyssNavCommandKind.SelectReplaceThumbnail:
                State = AbyssCodeTransactionState.SelectingReplaceTarget;
                break;

            case AbyssNavCommandKind.ClickReplaceOnList:
                State = AbyssCodeTransactionState.ClickingReplace;
                break;

            case AbyssNavCommandKind.ConfirmCodeReplace:
                State = AbyssCodeTransactionState.ConfirmingReplacement;
                break;

            case AbyssNavCommandKind.DismissPopup:
                State = AbyssCodeTransactionState.DismissingResult;
                break;
        }

        StatusMessage = $"代码命令执行失败，准备重试（{RetryCount}/{MaxRetries}）：{command.Kind}";
    }

    public AbyssCodeTransactionResult Tick(AbyssCodeTransactionInput input)
    {
        if (input == null)
        {
            return MakeResult(AbyssNavCommand.None());
        }

        float dt = input.UnscaledDeltaTime > 0f ? input.UnscaledDeltaTime : 0f;
        _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);

        if (State == AbyssCodeTransactionState.Paused)
        {
            return MakePaused(StatusMessage);
        }

        return State switch
        {
            AbyssCodeTransactionState.Idle => HandleIdle(input),
            AbyssCodeTransactionState.WaitingForSelectionReady => HandleWaitingForSelectionReady(input),
            AbyssCodeTransactionState.SelectingCard => HandleSelectingCard(input),
            AbyssCodeTransactionState.WaitingForCardSelected => HandleWaitingForCardSelected(input),
            AbyssCodeTransactionState.ReceivingCard => HandleReceivingCard(input),
            AbyssCodeTransactionState.WaitingForGrantResult => HandleWaitingForGrantResult(input),
            AbyssCodeTransactionState.WaitingForReplaceList
                or AbyssCodeTransactionState.SwitchingReplaceTab
                or AbyssCodeTransactionState.SelectingReplaceTarget
                or AbyssCodeTransactionState.ClickingReplace => HandleReplaceList(input),
            AbyssCodeTransactionState.WaitingForReplaceConfirm
                or AbyssCodeTransactionState.ConfirmingReplacement => HandleReplaceConfirm(input),
            AbyssCodeTransactionState.Rerolling => HandleRerolling(input),
            AbyssCodeTransactionState.WaitingForRerollResult => HandleWaitingForRerollResult(input),
            AbyssCodeTransactionState.Declining => HandleDeclining(input),
            AbyssCodeTransactionState.DismissingResult => HandleDismissingResult(input),
            AbyssCodeTransactionState.WaitingForInventoryRefresh => HandleWaitingForInventoryRefresh(input),
            _ => MakeResult(AbyssNavCommand.None())
        };
    }

    private AbyssCodeTransactionResult HandleIdle(AbyssCodeTransactionInput input)
    {
        if (IsResultPopup(input.ActivePopup))
        {
            State = AbyssCodeTransactionState.DismissingResult;
            return HandleDismissingResult(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplacePopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
            return HandleReplaceConfirm(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplaceListPopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceList;
            return HandleReplaceList(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeSelectPopup)
        {
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        return MakeResult(AbyssNavCommand.None());
    }

    private AbyssCodeTransactionResult HandleWaitingForSelectionReady(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待代码选择弹窗就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        AbyssCodePickDecision decision = _codePicker.PickCode(BuildPickContext(input, snap));
        if (decision.DecisionKind == AbyssCodeDecisionKind.Wait)
        {
            StatusMessage = string.IsNullOrWhiteSpace(decision.Reason) ? "等待代码选择条件满足" : decision.Reason;
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        string summary = GetDecisionSummary(decision);
        if (decision.ShouldPause || decision.DecisionKind == AbyssCodeDecisionKind.Pause)
        {
            LastDecisionSummary = summary;
            return PauseTransaction(summary);
        }

        if (decision.DecisionKind == AbyssCodeDecisionKind.Reroll)
        {
            LastDecisionSummary = summary;
            State = AbyssCodeTransactionState.Rerolling;
            return HandleRerolling(input);
        }

        if (decision.DecisionKind == AbyssCodeDecisionKind.Decline)
        {
            LastDecisionSummary = summary;
            _declineCommandSent = false;
            State = AbyssCodeTransactionState.Declining;
            return HandleDeclining(input);
        }

        if (decision.DecisionKind is AbyssCodeDecisionKind.Select
            or AbyssCodeDecisionKind.Upgrade
            or AbyssCodeDecisionKind.Replace)
        {
            if (!TryResolvePlannedCode(snap, decision, out int slotIndex, out long codeId, out string error))
            {
                LastDecisionSummary = error;
                return PauseTransaction(error);
            }

            PlannedSlotIndex = slotIndex;
            PlannedCodeId = codeId;
            PlannedMode = snap.Mode;
            PlannedRemoveCodeId = decision.ReplaceRemoveCodeId;
            PlannedRemoveTabIndex = decision.ReplaceRemoveTabIndex;
            PlannedRemoveModelIndex = decision.ReplaceRemoveModelIndex;
            RequiresReplace = decision.RequiresReplace || decision.DecisionKind == AbyssCodeDecisionKind.Replace;
            _plannedPopupInstanceId = snap.PopupInstanceId;
            _plannedRemainingReroll = snap.RemainingReroll;
            _plannedRerollSequence = snap.RerollSequence;
            LastDecisionSummary = summary;
            BaselineInventorySignature = input.InventorySignature;

            if (snap.SelectedCodeId == PlannedCodeId && snap.CanReceive)
            {
                State = AbyssCodeTransactionState.ReceivingCard;
                return HandleReceivingCard(input);
            }

            State = AbyssCodeTransactionState.SelectingCard;
            return HandleSelectingCard(input);
        }

        return PauseTransaction($"未知的代码选择决策：{decision.DecisionKind}");
    }

    private AbyssCodeTransactionResult HandleSelectingCard(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待代码选择弹窗解除保护";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (IsPlanStaleForSelectPopup(snap))
        {
            ClearPlan();
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (!PlannedCodeId.HasValue || !PlannedSlotIndex.HasValue)
        {
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (snap.SelectedCodeId == PlannedCodeId.Value && snap.CanReceive)
        {
            State = AbyssCodeTransactionState.ReceivingCard;
            return HandleReceivingCard(input);
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后选卡";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.WaitingForCardSelected;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.SelectCodeOption,
            CodeId = PlannedCodeId,
            OptionSlotIndex = PlannedSlotIndex,
            Reason = LastDecisionSummary
        });
    }

    private AbyssCodeTransactionResult HandleWaitingForCardSelected(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待卡片选中确认";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (IsPlanStaleForSelectPopup(snap))
        {
            ClearPlan();
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (!PlannedCodeId.HasValue || snap.SelectedCodeId != PlannedCodeId.Value)
        {
            StatusMessage = "等待目标代码变为已选中";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (!snap.CanReceive)
        {
            StatusMessage = "等待领取按钮变为可点击";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.ReceivingCard;
        return HandleReceivingCard(input);
    }

    private AbyssCodeTransactionResult HandleReceivingCard(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待领取按钮就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (IsPlanStaleForSelectPopup(snap))
        {
            ClearPlan();
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (!PlannedCodeId.HasValue || !PlannedSlotIndex.HasValue)
        {
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (snap.SelectedCodeId != PlannedCodeId.Value)
        {
            State = AbyssCodeTransactionState.SelectingCard;
            return HandleSelectingCard(input);
        }

        if (!snap.CanReceive)
        {
            StatusMessage = "等待领取按钮变为可用";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待按钮节流冷却后领取";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.WaitingForGrantResult;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.ConfirmCodeReceive,
            CodeId = PlannedCodeId,
            OptionSlotIndex = PlannedSlotIndex,
            Reason = LastDecisionSummary
        });
    }

    private AbyssCodeTransactionResult HandleWaitingForGrantResult(AbyssCodeTransactionInput input)
    {
        if (IsResultPopup(input.ActivePopup))
        {
            State = AbyssCodeTransactionState.DismissingResult;
            return HandleDismissingResult(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplaceListPopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceList;
            return HandleReplaceList(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplacePopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
            return HandleReplaceConfirm(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.None && HasInventorySignatureChanged(input.InventorySignature))
        {
            return CompleteTransaction("代码领取完成（持有已变更）", inventoryMutated: true);
        }

        StatusMessage = "等待代码领取结果";
        return MakeResult(AbyssNavCommand.None(StatusMessage));
    }

    private AbyssCodeTransactionResult HandleRerolling(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待重随按钮就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后重随";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        PendingRerollFingerprint = new RerollFingerprint(
            snap.PopupInstanceId,
            snap.RemainingReroll,
            snap.RerollSequence,
            ExtractCandidateIds(snap));
        State = AbyssCodeTransactionState.WaitingForRerollResult;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.RerollCodeOptions,
            Reason = LastDecisionSummary
        });
    }

    private AbyssCodeTransactionResult HandleWaitingForRerollResult(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            PendingRerollFingerprint = null;
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待重随刷新完成";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        RerollFingerprint? fp = PendingRerollFingerprint;
        bool refreshed = fp == null ||
            snap.RemainingReroll < fp.RemainingReroll ||
            snap.PopupInstanceId != fp.PopupInstanceId ||
            snap.RerollSequence != fp.RerollSequence;

        if (!refreshed)
        {
            StatusMessage = "等待重随指纹更新";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        PendingRerollFingerprint = null;
        State = AbyssCodeTransactionState.WaitingForSelectionReady;
        return HandleWaitingForSelectionReady(input);
    }

    private AbyssCodeTransactionResult HandleDeclining(AbyssCodeTransactionInput input)
    {
        if (_declineCommandSent)
        {
            if (input.ActivePopup == AbyssNavPopupKind.None)
            {
                bool mutated = HasInventorySignatureChanged(input.InventorySignature);
                return CompleteTransaction("已放弃代码选择", inventoryMutated: mutated);
            }

            if (IsResultPopup(input.ActivePopup))
            {
                State = AbyssCodeTransactionState.DismissingResult;
                return HandleDismissingResult(input);
            }

            StatusMessage = "等待放弃后弹窗关闭";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (input.ActivePopup != AbyssNavPopupKind.CodeSelectPopup)
        {
            return RouteUnexpectedPopup(input);
        }

        AbyssCodeSelectPopupSnapshot? snap = input.SelectSnapshot;
        if (snap == null || !snap.IsReady || snap.IsTouchGuardActive)
        {
            StatusMessage = "等待放弃按钮就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后放弃";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        BaselineInventorySignature = input.InventorySignature;
        _declineCommandSent = true;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.DeclineCodeSelect,
            Reason = LastDecisionSummary
        });
    }

    private AbyssCodeTransactionResult HandleReplaceList(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeReplaceListPopup)
        {
            if (input.ActivePopup == AbyssNavPopupKind.CodeReplacePopup)
            {
                State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
                return HandleReplaceConfirm(input);
            }

            if (IsResultPopup(input.ActivePopup))
            {
                State = AbyssCodeTransactionState.DismissingResult;
                return HandleDismissingResult(input);
            }

            if (input.ActivePopup == AbyssNavPopupKind.None)
            {
                bool mutated = HasInventorySignatureChanged(input.InventorySignature);
                return CompleteTransaction(
                    mutated ? "代码替换完成（持有已变更）" : "替换列表弹窗已关闭",
                    inventoryMutated: mutated);
            }

            return RouteUnexpectedPopup(input);
        }

        AbyssCodeReplaceListPopupSnapshot? listSnap = input.ReplaceListSnapshot;
        if (listSnap == null || !listSnap.IsReady)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceList;
            StatusMessage = "等待替换列表弹窗就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (!listSnap.IsReplaceMode)
        {
            return PauseTransaction("代码列表弹窗非替换模式，已暂停");
        }

        bool hasCompatiblePlan =
            PlannedRemoveCodeId.HasValue &&
            PlannedRemoveTabIndex.HasValue &&
            PlannedRemoveModelIndex.HasValue &&
            PlannedCodeId.HasValue &&
            PlannedCodeId.Value == listSnap.AfterCodeId &&
            (!PlannedMode.HasValue || PlannedMode.Value == listSnap.Mode);

        if (hasCompatiblePlan)
        {
            AbyssOwnedCodeSnapshot? matchedOwned = FindEligibleRemoveTarget(
                listSnap.OwnedCodes,
                PlannedRemoveCodeId!.Value,
                listSnap.AllowHappeningAsReplaceSource);
            if (matchedOwned == null)
            {
                hasCompatiblePlan = false;
            }
            else if (PlannedRemoveTabIndex!.Value != matchedOwned.TabIndex ||
                     PlannedRemoveModelIndex!.Value != matchedOwned.ModelIndex)
            {
                PlannedRemoveTabIndex = matchedOwned.TabIndex;
                PlannedRemoveModelIndex = matchedOwned.ModelIndex;
            }
        }

        if (!hasCompatiblePlan)
        {
            AbyssCodePickDecision decision = _codePicker.PickReplaceTarget(new AbyssCodeReplaceContext
            {
                Mode = listSnap.Mode,
                AfterCodeId = listSnap.AfterCodeId,
                AfterGrantLevel = listSnap.AfterGrantLevel,
                CanCancelReplace = listSnap.CanCancelReplace,
                AllowHappeningAsReplaceSource = listSnap.AllowHappeningAsReplaceSource,
                OwnedCodes = new List<AbyssOwnedCodeSnapshot>(listSnap.OwnedCodes),
                PartyMembers = listSnap.PartyMembers != null
                    ? new List<AbyssPartyMemberSnapshot>(listSnap.PartyMembers)
                    : null,
                Telemetry = input.Telemetry
            });

            if (decision.DecisionKind == AbyssCodeDecisionKind.Wait)
            {
                State = AbyssCodeTransactionState.WaitingForReplaceList;
                StatusMessage = string.IsNullOrWhiteSpace(decision.Reason) ? "等待替换目标判定" : decision.Reason;
                return MakeResult(AbyssNavCommand.None(StatusMessage));
            }

            string summary = GetDecisionSummary(decision);
            if (decision.ShouldPause ||
                decision.DecisionKind == AbyssCodeDecisionKind.Pause ||
                !decision.ReplaceRemoveCodeId.HasValue ||
                !decision.ReplaceRemoveTabIndex.HasValue ||
                !decision.ReplaceRemoveModelIndex.HasValue)
            {
                LastDecisionSummary = summary;
                return PauseTransaction(summary);
            }

            PlannedCodeId = listSnap.AfterCodeId;
            PlannedMode = listSnap.Mode;
            PlannedRemoveCodeId = decision.ReplaceRemoveCodeId;
            PlannedRemoveTabIndex = decision.ReplaceRemoveTabIndex;
            PlannedRemoveModelIndex = decision.ReplaceRemoveModelIndex;
            RequiresReplace = true;
            LastDecisionSummary = summary;
            BaselineInventorySignature = input.InventorySignature;
        }
        else if (BaselineInventorySignature == null)
        {
            BaselineInventorySignature = input.InventorySignature;
        }

        int targetTab = PlannedRemoveTabIndex!.Value;
        long targetRemoveId = PlannedRemoveCodeId!.Value;
        int targetModelIndex = PlannedRemoveModelIndex!.Value;
        long targetAfterId = PlannedCodeId!.Value;

        if (listSnap.CurrentTabIndex != targetTab || listSnap.TabGroupCurrentIndex != targetTab)
        {
            State = AbyssCodeTransactionState.SwitchingReplaceTab;
            if (_cooldownRemaining > 0f)
            {
                StatusMessage = "等待操作冷却后切换替换页签";
                return MakeResult(AbyssNavCommand.None(StatusMessage));
            }

            return EmitCommand(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.SwitchReplaceTab,
                CodeId = targetAfterId,
                RemoveCodeId = targetRemoveId,
                TabIndex = targetTab,
                Reason = $"切换至替换页签 {targetTab}"
            });
        }

        if (listSnap.SelectedRemoveCodeId != targetRemoveId)
        {
            State = AbyssCodeTransactionState.SelectingReplaceTarget;
            if (_cooldownRemaining > 0f)
            {
                StatusMessage = "等待操作冷却后选择替换目标";
                return MakeResult(AbyssNavCommand.None(StatusMessage));
            }

            return EmitCommand(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.SelectReplaceThumbnail,
                CodeId = targetAfterId,
                RemoveCodeId = targetRemoveId,
                TabIndex = targetTab,
                OptionSlotIndex = targetModelIndex,
                Reason = $"选择待替换代码 {targetRemoveId}"
            });
        }

        if (listSnap.AfterCodeId != targetAfterId || !listSnap.CanClickReplace)
        {
            State = AbyssCodeTransactionState.SelectingReplaceTarget;
            StatusMessage = "等待替换按钮变为可点击";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.ClickingReplace;
        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后点击替换";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.ClickReplaceOnList,
            CodeId = targetAfterId,
            RemoveCodeId = targetRemoveId,
            TabIndex = targetTab,
            Reason = $"确认进入替换二次弹窗：{targetRemoveId} -> {targetAfterId}"
        });
    }

    private AbyssCodeTransactionResult HandleReplaceConfirm(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup != AbyssNavPopupKind.CodeReplacePopup)
        {
            if (IsResultPopup(input.ActivePopup))
            {
                State = AbyssCodeTransactionState.DismissingResult;
                return HandleDismissingResult(input);
            }

            if (input.ActivePopup == AbyssNavPopupKind.None)
            {
                if (State == AbyssCodeTransactionState.ConfirmingReplacement &&
                    HasInventorySignatureChanged(input.InventorySignature))
                {
                    return CompleteTransaction("代码替换完成（持有已变更）", inventoryMutated: true);
                }

                StatusMessage = "等待替换二次确认弹窗关闭或打开";
                return MakeResult(AbyssNavCommand.None(StatusMessage));
            }

            StatusMessage = "等待替换二次确认弹窗出现";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        AbyssCodeReplaceConfirmPopupSnapshot? confirmSnap = input.ReplaceConfirmSnapshot;
        if (confirmSnap == null || !confirmSnap.IsReady)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
            StatusMessage = "等待替换二次确认弹窗就绪";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (!PlannedCodeId.HasValue || !PlannedRemoveCodeId.HasValue)
        {
            return PauseTransaction("替换二次确认缺少计划代码 ID，已安全中止");
        }

        if (confirmSnap.BeforeCodeId != PlannedRemoveCodeId.Value ||
            confirmSnap.AfterCodeId != PlannedCodeId.Value)
        {
            return PauseTransaction(
                $"替换二次确认 ID 不匹配：实际 ({confirmSnap.BeforeCodeId} -> {confirmSnap.AfterCodeId})，计划 ({PlannedRemoveCodeId.Value} -> {PlannedCodeId.Value})");
        }

        if (confirmSnap.Mode.HasValue &&
            PlannedMode.HasValue &&
            confirmSnap.Mode.Value != PlannedMode.Value)
        {
            return PauseTransaction(
                $"替换二次确认模式不匹配：实际 {confirmSnap.Mode.Value}，计划 {PlannedMode.Value}");
        }

        State = AbyssCodeTransactionState.ConfirmingReplacement;
        if (!confirmSnap.CanConfirm)
        {
            StatusMessage = "等待替换确认按钮变为可点击";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后确认替换";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        State = AbyssCodeTransactionState.WaitingForInventoryRefresh;
        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.ConfirmCodeReplace,
            CodeId = PlannedCodeId,
            RemoveCodeId = PlannedRemoveCodeId,
            Reason = $"确认替换：{PlannedRemoveCodeId.Value} -> {PlannedCodeId.Value}"
        });
    }

    private AbyssCodeTransactionResult HandleDismissingResult(AbyssCodeTransactionInput input)
    {
        if (input.ActivePopup == AbyssNavPopupKind.None)
        {
            return CompleteTransaction("代码结果弹窗已关闭", inventoryMutated: true);
        }

        if (!IsResultPopup(input.ActivePopup))
        {
            return RouteUnexpectedPopup(input);
        }

        if (_cooldownRemaining > 0f)
        {
            StatusMessage = "等待操作冷却后关闭结果弹窗";
            return MakeResult(AbyssNavCommand.None(StatusMessage));
        }

        return EmitCommand(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.DismissPopup,
            Reason = "关闭代码结果弹窗"
        });
    }

    private AbyssCodeTransactionResult HandleWaitingForInventoryRefresh(AbyssCodeTransactionInput input)
    {
        if (IsResultPopup(input.ActivePopup))
        {
            State = AbyssCodeTransactionState.DismissingResult;
            return HandleDismissingResult(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.None &&
            HasInventorySignatureChanged(input.InventorySignature))
        {
            return CompleteTransaction("代码事务完成（持有已变更）", inventoryMutated: true);
        }

        StatusMessage = "等待持有数据刷新";
        return MakeResult(AbyssNavCommand.None(StatusMessage));
    }

    private AbyssCodeTransactionResult RouteUnexpectedPopup(AbyssCodeTransactionInput input)
    {
        if (IsResultPopup(input.ActivePopup))
        {
            State = AbyssCodeTransactionState.DismissingResult;
            return HandleDismissingResult(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplaceListPopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceList;
            return HandleReplaceList(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeReplacePopup)
        {
            State = AbyssCodeTransactionState.WaitingForReplaceConfirm;
            return HandleReplaceConfirm(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.CodeSelectPopup)
        {
            State = AbyssCodeTransactionState.WaitingForSelectionReady;
            return HandleWaitingForSelectionReady(input);
        }

        if (input.ActivePopup == AbyssNavPopupKind.None)
        {
            bool mutated = HasInventorySignatureChanged(input.InventorySignature);
            return CompleteTransaction(
                mutated ? "代码弹窗已关闭（持有已变更）" : "代码弹窗已关闭",
                inventoryMutated: mutated);
        }

        StatusMessage = $"等待未预期弹窗切换：{input.ActivePopup}";
        return MakeResult(AbyssNavCommand.None(StatusMessage));
    }

    private bool HasInventorySignatureChanged(string? currentInventorySignature) =>
        BaselineInventorySignature != null &&
        currentInventorySignature != null &&
        !string.Equals(currentInventorySignature, BaselineInventorySignature, StringComparison.Ordinal);

    private AbyssCodeTransactionResult EmitCommand(AbyssNavCommand command)
    {
        _cooldownRemaining = Math.Max(0f, ActionCooldownSeconds);
        if (!string.IsNullOrWhiteSpace(command.Reason))
        {
            StatusMessage = command.Reason;
        }

        return MakeResult(command);
    }

    private AbyssCodeTransactionResult CompleteTransaction(string message, bool inventoryMutated)
    {
        ClearPlan();
        RetryCount = 0;
        _cooldownRemaining = 0f;
        _declineCommandSent = false;
        State = AbyssCodeTransactionState.Idle;
        StatusMessage = message;
        return new AbyssCodeTransactionResult
        {
            Command = AbyssNavCommand.None(message),
            InventoryMutated = inventoryMutated,
            IsPaused = false,
            PauseReason = string.Empty,
            IsActive = false
        };
    }

    private AbyssCodeTransactionResult PauseTransaction(string reason)
    {
        string safeReason = string.IsNullOrWhiteSpace(reason) ? "代码事务已暂停" : reason;
        State = AbyssCodeTransactionState.Paused;
        StatusMessage = safeReason;
        return MakePaused(safeReason);
    }

    private AbyssCodeTransactionResult MakeResult(AbyssNavCommand command) => new()
    {
        Command = command,
        InventoryMutated = false,
        IsPaused = false,
        PauseReason = string.Empty,
        IsActive = IsActive
    };

    private static AbyssCodeTransactionResult MakePaused(string reason) => new()
    {
        Command = AbyssNavCommand.None(reason),
        InventoryMutated = false,
        IsPaused = true,
        PauseReason = reason,
        IsActive = false
    };

    private void ClearPlan()
    {
        PlannedCodeId = null;
        PlannedSlotIndex = null;
        PlannedRemoveCodeId = null;
        PlannedRemoveTabIndex = null;
        PlannedRemoveModelIndex = null;
        PlannedMode = null;
        RequiresReplace = false;
        PendingRerollFingerprint = null;
        BaselineInventorySignature = null;
        _plannedPopupInstanceId = null;
        _plannedRemainingReroll = null;
        _plannedRerollSequence = null;
    }

    private bool IsPlanStaleForSelectPopup(AbyssCodeSelectPopupSnapshot snap)
    {
        if (!PlannedCodeId.HasValue)
        {
            return true;
        }

        if (_plannedPopupInstanceId.HasValue && snap.PopupInstanceId != _plannedPopupInstanceId.Value)
        {
            return true;
        }

        if (_plannedRemainingReroll.HasValue && snap.RemainingReroll != _plannedRemainingReroll.Value)
        {
            return true;
        }

        if (_plannedRerollSequence.HasValue && snap.RerollSequence != _plannedRerollSequence.Value)
        {
            return true;
        }

        return !ContainsCandidate(snap, PlannedCodeId.Value);
    }

    private static bool ContainsCandidate(AbyssCodeSelectPopupSnapshot snap, long codeId)
    {
        if (snap.Candidates == null)
        {
            return false;
        }

        for (int i = 0; i < snap.Candidates.Count; i++)
        {
            AbyssCodeCandidateSnapshot candidate = snap.Candidates[i];
            if (candidate != null && candidate.CodeId == codeId)
            {
                return true;
            }
        }

        return false;
    }

    private static AbyssCodePickContext BuildPickContext(
        AbyssCodeTransactionInput input,
        AbyssCodeSelectPopupSnapshot snap)
    {
        List<string> summaries;
        if (input.CodeCandidateSummaries != null)
        {
            summaries = new List<string>(input.CodeCandidateSummaries);
        }
        else
        {
            summaries = new List<string>(snap.Candidates.Count);
            for (int i = 0; i < snap.Candidates.Count; i++)
            {
                summaries.Add(snap.Candidates[i].Summary);
            }
        }

        return new AbyssCodePickContext
        {
            Mode = snap.Mode,
            FloorLevel = input.FloorLevel ?? input.Telemetry?.FloorLevel,
            CurrentNodeKey = input.CurrentNodeKey,
            Telemetry = input.Telemetry,
            CandidateCount = snap.Candidates.Count > 0 ? snap.Candidates.Count : input.CodeCandidateCount,
            CandidateSummaries = summaries,
            SelectSnapshot = snap
        };
    }

    private static bool TryResolvePlannedCode(
        AbyssCodeSelectPopupSnapshot snap,
        AbyssCodePickDecision decision,
        out int slotIndex,
        out long codeId,
        out string error)
    {
        slotIndex = 0;
        codeId = 0;
        error = string.Empty;

        if (!decision.SelectedIndex.HasValue)
        {
            error = "代码选择决策缺少槽位索引";
            return false;
        }

        slotIndex = decision.SelectedIndex.Value;
        if (decision.SelectedCodeId.HasValue)
        {
            codeId = decision.SelectedCodeId.Value;
            if (!ContainsCandidate(snap, codeId))
            {
                error = $"决策代码 ID {codeId} 不在当前候选中";
                return false;
            }

            return true;
        }

        for (int i = 0; i < snap.Candidates.Count; i++)
        {
            AbyssCodeCandidateSnapshot candidate = snap.Candidates[i];
            if (candidate != null && candidate.SlotIndex == slotIndex)
            {
                codeId = candidate.CodeId;
                return true;
            }
        }

        if (slotIndex >= 0 && slotIndex < snap.Candidates.Count && snap.Candidates[slotIndex] != null)
        {
            codeId = snap.Candidates[slotIndex].CodeId;
            return true;
        }

        error = $"无法解析槽位 {slotIndex} 对应的代码 ID";
        return false;
    }

    private static AbyssOwnedCodeSnapshot? FindEligibleRemoveTarget(
        IReadOnlyList<AbyssOwnedCodeSnapshot>? ownedCodes,
        long targetRemoveCodeId,
        bool allowHappeningAsReplaceSource)
    {
        if (ownedCodes == null)
        {
            return null;
        }

        for (int i = 0; i < ownedCodes.Count; i++)
        {
            AbyssOwnedCodeSnapshot owned = ownedCodes[i];
            if (owned == null || owned.CodeId != targetRemoveCodeId)
            {
                continue;
            }

            if (!owned.CanRemoveOnReplace || !owned.IsInteractable)
            {
                continue;
            }

            if (owned.IsHappening && !allowHappeningAsReplaceSource)
            {
                continue;
            }

            return owned;
        }

        return null;
    }

    private static List<long> ExtractCandidateIds(AbyssCodeSelectPopupSnapshot snap)
    {
        var ids = new List<long>(snap.Candidates.Count);
        for (int i = 0; i < snap.Candidates.Count; i++)
        {
            AbyssCodeCandidateSnapshot candidate = snap.Candidates[i];
            if (candidate != null)
            {
                ids.Add(candidate.CodeId);
            }
        }

        return ids;
    }

    private static string GetDecisionSummary(AbyssCodePickDecision decision) =>
        !string.IsNullOrWhiteSpace(decision.Summary)
            ? decision.Summary
            : decision.Reason ?? string.Empty;
}
