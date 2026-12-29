using System;
using System.Collections.Generic;
using Absf;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Project;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Outgame.Event;
using Project.QuestSelect.SpecialQuest;
using Project.User;

namespace IfYouGazeLongIntoAbyss3.EventClearing.Unity;

public static class EventCatalogReader
{
    public static EventClearingCatalogResponse ReadCatalog()
    {
        var response = new EventClearingCatalogResponse();

        bool hasServerTime = TryReadServerTime(out Il2CppSystem.DateTime serverNow, out string? serverTimeText);
        response.ServerTimeText = serverTimeText;

        UserData? userData = SafeGetEngine<UserData>();
        MasterDataStore? master = SafeGetEngine<MasterDataStore>();
        if (master == null || userData == null || !hasServerTime)
        {
            response.Ready = false;
            return response;
        }

        var mEvents = ReadCache<MEvents>(master);
        if (mEvents == null)
        {
            response.Ready = false;
            return response;
        }

        response.Ready = true;

        var displayOrderByEventId = BuildBannerDisplayOrderMap(master);
        var storyStages = ReadCache<MEventStoryStages>(master);
        var storyStore = userData.StoryEventDataStore;

        var itemsWithOrder = new List<(int Order, EventCatalogItemDto Item)>();
        for (int i = 0; i < mEvents.Length; i++)
        {
            MEvents? ev = mEvents[i];
            if (ev == null)
            {
                continue;
            }

            bool isOpening = SafeBool(() => SpecialQuestModel.IsEventOpening(ev, serverNow));
            bool isWithinDisplay = SafeBool(() => SpecialQuestModel.IsWithinEventDisplayPeriod(ev, serverNow));
            if (!isOpening && !isWithinDisplay)
            {
                continue;
            }

            bool isEnd = SafeBool(() => EventCommon.IsEnd(ev.id));
            bool isClosed = SafeBool(() => EventCommon.IsClosed(ev.id));

            string phase;
            if (isOpening && !isEnd)
            {
                phase = "opening";
            }
            else if (isEnd && !isClosed)
            {
                phase = "receivingPeriod";
            }
            else
            {
                phase = "closed";
            }

            bool supported = (EventType)ev.type == EventType.Story;
            string typeName = Enum.IsDefined(typeof(EventType), ev.type)
                ? ((EventType)ev.type).ToString()
                : $"Unknown({ev.type})";

            bool? isJoined = null;
            try
            {
                isJoined = userData.EventDataStore?.IsJoined(ev.id);
            }
            catch
            {
                isJoined = null;
            }

            bool? isUnlocked = null;
            if (ev.type is >= 1 and <= 11)
            {
                try
                {
                    var lockType = (FeatureLockType)(1000 + ev.type);
                    isUnlocked = userData.FeatureLockDataStore?.IsAlreadyUnlocked(lockType);
                }
                catch
                {
                    isUnlocked = null;
                }
            }

            EventProgressDto progress = supported
                ? ComputeStoryEventProgress(ev.id, storyStages, storyStore)
                : new EventProgressDto();

            bool canStart = true;
            string? unavailableReason = null;
            if (!supported)
            {
                canStart = false;
                unavailableReason = "当前活动模板暂不支持";
            }
            else if (!string.Equals(phase, "opening", StringComparison.Ordinal))
            {
                canStart = false;
                unavailableReason = string.Equals(phase, "receivingPeriod", StringComparison.Ordinal)
                    ? "活动处于报酬领取期间"
                    : "活动已结束";
            }
            else if (isUnlocked == false)
            {
                canStart = false;
                unavailableReason = "功能尚未解锁";
            }
            else if (storyStages == null || storyStore == null)
            {
                canStart = false;
                unavailableReason = "活动进度尚未就绪";
            }
            else if (progress.Total > 0 && progress.Cleared >= progress.Total)
            {
                canStart = false;
                unavailableReason = "所有关卡已首通";
            }

            var dto = new EventCatalogItemDto
            {
                EventId = ev.id,
                Type = ev.type,
                TypeName = typeName,
                Name = ev.name ?? string.Empty,
                Phase = phase,
                OpenAt = ev.open_at ?? string.Empty,
                EndAt = ev.end_at ?? string.Empty,
                CloseAt = ev.close_at ?? string.Empty,
                Supported = supported,
                IsFeatureUnlocked = isUnlocked,
                IsJoined = isJoined,
                CanStart = canStart,
                UnavailableReason = unavailableReason,
                Progress = progress
            };

            int order = displayOrderByEventId.TryGetValue(ev.id, out int bannerOrder) ? bannerOrder : int.MaxValue;
            itemsWithOrder.Add((order, dto));
        }

        itemsWithOrder.Sort((a, b) =>
        {
            int cmp = a.Order.CompareTo(b.Order);
            if (cmp != 0)
            {
                return cmp;
            }

            return b.Item.EventId.CompareTo(a.Item.EventId);
        });

        for (int i = 0; i < itemsWithOrder.Count; i++)
        {
            response.Events.Add(itemsWithOrder[i].Item);
        }

        return response;
    }

    public static bool TryFindEvent(long eventId, out EventCatalogItemDto? item, out bool ready)
    {
        EventClearingCatalogResponse catalog = ReadCatalog();
        ready = catalog.Ready;
        item = null;
        if (!ready)
        {
            return false;
        }

        for (int i = 0; i < catalog.Events.Count; i++)
        {
            if (catalog.Events[i].EventId == eventId)
            {
                item = catalog.Events[i];
                return true;
            }
        }

        return false;
    }

    private static Il2CppArrayBase<T>? ReadCache<T>(MasterDataStore master)
    {
        // TryGetCache 的 out 参数会实例化抽象 Il2CppArrayBase<T>。GetCache 正确包装原生数组。
        try
        {
            return master.GetCache<T>();
        }
        catch (Il2CppException ex) when (ex.Message.Contains("KeyNotFoundException", StringComparison.Ordinal))
        {
            // 标题画面已经能取得 MasterDataStore，但表还未装入。
            return null;
        }
    }

    private static Dictionary<long, int> BuildBannerDisplayOrderMap(MasterDataStore master)
    {
        var map = new Dictionary<long, int>();
        var banners = ReadCache<MEventBanners>(master);
        if (banners == null)
        {
            return map;
        }

        for (int i = 0; i < banners.Length; i++)
        {
            MEventBanners? b = banners[i];
            if (b == null)
            {
                continue;
            }

            if (!map.TryGetValue(b.m_event_id, out int existing) || b.display_order < existing)
            {
                map[b.m_event_id] = b.display_order;
            }
        }

        return map;
    }

    private static EventProgressDto ComputeStoryEventProgress(
        long eventId,
        Il2CppArrayBase<MEventStoryStages>? storyStages,
        StoryEventDataStore? store)
    {
        var progress = new EventProgressDto();
        if (storyStages == null || store == null)
        {
            return progress;
        }

        for (int i = 0; i < storyStages.Length; i++)
        {
            MEventStoryStages? row = storyStages[i];
            if (row == null || row.m_event_id != eventId)
            {
                continue;
            }

            progress.Total++;
            bool isStory = (Project.StoryEvent.StageType)row.type == Project.StoryEvent.StageType.Novel;
            if (isStory)
            {
                progress.StoryTotal++;
            }
            else
            {
                progress.BattleTotal++;
            }

            StoryEventStageStatus status;
            try
            {
                status = store.GetStatus(row.id);
            }
            catch
            {
                status = StoryEventStageStatus.Unreleased;
            }

            switch (status)
            {
                case StoryEventStageStatus.Cleared:
                    progress.Cleared++;
                    if (isStory) progress.StoryCleared++;
                    else progress.BattleCleared++;
                    break;
                case StoryEventStageStatus.UnCleared:
                    progress.UnCleared++;
                    if (isStory) progress.PendingUnlockedStories++;
                    else progress.PendingUnlockedBattles++;
                    break;
                case StoryEventStageStatus.Unseen:
                    progress.Unseen++;
                    if (isStory) progress.PendingUnlockedStories++;
                    else progress.PendingUnlockedBattles++;
                    break;
                default:
                    progress.Unreleased++;
                    break;
            }
        }

        return progress;
    }

    private static bool TryReadServerTime(out Il2CppSystem.DateTime now, out string? timeText)
    {
        now = default;
        timeText = null;
        try
        {
            IServerTimeAccessor? accessor = SafeGetEngine<IServerTimeAccessor>();
            if (accessor != null)
            {
                now = accessor.NowTime;
                timeText = now.ToString();
                return true;
            }

            AppServerTimeAccessor? appAccessor = SafeGetEngine<AppServerTimeAccessor>();
            if (appAccessor != null)
            {
                now = appAccessor.NowTime;
                timeText = now.ToString();
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static T? SafeGetEngine<T>() where T : class
    {
        try
        {
            return Engine.Get<T>();
        }
        catch
        {
            return null;
        }
    }

    private static bool SafeBool(Func<bool> reader)
    {
        try
        {
            return reader();
        }
        catch
        {
            return false;
        }
    }
}
