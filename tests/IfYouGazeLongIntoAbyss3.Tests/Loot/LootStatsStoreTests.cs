using System;
using System.Collections.Generic;
using System.IO;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class LootStatsStoreTests : IDisposable
{
    private readonly string _tempDir;

    public LootStatsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "IYGLIA3_LootStatsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsBucketsAndItemsAtomically()
    {
        string path = Path.Combine(_tempDir, "loot-stats.json");
        var store = new LootStatsStore(path);
        var agg = new LootStatsAggregator();
        agg.RecordCapture(new LootCaptureRecord
        {
            CaptureId = 1,
            CapturedAtUtc = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero),
            Source = "Nether2",
            Drops = new List<LootDropEntry>
            {
                new() { ContentType = 31, ContentId = 210331, Amount = 1, Rarity = 4, IsEquipmentBag = true, EquipmentType = 1010, BagRank = 3 },
                new() { ContentType = 31, ContentId = 110001, Amount = 2, Rarity = 3, IsAppraisalLens = true, Name = "鑑定レンズ「装備」" }
            }
        });

        store.Save(agg.CreateSnapshot());
        Assert.False(File.Exists(path + ".tmp"));

        string savedJson = File.ReadAllText(path);
        Assert.DoesNotContain("\"total\":", savedJson);

        var loadedDoc = store.Load();
        var reloadedAgg = new LootStatsAggregator();
        reloadedAgg.LoadFrom(loadedDoc);

        var n2 = reloadedAgg.Document.Buckets.Nether2;
        Assert.Equal(1, n2.TotalBattles);
        Assert.Equal(3, n2.TotalDropAmount);
        Assert.Equal(1, n2.HighestBagRarityBattles.Le);
        Assert.Equal(1, n2.AppraisalLensBattles);
        Assert.Equal(2, n2.Items.Count);
        Assert.Equal(2, n2.NextUpdateSeq);
    }

    [Fact]
    public void Load_CorruptedJson_ReturnsFreshDocumentAndLogsWarning()
    {
        string path = Path.Combine(_tempDir, "loot-stats-bad.json");
        File.WriteAllText(path, "{broken json!!!");
        var warnings = new List<string>();
        var store = new LootStatsStore(path);

        var doc = store.Load(warnings.Add);

        Assert.NotNull(doc);
        Assert.NotEmpty(warnings);
        Assert.Equal(0, doc.Buckets.Nether1.TotalBattles);
        Assert.Equal(0, doc.Buckets.Nether2.TotalBattles);
    }
}
