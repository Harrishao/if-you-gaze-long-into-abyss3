using System;
using System.Collections.Generic;
using System.Linq;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class AbyssNavCoordinator
{
    private readonly IAbyssCodePicker _codePicker;
    private readonly AbyssCodeTransactionStateMachine _codeTransaction;
    private readonly AbyssNavSettings _settings = new();
    private readonly Dictionary<string, AbyssNodeChoicePlan> _rememberedChoices = new(StringComparer.Ordinal);

    private float _cooldownRemaining;
    private float _popupElapsed;
    private long _hintInstanceId;
    private int _hintAttempts;
    private float _resultReadyElapsed;
    private AbyssNavPopupKind _lastPopup = AbyssNavPopupKind.None;
    private AbyssMode? _lastMapMode;
    private string? _pendingErosionNodeKey;
    private AbyssNavState? _latchedPauseState;
    private string _latchedPauseMessage = string.Empty;
    private bool _globalGuardPauseLatched;

    public AbyssNavCoordinator(IAbyssCodePicker? codePicker = null)
    {
        _codePicker = codePicker ?? new PauseForManualCodePicker();
        _codeTransaction = new AbyssCodeTransactionStateMachine(_codePicker)
        {
            ActionCooldownSeconds = ActionCooldownSeconds
        };
    }

    public AbyssNavSettings Settings => _settings.Clone();
    public AbyssNavState State { get; private set; } = AbyssNavState.Idle;
    public string StatusMessage { get; private set; } = "空闲";
    public float ActionCooldownSeconds { get; set; } = 0.55f;
    public float PopupSettleSeconds { get; set; } = 0.45f;
    public int? PendingTargetTicketCount { get; private set; }
    public AbyssRoutePlan? LastPlan { get; private set; }
    public AbyssCodeTransactionState CodeTransactionState => _codeTransaction.State;
    public string LastCodePickSummary => _codeTransaction.LastDecisionSummary;
    public bool LastTickMutatedInventory { get; private set; }

    public void SetEnabled(bool enabled)
    {
        _settings.Enabled = enabled;
        ClearPauseLatch();

        if (enabled)
        {
            _settings.CodePickerObserveOnly = false;
            _codeTransaction.Resume();
            _cooldownRemaining = 0f;
            _resultReadyElapsed = 0f;
            _popupElapsed = 0f;
            _lastPopup = AbyssNavPopupKind.None;
            State = AbyssNavState.Running;
            StatusMessage = "自动寻路已开启";
        }
        else
        {
            _codeTransaction.Reset();
            PendingTargetTicketCount = null;
            _pendingErosionNodeKey = null;
            LastPlan = null;
            _rememberedChoices.Clear();
            State = AbyssNavState.Idle;
            StatusMessage = "已关闭";
        }
    }

    public void ResumeCodePicker()
    {
        if (!_settings.Enabled) return;
        if (_latchedPauseState == AbyssNavState.PausedNeedCodePicker)
        {
            ClearPauseLatch();
        }

        _codeTransaction.Resume();
        State = AbyssNavState.Running;
        StatusMessage = "已恢复自动抓码";
    }

    public void ApplySettings(AbyssNavSettingsPatch? patch)
    {
        if (patch == null)
        {
            return;
        }

        bool policyChanged = false;

        if (patch.TripleTicketStartFloor.HasValue)
        {
            int nextFloor = Math.Max(1, patch.TripleTicketStartFloor.Value);
            if (_settings.TripleTicketStartFloor != nextFloor)
            {
                _settings.TripleTicketStartFloor = nextFloor;
                policyChanged = _lastMapMode != AbyssMode.Nether2;
            }
        }

        if (patch.EnableSmartTripleTicket.HasValue && _settings.EnableSmartTripleTicket != patch.EnableSmartTripleTicket.Value)
        {
            _settings.EnableSmartTripleTicket = patch.EnableSmartTripleTicket.Value;
            policyChanged = true;
        }

        if (patch.HasTargetFloorLimit)
        {
            int? nextLimit = patch.TargetFloorLimit is > 0 ? patch.TargetFloorLimit.Value : null;
            if (_settings.TargetFloorLimit != nextLimit)
            {
                _settings.TargetFloorLimit = nextLimit;
                policyChanged = true;
            }
        }

        if (policyChanged)
        {
            PendingTargetTicketCount = null;
            ClearPauseLatch();
        }

        if (patch.Enabled.HasValue)
        {
            SetEnabled(patch.Enabled.Value);
        }

        if (patch.CodePickerObserveOnly.HasValue)
        {
            _settings.CodePickerObserveOnly = patch.CodePickerObserveOnly.Value;
        }
    }

    public void Pause(string reason = "已手动暂停")
    {
        SetEnabled(false);
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "已手动暂停" : reason;
    }

    public void LatchErrorPause(string reason)
    {
        if (!_settings.Enabled)
        {
            return;
        }

        _pendingErosionNodeKey = null;
        _globalGuardPauseLatched = true;
        LatchPause(AbyssNavState.PausedError, string.IsNullOrWhiteSpace(reason) ? "检测到系统异常弹窗，已安全暂停" : reason);
    }

    public void NotifyCommandExecutionFailed(AbyssNavCommand? command)
    {
        if (command == null || !_settings.Enabled)
        {
            return;
        }

        if (AbyssCodeTransactionStateMachine.IsCodeTransactionCommandKind(command.Kind) ||
            (command.Kind == AbyssNavCommandKind.DismissPopup && _codeTransaction.IsActive))
        {
            _codeTransaction.NotifyCommandExecutionFailed(command);
            if (_codeTransaction.State == AbyssCodeTransactionState.Paused)
            {
                LatchPause(AbyssNavState.PausedNeedCodePicker, _codeTransaction.StatusMessage);
            }
            else if (!string.IsNullOrWhiteSpace(_codeTransaction.StatusMessage))
            {
                StatusMessage = _codeTransaction.StatusMessage;
            }

            return;
        }

        if (command.Kind == AbyssNavCommandKind.ConfirmBoost && command.TargetTicketCount.HasValue)
        {
            PendingTargetTicketCount = command.TargetTicketCount.Value;
        }

        _pendingErosionNodeKey = command.Kind == AbyssNavCommandKind.ConfirmErosionCaution
            ? command.TargetNodeKey
            : null;
        StatusMessage = $"命令执行失败，等待重试：{command.Kind}";
    }

    public AbyssNavCommand Tick(AbyssNavFrameInput input)
    {
        LastTickMutatedInventory = false;
        if (input == null)
        {
            return AbyssNavCommand.None();
        }

        _codeTransaction.ActionCooldownSeconds = ActionCooldownSeconds;

        float dt = input.UnscaledDeltaTime > 0f ? input.UnscaledDeltaTime : 0f;
        _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);

        if (input.ActivePopup != _lastPopup || input.HintInstanceId != _hintInstanceId)
        {
            _lastPopup = input.ActivePopup;
            _hintInstanceId = input.HintInstanceId;
            _hintAttempts = 0;
            _popupElapsed = 0f;
        }
        _popupElapsed += dt;

        bool inResult = AbyssSlCoordinator.IsNetherResultScene(input.ActiveSceneName);
        _resultReadyElapsed = inResult && input.CanAdvanceNetherResult &&
            input.ActivePopup == AbyssNavPopupKind.None && !input.IsGlobalGuardHandling &&
            !input.IsAbyssSlBusy && !input.IsBattleActive
            ? _resultReadyElapsed + dt
            : 0f;

        if (!_settings.Enabled)
        {
            State = AbyssNavState.Idle;
            return AbyssNavCommand.None(StatusMessage);
        }

        if (input.IsGlobalGuardHandling || input.ActivePopup == AbyssNavPopupKind.GlobalGuardManagedPopup)
        {
            StatusMessage = !string.IsNullOrWhiteSpace(input.ActivePopupBlockingReason)
                ? input.ActivePopupBlockingReason
                : "全局异常防护处理中，保持当前状态";
            return AbyssNavCommand.None(StatusMessage);
        }

        AbyssMapSnapshot? map = input.MapSnapshot;
        bool onNether2Map = input.IsInNetherMapScene && map?.Mode == AbyssMode.Nether2;
        if (!onNether2Map || _pendingErosionNodeKey != map?.CurrentNodeKey)
        {
            _pendingErosionNodeKey = null;
        }

        if (input.IsBattleActive || input.IsAbyssSlBusy || input.IsInExplorationScene)
        {
            _pendingErosionNodeKey = null;
            State = AbyssNavState.YieldingToSl;
            StatusMessage = "战斗/SL 进行中，让渡控制权";
            return AbyssNavCommand.None(StatusMessage);
        }

        if (input.ActivePopup == AbyssNavPopupKind.ManualDecisionBlockingPopup)
        {
            _pendingErosionNodeKey = null;
            StatusMessage = !string.IsNullOrWhiteSpace(input.ActivePopupBlockingReason)
                ? input.ActivePopupBlockingReason
                : "存在需人工决策弹窗，暂停自动操作";
            return AbyssNavCommand.None(StatusMessage);
        }

        if (input.ActivePopup == AbyssNavPopupKind.UnknownBlockingPopup)
        {
            _pendingErosionNodeKey = null;
            StatusMessage = "存在未识别顶层阻断弹窗，暂停自动操作";
            return AbyssNavCommand.None(StatusMessage);
        }

        if ((input.ActivePopup == AbyssNavPopupKind.ErosionNotificationPopup && !onNether2Map) ||
            (input.ActivePopup == AbyssNavPopupKind.ErosionCautionPopup && string.IsNullOrEmpty(_pendingErosionNodeKey)))
        {
            StatusMessage = "等待手动处理侵蚀度提示";
            return AbyssNavCommand.None(StatusMessage);
        }

        if (map != null && map.Mode != _lastMapMode)
        {
            // Node keys and pending ticket decisions are local to one abyss.
            _lastMapMode = map.Mode;
            LastPlan = null;
            _rememberedChoices.Clear();
            PendingTargetTicketCount = null;
            if (_latchedPauseState != AbyssNavState.PausedNeedCodePicker && !_globalGuardPauseLatched)
            {
                ClearPauseLatch();
            }
        }

        bool isCodePopup = AbyssCodeTransactionStateMachine.IsCodePopup(input.ActivePopup);
        if (input.ActivePopup == AbyssNavPopupKind.CodeSelectPopup && _codePicker is PauseForManualCodePicker)
        {
            SetPaused(AbyssNavState.PausedNeedCodePicker, "等待人工处理代码弹窗");
            return AbyssNavCommand.None(StatusMessage);
        }

        if (isCodePopup || _codeTransaction.IsActive)
        {
            AbyssCodeTransactionResult txResult = _codeTransaction.Tick(new AbyssCodeTransactionInput
            {
                UnscaledDeltaTime = dt,
                Mode = input.CodeSelectSnapshot?.Mode
                    ?? input.CodeReplaceListSnapshot?.Mode
                    ?? input.CodeReplaceConfirmSnapshot?.Mode
                    ?? map?.Mode
                    ?? AbyssMode.Nether1,
                FloorLevel = map?.Telemetry?.FloorLevel ?? map?.FloorLevel,
                CurrentNodeKey = map?.CurrentNodeKey,
                Telemetry = map?.Telemetry,
                ActivePopup = input.ActivePopup,
                CodeCandidateCount = input.CodeCandidateCount,
                CodeCandidateSummaries = input.CodeCandidateSummaries,
                SelectSnapshot = input.CodeSelectSnapshot,
                ReplaceListSnapshot = input.CodeReplaceListSnapshot,
                ReplaceConfirmSnapshot = input.CodeReplaceConfirmSnapshot,
                InventorySignature = input.InventorySignature
            });

            if (txResult.InventoryMutated)
            {
                LastPlan = null;
                _rememberedChoices.Clear();
                LastTickMutatedInventory = true;
            }

            if (txResult.IsPaused)
            {
                LatchPause(AbyssNavState.PausedNeedCodePicker, txResult.PauseReason);
                return AbyssNavCommand.None(StatusMessage);
            }

            if (txResult.Command.Kind != AbyssNavCommandKind.None)
            {
                return IssueAction(txResult.Command);
            }

            if (txResult.IsActive || isCodePopup || txResult.InventoryMutated)
            {
                if (!string.IsNullOrWhiteSpace(_codeTransaction.StatusMessage))
                {
                    StatusMessage = _codeTransaction.StatusMessage;
                }

                return AbyssNavCommand.None(StatusMessage);
            }
        }

        if (_latchedPauseState.HasValue)
        {
            State = _latchedPauseState.Value;
            StatusMessage = _latchedPauseMessage;
            return AbyssNavCommand.None(StatusMessage);
        }

        if (input.ActivePopup != AbyssNavPopupKind.None)
        {
            return HandlePopup(input, map);
        }

        if (inResult)
        {
            if (!input.CanAdvanceNetherResult || _resultReadyElapsed < PopupSettleSeconds || _cooldownRemaining > 0f)
            {
                StatusMessage = "等待深渊战斗结算就绪";
                return AbyssNavCommand.None(StatusMessage);
            }

            return IssueAction(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.AdvanceNetherResult,
                Reason = "深渊战斗结算，点击下一步"
            });
        }

        if (!input.IsInNetherMapScene)
        {
            return AbyssNavCommand.None("不在深渊地图场景");
        }

        if (map == null || !map.Available)
        {
            SetPaused(AbyssNavState.PausedNoRoute, map?.Error ?? "地图数据不可用");
            return AbyssNavCommand.None(StatusMessage);
        }

        AbyssRoutePlan plan = map.Plan ?? AbyssRoutePlanner.Plan(map, input.SlRules);
        LastPlan = plan;
        RememberPlanChoices(plan);

        if (!plan.IsFeasible || plan.PathNodeKeys.Count < 2)
        {
            SetPaused(AbyssNavState.PausedNoRoute, plan.FailureReason ?? "未找到可行路径");
            return AbyssNavCommand.None(StatusMessage);
        }

        State = AbyssNavState.Running;
        StatusMessage = AbyssNavHelpers.FormatPlanSummary(plan);

        if (_cooldownRemaining > 0f)
        {
            return AbyssNavCommand.None("等待操作冷却");
        }

        return IssueAction(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.ClickMapNode,
            TargetNodeKey = plan.PathNodeKeys[1],
            Reason = $"前往节点 {plan.PathNodeKeys[1]}"
        });
    }

    public AbyssNavStatusSnapshot BuildStatusSnapshot(AbyssTelemetrySnapshot? telemetry, AbyssMode? activeMode)
    {
        int multiplier = AbyssNavHelpers.ComputeEffectiveMultiplier(telemetry);
        return new AbyssNavStatusSnapshot
        {
            Enabled = _settings.Enabled,
            State = State,
            StatusMessage = StatusMessage,
            ActiveMode = activeMode,
            TripleTicketStartFloor = _settings.TripleTicketStartFloor,
            EnableSmartTripleTicket = _settings.EnableSmartTripleTicket,
            TargetFloorLimit = _settings.TargetFloorLimit,
            FloorLevel = telemetry?.FloorLevel,
            ErosionPoint = telemetry?.ErosionPoint,
            MaxErosionPoint = activeMode.HasValue
                ? AbyssNavHelpers.ResolveMaxErosionPoint(activeMode.Value)
                : telemetry?.MaxErosionPoint,
            IsErosionAnomalous = telemetry?.IsErosionAnomalous ?? false,
            AliveCount = telemetry?.AliveCount ?? 0,
            PartyMemberCount = telemetry?.PartyMembers?.Count ?? 0,
            MinAliveHpPercent = telemetry?.MinAliveHpPercent,
            MaxAliveHpPercent = telemetry?.MaxAliveHpPercent,
            UsedTicket = telemetry?.UsedTicket,
            EffectiveMultiplier = multiplier,
            CanNetherBoost = telemetry?.CanNetherBoost,
            TicketCount = telemetry?.TicketCount,
            AvailablePlayCount = telemetry?.AvailablePlayCount,
            NetherGold = telemetry?.NetherGold,
            TreasureKey = telemetry?.TreasureKey,
            HasFeasiblePlan = LastPlan?.IsFeasible == true,
            PlanSummary = LastPlan != null ? AbyssNavHelpers.FormatPlanSummary(LastPlan) : null,
            CodePickerEnabled = _settings.Enabled,
            CodePickerObserveOnly = _settings.CodePickerObserveOnly,
            CodeTransactionState = _codeTransaction.State.ToString(),
            BlueNetCount = telemetry?.BlueNetCount,
            HasBlue5ErosionSkill = telemetry?.HasBlue5ErosionSkill,
            ErosionRiseDelta = telemetry?.ErosionRiseDelta,
            ErosionFallDelta = telemetry?.ErosionFallDelta,
            HasResolvedErosionModifiers = telemetry?.HasResolvedErosionModifiers ?? false,
            LastCodePickSummary = string.IsNullOrEmpty(_codeTransaction.LastDecisionSummary)
                ? null
                : _codeTransaction.LastDecisionSummary
        };
    }

    private AbyssNavCommand HandlePopup(AbyssNavFrameInput input, AbyssMapSnapshot? map)
    {
        if (!IsPopupReady())
        {
            return AbyssNavCommand.None("等待弹窗稳定");
        }

        AbyssTelemetrySnapshot? telemetry = map?.Telemetry;
        AbyssMapNodeSnapshot? currentNode = FindCurrentNode(map);
        string? currentNodeKey = map?.CurrentNodeKey ?? currentNode?.NodeKey;

        switch (input.ActivePopup)
        {
            case AbyssNavPopupKind.ReturnItemSelectionPopup:
            {
                AbyssNavCommand next = PlanReturnItems(input.ReturnItems);
                if (next.Kind != AbyssNavCommandKind.None) return IssueAction(next);
                StatusMessage = next.Reason;
                return next;
            }

            case AbyssNavPopupKind.FloorEventHintBoxPopup:
                if (!string.IsNullOrEmpty(input.ActivePopupBlockingReason))
                {
                    StatusMessage = input.ActivePopupBlockingReason;
                    return AbyssNavCommand.None(StatusMessage);
                }
                if (_hintInstanceId == 0 || _hintAttempts >= AbyssHintPolicy.MaxAttempts)
                {
                    StatusMessage = "深渊提示未关闭，等待手动处理";
                    return AbyssNavCommand.None(StatusMessage);
                }
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.DismissFloorEventHint,
                    HintInstanceId = _hintInstanceId,
                    HintAttempt = ++_hintAttempts,
                    Reason = $"关闭深渊提示（{_hintAttempts}/{AbyssHintPolicy.MaxAttempts}）"
                });

            case AbyssNavPopupKind.ErosionNotificationPopup:
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.DismissErosionNotification,
                    Reason = "关闭第二深渊侵蚀度提示"
                });

            case AbyssNavPopupKind.ErosionCautionPopup:
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.ConfirmErosionCaution,
                    TargetNodeKey = _pendingErosionNodeKey,
                    Reason = "确认第二深渊当前节点的侵蚀度变化"
                });

            case AbyssNavPopupKind.SkipPopup:
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.CancelSkipPopup,
                    Reason = "取消跳层提示"
                });

            case AbyssNavPopupKind.CodeReceivedPopup:
            case AbyssNavPopupKind.CodeReplaceCompletePopup:
            case AbyssNavPopupKind.CodeLevelUpPopup:
            case AbyssNavPopupKind.HintBoxPopup:
            case AbyssNavPopupKind.ContentAcquiredPopup:
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.DismissPopup,
                    Reason = "关闭提示弹窗"
                });

            case AbyssNavPopupKind.ContinueConfirmPopup:
            case AbyssNavPopupKind.BoostConfirmPopup:
            {
                bool confirmingBoost = input.ActivePopup == AbyssNavPopupKind.BoostConfirmPopup;
                // A boost popup can already be open when navigation starts.
                AbyssContinueTicketDecision decision = confirmingBoost && PendingTargetTicketCount is int pending
                    ? AbyssContinueTicketDecision.Proceed(pending, $"确认使用 {pending} 张票推进")
                    : AbyssRoutePlanner.EvaluateContinueTicketPolicy(
                        telemetry?.FloorLevel ?? map?.FloorLevel,
                        _settings.TripleTicketStartFloor,
                        _settings.EnableSmartTripleTicket,
                        _settings.TargetFloorLimit,
                        telemetry?.CanNetherBoost,
                        telemetry?.AvailablePlayCount,
                        map?.Mode ?? AbyssMode.Nether1);
                if (!decision.CanProceed)
                {
                    PendingTargetTicketCount = null;
                    LatchPause(decision.PauseState ?? AbyssNavState.PausedError, decision.Reason);
                    return AbyssNavCommand.None(StatusMessage);
                }

                PendingTargetTicketCount = confirmingBoost ? null : decision.TargetTickets;
                return IssueAction(new AbyssNavCommand
                {
                    Kind = confirmingBoost ? AbyssNavCommandKind.ConfirmBoost : AbyssNavCommandKind.ConfirmContinue,
                    TargetTicketCount = decision.TargetTickets,
                    Reason = decision.Reason
                });
            }

            case AbyssNavPopupKind.ShopConfirmPopup:
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.ConfirmShopPurchase,
                    Reason = "确认购买商店物品"
                });

            case AbyssNavPopupKind.ShopPopup:
                return HandleShopPopup(input, map, currentNode, currentNodeKey, telemetry);

            case AbyssNavPopupKind.RecoverPopup:
                return HandleRecoverPopup(map, currentNodeKey, telemetry);

            case AbyssNavPopupKind.EventPopup:
                return HandleEventOrTreasurePopup(
                    isTreasure: false,
                    input.ActivePopupEventOptions ?? currentNode?.EventOptions,
                    map,
                    currentNodeKey,
                    telemetry);

            case AbyssNavPopupKind.TreasurePopup:
                return HandleEventOrTreasurePopup(
                    isTreasure: true,
                    input.ActivePopupEventOptions ?? currentNode?.EventOptions,
                    map,
                    currentNodeKey,
                    telemetry);

            default:
                return AbyssNavCommand.None();
        }
    }

    internal static AbyssNavCommand PlanReturnItems(AbyssReturnItemsSnapshot? items)
    {
        if (items == null || items.ItemCount <= 0 || items.MaxSelectedCount <= 0)
        {
            return AbyssNavCommand.None("等待送回基地的物资列表就绪");
        }

        int target = Math.Min(items.ItemCount, items.MaxSelectedCount);
        var selected = new HashSet<int>(items.SelectedIndices);
        if (selected.Count != items.SelectedIndices.Count || selected.Count > target ||
            selected.Any(index => index < 0 || index >= items.ItemCount))
        {
            return AbyssNavCommand.None("等待送回物资的选择状态同步");
        }

        if (selected.Count < target)
        {
            int index = 0;
            while (selected.Contains(index)) index++;
            return new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.SelectReturnItem,
                OptionSlotIndex = index,
                Reason = $"选择第 {index + 1} 件物资送回基地（{selected.Count + 1}/{target}）"
            };
        }

        return items.CanConfirm
            ? new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.ConfirmReturnItems,
                Reason = $"送回 {target} 件物资并继续探索"
            }
            : AbyssNavCommand.None("等待物资送回按钮可用");
    }

    private AbyssNavCommand HandleShopPopup(
        AbyssNavFrameInput input,
        AbyssMapSnapshot? map,
        AbyssMapNodeSnapshot? currentNode,
        string? currentNodeKey,
        AbyssTelemetrySnapshot? telemetry)
    {
        int multiplier = AbyssNavHelpers.ComputeEffectiveMultiplier(telemetry);
        if (multiplier <= 1)
        {
            return IssueAction(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.CloseShop,
                Reason = "非多倍票模式关闭商店"
            });
        }

        IReadOnlyList<AbyssShopItemSnapshot>? items = input.ActivePopupShopItems ?? currentNode?.ShopItems;
        if (items == null || items.Count == 0)
        {
            return IssueAction(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.CloseShop,
                Reason = "商店无可用商品，关闭商店"
            });
        }

        AbyssNodeChoicePlan? planned = LookupChoice(map, currentNodeKey);
        if (planned != null && string.Equals(planned.ChosenKind, "shop", StringComparison.Ordinal))
        {
            for (int i = 0; i < planned.ShopPurchaseIds.Count; i++)
            {
                long id = planned.ShopPurchaseIds[i];
                AbyssShopItemSnapshot? item = FindAvailableShopItem(items, id);
                if (item != null)
                {
                    return IssueAction(new AbyssNavCommand
                    {
                        Kind = AbyssNavCommandKind.BuyShopItem,
                        ShopContentId = item.ShopContentId,
                        Reason = $"购买计划商品 {item.Name}"
                    });
                }
            }

            return IssueAction(new AbyssNavCommand
            {
                Kind = AbyssNavCommandKind.CloseShop,
                Reason = "计划商品已全部购买，关闭商店"
            });
        }

        if (telemetry?.NetherGold != null && input.SlRules != null)
        {
            AbyssMode mode = map?.Mode ?? AbyssMode.Nether1;
            int floor = telemetry.FloorLevel ?? map?.FloorLevel ?? currentNode?.FloorLevel ?? 0;
            List<SlConditionNode> leaves = SlShopTargetMatcher.ExtractPositiveLeaves(input.SlRules, mode, floor);
            List<AbyssShopItemSnapshot> picked = SlShopTargetMatcher.SelectShopPurchases(
                items,
                leaves,
                telemetry.NetherGold.Value,
                out _);
            if (picked.Count > 0)
            {
                return IssueAction(new AbyssNavCommand
                {
                    Kind = AbyssNavCommandKind.BuyShopItem,
                    ShopContentId = picked[0].ShopContentId,
                    Reason = $"购买 SL 命中商品 {picked[0].Name}"
                });
            }
        }

        return IssueAction(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.CloseShop,
            Reason = "商店无匹配可购商品，关闭商店"
        });
    }

    private AbyssNavCommand HandleRecoverPopup(
        AbyssMapSnapshot? map,
        string? currentNodeKey,
        AbyssTelemetrySnapshot? telemetry)
    {
        AbyssNodeChoicePlan? planned = LookupChoice(map, currentNodeKey);
        string? choiceKind = null;
        string reason = string.Empty;

        if (planned != null && (planned.ChosenKind == "rest" || planned.ChosenKind == "cleanse"))
        {
            choiceKind = planned.ChosenKind;
            reason = planned.Reason;
        }
        else
        {
            choiceKind = AbyssRoutePlanner.PickFallbackRecoveryChoice(telemetry, map?.Mode ?? AbyssMode.Nether1);
            reason = choiceKind == "cleanse" ? "局部风险兜底：净化侵蚀" : "局部风险兜底：回复生命";
        }

        if (string.IsNullOrEmpty(choiceKind))
        {
            SetPaused(AbyssNavState.PausedNoRoute, "恢复弹窗无法计算安全选项");
            return AbyssNavCommand.None(StatusMessage);
        }

        return IssueAction(new AbyssNavCommand
        {
            Kind = AbyssNavCommandKind.SelectRecoveryChoice,
            ChoiceKind = choiceKind,
            Reason = reason
        });
    }

    private AbyssNavCommand HandleEventOrTreasurePopup(
        bool isTreasure,
        IReadOnlyList<AbyssEventOptionSnapshot>? options,
        AbyssMapSnapshot? map,
        string? currentNodeKey,
        AbyssTelemetrySnapshot? telemetry)
    {
        if (options == null || options.Count == 0)
        {
            SetPaused(AbyssNavState.PausedNoRoute, isTreasure ? "宝箱弹窗无可用选项" : "事件弹窗无可用选项");
            return AbyssNavCommand.None(StatusMessage);
        }

        AbyssNodeChoicePlan? planned = LookupChoice(map, currentNodeKey);
        AbyssEventOptionSnapshot? chosen = MatchPlannedOption(options, planned, isTreasure);
        string reason = planned?.Reason ?? string.Empty;

        if (chosen == null)
        {
            AbyssMode mode = map?.Mode ?? AbyssMode.Nether1;
            chosen = isTreasure
                ? AbyssRoutePlanner.PickFallbackTreasureOption(options, telemetry, mode)
                : AbyssRoutePlanner.PickFallbackEventOption(options, telemetry, mode);
            reason = isTreasure ? "局部风险兜底：选择宝箱开启方式" : "局部风险兜底：选择事件选项";
        }

        if (chosen == null)
        {
            SetPaused(AbyssNavState.PausedNoRoute, isTreasure ? "当前宝箱无安全可选项" : "当前事件无安全可选项");
            return AbyssNavCommand.None(StatusMessage);
        }

        bool mayRaiseErosion = map?.Mode == AbyssMode.Nether2 &&
            (AbyssRoutePlanner.HasTargetType(chosen, AbyssRoutePlanner.TargetTypeErosion) ||
             AbyssRoutePlanner.HasTargetType(chosen, AbyssRoutePlanner.TargetTypeBattle));
        return IssueAction(new AbyssNavCommand
        {
            Kind = isTreasure ? AbyssNavCommandKind.SelectTreasureOption : AbyssNavCommandKind.SelectEventOption,
            OptionPartId = chosen.PartId,
            OptionSlotIndex = chosen.SlotIndex,
            Reason = reason
        }, pendingErosionNodeKey: mayRaiseErosion ? currentNodeKey : null);
    }

    private AbyssEventOptionSnapshot? MatchPlannedOption(
        IReadOnlyList<AbyssEventOptionSnapshot> options,
        AbyssNodeChoicePlan? planned,
        bool isTreasure)
    {
        if (planned == null)
        {
            return null;
        }

        if (planned.OptionPartId.HasValue && planned.OptionPartId.Value > 0)
        {
            for (int i = 0; i < options.Count; i++)
            {
                AbyssEventOptionSnapshot opt = options[i];
                if (opt != null && opt.IsSelectable && opt.PartId == planned.OptionPartId.Value)
                {
                    return opt;
                }
            }
        }

        if (isTreasure)
        {
            int targetType = planned.ChosenKind switch
            {
                "treasure_key" => AbyssRoutePlanner.TargetTypeTreasureKeyUsed,
                "treasure_hp" => AbyssRoutePlanner.TargetTypeDamage,
                "treasure_erosion" => AbyssRoutePlanner.TargetTypeErosion,
                _ => 0
            };
            if (targetType != 0)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    AbyssEventOptionSnapshot opt = options[i];
                    if (opt != null && opt.IsSelectable && AbyssRoutePlanner.HasTargetType(opt, targetType))
                    {
                        return opt;
                    }
                }
            }
        }

        if (planned.OptionSlotIndex.HasValue)
        {
            for (int i = 0; i < options.Count; i++)
            {
                AbyssEventOptionSnapshot opt = options[i];
                if (opt != null && opt.IsSelectable && opt.SlotIndex == planned.OptionSlotIndex.Value)
                {
                    return opt;
                }
            }
        }

        return null;
    }

    private void RememberPlanChoices(AbyssRoutePlan plan)
    {
        if (!plan.IsFeasible || plan.NodeChoices == null)
        {
            return;
        }

        for (int i = 0; i < plan.NodeChoices.Count; i++)
        {
            AbyssNodeChoicePlan choice = plan.NodeChoices[i];
            if (choice != null && !string.IsNullOrEmpty(choice.NodeKey))
            {
                _rememberedChoices[choice.NodeKey] = choice;
            }
        }
    }

    private AbyssNodeChoicePlan? LookupChoice(AbyssMapSnapshot? map, string? nodeKey)
    {
        if (string.IsNullOrEmpty(nodeKey))
        {
            return null;
        }

        if (map?.Plan?.NodeChoices != null)
        {
            for (int i = 0; i < map.Plan.NodeChoices.Count; i++)
            {
                AbyssNodeChoicePlan choice = map.Plan.NodeChoices[i];
                if (choice != null && string.Equals(choice.NodeKey, nodeKey, StringComparison.Ordinal))
                {
                    return choice;
                }
            }
        }

        if (_rememberedChoices.TryGetValue(nodeKey, out AbyssNodeChoicePlan? remembered))
        {
            return remembered;
        }

        return null;
    }

    private static AbyssMapNodeSnapshot? FindCurrentNode(AbyssMapSnapshot? map)
    {
        if (map?.Nodes == null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(map.CurrentNodeKey))
        {
            for (int i = 0; i < map.Nodes.Count; i++)
            {
                AbyssMapNodeSnapshot node = map.Nodes[i];
                if (node != null && string.Equals(node.NodeKey, map.CurrentNodeKey, StringComparison.Ordinal))
                {
                    return node;
                }
            }
        }

        for (int i = 0; i < map.Nodes.Count; i++)
        {
            if (map.Nodes[i]?.IsCurrent == true)
            {
                return map.Nodes[i];
            }
        }

        return null;
    }

    private static AbyssShopItemSnapshot? FindAvailableShopItem(IReadOnlyList<AbyssShopItemSnapshot> items, long shopContentId)
    {
        for (int i = 0; i < items.Count; i++)
        {
            AbyssShopItemSnapshot item = items[i];
            if (item != null && !item.SoldOut && item.ShopContentId == shopContentId)
            {
                return item;
            }
        }

        return null;
    }

    private bool IsPopupReady() =>
        _popupElapsed >= Math.Max(0f, PopupSettleSeconds) && _cooldownRemaining <= 0f;

    private AbyssNavCommand IssueAction(AbyssNavCommand command, string? pendingErosionNodeKey = null)
    {
        // Only a selection made by this navigator can authorize the following caution.
        _pendingErosionNodeKey = pendingErosionNodeKey;
        _cooldownRemaining = Math.Max(0f, ActionCooldownSeconds);
        State = AbyssNavState.Running;
        if (!string.IsNullOrWhiteSpace(command.Reason))
        {
            StatusMessage = command.Reason;
        }
        return command;
    }

    private void SetPaused(AbyssNavState state, string message)
    {
        State = state;
        StatusMessage = string.IsNullOrWhiteSpace(message) ? "已暂停" : message;
    }

    private void LatchPause(AbyssNavState state, string message)
    {
        _latchedPauseState = state;
        _latchedPauseMessage = string.IsNullOrWhiteSpace(message) ? "已暂停" : message;
        State = state;
        StatusMessage = _latchedPauseMessage;
    }

    private void ClearPauseLatch()
    {
        _latchedPauseState = null;
        _latchedPauseMessage = string.Empty;
        _globalGuardPauseLatched = false;
    }
}
