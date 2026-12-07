using System;
using System.Collections.Generic;
using System.Globalization;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public sealed class DailyRoutineCoordinator
{
    private const float HomeGiftPopupWaitSeconds = 4.0f;

    private readonly Queue<TaskKind> _pendingTasks = new();
    private readonly List<TaskKind> _completedTasks = new();
    private readonly List<string> _summaryNotes = new();
    private readonly HashSet<(bool IsFixed, long CharacterId, long VisitorId)> _triggeredHomeGifts = new();
    private readonly HashSet<int> _skippedUnionTowers = new();
    private readonly HashSet<int> _blockedDisasterSlots = new();

    private RunOptions _options = new();
    private TaskKind? _currentTask;
    private bool _returningHomeAtEnd;

    private float _cooldownRemaining;
    private float _stuckTimer;
    private string? _lastFingerprint;
    private AutomationActionKind _lastActionKind;
    private int _lastActionIndex;
    private long _lastActionCharacterId;
    private int _sameActionStreak;

    // Task-local state
    private bool _idleRewardsClaimed;
    private bool _waitingForHomeGiftPopup;
    private float _homeGiftWaitTimer;
    private bool _unionSweptSinceOpen;
    private bool _unionSkipSubmitPending;
    private int _activeUnionTowerIndex = -1;
    private bool _disasterSweptSinceOpen;
    private bool _disasterSkipSubmitPending;
    private bool _expectingDisasterBattleConfirm;
    private bool _disasterBattleTransitionPending;
    private bool _disasterExhausted;
    private int _activeDisasterSlotIndex = -1;

    public AutomationRunStatus Status { get; private set; } = AutomationRunStatus.Idle;
    public TaskKind? CurrentTask => _currentTask;
    public string StatusMessage { get; private set; } = "就绪";
    public IReadOnlyList<TaskKind> CompletedTasks => _completedTasks;
    public IReadOnlyList<string> SummaryNotes => _summaryNotes;

    public void Start(RunOptions options)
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

        _options = options;
        ResetRuntimeState();

        if (options.RunIdleRewards)
        {
            _pendingTasks.Enqueue(TaskKind.IdleRewards);
        }

        if (options.RunHomeGifts)
        {
            _pendingTasks.Enqueue(TaskKind.HomeGifts);
        }

        if (options.RunUnionRequest)
        {
            _pendingTasks.Enqueue(TaskKind.UnionRequest);
        }

        if (options.RunDisaster)
        {
            _pendingTasks.Enqueue(TaskKind.Disaster);
        }

        if (_pendingTasks.Count == 0)
        {
            Status = AutomationRunStatus.Completed;
            StatusMessage = "未勾选任何任务";
            return;
        }

        _currentTask = _pendingTasks.Dequeue();
        Status = AutomationRunStatus.Running;
        StatusMessage = $"开始执行: {FormatTaskName(_currentTask.Value)}";
    }

    public void Stop(string? reason = null)
    {
        _pendingTasks.Clear();
        _currentTask = null;
        _returningHomeAtEnd = false;
        Status = AutomationRunStatus.Stopped;
        StatusMessage = string.IsNullOrWhiteSpace(reason) ? "已手动停止" : reason;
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

        float activeTimeout = state.Scene == GameSceneKind.DisasterBattle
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
                action.TargetCharacterId == _lastActionCharacterId;

            _sameActionStreak = isSameAction ? _sameActionStreak + 1 : 1;
            _lastActionKind = action.Kind;
            _lastActionIndex = action.TargetIndex;
            _lastActionCharacterId = action.TargetCharacterId;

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
            TaskKind.UnionRequest => StepUnionRequest(state),
            TaskKind.Disaster => StepDisaster(state),
            _ => AutomationAction.Wait("未知任务")
        };
    }

    private AutomationAction StepReturnHomeAtEnd(GameScreenState state)
    {
        if (IsRewardPopup(state.TopPopup))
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
            Status = AutomationRunStatus.Completed;
            StatusMessage = "日常清理已完成";
            return AutomationAction.Wait(StatusMessage);
        }

        return NavigateViaFooterOrHeaderBack(
            state,
            AutomationActionKind.ClickFooterHome,
            footerDescription: "日常完成，返回主页",
            backDescription: "日常完成，点击返回离开当前页",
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
        if (state.TopPopup == TopPopupKind.SimpleReward)
        {
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "主页礼物: 关闭奖励弹窗");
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
                Description: $"主页礼物: 领取角色 {candidate.CharacterId} 礼物");
        }

        CompleteCurrentTask($"主页小人礼物: 已清理完毕(共触发 {_triggeredHomeGifts.Count} 次)", state);
        return DispatchCurrentPhase(state);
    }

    private AutomationAction StepUnionRequest(GameScreenState state)
    {
        if (state.TopPopup == TopPopupKind.ClearReward)
        {
            _unionSkipSubmitPending = false;
            _unionSweptSinceOpen = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "每日势力塔: 关闭扫荡奖励弹窗");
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

        if (state.TopPopup == TopPopupKind.SimpleReward)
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
            _disasterSkipSubmitPending = false;
            _disasterSweptSinceOpen = true;
            return new AutomationAction(AutomationActionKind.ClickTopPopupClose, Description: "每日灾厄: 关闭扫荡奖励弹窗");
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

        if (state.TopPopup == TopPopupKind.SimpleReward)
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

    private static AutomationAction NavigateViaFooterOrHeaderBack(
        GameScreenState state,
        AutomationActionKind footerAction,
        string footerDescription,
        string backDescription,
        string waitDescription)
    {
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
                ? "日常清理已完成"
                : "日常完成，正在返回主页";
        }
    }

    private void Halt(string reason)
    {
        Status = AutomationRunStatus.Halted;
        StatusMessage = reason;
    }

    private void ResetRuntimeState()
    {
        _pendingTasks.Clear();
        _completedTasks.Clear();
        _summaryNotes.Clear();
        _triggeredHomeGifts.Clear();
        _skippedUnionTowers.Clear();
        _blockedDisasterSlots.Clear();

        _currentTask = null;
        _returningHomeAtEnd = false;
        _cooldownRemaining = 0f;
        _stuckTimer = 0f;
        _lastFingerprint = null;
        _lastActionKind = AutomationActionKind.None;
        _lastActionIndex = -1;
        _lastActionCharacterId = 0;
        _sameActionStreak = 0;

        _idleRewardsClaimed = false;
        _waitingForHomeGiftPopup = false;
        _homeGiftWaitTimer = 0f;
        _unionSweptSinceOpen = false;
        _unionSkipSubmitPending = false;
        _activeUnionTowerIndex = -1;
        _disasterSweptSinceOpen = false;
        _disasterSkipSubmitPending = false;
        _expectingDisasterBattleConfirm = false;
        _disasterBattleTransitionPending = false;
        _disasterExhausted = false;
        _activeDisasterSlotIndex = -1;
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

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{_currentTask}|{_returningHomeAtEnd}|{state.Scene}|{state.HasGlobalFooter}|{state.HasGlobalBackButton}|{state.TopPopup}|{state.TopPopupTypeName}|{state.TopPopupIsClosing}|{state.TopPopupHasConfirmButton}|{state.TopPopupDisasterIsSpecialBoss}|{state.IdleRewardsBox}|{safeHomeGiftCount}|{state.QuestSelectUnionRemaining}|{state.QuestSelectDisasterRemaining}|{towers.Count}|{unionRemainingSum}|{unionReadyCount}|{safeDisasterSlotCount}|{state.TopPopupSkipButtonReady}|{state.TopPopupSkipMaxReady}|{state.IsInputBlocked}|{state.DisasterTopHasPlayingAnimation}|{_unionSweptSinceOpen}|{_unionSkipSubmitPending}|{_disasterSweptSinceOpen}|{_disasterSkipSubmitPending}|{_disasterBattleTransitionPending}");
    }

    private static bool IsRewardPopup(TopPopupKind kind) =>
        kind is TopPopupKind.SimpleReward
            or TopPopupKind.IdleReward
            or TopPopupKind.ClearReward
            or TopPopupKind.SkipReward;

    public static string FormatTaskName(TaskKind kind) => kind switch
    {
        TaskKind.IdleRewards => "挂机收益",
        TaskKind.HomeGifts => "主页礼物",
        TaskKind.UnionRequest => "每日势力塔",
        TaskKind.Disaster => "每日灾厄",
        _ => kind.ToString()
    };
}
