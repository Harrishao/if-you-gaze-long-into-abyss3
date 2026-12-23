using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public enum LootSourceKind
{
    Unknown,
    Nether1,
    Nether2,
    EncounterQuest,
    DisasterQuest,
    ChapterQuest,
    UnionRequest,
    EventQuest,
    Other
}

public static class LootSourceClassifier
{
    public static LootSourceKind FromQuestType(int questType, int stageType) => questType switch
    {
        110 => LootSourceKind.Nether1,
        111 => LootSourceKind.Nether2,
        5 => LootSourceKind.EncounterQuest,
        4 or 102 => LootSourceKind.DisasterQuest,
        2 or 3 => LootSourceKind.ChapterQuest,
        6 => LootSourceKind.UnionRequest,
        >= 100 and <= 108 => LootSourceKind.EventQuest,
        _ => stageType == 4 ? LootSourceKind.Nether1 : LootSourceKind.Other
    };

    public static bool IsNetherSource(LootSourceKind source) =>
        source is LootSourceKind.Nether1 or LootSourceKind.Nether2;

    public static bool IsNetherSource(string? sourceName) =>
        string.Equals(sourceName, nameof(LootSourceKind.Nether1), StringComparison.Ordinal) ||
        string.Equals(sourceName, nameof(LootSourceKind.Nether2), StringComparison.Ordinal);
}

public enum LootBattleCategory
{
    Unknown,
    Normal,
    Boss,
    MiniBoss,
    Event,
    Other
}

public static class LootBattleCategoryMapper
{
    public static LootBattleCategory FromRawNetherFloorType(int rawFloorType) => rawFloorType switch
    {
        0 => LootBattleCategory.Unknown,
        1 => LootBattleCategory.Normal,
        2 => LootBattleCategory.Boss,
        3 => LootBattleCategory.MiniBoss,
        4 => LootBattleCategory.Event,
        _ => LootBattleCategory.Other
    };
}

public enum LootRarity
{
    None = 0,
    R = 1,
    SR = 2,
    SSR = 3,
    LE = 4,
    Unique = 5
}

public enum LootEquipmentType
{
    Unknown = 0,
    OneHandSword = 1010,
    GreatSword = 1020,
    Fists = 1030,
    Bow = 1040,
    Gun = 1050,
    Staff = 1060,
    Grimoire = 1070,
    Pickel = 1080,
    Mail = 2010,
    Cloak = 2020,
    WorkWear = 2030,
    Accessory = 3010
}

public sealed record RawBattleDrop(
    long Sid,
    int ContentType,
    long ContentId,
    int Amount,
    int DropRarityLevel,
    bool IsRareDrop);

public sealed record RawBattleCaptureInput(
    DateTimeOffset CapturedAtUtc,
    int QuestType,
    long QuestId,
    int StageType,
    int? FloorLevel,
    int? FloorIndex,
    LootBattleCategory BattleCategory,
    IReadOnlyList<RawBattleDrop> Drops,
    string CaptureTag = "");

public sealed record ResolvedItemMetadata(
    string Name,
    LootRarity Rarity,
    bool? IsEquipmentBagFromMaster = null,
    LootEquipmentType? EquipmentTypeFromMaster = null);

public interface IItemMetadataLookup
{
    ResolvedItemMetadata Resolve(int contentType, long contentId, int dropRarityLevel);
}

public static class LootJsonOptions
{
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static readonly JsonSerializerOptions Indented = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}

public sealed class LootDropEntry
{
    public long Sid { get; set; }
    public int ContentType { get; set; }
    public long ContentId { get; set; }
    public int Amount { get; set; }
    public int Rarity { get; set; }
    public int DropRarityLevel { get; set; }
    public bool IsRareDrop { get; set; }
    public bool IsEquipmentBag { get; set; }
    public int? EquipmentType { get; set; }
    public int? BagRank { get; set; }
    public bool IsAppraisalLens { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class LootCaptureRecord
{
    public int SchemaVersion { get; set; } = 1;
    public long CaptureId { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
    public string Source { get; set; } = nameof(LootSourceKind.Unknown);
    public int QuestType { get; set; }
    public long QuestId { get; set; }
    public int StageType { get; set; }
    public int? FloorLevel { get; set; }
    public int? FloorIndex { get; set; }
    public string BattleCategory { get; set; } = nameof(LootBattleCategory.Unknown);
    public List<LootDropEntry> Drops { get; set; } = new();
}

public sealed class HighestBagRarityCounts
{
    public long None { get; set; }
    public long R { get; set; }
    public long Sr { get; set; }
    public long Ssr { get; set; }
    public long Le { get; set; }
    public long Unique { get; set; }

    [JsonIgnore]
    public long Total => None + R + Sr + Ssr + Le + Unique;

    public HighestBagRarityCounts Clone() => new()
    {
        None = None,
        R = R,
        Sr = Sr,
        Ssr = Ssr,
        Le = Le,
        Unique = Unique
    };
}

public sealed class LootLedgerEntry
{
    public string Key { get; set; } = string.Empty;
    public string Kind { get; set; } = "item";
    public int ContentType { get; set; }
    public long? ContentId { get; set; }
    public int Rarity { get; set; }
    public int? EquipmentType { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public long TotalAmount { get; set; }
    public long BattleAppearCount { get; set; }
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public long UpdateSeq { get; set; }

    public LootLedgerEntry Clone() => new()
    {
        Key = Key,
        Kind = Kind,
        ContentType = ContentType,
        ContentId = ContentId,
        Rarity = Rarity,
        EquipmentType = EquipmentType,
        DisplayName = DisplayName,
        TotalAmount = TotalAmount,
        BattleAppearCount = BattleAppearCount,
        FirstSeenUtc = FirstSeenUtc,
        LastSeenUtc = LastSeenUtc,
        UpdateSeq = UpdateSeq
    };
}

public sealed class NetherLootStatsBucket
{
    public long TotalBattles { get; set; }
    public long TotalDropAmount { get; set; }
    public HighestBagRarityCounts HighestBagRarityBattles { get; set; } = new();
    public long AppraisalLensBattles { get; set; }
    public long NextUpdateSeq { get; set; }
    public List<LootLedgerEntry> Items { get; set; } = new();

    public NetherLootStatsBucket Clone()
    {
        var copy = new NetherLootStatsBucket
        {
            TotalBattles = TotalBattles,
            TotalDropAmount = TotalDropAmount,
            HighestBagRarityBattles = (HighestBagRarityBattles ?? new HighestBagRarityCounts()).Clone(),
            AppraisalLensBattles = AppraisalLensBattles,
            NextUpdateSeq = NextUpdateSeq,
            Items = new List<LootLedgerEntry>(Items?.Count ?? 0)
        };

        if (Items != null)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i] != null)
                {
                    copy.Items.Add(Items[i].Clone());
                }
            }
        }

        return copy;
    }
}

public sealed class LootStatsBuckets
{
    public NetherLootStatsBucket Nether1 { get; set; } = new();
    public NetherLootStatsBucket Nether2 { get; set; } = new();
}

public sealed class LootStatsDocument
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public LootStatsBuckets Buckets { get; set; } = new();
}
