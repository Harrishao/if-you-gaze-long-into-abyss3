using System;
using System.IO;
using System.Linq;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class LootCaptureStoreTests : IDisposable
{
    private readonly string _tempDir;

    public LootCaptureStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "IYGLIA3_LootCaptureTests_" + Guid.NewGuid().ToString("N"));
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
    public void Append_CompactsOnlyAtMaxPlusSlack_AndRetainsLatestMaxRecords()
    {
        string filePath = Path.Combine(_tempDir, "loot-captures.jsonl");
        var store = new LootCaptureStore(filePath, maxHistory: 5, compactionSlack: 3);

        Assert.Equal(5, store.MaxHistory);
        Assert.Equal(8, store.CompactionThreshold);

        for (int i = 1; i <= 7; i++)
        {
            store.Append(CreateRecord(i));
        }

        Assert.Equal(5, store.RecentCount);
        Assert.Equal(7, store.DiskLineCount);
        Assert.Equal(7, File.ReadAllLines(filePath).Length);
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, store.GetRecent().Select(r => r.CaptureId).ToArray());


        store.Append(CreateRecord(8));

        Assert.Equal(5, store.RecentCount);
        Assert.Equal(5, store.DiskLineCount);
        Assert.Equal(5, File.ReadAllLines(filePath).Length);
        Assert.Equal(new long[] { 4, 5, 6, 7, 8 }, store.GetRecent().Select(r => r.CaptureId).ToArray());
        Assert.False(File.Exists(filePath + ".tmp"));
    }

    [Fact]
    public void Append_Default500AndSlack100_CompactsAt600BackTo500()
    {
        string filePath = Path.Combine(_tempDir, "loot-captures-500.jsonl");
        var store = new LootCaptureStore(filePath, maxHistory: 500, compactionSlack: 100);

        Assert.Equal(500, store.MaxHistory);
        Assert.Equal(600, store.CompactionThreshold);

        for (int i = 1; i <= 599; i++)
        {
            store.Append(CreateRecord(i));
        }

        Assert.Equal(500, store.RecentCount);
        Assert.Equal(599, store.DiskLineCount);
        Assert.Equal(599, File.ReadAllLines(filePath).Length);

        store.Append(CreateRecord(600));

        Assert.Equal(500, store.RecentCount);
        Assert.Equal(500, store.DiskLineCount);
        Assert.Equal(500, File.ReadAllLines(filePath).Length);
        Assert.Equal(101, store.GetRecent()[0].CaptureId);
        Assert.Equal(600, store.GetRecent()[499].CaptureId);
        Assert.False(File.Exists(filePath + ".tmp"));
    }

    [Fact]
    public void Load_SkipsCorruptedLines_ResumesNextId_AndCompactsIfOverThreshold()
    {
        string filePath = Path.Combine(_tempDir, "loot-captures-corrupt.jsonl");
        for (int i = 1; i <= 6; i++)
        {
            // Write raw JSONL lines directly so disk has 6 valid lines + 1 corrupt line (7 >= 6)
            var seeded = CreateRecord(i);
            seeded.CaptureId = i;
            string line = System.Text.Json.JsonSerializer.Serialize(seeded, LootJsonOptions.Compact);
            File.AppendAllText(filePath, line + "\n");
            if (i == 3)
            {
                File.AppendAllText(filePath, "{corrupted json line\n");
            }
        }

        var warnings = new System.Collections.Generic.List<string>();
        var reloaded = new LootCaptureStore(filePath, maxHistory: 4, compactionSlack: 2);
        reloaded.Load(warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Equal(4, reloaded.RecentCount);
        Assert.Equal(4, reloaded.DiskLineCount);
        Assert.Equal(new long[] { 3, 4, 5, 6 }, reloaded.GetRecent().Select(r => r.CaptureId).ToArray());
        Assert.Equal(7, reloaded.NextCaptureId);
        Assert.Equal(4, File.ReadAllLines(filePath).Length);

        // Next auto-assigned CaptureId should be 7
        var next = CreateRecord(0);
        reloaded.Append(next);
        Assert.Equal(7, next.CaptureId);
    }

    [Fact]
    public void Append_PreservesReadableCjkTextWithoutUnicodeEscaping()
    {
        string filePath = Path.Combine(_tempDir, "loot-captures-cjk.jsonl");
        var store = new LootCaptureStore(filePath);
        var record = CreateRecord(1);
        record.Drops.Add(new LootDropEntry
        {
            Sid = 42,
            ContentType = 31,
            ContentId = 110001,
            Amount = 1,
            Rarity = 3,
            IsAppraisalLens = true,
            Name = "鑑定レンズ「装備」"
        });

        store.Append(record);

        string content = File.ReadAllText(filePath);
        Assert.Contains("鑑定レンズ「装備」", content);
        Assert.DoesNotContain("\\u9451", content);
    }

    private static LootCaptureRecord CreateRecord(int questId) => new()
    {
        CapturedAtUtc = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).AddSeconds(questId),
        Source = "Nether1",
        QuestType = 110,
        QuestId = questId,
        StageType = 4,
        FloorLevel = 91,
        FloorIndex = 1,
        BattleCategory = "Normal"
    };
}
