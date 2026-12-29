using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Core;

public sealed class EventClearingCoordinator
{
    private const int MaxDisassemblyResultCloses = 8;

    private readonly AutomationActivityLog _activityLog;
    private readonly HashSet<long> _skippedStageIds = new();

    private EventClearingOptions _options = new();
    private float _cooldownRemaining;
    private float _stuckTimer;
    private string? _lastFingerprint;
    private EventClearingActionKind _lastActionKind;
    private int _lastActionIndex = -1;
    private long _lastActionTargetId;
    private int _sameActionStreak;

    private bool _awaitingStoryPlayConfirm;
    private bool _awaitingStaminaCloseDetail;
    private bool _battleResultCounted;
    private bool _novelEntered;
    private int _disassemblyCloseCount;

    public EventClearingCoordinator(Func<DateTimeOffset>? utcNow = null)
    {
        _activityLog = new AutomationActivityLog(capacity: 50, utcNow: utcNow);
    }

    public AutomationRunStatus Status { get; private set; } = AutomationRunStatus.Idle;
    public long RunSeq { get; private set; }
    public string StatusMessage { get; private set; } = "就绪";
    public string? StopReason { get; private set; }
    public long? TargetEventId { get; private set; }
    public string? TargetEventName { get; private set; }
    public string? TargetEventType { get; private set; }
    public string? CurrentStageName { get; private set; }
    public int ClearedBattlesThisRun { get; private set; }
    public int ClearedStoriesThisRun { get; private set; }

    public List<AutomationActivityEntry> GetRecentActivities(int limit = 50) =>
        _activityLog.GetRecent(limit);

    public static bool IsBlockedByGeneralSl(bool generalSlEnabled, bool generalSlBusy) =>
        generalSlEnabled || generalSlBusy;

    public bool TryStart(long eventId, string eventName, string eventType, EventClearingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (eventId <= 0 || Status == AutomationRunStatus.Running)
        {
            return false;
        }

        _options = options;
        ResetRuntimeState();
        TargetEventId = eventId;
        TargetEventName = string.IsNullOrWhiteSpace(eventName) ? eventId.ToString() : eventName.Trim();
        TargetEventType = string.IsNullOrWhiteSpace(eventType) ? "Story" : eventType.Trim();
        RunSeq++;
        Status = AutomationRunStatus.Running;
        StatusMessage = $"开始开荒活动: {TargetEventName} ({TargetEventId})";
        _activityLog.Append("flow_start", StatusMessage, deduplicateConsecutive: false);
        return true;
    }

    public void Stop(string? reason = null)
    {
        if (Status != AutomationRunStatus.Running)
        {
            return;
        }

        string effective = string.IsNullOrWhiteSpace(reason) ? "已手动停止活动开荒" : reason.Trim();
        StopReason = effective;
        StatusMessage = effective;
        Status = AutomationRunStatus.Stopped;
        ClearTransientFlags();
        _activityLog.Append("flow_stopped", effective, deduplicateConsecutive: false);
    }

    public void HaltExternal(string reason)
    {
        if (Status != AutomationRunStatus.Running)
        {
            return;
        }

        string effective = string.IsNullOrWhiteSpace(reason) ? "外部异常中止" : reason.Trim();
        Halt(effective);
    }

    public void NotifyActionExecutionFailed(EventClearingAction action)
    {
        if (Status != AutomationRunStatus.Running)
        {
            return;
        }

        _activityLog.Append("status", $"动作执行失败: {action.Kind} ({action.Description})", deduplicateConsecutive: true);
    }

    public EventClearingAction Tick(EventClearingScreenState screen, float unscaledDeltaTime)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Status != AutomationRunStatus.Running)
        {
            return EventClearingAction.None();
        }

        float dt = Math.Max(0f, unscaledDeltaTime);
        if (_cooldownRemaining > 0f)
        {
            _cooldownRemaining = Math.Max(0f, _cooldownRemaining - dt);
        }

        bool isBattleScene = screen.Scene is GameSceneKind.ExplorationBattle or GameSceneKind.DisasterBattle;
        float timeout = isBattleScene ? _options.BattleTimeoutSeconds : _options.StepTimeoutSeconds;

        string fingerprint = BuildFingerprint(screen);
        if (!string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
        {
            _lastFingerprint = fingerprint;
            _stuckTimer = 0f;
            _sameActionStreak = 0;
        }
        else
        {
            _stuckTimer += dt;
            if (_stuckTimer > timeout)
            {
                Halt(isBattleScene
                    ? $"等待战斗结束超时({timeout:0}秒)，已安全停止"
                    : $"界面状态超时未变化({timeout:0}秒)，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }
        }

        if (isBattleScene)
        {
            _battleResultCounted = false;
            _awaitingStoryPlayConfirm = false;
            _disassemblyCloseCount = 0;
            StatusMessage = "自动战斗进行中...";
            return EventClearingAction.None(StatusMessage);
        }

        if (screen.IsInputBlocked || screen.TopPopupIsClosing)
        {
            return EventClearingAction.None("等待加载或过渡动画...");
        }

        if (_cooldownRemaining > 0f)
        {
            return EventClearingAction.None("动作冷却中...");
        }

        EventClearingAction action = screen.TopPopup != EventClearingPopupKind.None
            ? HandleTopPopup(screen)
            : HandleScene(screen);

        if (Status != AutomationRunStatus.Running)
        {
            return action.Kind != EventClearingActionKind.None
                ? action
                : EventClearingAction.None(StatusMessage);
        }

        if (action.Kind == EventClearingActionKind.None)
        {
            return action;
        }

        if (action.Kind == _lastActionKind &&
            action.TargetIndex == _lastActionIndex &&
            action.TargetId == _lastActionTargetId)
        {
            _sameActionStreak++;
        }
        else
        {
            _lastActionKind = action.Kind;
            _lastActionIndex = action.TargetIndex;
            _lastActionTargetId = action.TargetId;
            _sameActionStreak = 1;
        }

        if (_sameActionStreak > _options.MaxConsecutiveSameAction)
        {
            Halt($"连续重复动作 {action.Kind} 超过上限({_options.MaxConsecutiveSameAction}次)，已安全停止");
            return EventClearingAction.None(StatusMessage);
        }

        _cooldownRemaining = Math.Max(0f, _options.ActionCooldownSeconds);
        if (!string.IsNullOrWhiteSpace(action.Description))
        {
            StatusMessage = action.Description;
        }

        return action;
    }

    private EventClearingAction HandleTopPopup(EventClearingScreenState screen)
    {
        switch (screen.TopPopup)
        {
            case EventClearingPopupKind.StaminaRecovery:
                _awaitingStaminaCloseDetail = true;
                _activityLog.Append("status", "检测到体力不足弹窗，正在取消并停止开荒");
                return new EventClearingAction(EventClearingActionKind.ClickTopPopupCancel, Description: "取消体力恢复弹窗");

            case EventClearingPopupKind.UnsafePurchaseConfirm:
                Halt("检测到付费/点数恢复确认弹窗，已取消并安全停止");
                return new EventClearingAction(EventClearingActionKind.ClickTopPopupCancel, Description: "取消付费确认弹窗");

            case EventClearingPopupKind.EquipmentDisassemblyConfirm:
                Halt("检测到装备上限/自动分解确认弹窗，已取消并安全停止");
                return new EventClearingAction(EventClearingActionKind.ClickTopPopupCancel, Description: "取消装备分解确认弹窗");

            case EventClearingPopupKind.EquipmentDisassemblyResult:
            case EventClearingPopupKind.EquipmentMileageLevelUp:
                _disassemblyCloseCount++;
                if (_disassemblyCloseCount > MaxDisassemblyResultCloses)
                {
                    Halt("装备分解结果弹窗连续出现次数过多，已安全停止");
                    return EventClearingAction.None(StatusMessage);
                }

                return screen.TopPopupCloseClickable
                    ? new EventClearingAction(EventClearingActionKind.ClickTopPopupClose, Description: "关闭装备分解结果弹窗")
                    : EventClearingAction.None("等待装备分解结果弹窗关闭按钮...");

            case EventClearingPopupKind.ClearReward:
            case EventClearingPopupKind.RewardPopup:
                return screen.TopPopupCloseClickable
                    ? new EventClearingAction(EventClearingActionKind.ClickTopPopupClose, Description: "关闭奖励弹窗")
                    : EventClearingAction.None("等待奖励弹窗可关闭...");

            case EventClearingPopupKind.ImageBanner:
                if (screen.TopPopupPagerRightClickable)
                {
                    return new EventClearingAction(EventClearingActionKind.ClickTopPopupPagerRight, Description: "翻阅活动引导图");
                }

                return screen.TopPopupCloseClickable
                    ? new EventClearingAction(EventClearingActionKind.ClickTopPopupClose, Description: "关闭活动引导弹窗")
                    : EventClearingAction.None("等待活动引导弹窗可关闭...");

            case EventClearingPopupKind.StoryPlayConfirm:
                if (!_awaitingStoryPlayConfirm)
                {
                    Halt("检测到非预期的二次确认弹窗，已安全停止");
                    return EventClearingAction.None(StatusMessage);
                }

                if (!screen.TopPopupConfirmClickable)
                {
                    return EventClearingAction.None("等待剧情播放确认按钮...");
                }

                _awaitingStoryPlayConfirm = false;
                return new EventClearingAction(EventClearingActionKind.ClickTopPopupConfirm, Description: "确认播放活动剧情");

            case EventClearingPopupKind.NovelSkipConfirm:
                if (!_options.SkipStory || screen.Scene != GameSceneKind.Novel)
                {
                    Halt("检测到非预期的剧情跳过确认弹窗，已安全停止");
                    return EventClearingAction.None(StatusMessage);
                }

                return screen.TopPopupConfirmClickable
                    ? new EventClearingAction(EventClearingActionKind.ClickTopPopupConfirm, Description: "确认跳过剧情")
                    : EventClearingAction.None("等待剧情跳过确认按钮...");

            case EventClearingPopupKind.StoryEventQuestDetail:
                if (_awaitingStaminaCloseDetail)
                {
                    _awaitingStaminaCloseDetail = false;
                    Halt("体力不足，已安全停止");
                    return new EventClearingAction(EventClearingActionKind.ClickTopPopupCancel, Description: "关闭关卡详情窗(体力不足)");
                }

                if (!screen.TopPopupConfirmClickable)
                {
                    return EventClearingAction.None("等待关卡详情出击按钮...");
                }

                _battleResultCounted = false;
                _disassemblyCloseCount = 0;
                return new EventClearingAction(EventClearingActionKind.ClickTopPopupConfirm, Description: "出击挑战活动关卡");

            case EventClearingPopupKind.SafeNoticeText:
                return screen.TopPopupCloseClickable
                    ? new EventClearingAction(EventClearingActionKind.ClickTopPopupClose, Description: "关闭提示弹窗")
                    : EventClearingAction.None("等待提示弹窗可关闭...");

            case EventClearingPopupKind.Unknown:
            default:
                string typeLabel = string.IsNullOrWhiteSpace(screen.TopPopupTypeName) ? "Unknown" : screen.TopPopupTypeName!;
                Halt($"检测到未适配弹窗({typeLabel})，已安全停止");
                return EventClearingAction.None(StatusMessage);
        }
    }

    private EventClearingAction HandleScene(EventClearingScreenState screen)
    {
        switch (screen.Scene)
        {
            case GameSceneKind.Novel:
                return HandleNovelScene(screen.Novel);

            case GameSceneKind.ExplorationResult:
                return HandleBattleResultScene(screen.ExplorationResult, EventClearingActionKind.ClickExplorationResultNext);

            case GameSceneKind.DisasterResult:
                return HandleBattleResultScene(screen.DisasterResult, EventClearingActionKind.ClickDisasterResultNext);

            case GameSceneKind.StoryEvent:
                return HandleStoryEventScene(screen);

            case GameSceneKind.QuestSelect:
                return HandleQuestSelectScene(screen.QuestSelectBanner);

            default:
                if (screen.HasGlobalFooter)
                {
                    return new EventClearingAction(EventClearingActionKind.ClickFooterQuestSelect, Description: "前往关卡选择界面");
                }

                if (screen.HasGlobalBackButton)
                {
                    return new EventClearingAction(EventClearingActionKind.ClickHeaderBack, Description: "返回上级界面");
                }

                return EventClearingAction.None("等待可用导航入口...");
        }
    }

    private EventClearingAction HandleNovelScene(NovelScreenSnapshot? novel)
    {
        _awaitingStoryPlayConfirm = false;
        if (!_options.SkipStory)
        {
            Halt("已进入剧情场景，请手动观看后重新启动");
            return EventClearingAction.None(StatusMessage);
        }

        _novelEntered = true;
        if (novel == null || !novel.IsLoaded || novel.IsEnd || !novel.IsButtonEnable || !novel.IsSkipButtonClickable)
        {
            return EventClearingAction.None("等待剧情跳过按钮就绪...");
        }

        return new EventClearingAction(EventClearingActionKind.ClickNovelSkip, Description: "跳过活动剧情");
    }

    private EventClearingAction HandleBattleResultScene(BattleResultSnapshot? result, EventClearingActionKind nextAction)
    {
        _awaitingStoryPlayConfirm = false;
        if (result == null || !result.IsLoaded)
        {
            return EventClearingAction.None("等待战斗结算加载...");
        }

        if (result.Outcome == BattleOutcomeKind.Lose)
        {
            Halt("战斗失败，已安全停止");
            return EventClearingAction.None(StatusMessage);
        }

        if (result.Outcome == BattleOutcomeKind.Win && !_battleResultCounted)
        {
            _battleResultCounted = true;
            ClearedBattlesThisRun++;
            string stageText = string.IsNullOrWhiteSpace(CurrentStageName) ? "活动关卡" : CurrentStageName!;
            _activityLog.Append("status", $"首通胜利: {stageText} (本轮战斗 {ClearedBattlesThisRun})");
        }

        if (result.Outcome == BattleOutcomeKind.Win && result.IsNextButtonClickable)
        {
            return new EventClearingAction(nextAction, Description: "战斗胜利，返回活动界面");
        }

        return EventClearingAction.None("等待结算下一步按钮就绪...");
    }

    private EventClearingAction HandleStoryEventScene(EventClearingScreenState screen)
    {
        _battleResultCounted = false;
        _disassemblyCloseCount = 0;

        StoryEventScreenSnapshot? ev = screen.StoryEvent;
        if (ev == null || !ev.IsLoaded)
        {
            return EventClearingAction.None("等待活动界面加载...");
        }

        if (TargetEventId.HasValue && ev.ActiveEventId > 0 && ev.ActiveEventId != TargetEventId.Value)
        {
            return screen.HasGlobalFooter
                ? new EventClearingAction(EventClearingActionKind.ClickFooterQuestSelect, Description: "当前处于其他活动页，返回关卡选择")
                : screen.HasGlobalBackButton
                    ? new EventClearingAction(EventClearingActionKind.ClickHeaderBack, Description: "离开当前活动页")
                    : EventClearingAction.None("等待退出其他活动页...");
        }

        if (ev.IsReceivingPeriod || !ev.IsStageOpen)
        {
            Halt("活动已进入报酬领取期间或已结束，已安全停止");
            return EventClearingAction.None(StatusMessage);
        }

        if (_novelEntered)
        {
            _novelEntered = false;
            ClearedStoriesThisRun++;
            string storyText = string.IsNullOrWhiteSpace(CurrentStageName) ? "活动剧情" : CurrentStageName!;
            _activityLog.Append("status", $"已跳过剧情: {storyText} (本轮剧情 {ClearedStoriesThisRun})");
        }

        StoryEventPlanResult plan = StoryEventStagePlanner.PlanNext(ev, _options.SkipStory, _skippedStageIds);
        switch (plan.Outcome)
        {
            case StoryEventPlanOutcome.AllCleared:
            case StoryEventPlanOutcome.BlockedByUnreadStory:
            case StoryEventPlanOutcome.BlockedByInsufficientTickets:
            case StoryEventPlanOutcome.NoPlayableStage:
                Complete(plan.Reason);
                return EventClearingAction.None(StatusMessage);

            case StoryEventPlanOutcome.PlayStory:
                return HandlePlayStoryPlan(ev, plan.StoryTarget!);

            case StoryEventPlanOutcome.ChallengeBattle:
                return HandleChallengeBattlePlan(ev, plan.StageTarget!);

            default:
                Complete("活动开荒结束");
                return EventClearingAction.None(StatusMessage);
        }
    }

    private EventClearingAction HandlePlayStoryPlan(StoryEventScreenSnapshot ev, StoryEventStoryItemSnapshot target)
    {
        CurrentStageName = target.Title;

        if (ev.ActiveMainTab != StoryStageKind.Novel)
        {
            StoryEventTabSnapshot? novelTab = FindMainTab(ev.SafeMainTabs, StoryStageKind.Novel);
            if (novelTab == null)
            {
                Halt("未找到剧情页签，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (novelTab.IsLocked)
            {
                Halt("剧情页签处于锁定状态，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (!novelTab.IsClickable)
            {
                return EventClearingAction.None("等待剧情页签可点击...");
            }

            return new EventClearingAction(
                EventClearingActionKind.ClickStoryEventMainTab,
                TargetIndex: novelTab.TabIndex,
                Description: "切换至剧情页签");
        }

        StoryEventStoryItemSnapshot viewItem = FindStoryByIdOrIndex(ev.SafeStories, target) ?? target;
        if (!viewItem.IsPlayButtonVisible)
        {
            return new EventClearingAction(
                EventClearingActionKind.ScrollStoryListToIndex,
                TargetIndex: viewItem.Index,
                TargetId: viewItem.StageId,
                Description: $"滚动至剧情: {viewItem.Title}");
        }

        if (!viewItem.IsPlayButtonClickable)
        {
            return EventClearingAction.None($"等待剧情按钮可点击: {viewItem.Title}");
        }

        _awaitingStoryPlayConfirm = true;
        return new EventClearingAction(
            EventClearingActionKind.ClickStoryPlayButton,
            TargetIndex: viewItem.Index,
            TargetId: viewItem.StageId,
            Description: $"播放剧情: {viewItem.Title}");
    }

    private EventClearingAction HandleChallengeBattlePlan(StoryEventScreenSnapshot ev, StoryEventStageItemSnapshot target)
    {
        CurrentStageName = target.Title;

        if (ev.ActiveMainTab != target.StageType)
        {
            StoryEventTabSnapshot? tab = FindMainTab(ev.SafeMainTabs, target.StageType);
            if (tab == null)
            {
                Halt($"未找到页签 {target.StageType}，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (tab.IsLocked)
            {
                Halt($"目标页签 {target.StageType} 处于锁定状态，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (!tab.IsClickable)
            {
                return EventClearingAction.None($"等待页签 {target.StageType} 可点击...");
            }

            return new EventClearingAction(
                EventClearingActionKind.ClickStoryEventMainTab,
                TargetIndex: tab.TabIndex,
                Description: $"切换至页签: {target.StageType}");
        }

        if (ev.SafeDifficultyTabs.Count > 0 &&
            target.Difficulty != StoryDifficultyKind.Unknown &&
            ev.ActiveDifficultyTab != target.Difficulty)
        {
            StoryEventDifficultyTabSnapshot? diffTab = FindDifficultyTab(ev.SafeDifficultyTabs, target.Difficulty);
            if (diffTab == null)
            {
                Halt($"未找到难度页签 {target.Difficulty}，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (diffTab.IsLocked)
            {
                Halt($"目标难度 {target.Difficulty} 处于锁定状态，已安全停止");
                return EventClearingAction.None(StatusMessage);
            }

            if (!diffTab.IsClickable)
            {
                return EventClearingAction.None($"等待难度页签 {target.Difficulty} 可点击...");
            }

            return new EventClearingAction(
                EventClearingActionKind.ClickStoryEventDifficultyTab,
                TargetIndex: diffTab.TabIndex,
                Description: $"切换至难度: {target.Difficulty}");
        }

        StoryEventStageItemSnapshot viewItem = FindStageById(ev.SafeCurrentTabStages, target.StageId) ?? target;
        if (!viewItem.IsChallengeButtonVisible)
        {
            return new EventClearingAction(
                EventClearingActionKind.ScrollStageListToIndex,
                TargetIndex: viewItem.Index,
                TargetId: viewItem.StageId,
                Description: $"滚动至关卡: {viewItem.Title}");
        }

        if (!viewItem.IsChallengeButtonClickable)
        {
            return EventClearingAction.None($"等待关卡挑战按钮可点击: {viewItem.Title}");
        }

        return new EventClearingAction(
            EventClearingActionKind.ClickStageChallengeButton,
            TargetIndex: viewItem.Index,
            TargetId: viewItem.StageId,
            Description: $"挑战关卡: {viewItem.Title}");
    }

    private EventClearingAction HandleQuestSelectScene(QuestSelectEventBannerState? banner)
    {
        _awaitingStoryPlayConfirm = false;
        if (banner == null || !banner.IsLoaded || banner.IsPlayingAnimation)
        {
            return EventClearingAction.None("等待活动横幅加载...");
        }

        if (!banner.TargetEventPageIndex.HasValue)
        {
            Halt("活动入口未找到，请确认活动是否仍在开放中");
            return EventClearingAction.None(StatusMessage);
        }

        if (banner.TargetBannerLocked)
        {
            Halt("该活动功能尚未解锁");
            return EventClearingAction.None(StatusMessage);
        }

        if (banner.TargetBannerReceivingPeriod)
        {
            Halt("该活动处于报酬领取期间，无法开荒");
            return EventClearingAction.None(StatusMessage);
        }

        if (banner.TargetBannerVisibleOnFocusPage && banner.TargetBannerClickable)
        {
            return new EventClearingAction(
                EventClearingActionKind.ClickQuestSelectEventBanner,
                TargetId: TargetEventId ?? 0,
                Description: $"进入活动: {TargetEventName}");
        }

        int targetPage = banner.TargetEventPageIndex.Value;
        if (targetPage != banner.FocusPageIndex)
        {
            bool goRight = targetPage > banner.FocusPageIndex;
            if (goRight && banner.RightButtonClickable)
            {
                return new EventClearingAction(EventClearingActionKind.ClickQuestSelectBannerRight, Description: "向右翻页查找活动横幅");
            }

            if (!goRight && banner.LeftButtonClickable)
            {
                return new EventClearingAction(EventClearingActionKind.ClickQuestSelectBannerLeft, Description: "向左翻页查找活动横幅");
            }
        }

        return EventClearingAction.None("等待活动横幅就绪...");
    }

    private static StoryEventTabSnapshot? FindMainTab(IReadOnlyList<StoryEventTabSnapshot> tabs, StoryStageKind kind)
    {
        for (int i = 0; i < tabs.Count; i++)
        {
            if (tabs[i].StageType == kind)
            {
                return tabs[i];
            }
        }

        return null;
    }

    private static StoryEventDifficultyTabSnapshot? FindDifficultyTab(IReadOnlyList<StoryEventDifficultyTabSnapshot> tabs, StoryDifficultyKind diff)
    {
        for (int i = 0; i < tabs.Count; i++)
        {
            if (tabs[i].Difficulty == diff)
            {
                return tabs[i];
            }
        }

        return null;
    }

    private static StoryEventStoryItemSnapshot? FindStoryByIdOrIndex(IReadOnlyList<StoryEventStoryItemSnapshot> list, StoryEventStoryItemSnapshot target)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].StageId == target.StageId)
            {
                return list[i];
            }
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Index == target.Index)
            {
                return list[i];
            }
        }

        return null;
    }

    private static StoryEventStageItemSnapshot? FindStageById(IReadOnlyList<StoryEventStageItemSnapshot> list, long stageId)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].StageId == stageId)
            {
                return list[i];
            }
        }

        return null;
    }

    private void Complete(string reason)
    {
        StopReason = reason;
        StatusMessage = reason;
        Status = AutomationRunStatus.Completed;
        ClearTransientFlags();
        _activityLog.Append("flow_done", reason, deduplicateConsecutive: false);
    }

    private void Halt(string reason)
    {
        StopReason = reason;
        StatusMessage = reason;
        Status = AutomationRunStatus.Halted;
        ClearTransientFlags();
        _activityLog.Append("flow_halted", reason, deduplicateConsecutive: false);
    }

    private void ResetRuntimeState()
    {
        _skippedStageIds.Clear();
        _cooldownRemaining = 0f;
        _stuckTimer = 0f;
        _lastFingerprint = null;
        _lastActionKind = EventClearingActionKind.None;
        _lastActionIndex = -1;
        _lastActionTargetId = 0;
        _sameActionStreak = 0;
        StopReason = null;
        CurrentStageName = null;
        ClearedBattlesThisRun = 0;
        ClearedStoriesThisRun = 0;
        ClearTransientFlags();
    }

    private void ClearTransientFlags()
    {
        _awaitingStoryPlayConfirm = false;
        _awaitingStaminaCloseDetail = false;
        _battleResultCounted = false;
        _novelEntered = false;
        _disassemblyCloseCount = 0;
    }

    private static string BuildFingerprint(EventClearingScreenState screen)
    {
        int focusPage = screen.QuestSelectBanner?.FocusPageIndex ?? -1;
        long activeEv = screen.StoryEvent?.ActiveEventId ?? 0;
        int mainTab = screen.StoryEvent != null ? (int)screen.StoryEvent.ActiveMainTab : -1;
        int diffTab = screen.StoryEvent != null ? (int)screen.StoryEvent.ActiveDifficultyTab : -1;
        return $"{screen.Scene}|{screen.TopPopup}|{screen.TopPopupTypeName}|{screen.IsInputBlocked}|{focusPage}|{activeEv}|{mainTab}|{diffTab}|{screen.Novel?.IsButtonEnable}|{screen.Novel?.IsSkipButtonClickable}|{screen.ExplorationResult?.Outcome}|{screen.DisasterResult?.Outcome}";
    }
}
