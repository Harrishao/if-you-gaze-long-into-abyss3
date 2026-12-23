using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public sealed class LootStatsAggregator
{
    private readonly Dictionary<string, LootLedgerEntry> _nether1Index = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LootLedgerEntry> _nether2Index = new(StringComparer.Ordinal);

    public LootStatsDocument Document { get; private set; } = new();

    public void LoadFrom(LootStatsDocument? document)
    {
        Document = NormalizeDocument(document);
        RebuildIndex(Document.Buckets.Nether1, _nether1Index);
        RebuildIndex(Document.Buckets.Nether2, _nether2Index);
    }

    public void Clear(string? bucket = null)
    {
        string normalized = (bucket ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized == "nether1")
        {
            Document.Buckets.Nether1 = new NetherLootStatsBucket();
            _nether1Index.Clear();
        }
        else if (normalized == "nether2")
        {
            Document.Buckets.Nether2 = new NetherLootStatsBucket();
            _nether2Index.Clear();
        }
        else
        {
            Document.Buckets.Nether1 = new NetherLootStatsBucket();
            Document.Buckets.Nether2 = new NetherLootStatsBucket();
            _nether1Index.Clear();
            _nether2Index.Clear();
        }

        Document.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public bool RecordCapture(LootCaptureRecord record)
    {
        if (record == null || !LootSourceClassifier.IsNetherSource(record.Source))
        {
            return false;
        }

        bool isNether2 = string.Equals(record.Source, nameof(LootSourceKind.Nether2), StringComparison.Ordinal);
        NetherLootStatsBucket bucket = isNether2 ? Document.Buckets.Nether2 : Document.Buckets.Nether1;
        Dictionary<string, LootLedgerEntry> index = isNether2 ? _nether2Index : _nether1Index;

        bucket.TotalBattles++;

        int highestBagRarity = 0;
        bool hasAppraisalLens = false;
        var seenKeysInBattle = new HashSet<string>(StringComparer.Ordinal);

        if (record.Drops != null)
        {
            for (int i = 0; i < record.Drops.Count; i++)
            {
                LootDropEntry drop = record.Drops[i];
                if (drop == null)
                {
                    continue;
                }

                if (drop.IsEquipmentBag && drop.Rarity > highestBagRarity)
                {
                    highestBagRarity = drop.Rarity;
                }

                if (drop.IsAppraisalLens)
                {
                    hasAppraisalLens = true;
                }

                int amount = Math.Max(0, drop.Amount);
                bucket.TotalDropAmount += amount;

                string key = LootItemClassifier.BuildLedgerKey(drop);
                bool firstAppearanceInBattle = seenKeysInBattle.Add(key);

                if (index.TryGetValue(key, out LootLedgerEntry? existing))
                {
                    existing.TotalAmount += amount;
                    if (firstAppearanceInBattle)
                    {
                        existing.BattleAppearCount++;
                    }

                    existing.LastSeenUtc = record.CapturedAtUtc;
                    existing.UpdateSeq = ++bucket.NextUpdateSeq;

                    if (!drop.IsEquipmentBag && !string.IsNullOrWhiteSpace(drop.Name))
                    {
                        existing.DisplayName = drop.Name;
                    }
                }
                else
                {
                    var entry = new LootLedgerEntry
                    {
                        Key = key,
                        Kind = drop.IsEquipmentBag ? "bag" : "item",
                        ContentType = drop.ContentType,
                        ContentId = drop.IsEquipmentBag ? null : drop.ContentId,
                        Rarity = drop.Rarity,
                        EquipmentType = drop.IsEquipmentBag ? drop.EquipmentType : null,
                        DisplayName = drop.IsEquipmentBag
                            ? LootItemClassifier.FormatBagDisplayName(drop.Rarity, drop.EquipmentType)
                            : drop.Name,
                        TotalAmount = amount,
                        BattleAppearCount = 1,
                        FirstSeenUtc = record.CapturedAtUtc,
                        LastSeenUtc = record.CapturedAtUtc,
                        UpdateSeq = ++bucket.NextUpdateSeq
                    };

                    index[key] = entry;
                    bucket.Items.Add(entry);
                }
            }
        }

        IncrementHighestBagRarity(bucket.HighestBagRarityBattles, highestBagRarity);
        if (hasAppraisalLens)
        {
            bucket.AppraisalLensBattles++;
        }

        Document.UpdatedAtUtc = record.CapturedAtUtc;
        return true;
    }

    public NetherLootStatsBucket BuildCombinedBucket()
    {
        NetherLootStatsBucket n1 = Document.Buckets.Nether1;
        NetherLootStatsBucket n2 = Document.Buckets.Nether2;

        var combined = new NetherLootStatsBucket
        {
            TotalBattles = n1.TotalBattles + n2.TotalBattles,
            TotalDropAmount = n1.TotalDropAmount + n2.TotalDropAmount,
            HighestBagRarityBattles = new HighestBagRarityCounts
            {
                None = n1.HighestBagRarityBattles.None + n2.HighestBagRarityBattles.None,
                R = n1.HighestBagRarityBattles.R + n2.HighestBagRarityBattles.R,
                Sr = n1.HighestBagRarityBattles.Sr + n2.HighestBagRarityBattles.Sr,
                Ssr = n1.HighestBagRarityBattles.Ssr + n2.HighestBagRarityBattles.Ssr,
                Le = n1.HighestBagRarityBattles.Le + n2.HighestBagRarityBattles.Le,
                Unique = n1.HighestBagRarityBattles.Unique + n2.HighestBagRarityBattles.Unique
            },
            AppraisalLensBattles = n1.AppraisalLensBattles + n2.AppraisalLensBattles,
            NextUpdateSeq = Math.Max(n1.NextUpdateSeq, n2.NextUpdateSeq)
        };

        var mergedIndex = new Dictionary<string, LootLedgerEntry>(StringComparer.Ordinal);
        MergeBucketItems(n1, combined.Items, mergedIndex);
        MergeBucketItems(n2, combined.Items, mergedIndex);

        return combined;
    }

    public LootStatsDocument CreateSnapshot() => new()
    {
        SchemaVersion = Document.SchemaVersion,
        UpdatedAtUtc = Document.UpdatedAtUtc,
        Buckets = new LootStatsBuckets
        {
            Nether1 = Document.Buckets.Nether1.Clone(),
            Nether2 = Document.Buckets.Nether2.Clone()
        }
    };

    public static double ComputeRatePercent(long count, long totalBattles) =>
        totalBattles > 0 ? 100.0 * count / totalBattles : 0.0;

    private static void IncrementHighestBagRarity(HighestBagRarityCounts counts, int rarity)
    {
        switch ((LootRarity)rarity)
        {
            case LootRarity.R:
                counts.R++;
                break;
            case LootRarity.SR:
                counts.Sr++;
                break;
            case LootRarity.SSR:
                counts.Ssr++;
                break;
            case LootRarity.LE:
                counts.Le++;
                break;
            case LootRarity.Unique:
                counts.Unique++;
                break;
            default:
                counts.None++;
                break;
        }
    }

    private static void MergeBucketItems(
        NetherLootStatsBucket source,
        List<LootLedgerEntry> targetList,
        Dictionary<string, LootLedgerEntry> index)
    {
        for (int i = 0; i < source.Items.Count; i++)
        {
            LootLedgerEntry item = source.Items[i];
            if (index.TryGetValue(item.Key, out LootLedgerEntry? existing))
            {
                existing.TotalAmount += item.TotalAmount;
                existing.BattleAppearCount += item.BattleAppearCount;
                if (item.FirstSeenUtc < existing.FirstSeenUtc)
                {
                    existing.FirstSeenUtc = item.FirstSeenUtc;
                }

                if (item.LastSeenUtc >= existing.LastSeenUtc)
                {
                    existing.LastSeenUtc = item.LastSeenUtc;
                    if (!string.IsNullOrWhiteSpace(item.DisplayName))
                    {
                        existing.DisplayName = item.DisplayName;
                    }
                }

                if (item.UpdateSeq > existing.UpdateSeq)
                {
                    existing.UpdateSeq = item.UpdateSeq;
                }
            }
            else
            {
                LootLedgerEntry clone = item.Clone();
                index[clone.Key] = clone;
                targetList.Add(clone);
            }
        }
    }

    private static LootStatsDocument NormalizeDocument(LootStatsDocument? doc)
    {
        var normalized = doc ?? new LootStatsDocument();
        normalized.SchemaVersion = normalized.SchemaVersion <= 0 ? 1 : normalized.SchemaVersion;
        normalized.Buckets ??= new LootStatsBuckets();
        normalized.Buckets.Nether1 ??= new NetherLootStatsBucket();
        normalized.Buckets.Nether2 ??= new NetherLootStatsBucket();
        normalized.Buckets.Nether1.HighestBagRarityBattles ??= new HighestBagRarityCounts();
        normalized.Buckets.Nether2.HighestBagRarityBattles ??= new HighestBagRarityCounts();
        normalized.Buckets.Nether1.Items ??= new List<LootLedgerEntry>();
        normalized.Buckets.Nether2.Items ??= new List<LootLedgerEntry>();
        return normalized;
    }

    private static void RebuildIndex(NetherLootStatsBucket bucket, Dictionary<string, LootLedgerEntry> index)
    {
        index.Clear();
        long maxSeq = bucket.NextUpdateSeq;
        var validItems = new List<LootLedgerEntry>(bucket.Items.Count);

        for (int i = 0; i < bucket.Items.Count; i++)
        {
            LootLedgerEntry? entry = bucket.Items[i];
            if (entry == null || string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            if (entry.UpdateSeq > maxSeq)
            {
                maxSeq = entry.UpdateSeq;
            }

            if (index.TryGetValue(entry.Key, out LootLedgerEntry? duplicate))
            {
                duplicate.TotalAmount += entry.TotalAmount;
                duplicate.BattleAppearCount += entry.BattleAppearCount;
                if (entry.FirstSeenUtc < duplicate.FirstSeenUtc)
                {
                    duplicate.FirstSeenUtc = entry.FirstSeenUtc;
                }

                if (entry.LastSeenUtc >= duplicate.LastSeenUtc)
                {
                    duplicate.LastSeenUtc = entry.LastSeenUtc;
                    if (!string.IsNullOrWhiteSpace(entry.DisplayName))
                    {
                        duplicate.DisplayName = entry.DisplayName;
                    }
                }

                if (entry.UpdateSeq > duplicate.UpdateSeq)
                {
                    duplicate.UpdateSeq = entry.UpdateSeq;
                }
            }
            else
            {
                index[entry.Key] = entry;
                validItems.Add(entry);
            }
        }

        bucket.Items = validItems;
        bucket.NextUpdateSeq = maxSeq;
    }
}
