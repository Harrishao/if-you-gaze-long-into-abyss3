using System;
using System.Collections.Generic;
using System.IO;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class GeneralSlConditionStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _filePath;

    public GeneralSlConditionStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "iyglia3-gensl-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _filePath = Path.Combine(_tempDir, "general-sl-condition.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private static SlConditionNode SampleCondition() => new()
    {
        Type = SlConditionTypes.Or,
        Children = new List<SlConditionNode>
        {
            new()
            {
                Type = SlConditionTypes.And,
                Children = new List<SlConditionNode>
                {
                    new()
                    {
                        Type = SlConditionTypes.Item,
                        ContentIds = new List<long> { 14000500, 14000500 },
                        ContentType = 0,
                        Label = "LE 弓",
                        MinCount = 1
                    },
                    new()
                    {
                        Type = SlConditionTypes.Not,
                        Child = new SlConditionNode
                        {
                            Type = SlConditionTypes.Item,
                            ContentIds = new List<long> { 999 },
                            MinCount = 1
                        }
                    }
                }
            },
            new()
            {
                Type = SlConditionTypes.EquipmentBag,
                Rarity = (int)LootRarity.LE,
                EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow },
                MinCount = 1
            }
        }
    };

    [Fact]
    public void MissingFile_DefaultsToNullCondition()
    {
        var store = new GeneralSlConditionStore(_filePath);
        GeneralSlConditionDocument doc = store.Load();

        Assert.Equal(1, doc.SchemaVersion);
        Assert.Null(doc.Condition);
    }

    [Fact]
    public void SaveAndReload_RoundtripsNormalizedTree_AndReturnsDeepClone()
    {
        var store = new GeneralSlConditionStore(_filePath);
        Assert.True(store.SaveCondition(SampleCondition(), out GeneralSlConditionDocument? saved, out List<string> errors));
        Assert.Empty(errors);
        Assert.NotNull(saved);
        Assert.NotNull(saved!.Condition);

        // Mutating returned snapshot must not affect stored state.
        saved.Condition!.Children![0].Children![0].ContentIds!.Add(123456);

        var reloaded = new GeneralSlConditionStore(_filePath);
        GeneralSlConditionDocument doc = reloaded.Load();
        Assert.NotNull(doc.Condition);
        SlConditionNode itemLeaf = doc.Condition!.Children![0].Children![0];
        Assert.Equal(new[] { 14000500L }, itemLeaf.ContentIds);
        Assert.Null(itemLeaf.ContentType);
        Assert.Equal(SlConditionTypes.Not, doc.Condition!.Children![0].Children![1].Type);
        Assert.Equal(SlConditionTypes.EquipmentBag, doc.Condition!.Children![1].Type);
    }

    [Fact]
    public void CorruptFile_RecoversToNullWithWarning()
    {
        File.WriteAllText(_filePath, "{broken-json");
        var warnings = new List<string>();
        var store = new GeneralSlConditionStore(_filePath);

        GeneralSlConditionDocument doc = store.Load(warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Null(doc.Condition);
    }

    [Fact]
    public void InvalidCondition_RejectsSaveAndPreservesPreviousData()
    {
        var store = new GeneralSlConditionStore(_filePath);
        Assert.True(store.SaveCondition(SampleCondition(), out _, out _));

        var invalid = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long>(),
            MinCount = 0
        };

        Assert.False(store.SaveCondition(invalid, out GeneralSlConditionDocument? saved, out List<string> errors));
        Assert.Null(saved);
        Assert.NotEmpty(errors);

        GeneralSlConditionDocument current = store.GetSnapshot();
        Assert.NotNull(current.Condition);
        Assert.Equal(SlConditionTypes.Or, current.Condition!.Type);
    }

    [Fact]
    public void SaveNullAndClearCondition_PersistEmptyCondition()
    {
        var store = new GeneralSlConditionStore(_filePath);
        Assert.True(store.SaveCondition(SampleCondition(), out _, out _));

        Assert.True(store.SaveCondition(null, out GeneralSlConditionDocument? clearedViaSave, out List<string> errors));
        Assert.Empty(errors);
        Assert.Null(clearedViaSave!.Condition);

        var reloaded1 = new GeneralSlConditionStore(_filePath);
        Assert.Null(reloaded1.Load().Condition);

        Assert.True(reloaded1.SaveCondition(SampleCondition(), out _, out _));
        GeneralSlConditionDocument cleared = reloaded1.ClearCondition();
        Assert.Null(cleared.Condition);

        var reloaded2 = new GeneralSlConditionStore(_filePath);
        Assert.Null(reloaded2.Load().Condition);
    }
}
