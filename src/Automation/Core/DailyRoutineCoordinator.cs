using System;
using System.Collections.Generic;
using System.Globalization;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public sealed class DailyRoutineCoordinator
{
    private const float HomeGiftPopupWaitSeconds = 4.0f;

    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Queue<TaskKind> _pendingTasks = new();
    private readonly List<TaskKind> _completedTasks = new();
    private readonly List<string> _summaryNotes = new();
    private readonly HashSet<(bool IsFixed, long CharacterId, long VisitorId)> _triggeredHomeGifts = new();
    private readonly HashSet<int> _skippedUnionTowers = new();
    private readonly HashSet<int> _blockedDisasterSlots = new();
    private readonly HashSet<long> _blockedFreeGemItemIds = new();
    private readonly HashSet<int> _visitedFreeGemSubTabIndices = new();
    private readonly HashSet<int> _exhaustedPresentTabs = new();

    private DailyRoutineCheckpoint? _dailyCheckpoint;
    private int _checkpointHomeGiftTriggeredCount;
    private int _checkpointFreeGemClaimedCount;
    private int _checkpointEncounterCompletedCount;

    private RunOptions _options = new();
    private TaskFlowKind? _currentFlow;
    private TaskKind? _currentTask;
    private bool _returningHomeAtEnd;

    private float _cooldownRemaining;
    private float _stuckTimer;
    private string? _lastFingerprint;
    private AutomationActionKind _lastActionKind;
    private int _lastActionIndex;
    private long _lastActionCharacterId;
    private long _lastActionVisitorId;
    private bool _lastActionIsFixedCharacter;
    private int _sameActionStreak;


    private bool _idleRewardsClaimed;
    private int _homeGiftPriorTriggeredCount;
    private bool _waitingForHomeGiftPopup;
    private float _homeGiftWaitTimer;
    private bool _freeGemPurchaseSubmitPending;
    private bool _freeGemPurchaseJustCompleted;
    private long _activeFreeGemPaymentMasterId;
    private int _freeGemClaimedCount;
    private bool _unionSweptSinceOpen;
    private bool _unionSkipSubmitPending;
    private int _activeUnionTowerIndex = -1;
    private bool _disasterSweptSinceOpen;
    private bool _disasterSkipSubmitPending;
    private bool _expectingDisasterBattleConfirm;
    private bool _disasterBattleTransitionPending;
    private bool _disasterExhausted;
    private int _activeDisasterSlotIndex = -1;
    private bool _encounterSweptSinceOpen;
    private bool _encounterSkipSubmitPending;
    private bool _encounterBattleTransitionPending;
    private bool _encounterResultCounted;
    private bool _encounterExhausted;
    private int _encounterCompletedCount;
    private bool _disassemblyCycleActive;
    private int _disassemblyRetryCount;
    private bool _missionReceiveSubmitPending;
    private bool _missionClaimedAny;
    private bool _missionExhausted;
    private int _missionClaimAttempts;
    private int _missionUnreceivedBeforeSubmit;
    private float _missionPostReceiveSettleRemaining;
    private bool _presentReceiveSubmitPending;
    private bool _presentJustReceived;
    private bool _presentBoxDoneClosing;
    private bool _presentClaimedAny;
    private int _activePresentTabIndex = -1;
    private int _presentCountBeforeSubmit = -1;
    private int _presentTab0Attempts;
    private int _presentTab1Attempts;

    public DailyRoutineCoordinator(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public AutomationRunStatus Status { get; private set; } = AutomationRunStatus.Idle;
    public TaskFlowKind? CurrentFlow => Status == AutomationRunStatus.Running ? _currentFlow : null;
    public TaskFlowKind? LastFlow => _currentFlow;
    public TaskKind? CurrentTask => _currentTask;
    public string StatusMessage { get; private set; } = "就绪";
    public IReadOnlyList<TaskKind> CompletedTasks => _completedTasks;
    public IReadOnlyList<string> SummaryNotes => _summaryNotes;
    public bool HasDailyCheckpoint => _dailyCheckpoint != null;
    public DailyRoutineCheckpoint? DailyCheckpoint => _dailyCheckpoint;
    public bool CanResumeDailyRoutine => Status != AutomationRunStatus.Running && _dailyCheckpoint != null;
    public bool CanDiscardDailyCheckpoint => Status != AutomationRunStatus.Running && _dailyCheckpoint != null;

    public bool CanStartFlow(TaskFlowKind flow) =>
        Enum.IsDefined(typeof(TaskFlowKind), flow) && Status != AutomationRunStatus.Running;

    public bool TryStart(TaskFlowKind flow, RunOptions options)
    {
        if (!Enum.IsDefined(typeof(TaskFlowKind), flow))
        {
            throw new ArgumentOutOfRangeException(nameof(flow), "Unknown task flow kind.");
        }

        ValidateOptions(options);

        if (Status == AutomationRunStatus.Running)
        {
            return false;
        }

        if (flow == TaskFlowKind.DailyRoutine)
        {
            ClearDailyCheckpoint();
        }

        _options = options;
        ResetRuntimeState();
        _currentFlow = flow;
        EnqueueFlowTasks(flow, options);

        if (_pendingTasks.Count == 0)
        {
            Status = AutomationRunStatus.Completed;
            StatusMessage = "未勾选任何任务";
            return true;
        }

        _currentTask = _pendingTasks.Dequeue();
        Status = AutomationRunStatus.Running;
        StatusMessage = $"开始执行({FormatFlowName(flow)}): {FormatTaskName(_currentTask.Value)}";
        return true;
    }

    public bool TryResumeDailyRoutine(RunOptions options)
    {
        ValidateOptions(options);

        if (Status == AutomationRunStatus.Running || _dailyCheckpoint == null)
        {
            return false;
        }

        DailyRoutineCheckpoint checkpoint = _dailyCheckpoint;
        int priorHomeGifts = _checkpointHomeGiftTriggeredCount;
        int priorFreeGems = _checkpointFreeGemClaimedCount;
        int priorEncounter = _checkpointEncounterCompletedCount;
        ClearDailyCheckpoint();

        ResetRuntimeState();
        _options = options;
        _currentFlow = TaskFlowKind.DailyRoutine;
        _completedTasks.AddRange(checkpoint.CompletedTasks);
        _summaryNotes.AddRange(checkpoint.SummaryNotes);

        if (checkpoint.ReturningHomeAtEnd)
        {
            _currentTask = null;
            _returningHomeAtEnd = true;
            Status = AutomationRunStatus.Running;
            StatusMessage = "从断点继续执行(做日常): 返回主页";
            return true;
        }

        for (int i = 0; i < checkpoint.RemainingTasks.Count; i++)
        {
            TaskKind task = checkpoint.RemainingTasks[i];
            if (IsTaskEnabled(task, options))
            {
                _pendingTasks.Enqueue(task);
            }
            else
            {
                _summaryNotes.Add($"{FormatTaskName(task)}: 断点恢复时已取消勾选(已跳过)");
            }
        }

        if (_pendingTasks.Count == 0)
        {
            Status = AutomationRunStatus.Completed;
            StatusMessage = "断点剩余任务均未勾选";
            return true;
        }

        _currentTask = _pendingTasks.Dequeue();
        if (_currentTask == checkpoint.CurrentTask)
        {
            if (_currentTask == TaskKind.HomeGifts)
            {
                _homeGiftPriorTriggeredCount = priorHomeGifts;
            }
            else if (_currentTask == TaskKind.FreeGems)
            {
                _freeGemClaimedCount = priorFreeGems;
            }
            else if (_currentTask == TaskKind.EncounterQuest)
            {
                _encounterCompletedCount = priorEncounter;
            }
        }

        Status = AutomationRunStatus.Running;
        StatusMessage = $"从断点继续执行(做日常): {FormatTaskName(_currentTask.Value)}";
        return true;
    }

    public bool DiscardDailyCheckpoint(string? reason = null)
    {
        if (Status == AutomationRunStatus.Running || _dailyCheckpoint == null)
        {
            return false;
        }

        ClearDailyCheckpoint();
        string effectiveReason = string.IsNullOrWhiteSpace(reason) ? "已放弃日常断点" : reason.Trim();
        if (_currentFlow == TaskFlowKind.DailyRoutine && Status is AutomationRunStatus.Halted or AutomationRunStatus.Stopped)
        {
            _pendingTasks.Clear();
            _currentTask = null;
            _returningHomeAtEnd = false;
            Status = AutomationRunStatus.Idle;
            StatusMessage = effectiveReason;
        }

        return true;
    }

    private static void ValidateOptions(RunOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ActionCooldownSeconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ActionCooldownSeconds cannot be negative.");
        }

        if (options.StepTimeoutSeconds <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "StepTimeoutSeconds must be positive.");
        }

        if (options.BattleTimeoutSeconds <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "BattleTimeoutSeconds must be positive.");
        }

        if (options.MaxConsecutiveSameAction <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxConsecutiveSameAction must be positive.");
        }
    }

    private static bool IsTaskEnabled(TaskKind task, RunOptions options) => task switch
    {
        TaskKind.IdleRewards => options.RunIdleRewards,
        TaskKind.HomeGifts => options.RunHomeGifts,
        TaskKind.FreeGems => options.RunFreeGems,
        TaskKind.UnionRequest => options.RunUnionRequest,
        TaskKind.Disaster => options.RunDisaster,
        TaskKind.EncounterQuest => options.RunEncounterQuest,
        TaskKind.Mission => options.RunMission,
        TaskKind.PresentBox => options.RunPresentBox,
        _ => false
    };

    private void EnqueueFlowTasks(TaskFlowKind flow, RunOptions options)
    {
        if (flow == TaskFlowKind.DailyRoutine)
        {
            if (options.RunHomeGifts)
            {
                _pendingTasks.Enqueue(TaskKind.HomeGifts);
            }

            if (options.RunIdleRewards)
            {
                _pendingTasks.Enqueue(TaskKind.IdleRewards);
            }

            if (options.RunFreeGems)
            {
                _pendingTasks.Enqueue(TaskKind.FreeGems);
            }

            if (options.RunUnionRequest)
            {
                _pendingTasks.Enqueue(TaskKind.UnionRequest);
            }

            if (options.RunEncounterQuest)
            {
                _pendingTasks.Enqueue(TaskKind.EncounterQuest);
            }

            if (options.RunDisaster)
            {
                _pendingTasks.Enqueue(TaskKind.Disaster);
            }

            return;
        }

        if (flow == TaskFlowKind.RewardClaim)
        {
            if (options.RunMission)
            {
                _pendingTasks.Enqueue(TaskKind.Mission);
            }

            if (options.RunPresentBox)
            {
                _pendingTasks.Enqueue(TaskKind.PresentBox);
            }
        }
    }

    public void Stop(string? reason = null)
    {
        string effectiveReason = string.IsNullOrWhiteSpace(reason) ? "已手动停止" : reason;
        SaveDailyCheckpointIfApplicable(AutomationRunStatus.Stopped, effectiveReason);

        _pendingTasks.Clear();
        _currentTask = null;
        _returningHomeAtEnd = false;
        Status = AutomationRunStatus.Stopped;
        StatusMessage = effectiveReason;
    }

    public void HaltExternal(string reason)
    {
        if (Status == AutomationRunStatus.Running)
        {
            Halt(string.IsNullOrWhiteSpace(reason) ? "检测到系统异常弹窗，已安全暂停" : reason);
        }
    }

    public void NotifyActionExecutionFailed(AutomationAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.Kind == AutomationActionKind.TriggerHomeGift)
        {
            _triggeredHomeGifts.Remove((action.TargetIsFixedCharacter, action.TargetCharacterId, action.TargetVisitorId));
            _waitingForHomeGiftPopup = false;
            _homeGiftWaitTimer = 0f;
        }
        else if (action.Kind == AutomationActionKind.ClickTopPopupConfirm)
        {
            _disasterBattleTransitionPending = false;
            _unionSkipSubmitPending = false;
            _disasterSkipSubmitPending = false;
            _encounterSkipSubmitPending = false;
            _encounterBattleTransitionPending = false;
            _freeGemPurchaseSubmitPending = false;
            _missionReceiveSubmitPending = false;
            _presentReceiveSubmitPending = false;
        }
        else if (action.Kind == AutomationActionKind.ClickExplorationResultNext)
        {
            if (_encounterResultCounted && _encounterCompletedCount > 0)
            {
                _encounterCompletedCount--;
            }

            _encounterResultCounted = false;
        }
        else if (action.Kind == AutomationActionKind.ClickMissionBulkReceive)
        {
            _missionReceiveSubmitPending = false;
            if (_missionClaimAttempts > 0)
            {
                _missionClaimAttempts--;
            }
        }
        else if (action.Kind == AutomationActionKind.ClickPresentBoxBatchReceive)
        {
            _presentReceiveSubmitPending = false;
            DecrementPresentTabAttempts(action.TargetIndex);
        }
    }

    public AutomationAction Tick(GameScreenState state, float unscaledDeltaTime)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (Status != AutomationRunStatus.Running)
        {
            return AutomationAction.Wait(StatusMessage);
        }

        float dt = Math.Max(0f, unscaledDeltaTime);
        if (_cooldownRemaining > 0f)
        {
            _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);
        }

        if (_missionPostReceiveSettleRemaining > 0f &&
            state.TopPopup == TopPopupKind.None &&
            !state.IsInputBlocked &&
            !state.TopPopupIsClosing)
        {
            _missionPostReceiveSettleRemaining = Math.Max(0f, _missionPostReceiveSettleRemaining - dt);
        }

        string fingerprint = ComputeFingerprint(state);
        if (!string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
        {
            _stuckTimer = _lastFingerprint == null ? dt : 0f;
            _lastFingerprint = fingerprint;
            _sameActionStreak = 0;
        }
        else
        {
            _stuckTimer += dt;
        }

        float activeTimeout = state.Scene is GameSceneKind.DisasterBattle or GameSceneKind.ExplorationBattle
            ? _options.BattleTimeoutSeconds
            : _options.StepTimeoutSeconds;

        if (_stuckTimer >= activeTimeout)
        {
            Halt($"操作超时({activeTimeout:0}s)，状态未变化: Scene={state.RawSceneName}, Popup={state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.IsInputBlocked)
        {
            StatusMessage = "等待加载/过渡完成...";
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.TopPopup == TopPopupKind.Unknown)
        {
            Halt($"检测到未识别弹窗({state.TopPopupTypeName ?? "Unknown"})，已安全暂停");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.TopPopupIsClosing)
        {
            StatusMessage = "等待弹窗关闭动画完成...";
            return AutomationAction.Wait(StatusMessage);
        }

        if (_waitingForHomeGiftPopup)
        {
            if (state.TopPopup == TopPopupKind.SimpleReward)
            {
                _waitingForHomeGiftPopup = false;
                _homeGiftWaitTimer = 0f;
            }
            else
            {
                _homeGiftWaitTimer += dt;
                if (_homeGiftWaitTimer < HomeGiftPopupWaitSeconds)
                {
                    StatusMessage = "等待小人礼物弹窗...";
                    return AutomationAction.Wait(StatusMessage);
                }

                _waitingForHomeGiftPopup = false;
                _homeGiftWaitTimer = 0f;
            }
        }

        if (_cooldownRemaining > 0f)
        {
            return AutomationAction.Wait(StatusMessage);
        }

        AutomationAction action = DispatchCurrentPhase(state);
        if (Status != AutomationRunStatus.Running)
        {
            return AutomationAction.Wait(StatusMessage);
        }

        if (action.Kind != AutomationActionKind.None)
        {
            bool isSameAction =
                action.Kind == _lastActionKind &&
                action.TargetIndex == _lastActionIndex &&
                action.TargetCharacterId == _lastActionCharacterId &&
                action.TargetVisitorId == _lastActionVisitorId &&
                action.TargetIsFixedCharacter == _lastActionIsFixedCharacter;

            _sameActionStreak = isSameAction ? _sameActionStreak + 1 : 1;
            _lastActionKind = action.Kind;
            _lastActionIndex = action.TargetIndex;
            _lastActionCharacterId = action.TargetCharacterId;
            _lastActionVisitorId = action.TargetVisitorId;
            _lastActionIsFixedCharacter = action.TargetIsFixedCharacter;

            if (_sameActionStreak > _options.MaxConsecutiveSameAction)
            {
                Halt($"连续重复点击无响应({action.Kind})，已安全中止");
                return AutomationAction.Wait(StatusMessage);
            }

            _cooldownRemaining = _options.ActionCooldownSeconds;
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

    private AutomationAction DispatchCurrentPhase(GameScreenState state)
    {
        if (_returningHomeAtEnd)
        {
            return StepReturnHomeAtEnd(state);
        }

        if (!_currentTask.HasValue)
        {
            _returningHomeAtEnd = true;
            return StepReturnHomeAtEnd(state);
        }

        return _currentTask.Value switch
        {
            TaskKind.IdleRewards => StepIdleRewards(state),
            TaskKind.HomeGifts => StepHomeGifts(state),
            TaskKind.FreeGems => StepFreeGems(state),
            TaskKind.UnionRequest => StepUnionRequest(state),
            TaskKind.Disaster => StepDisaster(state),
            TaskKind.EncounterQuest => StepEncounterQuest(state),
            TaskKind.Mission => StepMission(state),
            TaskKind.PresentBox => StepPresentBox(state),
            _ => AutomationAction.Wait("未知任务")
        };
    }

    private AutomationAction StepReturnHomeAtEnd(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.UsePurchasePoint)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "取消未预期的付费确认弹窗");
        }

        if (state.TopPopup == TopPopupKind.EquipmentDisassemblyConfirm)
        {
            return state.TopPopupHasCancelButton
                ? new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "取消装备上限/分解确认弹窗")
                : AutomationAction.Wait("等待装备确认弹窗取消按钮就绪...");
        }

        if (state.TopPopup is TopPopupKind.EquipmentDisassemblyResult or TopPopupKind.EquipmentMileageLevelUp)
        {
            return state.TopPopupCloseButtonClickable
                ? new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭装备分解结果弹窗")
                : AutomationAction.Wait("等待装备分解弹窗关闭按钮就绪...");
        }

        if (state.TopPopup == TopPopupKind.ItemReceived)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "关闭结算奖励确认弹窗");
        }

        if (IsRewardPopup(state.TopPopup) ||
            state.TopPopup is TopPopupKind.ExplorationInfoNotice or TopPopupKind.EncounterNoticeText)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭结算奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"收尾返回主页时出现未预期弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.Scene == GameSceneKind.Home)
        {
            _returningHomeAtEnd = false;
            if (_currentFlow == TaskFlowKind.DailyRoutine)
            {
                ClearDailyCheckpoint();
            }

            Status = AutomationRunStatus.Completed;
            StatusMessage = $"{GetFlowDonePrefix()}已完成";
            return AutomationAction.Wait(StatusMessage);
        }

        string returnPrefix = GetFlowReturnPrefix();
        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterHome,
            footerDescription: $"{returnPrefix}，返回主页",
            backDescription: $"{returnPrefix}，点击返回离开当前页",
            waitDescription: "等待导航栏以返回主页...");
    }

    private AutomationAction StepIdleRewards(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.IdleReward)
        {
            _idleRewardsClaimed = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "挂机收益: 关闭奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            if (IsRewardPopup(state.TopPopup))
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "挂机收益: 关闭奖励弹窗");
            }

            Halt($"挂机收益期间出现未预期弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        if (_idleRewardsClaimed)
        {
            CompleteCurrentTask("挂机收益: 已领取", state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene != GameSceneKind.Home)
        {
            return NavigateViaFooterOrHeaderBack(
                state,
                AutomationActionKind.ClickFooterHome,
                footerDescription: "挂机收益: 切换回主页",
                backDescription: "挂机收益: 点击返回以离开当前页",
                waitDescription: "挂机收益: 等待返回主页...");
        }

        if (state.IdleRewardsBox == IdleRewardsBoxState.Empty)
        {
            CompleteCurrentTask("挂机收益: 空(已跳过)", state);
            return DispatchCurrentPhase(state);
        }

        if (state.IdleRewardsBox == IdleRewardsBoxState.Claimable)
        {
            return new AutomationAction(AutomationActionKind.ClickIdleRewardsBox, Description: "挂机收益: 点击宝箱领取");
        }

        return AutomationAction.Wait("挂机收益: 等待宝箱状态就绪...");
    }

    private AutomationAction StepHomeGifts(GameScreenState state)
    {
        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "主页礼物: 关闭奖励/升级弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"主页送礼期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.Scene != GameSceneKind.Home)
        {
            return NavigateViaFooterOrHeaderBack(
                state,
                AutomationActionKind.ClickFooterHome,
                footerDescription: "主页礼物: 切换回主页",
                backDescription: "主页礼物: 点击返回以离开当前页",
                waitDescription: "主页礼物: 等待进入主页...");
        }

        var candidates = state.SafeHomeGiftCandidates;
        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (!candidate.IsSafeDailyGift)
            {
                continue;
            }

            var key = (candidate.IsFixedCharacter, candidate.CharacterId, candidate.VisitorId);
            if (_triggeredHomeGifts.Contains(key))
            {
                continue;
            }

            _triggeredHomeGifts.Add(key);
            _waitingForHomeGiftPopup = true;
            _homeGiftWaitTimer = 0f;
            return new AutomationAction(
                AutomationActionKind.TriggerHomeGift,
                TargetCharacterId: candidate.CharacterId,
                TargetVisitorId: candidate.VisitorId,
                TargetIsFixedCharacter: candidate.IsFixedCharacter,
                Description: candidate.CharacterId > 0
                    ? $"主页礼物: 领取角色 {candidate.CharacterId} 礼物"
                    : $"主页礼物: 领取访客 {candidate.VisitorId} 礼物");
        }

        CompleteCurrentTask($"主页小人礼物: 已清理完毕(共触发 {_homeGiftPriorTriggeredCount + _triggeredHomeGifts.Count} 次)", state);
        return DispatchCurrentPhase(state);
    }

    private AutomationAction StepFreeGems(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.ItemReceived)
        {
            _freeGemPurchaseSubmitPending = false;
            if (!_freeGemPurchaseJustCompleted)
            {
                _freeGemClaimedCount++;
                _freeGemPurchaseJustCompleted = true;
            }

            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日免费钻: 确认领取结果");
        }

        if (state.TopPopup == TopPopupKind.PaymentConfirm)
        {
            if (_freeGemPurchaseJustCompleted)
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日免费钻: 领取完毕，关闭确认弹窗");
            }

            if (_freeGemPurchaseSubmitPending)
            {
                return AutomationAction.Wait("每日免费钻: 已提交领取请求，等待结果...");
            }

            if (!state.TopPopupPaymentIsSafeFree)
            {
                if (_activeFreeGemPaymentMasterId > 0)
                {
                    _blockedFreeGemItemIds.Add(_activeFreeGemPaymentMasterId);
                }

                _summaryNotes.Add("每日免费钻: 检测到非免费购买确认弹窗，已安全取消");
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日免费钻: 非免费商品，安全取消");
            }

            if (state.TopPopupHasConfirmButton)
            {
                _freeGemPurchaseSubmitPending = true;
                return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日免费钻: 确认免费领取");
            }

            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日免费钻: 确认按钮不可用，取消弹窗");
        }

        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭延迟到达的奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"每日免费钻期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        _freeGemPurchaseSubmitPending = false;
        _freeGemPurchaseJustCompleted = false;

        if (state.Scene == GameSceneKind.PaymentShop)
        {
            if (!state.PaymentShopLoaded)
            {
                return AutomationAction.Wait("每日免费钻: 等待商店数据加载...");
            }

            var freeItems = state.SafePaymentFreeItems;
            for (int i = 0; i < freeItems.Count; i++)
            {
                var item = freeItems[i];
                if (!item.IsSafeClaimableFreeItem || _blockedFreeGemItemIds.Contains(item.PaymentMasterId))
                {
                    continue;
                }

                _activeFreeGemPaymentMasterId = item.PaymentMasterId;
                return new AutomationAction(
                    AutomationActionKind.ClickPaymentFreeItem,
                    TargetIndex: item.ItemIndex,
                    Description: $"每日免费钻: 领取免费礼包 #{item.ItemIndex}");
            }

            var subTabs = state.SafePaymentSubTabs;
            for (int i = 0; i < subTabs.Count; i++)
            {
                if (subTabs[i].IsSelected)
                {
                    _visitedFreeGemSubTabIndices.Add(subTabs[i].TabIndex);
                }
            }

            for (int i = 0; i < subTabs.Count; i++)
            {
                var tab = subTabs[i];
                if (!tab.IsActive ||
                    tab.IsSelected ||
                    !tab.IsClickable ||
                    !tab.HasPurchasableFreeItem ||
                    _visitedFreeGemSubTabIndices.Contains(tab.TabIndex))
                {
                    continue;
                }

                return new AutomationAction(
                    AutomationActionKind.ClickPaymentSubTab,
                    TargetIndex: tab.TabIndex,
                    Description: $"每日免费钻: 切换商店页签 #{tab.TabIndex}");
            }

            CompleteCurrentTask(
                _freeGemClaimedCount > 0 ? $"每日免费钻: 已领取 {_freeGemClaimedCount} 项" : "每日免费钻: 无可领取(已跳过)",
                state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.ShopTop)
        {
            return new AutomationAction(AutomationActionKind.ClickShopTopPaymentEntry, Description: "每日免费钻: 进入宝石购买商店");
        }

        if (state.HasHeaderAddGoldButton)
        {
            return new AutomationAction(AutomationActionKind.ClickHeaderAddGold, Description: "每日免费钻: 点击顶栏宝石入口");
        }

        if (state.Scene != GameSceneKind.Home)
        {
            return NavigateViaFooterOrHeaderBack(
                state,
                AutomationActionKind.ClickFooterHome,
                footerDescription: "每日免费钻: 切换回主页",
                backDescription: "每日免费钻: 点击返回以离开当前页",
                waitDescription: "每日免费钻: 等待导航栏...");
        }

        return AutomationAction.Wait("每日免费钻: 等待顶栏商店入口就绪...");
    }

    private AutomationAction StepUnionRequest(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.ClearReward)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount = 0;
            _unionSkipSubmitPending = false;
            _unionSweptSinceOpen = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "每日势力塔: 关闭扫荡奖励弹窗");
        }

        if (TryHandleEquipmentDisassemblyPopup(state, "每日势力塔", out AutomationAction disassemblyAction))
        {
            return disassemblyAction;
        }

        if (state.TopPopup == TopPopupKind.UnionRequestSkipConfirm)
        {
            if (_unionSweptSinceOpen)
            {
                _unionSkipSubmitPending = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日势力塔: 扫荡完成，关闭确认弹窗");
            }

            if (_unionSkipSubmitPending)
            {
                return AutomationAction.Wait("每日势力塔: 已提交扫荡，等待结算弹窗...");
            }

            if (state.TopPopupSkipMaxReady)
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupSkipMax, Description: "每日势力塔: 点击 MAX 拉满扫荡次数");
            }

            _unionSkipSubmitPending = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日势力塔: 确认扫荡");
        }

        if (state.TopPopup == TopPopupKind.UnionRequestDetail)
        {
            _unionSkipSubmitPending = false;
            if (_unionSweptSinceOpen)
            {
                _unionSweptSinceOpen = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日势力塔: 关闭详情返回列表");
            }

            if (state.TopPopupSkipButtonReady)
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupSkip, Description: "每日势力塔: 点击周回扫荡");
            }

            if (_activeUnionTowerIndex >= 0)
            {
                _skippedUnionTowers.Add(_activeUnionTowerIndex);
                _summaryNotes.Add($"势力塔[{_activeUnionTowerIndex}]: 不可扫荡(已跳过)");
            }

            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日势力塔: 不可扫荡，关闭详情");
        }

        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭延迟到达的礼物奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"每日势力塔期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        _unionSweptSinceOpen = false;
        _unionSkipSubmitPending = false;

        if (state.Scene == GameSceneKind.UnionRequest)
        {
            var towers = state.SafeUnionTowers;
            if (towers.Count == 0)
            {
                return AutomationAction.Wait("每日势力塔: 等待势力塔列表加载...");
            }

            for (int i = 0; i < towers.Count; i++)
            {
                var tower = towers[i];
                if (!tower.IsOpen || tower.RemainingCount <= 0 || _skippedUnionTowers.Contains(tower.Index))
                {
                    continue;
                }

                if (!tower.CanSkip)
                {
                    _skippedUnionTowers.Add(tower.Index);
                    _summaryNotes.Add($"势力塔 {tower.UnionKey}: 不可扫荡(已跳过)");
                    continue;
                }

                if (!tower.IsEntryButtonClickable)
                {
                    return AutomationAction.Wait($"每日势力塔: 等待 {tower.UnionKey} 入口按钮就绪...");
                }

                _activeUnionTowerIndex = tower.Index;
                return new AutomationAction(
                    AutomationActionKind.ClickUnionTowerChallenge,
                    TargetIndex: tower.Index,
                    Description: $"每日势力塔: 挑战 {tower.UnionKey} ({tower.RemainingCount}/{tower.MaxCount})");
            }

            CompleteCurrentTask("每日势力塔: 已全部扫荡完成", state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.QuestSelect)
        {
            if (state.QuestSelectUnionRemaining.HasValue && state.QuestSelectUnionRemaining.Value <= 0)
            {
                CompleteCurrentTask("每日势力塔: 今日次数为0(已跳过)", state);
                return DispatchCurrentPhase(state);
            }

            return new AutomationAction(AutomationActionKind.ClickQuestSelectUnionRequest, Description: "每日势力塔: 进入势力委托");
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterQuestSelect,
            footerDescription: "每日势力塔: 前往冒险入口",
            backDescription: "每日势力塔: 点击返回以离开当前页",
            waitDescription: "每日势力塔: 等待导航栏...");
    }

    private AutomationAction StepDisaster(GameScreenState state)
    {
        if (state.Scene == GameSceneKind.DisasterBattle)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount = 0;
            _disasterSkipSubmitPending = false;
            _expectingDisasterBattleConfirm = false;
            _disasterBattleTransitionPending = false;
            StatusMessage = "每日灾厄: 战斗中，等待完成...";
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.Scene == GameSceneKind.DisasterResult)
        {
            _disasterSkipSubmitPending = false;
            _expectingDisasterBattleConfirm = false;
            _disasterBattleTransitionPending = false;
            return new AutomationAction(AutomationActionKind.ClickDisasterResultNext, Description: "每日灾厄: 战斗结算，点击下一步");
        }

        if (state.TopPopup == TopPopupKind.SkipReward)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount = 0;
            _disasterSkipSubmitPending = false;
            _disasterSweptSinceOpen = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "每日灾厄: 关闭扫荡奖励弹窗");
        }

        if (TryHandleEquipmentDisassemblyPopup(state, "每日灾厄", out AutomationAction disassemblyAction))
        {
            return disassemblyAction;
        }

        if (state.TopPopup == TopPopupKind.SimpleSkipConfirm)
        {
            if (_disasterSweptSinceOpen)
            {
                _disasterSkipSubmitPending = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日灾厄: 扫荡完成，关闭确认弹窗");
            }

            if (_disasterSkipSubmitPending)
            {
                return AutomationAction.Wait("每日灾厄: 已提交扫荡，等待结算弹窗...");
            }

            _disasterSkipSubmitPending = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日灾厄: 确认扫荡");
        }

        if (state.TopPopup == TopPopupKind.ConfirmNoteButton2)
        {
            if (_expectingDisasterBattleConfirm)
            {
                _disasterBattleTransitionPending = true;
                return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日灾厄: 确认出击提示");
            }

            Halt("出现非预期的二次确认弹窗(ConfirmNoteButton2)，已安全暂停");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.TopPopup == TopPopupKind.DisasterDetail)
        {
            _disasterSkipSubmitPending = false;
            if (_disasterBattleTransitionPending)
            {
                StatusMessage = "每日灾厄: 正在进入战斗...";
                return AutomationAction.Wait(StatusMessage);
            }

            if (state.TopPopupDisasterIsSpecialBoss)
            {
                if (_activeDisasterSlotIndex >= 0)
                {
                    _blockedDisasterSlots.Add(_activeDisasterSlotIndex);
                }

                _summaryNotes.Add("每日灾厄: 检测到特殊大灾厄弹窗，已主动取消避让");
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日灾厄: 避让大灾厄，取消弹窗");
            }

            if (_disasterSweptSinceOpen)
            {
                _disasterSweptSinceOpen = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日灾厄: 关闭详情返回灾厄列表");
            }

            if (state.TopPopupSkipButtonReady)
            {
                _expectingDisasterBattleConfirm = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupSkip, Description: "每日灾厄: 点击扫荡");
            }

            if (state.TopPopupHasConfirmButton)
            {
                _expectingDisasterBattleConfirm = true;
                return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "每日灾厄: 未解锁扫荡，点击出击首打");
            }

            _disasterExhausted = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "每日灾厄: 无法出击或扫荡，关闭弹窗");
        }

        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭延迟到达的礼物奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"每日灾厄期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        _disasterSweptSinceOpen = false;
        _disasterSkipSubmitPending = false;
        _expectingDisasterBattleConfirm = false;
        _disasterBattleTransitionPending = false;

        if (_disasterExhausted)
        {
            CompleteCurrentTask("每日灾厄: 迎击次数已耗尽", state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.DisasterTop)
        {
            if (state.DisasterTopHasPlayingAnimation)
            {
                StatusMessage = "每日灾厄: 等待灾厄出现演出...";
                return AutomationAction.Wait(StatusMessage);
            }

            var slots = state.SafeDisasterSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (!slot.IsSafeNormalDisaster || _blockedDisasterSlots.Contains(slot.SlotIndex))
                {
                    continue;
                }

                _activeDisasterSlotIndex = slot.SlotIndex;
                return new AutomationAction(
                    AutomationActionKind.ClickDisasterSlot,
                    TargetIndex: slot.SlotIndex,
                    Description: $"每日灾厄: 打开常规小灾厄槽位 #{slot.SlotIndex}");
            }

            CompleteCurrentTask("每日灾厄: 常规小灾厄已清理完毕(大灾厄已避让)", state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.QuestSelect)
        {
            if (state.QuestSelectDisasterRemaining.HasValue && state.QuestSelectDisasterRemaining.Value <= 0)
            {
                CompleteCurrentTask("每日灾厄: 今日迎击数为0(已跳过)", state);
                return DispatchCurrentPhase(state);
            }

            return new AutomationAction(AutomationActionKind.ClickQuestSelectDisaster, Description: "每日灾厄: 进入灾厄战");
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterQuestSelect,
            footerDescription: "每日灾厄: 前往冒险入口",
            backDescription: "每日灾厄: 点击返回离开当前页",
            waitDescription: "每日灾厄: 等待导航栏...");
    }

    private AutomationAction StepEncounterQuest(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.UsePurchasePoint)
        {
            if (!_encounterExhausted)
            {
                _summaryNotes.Add("探索遭遇: 检测到付费恢复次数弹窗，已主动取消避让");
            }

            _encounterExhausted = true;
            _encounterSkipSubmitPending = false;
            _encounterBattleTransitionPending = false;
            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "探索遭遇: 禁止花钻恢复次数，取消弹窗");
        }

        if (state.Scene == GameSceneKind.ExplorationBattle)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount = 0;
            _encounterSkipSubmitPending = false;
            _encounterBattleTransitionPending = false;
            _encounterResultCounted = false;

            if (state.TopPopup != TopPopupKind.None)
            {
                Halt($"探索遭遇战斗期间出现意外弹窗: {state.TopPopup}");
                return AutomationAction.Wait(StatusMessage);
            }

            StatusMessage = "探索遭遇: 战斗中，等待自动战斗结束...";
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.Scene == GameSceneKind.ExplorationResult)
        {
            _encounterSkipSubmitPending = false;
            _encounterBattleTransitionPending = false;

            if (state.TopPopup is TopPopupKind.ClearReward
                or TopPopupKind.PlayerLvUp
                or TopPopupKind.SimpleReward
                or TopPopupKind.ExplorationInfoNotice
                or TopPopupKind.EncounterNoticeText)
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "探索遭遇: 关闭结算提示弹窗");
            }

            if (state.TopPopup != TopPopupKind.None)
            {
                Halt($"探索遭遇结算期间出现意外弹窗: {state.TopPopup}");
                return AutomationAction.Wait(StatusMessage);
            }

            if (state.ExplorationResult == null ||
                !state.ExplorationResult.IsLoaded ||
                state.ExplorationResult.Outcome == BattleOutcomeKind.Unknown)
            {
                return AutomationAction.Wait("探索遭遇: 等待战斗结算加载...");
            }

            if (state.ExplorationResult.Outcome == BattleOutcomeKind.Lose)
            {
                Halt("探索遭遇: 出击战斗失败，已中止流程");
                return AutomationAction.Wait(StatusMessage);
            }

            if (state.ExplorationResult.Outcome == BattleOutcomeKind.Win)
            {
                if (state.ExplorationResult.IsNextButtonClickable)
                {
                    if (!_encounterResultCounted)
                    {
                        _encounterResultCounted = true;
                        _encounterCompletedCount++;
                    }

                    return new AutomationAction(AutomationActionKind.ClickExplorationResultNext, Description: "探索遭遇: 战斗胜利，点击下一步");
                }

                return AutomationAction.Wait("探索遭遇: 等待结算演出完成...");
            }
        }

        if (state.TopPopup == TopPopupKind.SkipReward)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount = 0;
            _encounterSkipSubmitPending = false;
            if (!_encounterSweptSinceOpen)
            {
                _encounterSweptSinceOpen = true;
                _encounterCompletedCount++;
            }

            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "探索遭遇: 关闭扫荡奖励弹窗");
        }

        if (TryHandleEquipmentDisassemblyPopup(state, "探索遭遇", out AutomationAction disassemblyAction))
        {
            return disassemblyAction;
        }

        if (state.TopPopup == TopPopupKind.SimpleSkipConfirm)
        {
            if (_encounterSweptSinceOpen)
            {
                _encounterSkipSubmitPending = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "探索遭遇: 扫荡完成，关闭确认弹窗");
            }

            if (_encounterSkipSubmitPending)
            {
                return AutomationAction.Wait("探索遭遇: 已提交扫荡，等待结算弹窗...");
            }

            _encounterSkipSubmitPending = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "探索遭遇: 确认扫荡");
        }

        if (state.TopPopup == TopPopupKind.ExplorationQuestDetail)
        {
            _encounterSkipSubmitPending = false;
            if (_encounterBattleTransitionPending)
            {
                StatusMessage = "探索遭遇: 正在进入战斗...";
                return AutomationAction.Wait(StatusMessage);
            }

            if (_encounterSweptSinceOpen)
            {
                _encounterSweptSinceOpen = false;
                return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "探索遭遇: 关闭详情返回遭遇列表");
            }

            if (state.TopPopupSkipButtonReady)
            {
                return new AutomationAction(AutomationActionKind.ClickTopPopupSkip, Description: "探索遭遇: 点击扫荡");
            }

            if (state.TopPopupHasConfirmButton)
            {
                _encounterBattleTransitionPending = true;
                return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "探索遭遇: 不可扫荡，点击出击");
            }

            _encounterExhausted = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "探索遭遇: 无法出击或扫荡，关闭弹窗");
        }

        if (state.TopPopup is TopPopupKind.ExplorationInfoNotice
            or TopPopupKind.EncounterNoticeText
            or TopPopupKind.ClearReward
            or TopPopupKind.PlayerLvUp
            or TopPopupKind.SimpleReward)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "探索遭遇: 关闭提示/奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"探索遭遇期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        _encounterSweptSinceOpen = false;
        _encounterSkipSubmitPending = false;
        _encounterBattleTransitionPending = false;
        _encounterResultCounted = false;

        if (_encounterExhausted)
        {
            CompleteCurrentTask(
                _encounterCompletedCount > 0
                    ? $"探索遭遇: 已结束(完成{_encounterCompletedCount}次)"
                    : "探索遭遇: 挑战次数不足(已跳过)",
                state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.IdleExplorationEncounterList)
        {
            if (state.EncounterQuestList == null || !state.EncounterQuestList.IsLoaded)
            {
                return AutomationAction.Wait("探索遭遇: 等待遭遇关卡列表加载...");
            }

            if (state.EncounterQuestList.RemainingChallengeCount <= 0)
            {
                CompleteCurrentTask(
                    _encounterCompletedCount > 0
                        ? $"探索遭遇: 已完成{_encounterCompletedCount}次(次数已耗尽)"
                        : "探索遭遇: 今日挑战次数为0(已跳过)",
                    state);
                return DispatchCurrentPhase(state);
            }

            EncounterQuestItemState? best = EncounterQuestSelector.SelectBestCandidate(state.EncounterQuestList.Quests);
            if (best == null)
            {
                CompleteCurrentTask(
                    _encounterCompletedCount > 0
                        ? $"探索遭遇: 已完成{_encounterCompletedCount}次(无可用关卡)"
                        : "探索遭遇: 当前无可用遭遇关卡(已跳过)",
                    state);
                return DispatchCurrentPhase(state);
            }

            if (!best.IsChallengeButtonClickable)
            {
                return new AutomationAction(
                    AutomationActionKind.ScrollEncounterQuestIntoView,
                    TargetIndex: best.Index,
                    Description: $"探索遭遇: 滚动定位关卡 #{best.Index}");
            }

            return new AutomationAction(
                AutomationActionKind.ClickEncounterQuestChallenge,
                TargetIndex: best.Index,
                Description: $"探索遭遇: 挑战关卡 #{best.Index}");
        }

        if (state.Scene == GameSceneKind.IdleExplorationTop)
        {
            if (state.IdleExplorationTop == null || !state.IdleExplorationTop.IsLoaded)
            {
                return AutomationAction.Wait("探索遭遇: 等待探索界面加载...");
            }

            if (state.IdleExplorationTop.RemainingChallengeCount.HasValue &&
                state.IdleExplorationTop.RemainingChallengeCount.Value <= 0)
            {
                CompleteCurrentTask(
                    _encounterCompletedCount > 0
                        ? $"探索遭遇: 已完成{_encounterCompletedCount}次(次数已耗尽)"
                        : "探索遭遇: 今日挑战次数为0(已跳过)",
                    state);
                return DispatchCurrentPhase(state);
            }

            if (state.IdleExplorationTop.EncounterCount <= 0)
            {
                CompleteCurrentTask(
                    _encounterCompletedCount > 0
                        ? $"探索遭遇: 已完成{_encounterCompletedCount}次(关卡已清空)"
                        : "探索遭遇: 当前无遭遇关卡(已跳过)",
                    state);
                return DispatchCurrentPhase(state);
            }

            if (state.IdleExplorationTop.IsEncounterListButtonClickable)
            {
                return new AutomationAction(AutomationActionKind.ClickIdleExplorationEncounterEntry, Description: "探索遭遇: 打开遭遇关卡列表");
            }

            return AutomationAction.Wait("探索遭遇: 等待遭遇列表入口就绪...");
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterExploration,
            footerDescription: "探索遭遇: 前往探索队",
            backDescription: "探索遭遇: 点击返回离开当前页",
            waitDescription: "探索遭遇: 等待导航栏...");
    }

    private AutomationAction StepMission(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.ItemReceived)
        {
            _missionReceiveSubmitPending = false;
            _missionClaimedAny = true;
            _missionPostReceiveSettleRemaining = 0.8f;
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "任务奖励: 确认领取道具");
        }

        if (state.TopPopup == TopPopupKind.PlayerLvUp)
        {
            _missionPostReceiveSettleRemaining = 0f;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "任务奖励: 关闭玩家升级弹窗");
        }

        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭延迟到达的奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"任务奖励期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        if (state.Scene == GameSceneKind.HomeMission)
        {
            if (_missionReceiveSubmitPending)
            {
                return AutomationAction.Wait("任务奖励: 已提交一键领取，等待结果...");
            }

            if (state.HomeMission == null || !state.HomeMission.IsLoaded)
            {
                return AutomationAction.Wait("任务奖励: 等待任务列表加载...");
            }

            if (_missionClaimAttempts > 0 &&
                state.HomeMission.UnreceivedCount >= _missionUnreceivedBeforeSubmit &&
                _missionUnreceivedBeforeSubmit > 0)
            {
                _missionExhausted = true;
            }

            if (!_missionExhausted &&
                _missionClaimAttempts < 3 &&
                state.HomeMission.UnreceivedCount > 0 &&
                state.HomeMission.IsBulkReceiveClickable)
            {
                _missionUnreceivedBeforeSubmit = state.HomeMission.UnreceivedCount;
                _missionClaimAttempts++;
                _missionReceiveSubmitPending = true;
                _missionPostReceiveSettleRemaining = 0f;
                return new AutomationAction(AutomationActionKind.ClickMissionBulkReceive, Description: "任务奖励: 点击一键领取");
            }

            if (_missionPostReceiveSettleRemaining > 0f)
            {
                return AutomationAction.Wait("任务奖励: 等待升级结算弹窗...");
            }

            CompleteCurrentTask(_missionClaimedAny ? "任务奖励: 已一键领取" : "任务奖励: 无可领取(已跳过)", state);
            return DispatchCurrentPhase(state);
        }

        _missionReceiveSubmitPending = false;

        if (state.Scene == GameSceneKind.Home)
        {
            if (state.HomeHasClearMission == false)
            {
                CompleteCurrentTask("任务奖励: 无红点(已跳过)", state);
                return DispatchCurrentPhase(state);
            }

            if (state.HomeMissionButtonClickable)
            {
                return new AutomationAction(AutomationActionKind.ClickHomeMissionButton, Description: "任务奖励: 进入任务界面");
            }

            return AutomationAction.Wait("任务奖励: 等待主页任务按钮就绪...");
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterHome,
            footerDescription: "任务奖励: 切换回主页",
            backDescription: "任务奖励: 点击返回离开当前页",
            waitDescription: "任务奖励: 等待导航栏...");
    }

    private AutomationAction StepPresentBox(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.ItemReceived)
        {
            _presentReceiveSubmitPending = false;
            _presentClaimedAny = true;
            _presentJustReceived = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupConfirm, Description: "邮箱奖励: 确认领取结果");
        }

        if (state.TopPopup == TopPopupKind.PresentBoxSingleNote)
        {
            _presentReceiveSubmitPending = false;
            if (_activePresentTabIndex >= 0)
            {
                _exhaustedPresentTabs.Add(_activePresentTabIndex);
            }

            _summaryNotes.Add("邮箱奖励: 部分道具因上限无法领取(已跳过)");
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "邮箱奖励: 关闭无法领取提示");
        }

        if (state.TopPopup == TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "邮箱奖励: 关闭玩家升级弹窗");
        }

        if (state.TopPopup == TopPopupKind.PresentBox)
        {
            if (_presentReceiveSubmitPending)
            {
                return AutomationAction.Wait("邮箱奖励: 已提交一键领取，等待结果...");
            }

            if (state.PresentBox == null)
            {
                return AutomationAction.Wait("邮箱奖励: 等待邮箱状态加载...");
            }

            if (_presentJustReceived)
            {
                _presentJustReceived = false;
                if (_activePresentTabIndex >= 0 &&
                    _presentCountBeforeSubmit >= 0 &&
                    state.PresentBox.DisplayedUnclaimedCount >= _presentCountBeforeSubmit)
                {
                    _exhaustedPresentTabs.Add(_activePresentTabIndex);
                }
            }

            for (int tabIdx = 0; tabIdx <= 1; tabIdx++)
            {
                if (_exhaustedPresentTabs.Contains(tabIdx))
                {
                    continue;
                }

                if (state.PresentBox.CurrentTabIndex != tabIdx)
                {
                    bool tabClickable = tabIdx == 0
                        ? state.PresentBox.DeadlineTabClickable
                        : state.PresentBox.NonDeadlineTabClickable;
                    if (tabClickable)
                    {
                        string tabLabel = tabIdx == 0 ? "有期限" : "无期限";
                        return new AutomationAction(
                            AutomationActionKind.ClickPresentBoxTab,
                            TargetIndex: tabIdx,
                            Description: $"邮箱奖励: 切换至{tabLabel}页签");
                    }

                    return AutomationAction.Wait("邮箱奖励: 等待页签可点击...");
                }

                if (state.PresentBox.IsEmpty ||
                    !state.PresentBox.IsBatchReceiveClickable ||
                    GetPresentTabAttempts(tabIdx) >= 5)
                {
                    _exhaustedPresentTabs.Add(tabIdx);
                    continue;
                }

                _activePresentTabIndex = tabIdx;
                _presentCountBeforeSubmit = state.PresentBox.DisplayedUnclaimedCount;
                IncrementPresentTabAttempts(tabIdx);
                _presentReceiveSubmitPending = true;
                string currentLabel = tabIdx == 0 ? "有期限" : "无期限";
                return new AutomationAction(
                    AutomationActionKind.ClickPresentBoxBatchReceive,
                    TargetIndex: tabIdx,
                    Description: $"邮箱奖励: 一键领取{currentLabel}奖励");
            }

            _presentBoxDoneClosing = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: "邮箱奖励: 领取完成，关闭邮箱");
        }

        if (state.TopPopup is TopPopupKind.SimpleReward or TopPopupKind.PlayerLvUp)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "关闭延迟到达的奖励弹窗");
        }

        if (state.TopPopup != TopPopupKind.None)
        {
            Halt($"邮箱奖励期间出现意外弹窗: {state.TopPopup}");
            return AutomationAction.Wait(StatusMessage);
        }

        _presentReceiveSubmitPending = false;

        if (_presentBoxDoneClosing)
        {
            _presentBoxDoneClosing = false;
            CompleteCurrentTask(
                _presentClaimedAny ? "邮箱奖励: 已一键领取(有期限+无期限)" : "邮箱奖励: 无可领取(已跳过)",
                state);
            return DispatchCurrentPhase(state);
        }

        if (state.Scene == GameSceneKind.Home)
        {
            if (state.HomePresentCount.HasValue && state.HomePresentCount.Value <= 0)
            {
                CompleteCurrentTask("邮箱奖励: 数量为0(已跳过)", state);
                return DispatchCurrentPhase(state);
            }

            if (state.HomePresentBoxButtonClickable)
            {
                return new AutomationAction(AutomationActionKind.ClickHomePresentBoxButton, Description: "邮箱奖励: 打开礼物箱");
            }

            return AutomationAction.Wait("邮箱奖励: 等待礼物箱按钮就绪...");
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterHome,
            footerDescription: "邮箱奖励: 切换回主页",
            backDescription: "邮箱奖励: 点击返回离开当前页",
            waitDescription: "邮箱奖励: 等待导航栏...");
    }

    private int GetPresentTabAttempts(int tabIndex) => tabIndex switch
    {
        0 => _presentTab0Attempts,
        1 => _presentTab1Attempts,
        _ => 0
    };

    private void IncrementPresentTabAttempts(int tabIndex)
    {
        if (tabIndex == 0)
        {
            _presentTab0Attempts++;
        }
        else if (tabIndex == 1)
        {
            _presentTab1Attempts++;
        }
    }

    private void DecrementPresentTabAttempts(int tabIndex)
    {
        if (tabIndex == 0 && _presentTab0Attempts > 0)
        {
            _presentTab0Attempts--;
        }
        else if (tabIndex == 1 && _presentTab1Attempts > 0)
        {
            _presentTab1Attempts--;
        }
    }

    private static AutomationAction NavigateViaFooterOrHeaderBack(
        GameScreenState state,
        AutomationActionKind footerAction,
        string footerDescription,
        string backDescription,
        string waitDescription)
    {
        if (footerAction == AutomationActionKind.ClickFooterHome &&
            state.Scene == GameSceneKind.HomeMission &&
            state.HasGlobalBackButton)
        {
            return new AutomationAction(AutomationActionKind.ClickHeaderBack, Description: backDescription);
        }

        if (state.HasGlobalFooter)
        {
            return new AutomationAction(footerAction, Description: footerDescription);
        }

        if (state.HasGlobalBackButton)
        {
            return new AutomationAction(AutomationActionKind.ClickHeaderBack, Description: backDescription);
        }

        return AutomationAction.Wait(waitDescription);
    }

    private void CompleteCurrentTask(string note, GameScreenState state)
    {
        if (_currentTask.HasValue)
        {
            _completedTasks.Add(_currentTask.Value);
        }

        _summaryNotes.Add(note);
        _homeGiftPriorTriggeredCount = 0;
        _disassemblyCycleActive = false;
        _disassemblyRetryCount = 0;
        _stuckTimer = 0f;
        _sameActionStreak = 0;
        _lastFingerprint = null;

        if (_pendingTasks.Count > 0)
        {
            _currentTask = _pendingTasks.Dequeue();
            StatusMessage = $"切换下一任务: {FormatTaskName(_currentTask.Value)}";
        }
        else
        {
            _currentTask = null;
            _returningHomeAtEnd = true;
            StatusMessage = state.Scene == GameSceneKind.Home
                ? $"{GetFlowDonePrefix()}已完成"
                : $"{GetFlowReturnPrefix()}，正在返回主页";
        }
    }

    private bool TryHandleEquipmentDisassemblyPopup(
        GameScreenState state,
        string taskLabel,
        out AutomationAction action)
    {
        if (state.TopPopup == TopPopupKind.EquipmentMileageLevelUp)
        {
            action = state.TopPopupCloseButtonClickable
                ? new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: $"{taskLabel}: 关闭装备里程碑升级弹窗")
                : AutomationAction.Wait($"{taskLabel}: 等待装备里程碑升级弹窗就绪...");
            return true;
        }

        if (state.TopPopup is TopPopupKind.EquipmentDisassemblyResult or TopPopupKind.EquipmentDisassemblyConfirm)
        {
            if (_disassemblyRetryCount >= 1 && !_disassemblyCycleActive)
            {
                Halt($"{taskLabel}: 装备分解弹窗再次出现，已安全中止任务");
                action = AutomationAction.Wait(StatusMessage);
                return true;
            }

            _disassemblyCycleActive = true;
            _encounterBattleTransitionPending = false;
            _encounterSkipSubmitPending = false;
            _disasterBattleTransitionPending = false;
            _disasterSkipSubmitPending = false;
            _expectingDisasterBattleConfirm = false;
            _unionSkipSubmitPending = false;

            if (state.TopPopup == TopPopupKind.EquipmentDisassemblyConfirm)
            {
                action = state.TopPopupHasCancelButton
                    ? new AutomationAction(AutomationActionKind.ClickTopPopupCancel, Description: $"{taskLabel}: 取消装备上限/分解确认弹窗")
                    : AutomationAction.Wait($"{taskLabel}: 等待装备确认弹窗取消按钮就绪...");
                return true;
            }

            action = state.TopPopupCloseButtonClickable
                ? new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: $"{taskLabel}: 关闭装备分解结果弹窗")
                : AutomationAction.Wait($"{taskLabel}: 等待装备分解结算动画完成...");
            return true;
        }

        if (_disassemblyCycleActive)
        {
            _disassemblyCycleActive = false;
            _disassemblyRetryCount++;
        }

        action = default!;
        return false;
    }

    private void Halt(string reason)
    {
        SaveDailyCheckpointIfApplicable(AutomationRunStatus.Halted, reason);
        Status = AutomationRunStatus.Halted;
        StatusMessage = reason;
    }

    private void SaveDailyCheckpointIfApplicable(AutomationRunStatus interruptedStatus, string reason)
    {
        if (Status != AutomationRunStatus.Running ||
            _currentFlow != TaskFlowKind.DailyRoutine ||
            (!_currentTask.HasValue && _pendingTasks.Count == 0 && !_returningHomeAtEnd))
        {
            return;
        }

        _dailyCheckpoint = CaptureDailyCheckpoint(interruptedStatus, reason);
        _checkpointHomeGiftTriggeredCount = _homeGiftPriorTriggeredCount + _triggeredHomeGifts.Count;
        _checkpointFreeGemClaimedCount = _freeGemClaimedCount;
        _checkpointEncounterCompletedCount = _encounterCompletedCount;
    }

    private DailyRoutineCheckpoint CaptureDailyCheckpoint(AutomationRunStatus interruptedStatus, string reason)
    {
        var remaining = new List<TaskKind>(_pendingTasks.Count + (_currentTask.HasValue ? 1 : 0));
        if (_currentTask.HasValue)
        {
            remaining.Add(_currentTask.Value);
        }

        foreach (TaskKind task in _pendingTasks)
        {
            remaining.Add(task);
        }

        return new DailyRoutineCheckpoint(
            Flow: TaskFlowKind.DailyRoutine,
            CurrentTask: _currentTask,
            ReturningHomeAtEnd: _returningHomeAtEnd,
            RemainingTasks: remaining,
            CompletedTasks: new List<TaskKind>(_completedTasks),
            SummaryNotes: new List<string>(_summaryNotes),
            InterruptedStatus: interruptedStatus,
            Reason: reason,
            InterruptedAtUtc: _utcNow());
    }

    private void ClearDailyCheckpoint()
    {
        _dailyCheckpoint = null;
        _checkpointHomeGiftTriggeredCount = 0;
        _checkpointFreeGemClaimedCount = 0;
        _checkpointEncounterCompletedCount = 0;
    }

    private void ResetRuntimeState()
    {
        _pendingTasks.Clear();
        _completedTasks.Clear();
        _summaryNotes.Clear();
        _triggeredHomeGifts.Clear();
        _skippedUnionTowers.Clear();
        _blockedDisasterSlots.Clear();
        _blockedFreeGemItemIds.Clear();
        _visitedFreeGemSubTabIndices.Clear();
        _exhaustedPresentTabs.Clear();

        _currentFlow = null;
        _currentTask = null;
        _returningHomeAtEnd = false;
        _cooldownRemaining = 0f;
        _stuckTimer = 0f;
        _lastFingerprint = null;
        _lastActionKind = AutomationActionKind.None;
        _lastActionIndex = -1;
        _lastActionCharacterId = 0;
        _lastActionVisitorId = 0;
        _lastActionIsFixedCharacter = false;
        _sameActionStreak = 0;

        _idleRewardsClaimed = false;
        _homeGiftPriorTriggeredCount = 0;
        _waitingForHomeGiftPopup = false;
        _homeGiftWaitTimer = 0f;
        _freeGemPurchaseSubmitPending = false;
        _freeGemPurchaseJustCompleted = false;
        _activeFreeGemPaymentMasterId = 0;
        _freeGemClaimedCount = 0;
        _unionSweptSinceOpen = false;
        _unionSkipSubmitPending = false;
        _activeUnionTowerIndex = -1;
        _disasterSweptSinceOpen = false;
        _disasterSkipSubmitPending = false;
        _expectingDisasterBattleConfirm = false;
        _disasterBattleTransitionPending = false;
        _disasterExhausted = false;
        _activeDisasterSlotIndex = -1;
        _encounterSweptSinceOpen = false;
        _encounterSkipSubmitPending = false;
        _encounterBattleTransitionPending = false;
        _encounterResultCounted = false;
        _encounterExhausted = false;
        _encounterCompletedCount = 0;
        _disassemblyCycleActive = false;
        _disassemblyRetryCount = 0;
        _missionReceiveSubmitPending = false;
        _missionClaimedAny = false;
        _missionExhausted = false;
        _missionClaimAttempts = 0;
        _missionUnreceivedBeforeSubmit = 0;
        _missionPostReceiveSettleRemaining = 0f;
        _presentReceiveSubmitPending = false;
        _presentJustReceived = false;
        _presentBoxDoneClosing = false;
        _presentClaimedAny = false;
        _activePresentTabIndex = -1;
        _presentCountBeforeSubmit = -1;
        _presentTab0Attempts = 0;
        _presentTab1Attempts = 0;
    }

    private string ComputeFingerprint(GameScreenState state)
    {
        int safeHomeGiftCount = 0;
        var gifts = state.SafeHomeGiftCandidates;
        for (int i = 0; i < gifts.Count; i++)
        {
            var g = gifts[i];
            if (g.IsSafeDailyGift && !_triggeredHomeGifts.Contains((g.IsFixedCharacter, g.CharacterId, g.VisitorId)))
            {
                safeHomeGiftCount++;
            }
        }

        int unionRemainingSum = 0;
        int unionReadyCount = 0;
        var towers = state.SafeUnionTowers;
        for (int i = 0; i < towers.Count; i++)
        {
            if (towers[i].IsOpen && towers[i].RemainingCount > 0)
            {
                unionRemainingSum += towers[i].RemainingCount;
                if (towers[i].CanSkip && towers[i].IsEntryButtonClickable && !_skippedUnionTowers.Contains(towers[i].Index))
                {
                    unionReadyCount++;
                }
            }
        }

        int safeDisasterSlotCount = 0;
        var slots = state.SafeDisasterSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].IsSafeNormalDisaster && !_blockedDisasterSlots.Contains(slots[i].SlotIndex))
            {
                safeDisasterSlotCount++;
            }
        }

        int safeFreeGemItemCount = 0;
        var freeItems = state.SafePaymentFreeItems;
        for (int i = 0; i < freeItems.Count; i++)
        {
            var item = freeItems[i];
            if (item.IsSafeClaimableFreeItem && !_blockedFreeGemItemIds.Contains(item.PaymentMasterId))
            {
                safeFreeGemItemCount++;
            }
        }

        int selectedSubTabIndex = -1;
        int unvisitedFreeSubTabCount = 0;
        var subTabs = state.SafePaymentSubTabs;
        for (int i = 0; i < subTabs.Count; i++)
        {
            var tab = subTabs[i];
            if (tab.IsSelected)
            {
                selectedSubTabIndex = tab.TabIndex;
            }

            if (tab.IsActive &&
                !tab.IsSelected &&
                tab.IsClickable &&
                tab.HasPurchasableFreeItem &&
                !_visitedFreeGemSubTabIndices.Contains(tab.TabIndex))
            {
                unvisitedFreeSubTabCount++;
            }
        }

        EncounterQuestItemState? bestEncounter = EncounterQuestSelector.SelectBestCandidate(state.EncounterQuestList?.Quests);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{_currentFlow}|{_currentTask}|{_returningHomeAtEnd}|{state.Scene}|{state.HasGlobalFooter}|{state.HasGlobalBackButton}|{state.HasHeaderAddGoldButton}|{state.TopPopup}|{state.TopPopupTypeName}|{state.TopPopupIsClosing}|{state.TopPopupHasConfirmButton}|{state.TopPopupHasCancelButton}|{state.TopPopupCloseButtonClickable}|{state.TopPopupDisasterIsSpecialBoss}|{state.TopPopupPaymentIsSafeFree}|{state.IdleRewardsBox}|{safeHomeGiftCount}|{state.HomeHasClearMission}|{state.HomePresentCount}|{state.HomeMissionButtonClickable}|{state.HomePresentBoxButtonClickable}|{state.QuestSelectUnionRemaining}|{state.QuestSelectDisasterRemaining}|{towers.Count}|{unionRemainingSum}|{unionReadyCount}|{safeDisasterSlotCount}|{state.PaymentShopLoaded}|{state.PaymentShopCurrentSubCategory}|{selectedSubTabIndex}|{safeFreeGemItemCount}|{unvisitedFreeSubTabCount}|{_freeGemClaimedCount}|{_freeGemPurchaseSubmitPending}|{_freeGemPurchaseJustCompleted}|{state.HomeMission?.IsLoaded}|{state.HomeMission?.UnreceivedCount}|{state.HomeMission?.IsBulkReceiveClickable}|{_missionReceiveSubmitPending}|{_missionClaimedAny}|{_missionExhausted}|{_missionPostReceiveSettleRemaining > 0f}|{state.PresentBox?.CurrentTabIndex}|{state.PresentBox?.IsBatchReceiveClickable}|{state.PresentBox?.IsEmpty}|{state.PresentBox?.DisplayedUnclaimedCount}|{state.PresentBox?.DeadlineTabClickable}|{state.PresentBox?.NonDeadlineTabClickable}|{_presentReceiveSubmitPending}|{_presentBoxDoneClosing}|{_presentClaimedAny}|{_exhaustedPresentTabs.Count}|{state.TopPopupSkipButtonReady}|{state.TopPopupSkipMaxReady}|{state.IsInputBlocked}|{state.DisasterTopHasPlayingAnimation}|{_unionSweptSinceOpen}|{_unionSkipSubmitPending}|{_disasterSweptSinceOpen}|{_disasterSkipSubmitPending}|{_disasterBattleTransitionPending}|{state.IdleExplorationTop?.IsLoaded}|{state.IdleExplorationTop?.EncounterCount}|{state.IdleExplorationTop?.RemainingChallengeCount}|{state.IdleExplorationTop?.IsEncounterListButtonClickable}|{state.EncounterQuestList?.IsLoaded}|{state.EncounterQuestList?.RemainingChallengeCount}|{state.EncounterQuestList?.Quests.Count}|{bestEncounter?.Index}|{bestEncounter?.TEncounterQuestId}|{bestEncounter?.IsChallengeButtonClickable}|{state.ExplorationResult?.IsLoaded}|{state.ExplorationResult?.Outcome}|{state.ExplorationResult?.IsNextButtonClickable}|{_encounterSweptSinceOpen}|{_encounterSkipSubmitPending}|{_encounterBattleTransitionPending}|{_encounterResultCounted}|{_encounterCompletedCount}|{_encounterExhausted}|{_disassemblyCycleActive}|{_disassemblyRetryCount}");
    }

    private static bool IsRewardPopup(TopPopupKind kind) =>
        kind is TopPopupKind.SimpleReward
            or TopPopupKind.IdleReward
            or TopPopupKind.ClearReward
            or TopPopupKind.SkipReward
            or TopPopupKind.PlayerLvUp;

    private string GetFlowDonePrefix() =>
        _currentFlow == TaskFlowKind.RewardClaim ? "奖励领取" : "日常清理";

    private string GetFlowReturnPrefix() =>
        _currentFlow == TaskFlowKind.RewardClaim ? "奖励领取完成" : "日常完成";

    public static string FormatFlowName(TaskFlowKind flow) => flow switch
    {
        TaskFlowKind.DailyRoutine => "做日常",
        TaskFlowKind.RewardClaim => "领奖励",
        _ => flow.ToString()
    };

    public static string FormatTaskName(TaskKind kind) => kind switch
    {
        TaskKind.IdleRewards => "挂机收益",
        TaskKind.HomeGifts => "主页礼物",
        TaskKind.FreeGems => "每日免费钻",
        TaskKind.UnionRequest => "每日势力塔",
        TaskKind.Disaster => "每日灾厄",
        TaskKind.EncounterQuest => "探索遭遇",
        TaskKind.Mission => "任务奖励",
        TaskKind.PresentBox => "邮箱奖励",
        _ => kind.ToString()
    };
}
