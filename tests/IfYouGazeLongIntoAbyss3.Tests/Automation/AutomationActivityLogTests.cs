using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class AutomationActivityLogTests
{
    [Fact]
    public void Append_EnforcesCapacityAndMonotonicIdsAcrossClear()
    {
        var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var log = new AutomationActivityLog(capacity: 3, utcNow: () => now);

        Assert.Null(log.Append("status", "   "));

        var e1 = log.Append("status", "one");
        var e2 = log.Append("status", "two");
        var e3 = log.Append("status", "three");
        var e4 = log.Append("status", "four");

        Assert.NotNull(e1);
        Assert.NotNull(e2);
        Assert.NotNull(e3);
        Assert.NotNull(e4);
        Assert.Equal(1, e1!.Id);
        Assert.Equal(4, e4!.Id);
        Assert.Equal(3, log.Count);
        Assert.Equal(4, log.LatestId);

        List<AutomationActivityEntry> recent = log.GetRecent(limit: 10);
        Assert.Equal(new[] { 2L, 3L, 4L }, new[] { recent[0].Id, recent[1].Id, recent[2].Id });
        Assert.Equal(new[] { "two", "three", "four" }, new[] { recent[0].Message, recent[1].Message, recent[2].Message });

        List<AutomationActivityEntry> after = log.GetRecent(limit: 1, afterId: 2);
        Assert.Single(after);
        Assert.Equal(3, after[0].Id);

        log.Clear();
        Assert.Equal(0, log.Count);
        Assert.Equal(4, log.LatestId);

        var e5 = log.Append("status", "five");
        Assert.NotNull(e5);
        Assert.Equal(5, e5!.Id);
    }

    [Fact]
    public void Append_DeduplicatesConsecutiveIdenticalEntriesOnlyWhenRequested()
    {
        var log = new AutomationActivityLog();

        Assert.NotNull(log.Append("status", "waiting", TaskFlowKind.DailyRoutine, TaskKind.HomeGifts));
        Assert.Null(log.Append("status", "waiting", TaskFlowKind.DailyRoutine, TaskKind.HomeGifts));
        Assert.NotNull(log.Append("status", "waiting", TaskFlowKind.DailyRoutine, TaskKind.IdleRewards));
        Assert.NotNull(log.Append("note", "same note", TaskFlowKind.DailyRoutine, null, deduplicateConsecutive: false));
        Assert.NotNull(log.Append("note", "same note", TaskFlowKind.DailyRoutine, null, deduplicateConsecutive: false));

        Assert.Equal(4, log.Count);
    }

    [Fact]
    public void Tracker_CapturesAllSkippedNotesInSingleTickAndDeduplicatesRepeatedStatus()
    {
        var log = new AutomationActivityLog();
        var tracker = new AutomationStatusTracker(log);
        var coordinator = new DailyRoutineCoordinator();

        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, new RunOptions(
            RunHomeGifts: true,
            RunIdleRewards: true,
            RunFreeGems: true,
            RunUnionRequest: false,
            RunDisaster: false,
            RunEncounterQuest: false,
            ActionCooldownSeconds: 0.1f)));
        tracker.OnFlowStarted(coordinator);

        var homeState = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HasHeaderAddGoldButton: true,
            IdleRewardsBox: IdleRewardsBoxState.Empty);

        // Single Tick skips HomeGifts + IdleRewards and emits ClickHeaderAddGold for FreeGems.
        coordinator.Tick(homeState, 0.2f);
        tracker.Observe(coordinator);

        // Repeated identical frame updates must not spam duplicate status entries.
        int countAfterFirstTick = log.Count;
        for (int i = 0; i < 60; i++)
        {
            tracker.Observe(coordinator);
        }
        Assert.Equal(countAfterFirstTick, log.Count);

        List<AutomationActivityEntry> entries = log.GetRecent(50);
        Assert.Equal("flow_start", entries[0].Kind);
        Assert.Contains(entries, e => e.Kind == "note" && e.Message.Contains("主页小人礼物"));
        Assert.Contains(entries, e => e.Kind == "note" && e.Message.Contains("挂机收益"));
        Assert.Contains(entries, e => e.Kind == "status" && e.Task == nameof(TaskKind.FreeGems));
    }

    [Fact]
    public void Tracker_RecordsTerminalEventsRestartAndPopupDismiss()
    {
        var log = new AutomationActivityLog();
        var tracker = new AutomationStatusTracker(log);
        var coordinator = new DailyRoutineCoordinator();

        // Flow 1: Halts on unknown popup
        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, new RunOptions(RunHomeGifts: true)));
        tracker.OnFlowStarted(coordinator);
        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.Unknown,
            TopPopupTypeName: "MysteryPopup"), 0.2f);
        tracker.Observe(coordinator);
        Assert.Equal("flow_halted", log.GetRecent(1)[0].Kind);

        // Flow 2: Stopped manually
        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, new RunOptions(RunMission: true)));
        tracker.OnFlowStarted(coordinator);
        coordinator.Stop("用户手动取消");
        tracker.Observe(coordinator);
        AutomationActivityEntry stopped = log.GetRecent(1)[0];
        Assert.Equal("flow_stopped", stopped.Kind);
        Assert.Equal("用户手动取消", stopped.Message);

        // Flow 3: Immediate completion when no tasks selected (also verifies cursor reset)
        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, new RunOptions(RunMission: false, RunPresentBox: false)));
        tracker.OnFlowStarted(coordinator);
        AutomationActivityEntry emptyDone = log.GetRecent(1)[0];
        Assert.Equal("flow_done", emptyDone.Kind);
        Assert.Equal("未勾选任何任务", emptyDone.Message);

        // Popup auto-dismiss event
        tracker.RecordPopupDismissed("自动关弹窗: 关闭活动横幅");
        AutomationActivityEntry popup = log.GetRecent(1)[0];
        Assert.Equal("popup_dismiss", popup.Kind);
        Assert.Null(popup.Flow);
        Assert.Null(popup.Task);
        Assert.Equal("自动关弹窗: 关闭活动横幅", popup.Message);
    }

    [Fact]
    public void Tracker_RecordsCompletedEventAfterFinalTask()
    {
        var log = new AutomationActivityLog();
        var tracker = new AutomationStatusTracker(log);
        var coordinator = new DailyRoutineCoordinator();

        Assert.True(coordinator.TryStart(TaskFlowKind.RewardClaim, new RunOptions(
            RunMission: true,
            RunPresentBox: false,
            ActionCooldownSeconds: 0.1f)));
        tracker.OnFlowStarted(coordinator);

        coordinator.Tick(new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            HomeHasClearMission: false), 0.2f);
        tracker.Observe(coordinator);

        List<AutomationActivityEntry> entries = log.GetRecent(10);
        Assert.Contains(entries, e => e.Kind == "note" && e.Message.Contains("任务奖励"));
        Assert.Equal("flow_done", entries[^1].Kind);
        Assert.Equal("奖励领取已完成", entries[^1].Message);
    }

    [Fact]
    public void Tracker_OnFlowResumed_EmitsOnlyNewSkipNotes_AndDiscardPreventsDuplicateStatus()
    {
        var log = new AutomationActivityLog();
        var tracker = new AutomationStatusTracker(log);
        var coordinator = new DailyRoutineCoordinator();

        Assert.True(coordinator.TryStart(TaskFlowKind.DailyRoutine, new RunOptions(
            RunHomeGifts: true,
            RunIdleRewards: true,
            RunFreeGems: true,
            RunUnionRequest: false,
            RunDisaster: false,
            RunEncounterQuest: false,
            ActionCooldownSeconds: 0.1f)));
        tracker.OnFlowStarted(coordinator);

        // Complete HomeGifts on Home, then halt on IdleRewards
        var home = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            HasGlobalFooter: true,
            IdleRewardsBox: IdleRewardsBoxState.Claimable);
        coordinator.Tick(home, 0.2f);
        tracker.Observe(coordinator);
        coordinator.HaltExternal("测试中断");
        tracker.Observe(coordinator);

        int prevNotes = coordinator.DailyCheckpoint!.SummaryNotes.Count;
        Assert.Equal(1, prevNotes);

        // Resume with IdleRewards unchecked -> adds 1 skip note, does NOT duplicate HomeGifts note
        Assert.True(coordinator.TryResumeDailyRoutine(new RunOptions(
            RunHomeGifts: true,
            RunIdleRewards: false,
            RunFreeGems: true,
            RunUnionRequest: false,
            RunDisaster: false,
            RunEncounterQuest: false,
            ActionCooldownSeconds: 0.1f)));
        tracker.OnFlowResumed(coordinator, prevNotes);

        List<AutomationActivityEntry> afterResume = log.GetRecent(50);
        Assert.Single(afterResume, e => e.Kind == "note" && e.Message.Contains("主页小人礼物"));
        Assert.Single(afterResume, e => e.Kind == "note" && e.Message.Contains("挂机收益") && e.Message.Contains("已跳过"));
        Assert.Equal("flow_resumed", afterResume[^1].Kind);

        // Stop and discard -> Observe afterwards must not duplicate discard status
        coordinator.Stop("再次停止");
        tracker.Observe(coordinator);
        Assert.True(coordinator.DiscardDailyCheckpoint("放弃日常"));
        tracker.RecordCheckpointDiscarded(coordinator, "放弃日常");
        int countAfterDiscard = log.Count;
        tracker.Observe(coordinator);
        Assert.Equal(countAfterDiscard, log.Count);
        Assert.Equal("checkpoint_discarded", log.GetRecent(1)[0].Kind);
        Assert.Equal("放弃日常", log.GetRecent(1)[0].Message);
    }
}
