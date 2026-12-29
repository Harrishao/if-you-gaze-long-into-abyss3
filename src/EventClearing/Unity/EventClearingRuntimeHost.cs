using System;
using IfYouGazeLongIntoAbyss3.AbyssNav.Unity;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using IfYouGazeLongIntoAbyss3.Reappraisal.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Unity;

public static class EventClearingRuntimeHost
{
    private static readonly EventClearingCoordinator Coordinator = new();

    public static bool IsRunning => Coordinator.Status == AutomationRunStatus.Running;
    public static bool IsActiveForGlobalGuard => IsRunning;

    public static bool IsBlockedByGeneralSl() =>
        EventClearingCoordinator.IsBlockedByGeneralSl(
            PluginConfig.EnableGeneralSl.Value,
            GeneralSlRuntimeHost.State != GeneralSlState.Idle);

    public static EventClearingCatalogResponse GetCatalogSnapshot() =>
        EventCatalogReader.ReadCatalog();

    public static EventClearingStatusDto GetStatusSnapshot() => new()
    {
        Status = Coordinator.Status.ToString(),
        RunSeq = Coordinator.RunSeq,
        StatusMessage = Coordinator.StatusMessage,
        SkipStory = PluginConfig.EventClearingSkipStory.Value,
        TargetEventId = Coordinator.TargetEventId,
        TargetEventName = Coordinator.TargetEventName,
        TargetEventType = Coordinator.TargetEventType,
        CurrentStageName = Coordinator.CurrentStageName,
        ClearedBattlesThisRun = Coordinator.ClearedBattlesThisRun,
        ClearedStoriesThisRun = Coordinator.ClearedStoriesThisRun,
        BlockedByGeneralSl = IsBlockedByGeneralSl(),
        StopReason = Coordinator.StopReason,
        RecentActivities = Coordinator.GetRecentActivities(50)
    };

    public static EventClearingStatusDto UpdateSettings(bool? skipStory)
    {
        if (skipStory.HasValue)
        {
            PluginConfig.EventClearingSkipStory.Value = skipStory.Value;
        }

        return GetStatusSnapshot();
    }

    public static EventClearingStartOutcome TryStart(
        long eventId,
        bool? skipStoryOverride,
        Func<bool> isDailyRoutineRunning)
    {
        if (IsBlockedByGeneralSl())
        {
            string errorMessage = PluginConfig.EnableGeneralSl.Value
                ? "通用 SL 已启用，请先手动关闭通用 SL 后再启动活动开荒。"
                : "通用 SL 正在执行中，请等待通用 SL 结束后再启动活动开荒。";
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.BlockedByGeneralSl,
                errorMessage,
                GetStatusSnapshot());
        }

        if (IsRunning ||
            isDailyRoutineRunning() ||
            AbyssNavRuntimeHost.IsActiveForGlobalGuard ||
            WashHost.Active)
        {
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.AlreadyRunning,
                "已有其他自动化流程正在运行，请先停止后再启动活动开荒。",
                GetStatusSnapshot());
        }

        bool found = EventCatalogReader.TryFindEvent(eventId, out EventCatalogItemDto? item, out bool ready);
        if (!ready)
        {
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.NotReady,
                "游戏数据尚未加载就绪，请先登录进入游戏后再试。",
                GetStatusSnapshot());
        }

        if (!found || item == null)
        {
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.InvalidEvent,
                $"未找到当前开放的活动 {eventId}。",
                GetStatusSnapshot());
        }

        if (!item.CanStart)
        {
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.InvalidEvent,
                string.IsNullOrWhiteSpace(item.UnavailableReason) ? "该活动当前不可开荒。" : item.UnavailableReason,
                GetStatusSnapshot());
        }

        if (skipStoryOverride.HasValue)
        {
            PluginConfig.EventClearingSkipStory.Value = skipStoryOverride.Value;
        }

        var options = new EventClearingOptions(
            SkipStory: PluginConfig.EventClearingSkipStory.Value,
            ActionCooldownSeconds: Mathf.Max(0.55f, PluginConfig.ActionCooldownSeconds.Value),
            StepTimeoutSeconds: Mathf.Max(5f, PluginConfig.StepTimeoutSeconds.Value),
            BattleTimeoutSeconds: Mathf.Max(30f, PluginConfig.BattleTimeoutSeconds.Value));

        Behaviour.ResetGlobalPopupGuardPauseLatch();
        if (!Coordinator.TryStart(item.EventId, item.Name, item.TypeName, options))
        {
            return new EventClearingStartOutcome(
                EventClearingStartResultKind.AlreadyRunning,
                "活动开荒已在运行中。",
                GetStatusSnapshot());
        }

        Plugin.Log.LogInfo($"[EventClearing] Started event {item.EventId} ({item.Name}), skipStory={options.SkipStory}");
        return new EventClearingStartOutcome(EventClearingStartResultKind.Started, null, GetStatusSnapshot());
    }

    public static EventClearingStatusDto Stop(string? reason)
    {
        if (IsRunning)
        {
            string effective = string.IsNullOrWhiteSpace(reason) ? "通过 API 手动停止活动开荒" : reason.Trim();
            Coordinator.Stop(effective);
            Plugin.Log.LogInfo($"[EventClearing] Stopped: {effective}");
        }

        return GetStatusSnapshot();
    }

    public static void HaltExternal(string reason)
    {
        if (!IsRunning)
        {
            return;
        }

        Coordinator.HaltExternal(reason);
        Plugin.Log.LogWarning($"[EventClearing] Halted externally: {reason}");
    }

    public static void Shutdown()
    {
        if (IsRunning)
        {
            Coordinator.Stop("插件卸载，停止活动开荒");
        }
    }

    public static void TickMainThread(float unscaledDt, bool isGlobalGuardHandling)
    {
        if (!IsRunning)
        {
            return;
        }

        if (IsBlockedByGeneralSl())
        {
            string reason = PluginConfig.EnableGeneralSl.Value
                ? "检测到通用 SL 已启用，活动开荒已安全中止，请手动关闭通用 SL 后重试"
                : "检测到通用 SL 正在执行，活动开荒已安全中止，请等待通用 SL 结束后重试";
            HaltExternal(reason);
            return;
        }

        if (isGlobalGuardHandling)
        {
            return;
        }

        long targetEventId = Coordinator.TargetEventId ?? 0;
        EventClearingScreenState screen = EventClearingObserver.Observe(targetEventId);
        AutomationRunStatus prevStatus = Coordinator.Status;
        EventClearingAction action = Coordinator.Tick(screen, unscaledDt);

        if (action.Kind != EventClearingActionKind.None)
        {
            bool ok = EventClearingExecutor.Execute(action);
            if (!ok)
            {
                Plugin.Log.LogWarning($"[EventClearing] Action {action.Kind} returned false ({action.Description}).");
                Coordinator.NotifyActionExecutionFailed(action);
            }
        }

        if (Coordinator.Status != prevStatus)
        {
            Plugin.Log.LogInfo($"[EventClearing] Finished with status={Coordinator.Status}: {Coordinator.StatusMessage} (battles={Coordinator.ClearedBattlesThisRun}, stories={Coordinator.ClearedStoriesThisRun})");
        }
    }
}
