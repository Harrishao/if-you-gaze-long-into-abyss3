using System;
using System.Collections.Generic;
using System.IO;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class LootPipelineTests : IDisposable
{
    private readonly string _tempDir;

    public LootPipelineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "IYGLIA3_LootPipelineTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class StubMetadataLookup : IItemMetadataLookup
    {
        public ResolvedItemMetadata Resolve(int contentType, long contentId, int dropRarityLevel)
        {
            if (contentType == 31 && contentId == 110001)
                return new ResolvedItemMetadata("鑑定レンズ「装備」", LootRarity.SSR, IsEquipmentBagFromMaster: false);
            if (contentType == 31 && contentId == 210221)
                return new ResolvedItemMetadata("謎の袋(片手剣)", LootRarity.SSR, IsEquipmentBagFromMaster: true, EquipmentTypeFromMaster: LootEquipmentType.OneHandSword);
            return new ResolvedItemMetadata("SecretDropItem", LootRarity.R);
        }
    }

    [Fact]
    public void ProcessBattleCapture_RespectsEnableSwitches()
    {
        bool captureEnabled = false;
        bool statsEnabled = true;
        var (pipeline, captureStore, statsAgg, capturePath, statsPath) = CreatePipeline(
            () => captureEnabled,
            () => statsEnabled);

        var input = CreateNetherInput(DateTimeOffset.UtcNow, "stage-1");
        Assert.Null(pipeline.ProcessBattleCapture(input));
        Assert.False(File.Exists(capturePath));
        Assert.False(File.Exists(statsPath));

        captureEnabled = true;
        statsEnabled = false;
        var rec = pipeline.ProcessBattleCapture(input);
        Assert.NotNull(rec);
        Assert.Equal(1, captureStore.RecentCount);
        Assert.Equal(0, statsAgg.Document.Buckets.Nether1.TotalBattles);
        Assert.False(File.Exists(statsPath));
    }

    [Fact]
    public void ProcessBattleCapture_WritesJsonlForAll_AndStatsOnlyForNether_AndFiresEvent()
    {
        var (pipeline, captureStore, statsAgg, _, statsPath) = CreatePipeline(() => true, () => true);
        var events = new List<LootCaptureRecord>();
        pipeline.OnLootCaptured += events.Add;

        var t0 = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var encounter = new RawBattleCaptureInput(
            t0,
            QuestType: 5,
            QuestId: 99,
            StageType: 1,
            FloorLevel: null,
            FloorIndex: null,
            BattleCategory: LootBattleCategory.Unknown,
            Drops: new[] { new RawBattleDrop(1, 31, 110001, 1, 3, true) },
            CaptureTag: "exp:AAA:5:99");

        var nether1 = CreateNetherInput(t0.AddSeconds(10), "exp:BBB:110:1");

        Assert.NotNull(pipeline.ProcessBattleCapture(encounter));
        Assert.NotNull(pipeline.ProcessBattleCapture(nether1));

        Assert.Equal(2, captureStore.RecentCount);
        Assert.Equal(2, events.Count);
        Assert.Equal(1, statsAgg.Document.Buckets.Nether1.TotalBattles);
        Assert.Equal(0, statsAgg.Document.Buckets.Nether2.TotalBattles);
        Assert.True(File.Exists(statsPath));
    }

    [Fact]
    public void ProcessBattleCapture_DedupesSameCaptureTag_ButAllowsZeroDropRerollWithDifferentTag()
    {
        var (pipeline, captureStore, statsAgg, _, _) = CreatePipeline(() => true, () => true);
        var t0 = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        var zeroDrop1 = new RawBattleCaptureInput(
            t0, 110, 1, 4, 91, 0, LootBattleCategory.Normal, Array.Empty<RawBattleDrop>(), CaptureTag: "exp:111:110:1");
        var zeroDropDup = new RawBattleCaptureInput(
            t0.AddMilliseconds(500), 110, 1, 4, 91, 0, LootBattleCategory.Normal, Array.Empty<RawBattleDrop>(), CaptureTag: "exp:111:110:1");
        var zeroDropReroll = new RawBattleCaptureInput(
            t0.AddMilliseconds(900), 110, 1, 4, 91, 0, LootBattleCategory.Normal, Array.Empty<RawBattleDrop>(), CaptureTag: "exp:222:110:1");

        Assert.NotNull(pipeline.ProcessBattleCapture(zeroDrop1));
        Assert.Null(pipeline.ProcessBattleCapture(zeroDropDup));
        Assert.NotNull(pipeline.ProcessBattleCapture(zeroDropReroll));

        Assert.Equal(2, captureStore.RecentCount);
        Assert.Equal(2, statsAgg.Document.Buckets.Nether1.TotalBattles);
    }

    [Fact]
    public void FormatConciseSummary_DoesNotLeakItemNames()
    {
        var record = new LootCaptureRecord
        {
            CaptureId = 42,
            Source = "Nether1",
            FloorLevel = 91,
            BattleCategory = "MiniBoss",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210221, Amount = 1, Rarity = 3, IsEquipmentBag = true, Name = "謎の袋(片手剣)" },
                new() { ContentType = 31, ContentId = 110001, Amount = 1, Rarity = 3, IsAppraisalLens = true, Name = "鑑定レンズ「装備」" }
            }
        };

        string summary = LootPipeline.FormatConciseSummary(record);

        Assert.Contains("#42", summary);
        Assert.Contains("Nether1", summary);
        Assert.Contains("91", summary);
        Assert.Contains("MiniBoss", summary);
        Assert.Contains("drops=2", summary);
        Assert.Contains("max=SSR", summary);
        Assert.Contains("lens=1", summary);
        Assert.DoesNotContain("謎の袋", summary);
        Assert.DoesNotContain("鑑定レンズ", summary);
    }

    private (LootPipeline, LootCaptureStore, LootStatsAggregator, string, string) CreatePipeline(
        Func<bool> captureEnabled,
        Func<bool> statsEnabled)
    {
        string capturePath = Path.Combine(_tempDir, "loot-captures.jsonl");
        string statsPath = Path.Combine(_tempDir, "loot-stats.json");
        var captureStore = new LootCaptureStore(capturePath);
        var statsStore = new LootStatsStore(statsPath);
        var statsAgg = new LootStatsAggregator();
        var pipeline = new LootPipeline(
            new StubMetadataLookup(),
            captureStore,
            statsAgg,
            statsStore,
            captureEnabled,
            statsEnabled);
        return (pipeline, captureStore, statsAgg, capturePath, statsPath);
    }

    private static RawBattleCaptureInput CreateNetherInput(DateTimeOffset timestamp, string tag) => new(
        timestamp,
        QuestType: 110,
        QuestId: 1001,
        StageType: 4,
        FloorLevel: 91,
        FloorIndex: 2,
        BattleCategory: LootBattleCategory.MiniBoss,
        Drops: new[]
        {
            new RawBattleDrop(9001, 31, 210221, 1, 3, true),
            new RawBattleDrop(9002, 31, 110001, 1, 3, false)
        },
        CaptureTag: tag);
}
