using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class LootStatsAggregatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("EncounterQuest")]
    [InlineData("DisasterQuest")]
    [InlineData("ChapterQuest")]
    [InlineData("UnionRequest")]
    [InlineData("EventQuest")]
    [InlineData("Other")]
    [InlineData("Unknown")]
    public void RecordCapture_IgnoresNonNetherSources(string source)
    {
        var aggregator = new LootStatsAggregator();
        var record = new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = BaseTime,
            Source = source,
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "Lens" }
            }
        };

        bool recorded = aggregator.RecordCapture(record);

        Assert.False(recorded);
        Assert.Equal(0, aggregator.Document.Buckets.Nether1.TotalBattles);
        Assert.Equal(0, aggregator.Document.Buckets.Nether2.TotalBattles);
    }

    [Fact]
    public void RecordCapture_TracksHighestBagRarityPerBattleAndLensBattlesSeparately()
    {
        var aggregator = new LootStatsAggregator();

        // Battle 1: zero drops -> none++
        Assert.True(aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = BaseTime,
            Source = "Nether1",
            Drops = new List<LootDropEntry>()
        }));

        // Battle 2: R bag + SSR bag + 2 lenses -> ONLY ssr++, lensBattles++ (by 1), lens item amount += 2 & appear += 1
        Assert.True(aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 2,
            CapturedAtUtc = BaseTime.AddMinutes(1),
            Source = "Nether1",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210001, Amount = 1, Rarity = 1, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 0, Name = "R bag" },
                new() { ContentType = 31, ContentId = 210221, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 2, Name = "SSR bag" },
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "鑑定レンズ「装備」" },
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "鑑定レンズ「装備」" }
            }
        }));

        // Battle 3: SSR bag + LE bag -> ONLY le++
        Assert.True(aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 3,
            CapturedAtUtc = BaseTime.AddMinutes(2),
            Source = "Nether1",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210224, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1040, BagRank = 2 },
                new() { ContentType = 31, ContentId = 210331, Amount = 1, Rarity = 4, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 3 }
            }
        }));

        var bucket = aggregator.Document.Buckets.Nether1;
        Assert.Equal(3, bucket.TotalBattles);
        Assert.Equal(6, bucket.TotalDropAmount);
        Assert.Equal(1, bucket.HighestBagRarityBattles.None);
        Assert.Equal(0, bucket.HighestBagRarityBattles.R);
        Assert.Equal(1, bucket.HighestBagRarityBattles.Ssr);
        Assert.Equal(1, bucket.HighestBagRarityBattles.Le);
        Assert.Equal(bucket.TotalBattles, bucket.HighestBagRarityBattles.Total);
        Assert.Equal(1, bucket.AppraisalLensBattles);

        var lensItem = Assert.Single(bucket.Items, i => i.Key == "item:31:110001");
        Assert.Equal(2, lensItem.TotalAmount);
        Assert.Equal(1, lensItem.BattleAppearCount);
        Assert.Equal(33.333, LootStatsAggregator.ComputeRatePercent(bucket.AppraisalLensBattles, bucket.TotalBattles), 2);
    }

    [Fact]
    public void RecordCapture_MergesBagRanksAndLocalizationDriftedItemNames()
    {
        var aggregator = new LootStatsAggregator();

        // Same battle drops Rank3 and Rank5 SSR one-hand sword bags -> merge to 1 key, TotalAmount=2, BattleAppearCount=1
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = BaseTime,
            Source = "Nether1",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210021, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 0, Name = "JP bag" },
                new() { ContentType = 31, ContentId = 210221, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 2, Name = "ZH bag" },
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "鑑定レンズ「装備」" }
            }
        });

        // Second battle drops lens with Chinese name -> still same entry
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 2,
            CapturedAtUtc = BaseTime.AddMinutes(5),
            Source = "Nether1",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 110001, Amount = 2, Rarity = 3, IsAppraisalLens = true, Name = "鉴定透镜" }
            }
        });

        var bucket = aggregator.Document.Buckets.Nether1;
        Assert.Equal(2, bucket.Items.Count);

        var bagEntry = Assert.Single(bucket.Items, i => i.Key == "bag:3:1010");
        Assert.Equal("bag", bagEntry.Kind);
        Assert.Null(bagEntry.ContentId);
        Assert.Equal(1010, bagEntry.EquipmentType);
        Assert.Equal(2, bagEntry.TotalAmount);
        Assert.Equal(1, bagEntry.BattleAppearCount);
        Assert.Equal("SSR 片手剑 装备袋", bagEntry.DisplayName);

        var lensEntry = Assert.Single(bucket.Items, i => i.Key == "item:31:110001");
        Assert.Equal(3, lensEntry.TotalAmount);
        Assert.Equal(2, lensEntry.BattleAppearCount);
        Assert.Equal("鉴定透镜", lensEntry.DisplayName);
        Assert.True(lensEntry.UpdateSeq > bagEntry.UpdateSeq);
    }

    [Fact]
    public void BuildCombinedBucket_MergesNether1AndNether2WithoutMutatingOriginals()
    {
        var aggregator = new LootStatsAggregator();

        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = BaseTime,
            Source = "Nether1",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210221, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 2 }
            }
        });
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 2,
            CapturedAtUtc = BaseTime.AddMinutes(1),
            Source = "Nether2",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210021, Amount = 2, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 0 },
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "Lens" }
            }
        });

        var combined = aggregator.BuildCombinedBucket();

        Assert.Equal(1, aggregator.Document.Buckets.Nether1.TotalBattles);
        Assert.Equal(1, aggregator.Document.Buckets.Nether2.TotalBattles);
        Assert.Equal(2, combined.TotalBattles);
        Assert.Equal(4, combined.TotalDropAmount);
        Assert.Equal(2, combined.HighestBagRarityBattles.Ssr);
        Assert.Equal(1, combined.AppraisalLensBattles);

        var bag = Assert.Single(combined.Items, i => i.Key == "bag:3:1010");
        Assert.Equal(3, bag.TotalAmount);
        Assert.Equal(2, bag.BattleAppearCount);
    }

    [Fact]
    public void Clear_SupportsSingleBucketAndAllBuckets()
    {
        var aggregator = new LootStatsAggregator();
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = BaseTime,
            Source = "Nether1",
            Drops = new List<LootDropEntry> { new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "Lens" } }
        });
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 2,
            CapturedAtUtc = BaseTime.AddMinutes(1),
            Source = "Nether2",
            Drops = new List<LootDropEntry> { new() { ContentType = 31, ContentId = 210221, Amount = 1, Rarity = 3, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 2 } }
        });

        aggregator.Clear("nether1");
        Assert.Equal(0, aggregator.Document.Buckets.Nether1.TotalBattles);
        Assert.Empty(aggregator.Document.Buckets.Nether1.Items);
        Assert.Equal(1, aggregator.Document.Buckets.Nether2.TotalBattles);

        // Re-recording into Nether1 starts cleanly without stale index entries.
        aggregator.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 3,
            CapturedAtUtc = BaseTime.AddMinutes(2),
            Source = "Nether1",
            Drops = new List<LootDropEntry> { new() { ContentType = 31, ContentId = 110001, Amount = 2, Rarity = 3, IsAppraisalLens = true, Name = "Lens" } }
        });
        Assert.Equal(1, aggregator.Document.Buckets.Nether1.TotalBattles);
        Assert.Equal(2, Assert.Single(aggregator.Document.Buckets.Nether1.Items).TotalAmount);

        aggregator.Clear();
        Assert.Equal(0, aggregator.Document.Buckets.Nether1.TotalBattles);
        Assert.Equal(0, aggregator.Document.Buckets.Nether2.TotalBattles);
        Assert.Empty(aggregator.Document.Buckets.Nether2.Items);
    }
}
