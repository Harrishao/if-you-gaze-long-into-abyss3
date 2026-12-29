using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Absf;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Api;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Outgame.Event;
using Project.QuestSelect.SpecialQuest;
using Project.User;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public static class EventPreloadProbe
{
    public const string HarmonyId = "com.harrishao.if-you-gaze-long-into-abyss3.event-preload-probe";
    private const int MaxApplyHistory = 50;
    private const int MaxLoggedEmptyApplies = 3;

    private static readonly object Gate = new();
    private static readonly Queue<EventRecordApplyEntryDto> ApplyHistory = new();

    private static bool _installed;
    private static Harmony? _harmony;
    private static long _totalApplyCount;
    private static long _eventApplyCount;
    private static long _emptyEventApplyCount;
    private static long _nextEntrySeq = 1;

    public static void InstallHooks()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;
        try
        {
            MethodInfo? target = AccessTools.DeclaredMethod(
                typeof(UserData),
                nameof(UserData.Apply),
                new[] { typeof(RecordEntity) });

            if (target == null)
            {
                Plugin.Log.LogWarning("[EventPreloadProbe] Could not find UserData.Apply(RecordEntity).");
                return;
            }

            _harmony = new Harmony(HarmonyId);
            MethodInfo postfix = typeof(EventPreloadProbe).GetMethod(
                nameof(OnUserDataApplyPostfix),
                BindingFlags.NonPublic | BindingFlags.Static)!;

            _harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            Plugin.Log.LogInfo("[EventPreloadProbe] Installed Postfix hook on UserData.Apply(RecordEntity).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EventPreloadProbe] Failed to install hook: {ex.Message}");
        }
    }

    private static void OnUserDataApplyPostfix(RecordEntity? __0)
    {
        try
        {
            lock (Gate)
            {
                _totalApplyCount++;
            }

            if (__0 == null)
            {
                return;
            }

            var fields = new List<EventRecordFieldDeltaDto>();
            InspectUpDown("t_novel_events", __0.t_novel_events, fields);
            InspectUpDown("t_events", __0.t_events, fields);
            InspectUpDown("t_event_stage_effect_levels", __0.t_event_stage_effect_levels, fields);
            InspectUpDown("t_event_timed_parameters", __0.t_event_timed_parameters, fields);
            InspectUpDown("t_event_currencies", __0.t_event_currencies, fields);
            InspectUpDown("t_event_boss_tickets", __0.t_event_boss_tickets, fields);
            InspectUpDown("t_event_battle_stats", __0.t_event_battle_stats, fields);
            InspectUpDown("t_event_story_stages", __0.t_event_story_stages, fields);
            InspectUpDown("t_event_training_stages", __0.t_event_training_stages, fields);
            InspectUpDown("t_event_miner_quests", __0.t_event_miner_quests, fields);
            InspectUpDown("t_event_disaster_quests", __0.t_event_disaster_quests, fields);
            InspectUpDown("t_event_commission_quests", __0.t_event_commission_quests, fields);
            InspectUpDown("t_event_hunt_quests", __0.t_event_hunt_quests, fields);
            InspectUpDown("t_event_speedrun_quests", __0.t_event_speedrun_quests, fields);
            InspectUpDown("t_event_box_gachas", __0.t_event_box_gachas, fields);
            InspectUpDown("t_event_bonus_quests", __0.t_event_bonus_quests, fields);
            InspectUpDown("t_event_bonus_quest_stages", __0.t_event_bonus_quest_stages, fields);

            if (fields.Count == 0)
            {
                return;
            }

            bool hasData = false;
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].UpCount > 0 || fields[i].DownCount > 0)
                {
                    hasData = true;
                    break;
                }
            }

            string scene = SafeActiveSceneName();
            long seq;
            bool shouldLog;

            lock (Gate)
            {
                if (!hasData)
                {
                    _emptyEventApplyCount++;
                    shouldLog = _emptyEventApplyCount <= MaxLoggedEmptyApplies;
                }
                else
                {
                    _eventApplyCount++;
                    shouldLog = true;
                }

                if (!shouldLog)
                {
                    return;
                }

                seq = _nextEntrySeq++;
                var entry = new EventRecordApplyEntryDto
                {
                    Seq = seq,
                    TimestampUtc = DateTimeOffset.UtcNow,
                    ActiveScene = scene,
                    HasData = hasData,
                    Fields = fields
                };

                ApplyHistory.Enqueue(entry);
                while (ApplyHistory.Count > MaxApplyHistory)
                {
                    ApplyHistory.Dequeue();
                }
            }

            var sb = new StringBuilder();
            sb.Append("[EventPreloadProbe] UserData.Apply #")
                .Append(seq)
                .Append(" scene=")
                .Append(scene);
            if (!hasData)
            {
                sb.Append(" (empty)");
            }

            sb.Append(": ");
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(fields[i].Name)
                    .Append("(up=")
                    .Append(fields[i].UpCount)
                    .Append(",down=")
                    .Append(fields[i].DownCount)
                    .Append(')');
            }

            Plugin.Log.LogInfo(sb.ToString());
        }
        catch
        {
            // Never disrupt game logic from a read-only diagnostic probe.
        }
    }

    private static void InspectUpDown<T>(
        string name,
        UpDownEntityBase<T>? entity,
        List<EventRecordFieldDeltaDto> dst)
    {
        if (entity == null)
        {
            return;
        }

        int upCount = 0;
        int downCount = 0;
        try
        {
            if (entity.up != null)
            {
                upCount = entity.up.Length;
            }
        }
        catch
        {
            upCount = -1;
        }

        try
        {
            if (entity.down != null)
            {
                downCount = entity.down.Length;
            }
        }
        catch
        {
            downCount = -1;
        }

        dst.Add(new EventRecordFieldDeltaDto
        {
            Name = name,
            UpCount = upCount,
            DownCount = downCount
        });
    }

    public static EventPreloadProbeResponse CaptureSnapshot(bool includeAllEvents = false)
    {
        var response = new EventPreloadProbeResponse
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            ActiveScene = SafeActiveSceneName(),
            IncludeAllEvents = includeAllEvents
        };

        bool hasServerTime = false;
        Il2CppSystem.DateTime serverNow = default;
        try
        {
            IServerTimeAccessor? timeAccessor = null;
            try
            {
                timeAccessor = Engine.Get<IServerTimeAccessor>();
            }
            catch
            {
                timeAccessor = null;
            }

            AppServerTimeAccessor? appTimeAccessor = null;
            if (timeAccessor == null)
            {
                try
                {
                    appTimeAccessor = Engine.Get<AppServerTimeAccessor>();
                }
                catch
                {
                    appTimeAccessor = null;
                }
            }

            if (timeAccessor != null)
            {
                serverNow = timeAccessor.NowTime;
                hasServerTime = true;
                response.ServerTimeText = serverNow.ToString();
                try
                {
                    response.ServerUnixSeconds = timeAccessor.GetUnixTimeSeconds();
                }
                catch (Exception ex)
                {
                    response.Diagnostics.Add($"GetUnixTimeSeconds failed: {ex.Message}");
                }
            }
            else if (appTimeAccessor != null)
            {
                serverNow = appTimeAccessor.NowTime;
                hasServerTime = true;
                response.ServerTimeText = serverNow.ToString();
                try
                {
                    response.ServerUnixSeconds = appTimeAccessor.GetUnixTimeSeconds();
                }
                catch (Exception ex)
                {
                    response.Diagnostics.Add($"GetUnixTimeSeconds failed: {ex.Message}");
                }
            }
            else
            {
                response.Diagnostics.Add("IServerTimeAccessor/AppServerTimeAccessor is null.");
            }
        }
        catch (Exception ex)
        {
            response.Diagnostics.Add($"Read server time failed: {ex.Message}");
        }

        UserData? userData = null;
        try
        {
            userData = Engine.Get<UserData>();
            response.UserDataReady = userData != null;
        }
        catch (Exception ex)
        {
            response.Diagnostics.Add($"Engine.Get<UserData>() failed: {ex.Message}");
        }

        if (userData != null)
        {
            PopulateStoreCounts(userData, response.Stores, response.Diagnostics);
        }
        else
        {
            response.Diagnostics.Add("UserData is null.");
        }

        MasterDataStore? master = null;
        try
        {
            master = Engine.Get<MasterDataStore>();
            response.MasterDataReady = master != null;
        }
        catch (Exception ex)
        {
            response.Diagnostics.Add($"Engine.Get<MasterDataStore>() failed: {ex.Message}");
        }

        if (master != null)
        {
            PopulateEventSummaries(master, userData, hasServerTime, serverNow, includeAllEvents, response);
        }
        else
        {
            response.Diagnostics.Add("MasterDataStore is null.");
        }

        lock (Gate)
        {
            response.TotalApplyCount = _totalApplyCount;
            response.EventApplyCount = _eventApplyCount;
            response.EmptyEventApplyCount = _emptyEventApplyCount;
            foreach (EventRecordApplyEntryDto entry in ApplyHistory)
            {
                response.RecentRecordApplies.Add(entry);
            }
        }

        return response;
    }

    private static void PopulateStoreCounts(
        UserData userData,
        EventPreloadStoreCountsDto counts,
        List<string> diagnostics)
    {
        try
        {
            EventDataStore? eventStore = userData.EventDataStore;
            if (eventStore != null)
            {
                counts.Events = SafeUpDownCount(eventStore._eventDataStore);
                counts.EventCurrencies = SafeUpDownCount(eventStore._eventCurrencyDataStore);
                counts.EventBossTickets = SafeUpDownCount(eventStore._eventBossTicketDataStore);
                counts.EventTimedParameters = SafeUpDownCount(eventStore._eventTimedParameterDataStore);
                counts.EventStageEffectLevels = SafeUpDownCount(eventStore._eventStageEffectLevelDataStore);
                counts.EventBattleStats = SafeUpDownCount(eventStore._eventBattleStatsDataStore);
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"EventDataStore read failed: {ex.Message}");
        }

        counts.StoryStages = SafeRead(() => userData.StoryEventDataStore?._stageDataStore?.DataList?.Count ?? -1, "StoryEventDataStore", diagnostics);
        counts.TrainingStages = SafeRead(() => userData.TrainingEventDataStore?._stageDataStore?.DataList?.Count ?? -1, "TrainingEventDataStore", diagnostics);
        counts.MinerQuests = SafeRead(() => userData.MiningEventDataStore?._questDataStore?.DataList?.Count ?? -1, "MiningEventDataStore", diagnostics);
        counts.DisasterQuests = SafeRead(() => userData.DisasterEventDataStore?._eventDisasterQuestDataStore?.DataList?.Count ?? -1, "DisasterEventDataStore", diagnostics);
        counts.CommissionQuests = SafeRead(() => userData.CommissionEventDataStore?._eventCommissionQuestDataStore?.DataList?.Count ?? -1, "CommissionEventDataStore", diagnostics);
        counts.HuntQuests = SafeRead(() => userData.HuntEventDataStore?._questDataStore?.DataList?.Count ?? -1, "HuntEventDataStore", diagnostics);
        counts.SpeedRunQuests = SafeRead(() => userData.SpeedRunEventDataStore?._questDataStore?.DataList?.Count ?? -1, "SpeedRunEventDataStore", diagnostics);
        counts.BoxGachas = SafeRead(() => userData.BoxGachaEventDataStore?._eventBoxGachaDataStore?.DataList?.Count ?? -1, "BoxGachaEventDataStore", diagnostics);

        try
        {
            EventBonusQuestDataStore? bonusStore = userData.EventBonusQuestDataStore;
            if (bonusStore != null)
            {
                counts.BonusQuests = SafeUpDownCount(bonusStore._upDownEntityDataStore);
                counts.BonusQuestStages = SafeUpDownCount(bonusStore._stageDataStore);
                counts.BonusQuestAnyActive = bonusStore.AnyActive();
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"EventBonusQuestDataStore read failed: {ex.Message}");
        }
    }

    private static int SafeUpDownCount<TEntity, TData>(UpDownEntityDataStore<TEntity, TData>? store)
        where TData : new()
    {
        try
        {
            return store?.DataList?.Count ?? -1;
        }
        catch
        {
            return -1;
        }
    }

    private static int SafeRead(Func<int> reader, string label, List<string> diagnostics)
    {
        try
        {
            return reader();
        }
        catch (Exception ex)
        {
            diagnostics.Add($"{label} read failed: {ex.Message}");
            return -1;
        }
    }

    private static void PopulateEventSummaries(
        MasterDataStore master,
        UserData? userData,
        bool hasServerTime,
        Il2CppSystem.DateTime serverNow,
        bool includeAllEvents,
        EventPreloadProbeResponse response)
    {
        Il2CppArrayBase<MEvents>? mEvents;
        try
        {
            mEvents = master.GetCache<MEvents>();
        }
        catch (Exception ex)
        {
            response.Diagnostics.Add($"GetCache<MEvents>() failed: {ex.Message}");
            return;
        }

        if (mEvents == null)
        {
            response.Diagnostics.Add("GetCache<MEvents>() returned null.");
            return;
        }

        response.TotalMasterEventCount = mEvents.Length;
        if (!hasServerTime && !includeAllEvents)
        {
            response.Diagnostics.Add("Server time unavailable; skipped default display-period filter (pass ?all=true to inspect all MEvents).");
            return;
        }

        // Lazy master caches per template so each table is fetched at most once.
        Il2CppArrayBase<MEventStoryStages>? storyStages = null;
        bool storyLoaded = false;
        Il2CppArrayBase<MEventTrainingStages>? trainingStages = null;
        bool trainingLoaded = false;
        Il2CppArrayBase<MEventMinerQuests>? minerQuests = null;
        bool minerLoaded = false;
        Il2CppArrayBase<MEventDisasterQuests>? disasterQuests = null;
        bool disasterLoaded = false;
        Il2CppArrayBase<MEventHuntQuests>? huntQuests = null;
        bool huntLoaded = false;
        Il2CppArrayBase<MEventCommissionQuests>? commissionQuests = null;
        bool commissionLoaded = false;
        Il2CppArrayBase<MEventSpeedrunQuests>? speedRunQuests = null;
        bool speedRunLoaded = false;
        Dictionary<long, int>? speedRunStatusById = null;

        for (int i = 0; i < mEvents.Length; i++)
        {
            MEvents? ev = mEvents[i];
            if (ev == null)
            {
                continue;
            }

            bool isOpening = false;
            bool isWithinDisplay = false;
            if (hasServerTime)
            {
                try
                {
                    isOpening = SpecialQuestModel.IsEventOpening(ev, serverNow);
                }
                catch
                {
                    isOpening = false;
                }

                try
                {
                    isWithinDisplay = SpecialQuestModel.IsWithinEventDisplayPeriod(ev, serverNow);
                }
                catch
                {
                    isWithinDisplay = false;
                }
            }

            if (!includeAllEvents && !isOpening && !isWithinDisplay)
            {
                continue;
            }

            var summary = new EventPreloadEventSummaryDto
            {
                EventId = ev.id,
                Type = ev.type,
                TypeName = Enum.IsDefined(typeof(EventType), ev.type) ? ((EventType)ev.type).ToString() : $"Unknown({ev.type})",
                Name = ev.name ?? string.Empty,
                OpenAt = ev.open_at ?? string.Empty,
                EndAt = ev.end_at ?? string.Empty,
                CloseAt = ev.close_at ?? string.Empty,
                IsOpening = isOpening,
                IsWithinDisplayPeriod = isWithinDisplay
            };

            try
            {
                summary.IsEnd = EventCommon.IsEnd(ev.id);
            }
            catch
            {
                summary.IsEnd = null;
            }

            try
            {
                summary.IsClosed = EventCommon.IsClosed(ev.id);
            }
            catch
            {
                summary.IsClosed = null;
            }

            if (userData != null)
            {
                try
                {
                    summary.IsJoined = userData.EventDataStore?.IsJoined(ev.id);
                }
                catch
                {
                    summary.IsJoined = null;
                }

                if (ev.type is >= 1 and <= 11)
                {
                    try
                    {
                        var lockType = (FeatureLockType)(1000 + ev.type);
                        summary.IsFeatureUnlocked = userData.FeatureLockDataStore?.IsAlreadyUnlocked(lockType);
                    }
                    catch
                    {
                        summary.IsFeatureUnlocked = null;
                    }
                }
            }

            try
            {
                switch ((EventType)ev.type)
                {
                    case EventType.Story:
                        if (!storyLoaded)
                        {
                            storyLoaded = true;
                            storyStages = master.GetCache<MEventStoryStages>();
                        }
                        if (storyStages != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            StoryEventDataStore? store = userData?.StoryEventDataStore;
                            for (int j = 0; j < storyStages.Length; j++)
                            {
                                MEventStoryStages? row = storyStages[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.Training:
                        if (!trainingLoaded)
                        {
                            trainingLoaded = true;
                            trainingStages = master.GetCache<MEventTrainingStages>();
                        }
                        if (trainingStages != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            TrainingEventDataStore? store = userData?.TrainingEventDataStore;
                            for (int j = 0; j < trainingStages.Length; j++)
                            {
                                MEventTrainingStages? row = trainingStages[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.Miner:
                        if (!minerLoaded)
                        {
                            minerLoaded = true;
                            minerQuests = master.GetCache<MEventMinerQuests>();
                        }
                        if (minerQuests != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            MiningEventDataStore? store = userData?.MiningEventDataStore;
                            for (int j = 0; j < minerQuests.Length; j++)
                            {
                                MEventMinerQuests? row = minerQuests[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.Mutant:
                        if (!disasterLoaded)
                        {
                            disasterLoaded = true;
                            disasterQuests = master.GetCache<MEventDisasterQuests>();
                        }
                        if (disasterQuests != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            DisasterEventDataStore? store = userData?.DisasterEventDataStore;
                            for (int j = 0; j < disasterQuests.Length; j++)
                            {
                                MEventDisasterQuests? row = disasterQuests[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.Hunt:
                        if (!huntLoaded)
                        {
                            huntLoaded = true;
                            huntQuests = master.GetCache<MEventHuntQuests>();
                        }
                        if (huntQuests != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            HuntEventDataStore? store = userData?.HuntEventDataStore;
                            for (int j = 0; j < huntQuests.Length; j++)
                            {
                                MEventHuntQuests? row = huntQuests[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.Commission:
                        if (!commissionLoaded)
                        {
                            commissionLoaded = true;
                            commissionQuests = master.GetCache<MEventCommissionQuests>();
                        }
                        if (commissionQuests != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            CommissionEventDataStore? store = userData?.CommissionEventDataStore;
                            for (int j = 0; j < commissionQuests.Length; j++)
                            {
                                MEventCommissionQuests? row = commissionQuests[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (store != null)
                                {
                                    counts.AddStatusCode((int)store.GetStatus(row.id));
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = store != null ? counts : null;
                        }
                        break;

                    case EventType.SpeedRun:
                        if (!speedRunLoaded)
                        {
                            speedRunLoaded = true;
                            speedRunQuests = master.GetCache<MEventSpeedrunQuests>();
                            speedRunStatusById = BuildSpeedRunStatusMap(userData?.SpeedRunEventDataStore);
                        }
                        if (speedRunQuests != null)
                        {
                            var counts = new EventStageStatusCountsDto();
                            int total = 0;
                            int missing = 0;
                            for (int j = 0; j < speedRunQuests.Length; j++)
                            {
                                MEventSpeedrunQuests? row = speedRunQuests[j];
                                if (row == null || row.m_event_id != ev.id) continue;
                                total++;
                                if (speedRunStatusById != null)
                                {
                                    if (speedRunStatusById.TryGetValue(row.id, out int statusCode))
                                    {
                                        counts.AddStatusCode(statusCode);
                                    }
                                    else
                                    {
                                        missing++;
                                        counts.Other++;
                                    }
                                }
                            }
                            summary.MasterStageCount = total;
                            summary.StatusCounts = speedRunStatusById != null ? counts : null;
                            if (missing > 0)
                            {
                                response.Diagnostics.Add($"SpeedRun event {ev.id}: {missing}/{total} quests missing from DataList (counted as Other).");
                            }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                summary.Error = ex.Message;
            }

            response.Events.Add(summary);
        }
    }

    private static Dictionary<long, int>? BuildSpeedRunStatusMap(SpeedRunEventDataStore? store)
    {
        var list = store?.DataList;
        if (list == null)
        {
            return null;
        }

        var map = new Dictionary<long, int>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            SpeedRunEventQuestData? data = list[i];
            if (data != null)
            {
                map[data.MEventSpeedrunQuestId] = (int)data.Status;
            }
        }

        return map;
    }

    private static string SafeActiveSceneName()
    {
        try
        {
            return SceneManager.GetActiveScene().name ?? string.Empty;
        }
        catch
        {
            return "<unknown>";
        }
    }
}
