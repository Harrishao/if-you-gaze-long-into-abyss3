using System;
using System.Collections.Generic;
using System.Text.Json;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public static class LootItemClassifier
{
    public const int NetherItemContentType = 31;
    public const long AppraisalLensContentId = 110001;
    public const long MinErosionMaterialId = 200000;
    public const long MinBagContentId = 210000;
    public const long MinRankedBagContentId = 210001;
    public const long MaxRankedBagContentId = 210999;

    public static readonly int[] AutoProbeContentTypes =
    {
        NetherItemContentType, // 31: NetherItem
        70,                    // Weapon
        80,                    // Armor
        90,                    // Accessory
        30,                    // Item
        33                     // LimitedItem
    };

    public static ResolvedItemMetadata ResolveWithAutoProbe(
        IItemMetadataLookup lookup,
        long contentId,
        int? explicitContentType,
        out int resolvedContentType)
    {
        if (lookup == null)
        {
            throw new ArgumentNullException(nameof(lookup));
        }

        if (explicitContentType.HasValue && explicitContentType.Value > 0)
        {
            resolvedContentType = explicitContentType.Value;
            return lookup.Resolve(resolvedContentType, contentId, dropRarityLevel: 0);
        }

        ResolvedItemMetadata? fallback = null;
        for (int i = 0; i < AutoProbeContentTypes.Length; i++)
        {
            int candidateType = AutoProbeContentTypes[i];
            ResolvedItemMetadata candidate = lookup.Resolve(candidateType, contentId, dropRarityLevel: 0);
            if (i == 0)
            {
                fallback = candidate;
            }

            if (!string.IsNullOrWhiteSpace(candidate.Name) ||
                candidate.Rarity != LootRarity.None ||
                candidate.IsEquipmentBagFromMaster == true)
            {
                resolvedContentType = candidateType;
                return candidate;
            }
        }

        resolvedContentType = NetherItemContentType;
        return fallback ?? new ResolvedItemMetadata(string.Empty, LootRarity.None);
    }

    public static bool IsAppraisalLens(int contentType, long contentId) =>
        contentType == NetherItemContentType && contentId == AppraisalLensContentId;

    public static bool IsEquipmentBag(int contentType, long contentId, bool? isEquipmentBagFromMaster)
    {
        if (isEquipmentBagFromMaster.HasValue)
        {
            return isEquipmentBagFromMaster.Value;
        }

        return contentType == NetherItemContentType && contentId >= MinBagContentId;
    }

    public static LootEquipmentType? ResolveEquipmentType(
        bool isEquipmentBag,
        long contentId,
        LootEquipmentType? fromMaster)
    {
        if (!isEquipmentBag)
        {
            return null;
        }

        if (fromMaster.HasValue && fromMaster.Value != LootEquipmentType.Unknown)
        {
            return fromMaster.Value;
        }

        if (contentId < MinBagContentId)
        {
            return LootEquipmentType.Unknown;
        }

        return (contentId % 10) switch
        {
            1 => LootEquipmentType.OneHandSword,
            2 => LootEquipmentType.GreatSword,
            3 => LootEquipmentType.Fists,
            4 => LootEquipmentType.Bow,
            5 => LootEquipmentType.Gun,
            6 => LootEquipmentType.Staff,
            7 => LootEquipmentType.Grimoire,
            8 => LootEquipmentType.Pickel,
            _ => LootEquipmentType.Unknown
        };
    }

    public static int? InferBagRank(bool isEquipmentBag, long contentId)
    {
        if (!isEquipmentBag || contentId < MinRankedBagContentId || contentId > MaxRankedBagContentId)
        {
            return null;
        }

        long offset = contentId - MinRankedBagContentId;
        if ((offset % 100) >= 40)
        {
            return null;
        }

        return (int)(offset / 100);
    }

    public static LootRarity ResolveEffectiveRarity(
        int contentType,
        long contentId,
        int dropRarityLevel,
        LootRarity providerRarity,
        bool isEquipmentBag)
    {
        if (IsAppraisalLens(contentType, contentId))
        {
            return LootRarity.SSR;
        }

        if (isEquipmentBag)
        {
            if (IsValidRarity(providerRarity))
            {
                return providerRarity;
            }

            return InferBagRarity(contentId);
        }

        if (contentType == NetherItemContentType &&
            contentId >= MinErosionMaterialId &&
            contentId < MinBagContentId)
        {
            return IsValidRarity(providerRarity) ? providerRarity : LootRarity.LE;
        }

        if (IsValidRarity(providerRarity))
        {
            return providerRarity;
        }

        if (dropRarityLevel >= (int)LootRarity.R && dropRarityLevel <= (int)LootRarity.Unique)
        {
            return (LootRarity)dropRarityLevel;
        }

        return LootRarity.None;
    }

    public static LootRarity InferBagRarity(long contentId)
    {
        if (contentId < MinRankedBagContentId || contentId > MaxRankedBagContentId)
        {
            return LootRarity.None;
        }

        long offset = contentId - MinRankedBagContentId;
        if ((offset % 100) >= 40)
        {
            return LootRarity.None;
        }

        long tier = (offset % 100) / 10 + 1;
        return tier is >= (long)LootRarity.R and <= (long)LootRarity.LE
            ? (LootRarity)tier
            : LootRarity.None;
    }

    public static string FormatBagRankLabel(int? bagRank) => bagRank switch
    {
        0 => "Rank3",
        1 => "Rank4",
        2 => "Rank5",
        3 => "浸食Rank5",
        4 => "Rank6",
        > 4 => $"Rank{bagRank.Value + 2}",
        _ => string.Empty
    };

    public static string BuildLedgerKey(LootDropEntry drop)
    {
        if (drop.IsEquipmentBag)
        {
            return $"bag:{drop.Rarity}:{drop.EquipmentType ?? 0}";
        }

        return $"item:{drop.ContentType}:{drop.ContentId}";
    }

    public static string FormatRarityLabel(int rarity) => (LootRarity)rarity switch
    {
        LootRarity.R => "R",
        LootRarity.SR => "SR",
        LootRarity.SSR => "SSR",
        LootRarity.LE => "LE",
        LootRarity.Unique => "UQ",
        _ => "Unknown"
    };

    public static string FormatEquipmentTypeLabel(int? equipmentType) => equipmentType switch
    {
        (int)LootEquipmentType.OneHandSword => "片手剑",
        (int)LootEquipmentType.GreatSword => "双手剑",
        (int)LootEquipmentType.Fists => "拳",
        (int)LootEquipmentType.Bow => "弓",
        (int)LootEquipmentType.Gun => "铳",
        (int)LootEquipmentType.Staff => "杖",
        (int)LootEquipmentType.Grimoire => "魔导书",
        (int)LootEquipmentType.Pickel => "镐子",
        (int)LootEquipmentType.Mail => "铠",
        (int)LootEquipmentType.Cloak => "披风",
        (int)LootEquipmentType.WorkWear => "工作服",
        (int)LootEquipmentType.Accessory => "饰品",
        _ => string.Empty
    };

    public static string FormatBagDisplayName(int rarity, int? equipmentType)
    {
        string rarityLabel = FormatRarityLabel(rarity);
        string typeLabel = FormatEquipmentTypeLabel(equipmentType);
        return string.IsNullOrEmpty(typeLabel)
            ? $"{rarityLabel} 装备袋"
            : $"{rarityLabel} {typeLabel} 装备袋";
    }

    public static string BuildFallbackName(
        int contentType,
        long contentId,
        LootRarity rarity,
        bool isEquipmentBag,
        LootEquipmentType? equipType)
    {
        if (IsAppraisalLens(contentType, contentId))
        {
            return "鉴定透镜";
        }

        if (isEquipmentBag)
        {
            return FormatBagDisplayName((int)rarity, equipType.HasValue ? (int)equipType.Value : null);
        }

        if (contentType == NetherItemContentType && contentId >= MinErosionMaterialId && contentId < MinBagContentId)
        {
            return $"侵蚀素材#{contentId}";
        }

        if (contentType == 165)
        {
            return "深渊金币";
        }

        return $"type{contentType}/id{contentId}";
    }

    public static List<RawBattleDrop> DeduplicateDrops(IEnumerable<RawBattleDrop>? drops)
    {
        var result = new List<RawBattleDrop>();
        if (drops == null)
        {
            return result;
        }

        var seenSids = new HashSet<long>();
        foreach (RawBattleDrop drop in drops)
        {
            if (drop.Sid > 0 && !seenSids.Add(drop.Sid))
            {
                continue;
            }

            result.Add(drop);
        }

        return result;
    }

    public static List<RawBattleDrop> ParseStageDetailDrops(string? stageDetailJson)
    {
        if (string.IsNullOrWhiteSpace(stageDetailJson))
        {
            return new List<RawBattleDrop>();
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(stageDetailJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("drops", out JsonElement dropsElement) ||
                dropsElement.ValueKind != JsonValueKind.Array)
            {
                return new List<RawBattleDrop>();
            }

            var rawDrops = new List<RawBattleDrop>();
            foreach (JsonElement item in dropsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                long sid = ReadInt64(item, "sid");
                int contentType = (int)ReadInt64(item, "content_type");
                long contentId = ReadInt64(item, "content_id");
                int amount = (int)ReadInt64(item, "amount");
                int rarityLevel = (int)ReadInt64(item, "rarity_level");
                bool isRareDrop = ReadBool(item, "is_rare_drop");

                rawDrops.Add(new RawBattleDrop(sid, contentType, contentId, amount, rarityLevel, isRareDrop));
            }

            return DeduplicateDrops(rawDrops);
        }
        catch (JsonException)
        {
            return new List<RawBattleDrop>();
        }
        catch (ArgumentException)
        {
            return new List<RawBattleDrop>();
        }
    }

    private static bool IsValidRarity(LootRarity rarity) =>
        rarity >= LootRarity.R && rarity <= LootRarity.Unique;

    private static long ReadInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement property))
        {
            return 0;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out long number))
        {
            return number;
        }

        if (property.ValueKind == JsonValueKind.String && long.TryParse(property.GetString(), out long parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static bool ReadBool(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement property))
        {
            return false;
        }

        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when property.TryGetInt64(out long num) => num != 0,
            JsonValueKind.String when long.TryParse(property.GetString(), out long num) => num != 0,
            JsonValueKind.String => string.Equals(property.GetString(), "true", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}
