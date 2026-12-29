using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public sealed class EventStageStatusCountsDto
{
    public int Unreleased { get; set; }
    public int Unseen { get; set; }
    public int UnCleared { get; set; }
    public int Cleared { get; set; }
    public int Other { get; set; }

    public void AddStatusCode(int code)
    {
        switch (code)
        {
            case 0:
                Unreleased++;
                break;
            case 1:
                Unseen++;
                break;
            case 2:
                UnCleared++;
                break;
            case 99:
                Cleared++;
                break;
            default:
                Other++;
                break;
        }
    }
}

public sealed class EventPreloadStoreCountsDto
{
    public int Events { get; set; } = -1;
    public int EventCurrencies { get; set; } = -1;
    public int EventBossTickets { get; set; } = -1;
    public int EventTimedParameters { get; set; } = -1;
    public int EventStageEffectLevels { get; set; } = -1;
    public int EventBattleStats { get; set; } = -1;

    public int StoryStages { get; set; } = -1;
    public int TrainingStages { get; set; } = -1;
    public int MinerQuests { get; set; } = -1;
    public int DisasterQuests { get; set; } = -1;
    public int CommissionQuests { get; set; } = -1;
    public int HuntQuests { get; set; } = -1;
    public int SpeedRunQuests { get; set; } = -1;

    public int BoxGachas { get; set; } = -1;
    public int BonusQuests { get; set; } = -1;
    public int BonusQuestStages { get; set; } = -1;
    public bool? BonusQuestAnyActive { get; set; }
}

public sealed class EventPreloadEventSummaryDto
{
    public long EventId { get; set; }
    public int Type { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string OpenAt { get; set; } = string.Empty;
    public string EndAt { get; set; } = string.Empty;
    public string CloseAt { get; set; } = string.Empty;
    public bool IsOpening { get; set; }
    public bool IsWithinDisplayPeriod { get; set; }
    public bool? IsEnd { get; set; }
    public bool? IsClosed { get; set; }
    public bool? IsFeatureUnlocked { get; set; }
    public bool? IsJoined { get; set; }
    public int MasterStageCount { get; set; }
    public EventStageStatusCountsDto? StatusCounts { get; set; }
    public string? Error { get; set; }
}

public sealed class EventRecordFieldDeltaDto
{
    public string Name { get; set; } = string.Empty;
    public int UpCount { get; set; }
    public int DownCount { get; set; }
}

public sealed class EventRecordApplyEntryDto
{
    public long Seq { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public string ActiveScene { get; set; } = string.Empty;
    public bool HasData { get; set; }
    public List<EventRecordFieldDeltaDto> Fields { get; set; } = new();
}

public sealed class EventPreloadProbeResponse
{
    public DateTimeOffset CapturedAtUtc { get; set; }
    public string ActiveScene { get; set; } = string.Empty;
    public string? ServerTimeText { get; set; }
    public long? ServerUnixSeconds { get; set; }
    public bool UserDataReady { get; set; }
    public bool MasterDataReady { get; set; }
    public EventPreloadStoreCountsDto Stores { get; set; } = new();
    public bool IncludeAllEvents { get; set; }
    public int TotalMasterEventCount { get; set; }
    public List<EventPreloadEventSummaryDto> Events { get; set; } = new();
    public long TotalApplyCount { get; set; }
    public long EventApplyCount { get; set; }
    public long EmptyEventApplyCount { get; set; }
    public List<EventRecordApplyEntryDto> RecentRecordApplies { get; set; } = new();
    public List<string> Diagnostics { get; set; } = new();
}
