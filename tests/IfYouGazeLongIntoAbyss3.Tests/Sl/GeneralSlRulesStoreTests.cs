using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class GeneralSlRulesStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _rulesPath;
    private readonly string _legacyPath;

    public GeneralSlRulesStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "iyglia3-gensl-rules-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _rulesPath = Path.Combine(_tempDir, "general-sl-rules.json");
        _legacyPath = Path.Combine(_tempDir, "general-sl-condition.json");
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

    private static GeneralSlRule MakeItemRule(string id, string name, long contentId, bool enabled = true, int? contentType = 0) => new()
    {
        Id = id,
        Name = name,
        Enabled = enabled,
        Condition = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { contentId, contentId },
            ContentType = contentType,
            MinCount = 1
        }
    };

    [Fact]
    public void MissingFiles_StartsEmptySchemaV2()
    {
        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        GeneralSlRulesDocument doc = store.Load();

        Assert.Equal(2, doc.SchemaVersion);
        Assert.Empty(doc.Rules);
    }

    [Fact]
    public void CrudToggleCopyAndReload_WorkAtomicallyAndReturnDeepClones()
    {
        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        store.Load();

        Assert.True(store.AddRule(MakeItemRule("", "  弓  ", 14000500), out GeneralSlRule? created1, out List<string> errors1));
        Assert.Empty(errors1);
        Assert.NotNull(created1);
        Assert.False(string.IsNullOrWhiteSpace(created1!.Id));
        Assert.Equal("弓", created1.Name);
        Assert.Null(created1.Condition!.ContentType);
        Assert.Equal(new[] { 14000500L }, created1.Condition.ContentIds);

        // Mutating returned clone must not alter stored state.
        created1.Condition.ContentIds!.Add(999999);

        Assert.True(store.AddRule(MakeItemRule(created1.Id, "杖", 14000600, enabled: false), out GeneralSlRule? created2, out List<string> errors2));
        Assert.Empty(errors2);
        Assert.NotEqual(created1.Id, created2!.Id);

        Assert.True(store.SetRuleEnabled(created2.Id, true, out GeneralSlRule? toggled));
        Assert.True(toggled!.Enabled);

        Assert.True(store.CopyRule(created1.Id, null, out GeneralSlRule? copied));
        Assert.Equal("弓 (副本)", copied!.Name);
        Assert.NotEqual(created1.Id, copied.Id);

        Assert.True(store.UpdateRule(created1.Id, MakeItemRule(created1.Id, "炎之弓", 14000501), out GeneralSlRule? updated, out List<string> updErrors, out bool notFound));
        Assert.False(notFound);
        Assert.Empty(updErrors);
        Assert.Equal("炎之弓", updated!.Name);

        Assert.False(store.UpdateRule("missing", MakeItemRule("missing", "X", 123), out _, out _, out bool missingNotFound));
        Assert.True(missingNotFound);

        Assert.True(store.DeleteRule(copied.Id));
        Assert.False(store.DeleteRule("missing"));

        var reloaded = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        GeneralSlRulesDocument doc = reloaded.Load();
        Assert.Equal(2, doc.Rules.Count);
        Assert.Equal("炎之弓", doc.Rules[0].Name);
        Assert.Equal(new[] { 14000501L }, doc.Rules[0].Condition!.ContentIds);
        Assert.True(doc.Rules[1].Enabled);
        Assert.Equal("杖", doc.Rules[1].Name);
    }

    [Fact]
    public void ReplaceRules_DeduplicatesIds_AndInvalidPayloadPreservesPreviousData()
    {
        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        store.Load();

        var initial = new List<GeneralSlRule>
        {
            MakeItemRule("dup", "规则A", 101),
            MakeItemRule("dup", "规则B", 102)
        };
        Assert.True(store.ReplaceRules(initial, out List<string> errors));
        Assert.Empty(errors);

        GeneralSlRulesDocument snap = store.GetSnapshot();
        Assert.Equal(2, snap.Rules.Count);
        Assert.NotEqual(snap.Rules[0].Id, snap.Rules[1].Id);

        var bad = new List<GeneralSlRule>
        {
            new()
            {
                Id = "bad1",
                Name = "无效",
                Enabled = true,
                Condition = new SlConditionNode { Type = SlConditionTypes.Item, ContentIds = new List<long>(), MinCount = 0 }
            }
        };
        Assert.False(store.ReplaceRules(bad, out List<string> badErrors));
        Assert.NotEmpty(badErrors);
        Assert.Equal(2, store.GetSnapshot().Rules.Count);
    }

    [Fact]
    public void Load_MigratesLegacyConditionOnlyWhenRulesFileMissing()
    {
        var legacyDoc = new GeneralSlConditionDocument
        {
            SchemaVersion = 1,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            Condition = new SlConditionNode
            {
                Type = SlConditionTypes.Item,
                ContentIds = new List<long> { 14000500, 14000500 },
                ContentType = 0,
                MinCount = 1
            }
        };
        File.WriteAllText(_legacyPath, JsonSerializer.Serialize(legacyDoc, SlJsonOptions.Indented));

        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        GeneralSlRulesDocument migrated = store.Load();

        Assert.True(File.Exists(_rulesPath));
        Assert.True(File.Exists(_legacyPath));
        Assert.Single(migrated.Rules);
        Assert.Equal(GeneralSlRulesStore.DefaultLegacyRuleName, migrated.Rules[0].Name);
        Assert.True(migrated.Rules[0].Enabled);
        Assert.Equal(new[] { 14000500L }, migrated.Rules[0].Condition!.ContentIds);
        Assert.Null(migrated.Rules[0].Condition!.ContentType);

        // Once general-sl-rules.json exists, clearing it must not re-migrate from legacy file.
        Assert.True(store.ReplaceRules(new List<GeneralSlRule>(), out _));
        var reloaded = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        Assert.Empty(reloaded.Load().Rules);
    }

    [Fact]
    public void CorruptFile_RecoversToEmptyWithWarning()
    {
        File.WriteAllText(_rulesPath, "{broken");
        var warnings = new List<string>();
        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);

        GeneralSlRulesDocument doc = store.Load(warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Empty(doc.Rules);
    }

    [Fact]
    public void LegacyProjection_CombinesEnabledRulesAsOr_AndWritesSingleSource()
    {
        var store = new GeneralSlRulesStore(_rulesPath, _legacyPath);
        store.Load();

        Assert.Null(store.GetLegacyConditionSnapshot().Condition);

        Assert.True(store.AddRule(MakeItemRule("r1", "规则1", 101, enabled: true), out _, out _));
        Assert.Equal(SlConditionTypes.Item, store.GetLegacyConditionSnapshot().Condition!.Type);

        Assert.True(store.AddRule(MakeItemRule("r2", "规则2", 102, enabled: false), out _, out _));
        Assert.Equal(SlConditionTypes.Item, store.GetLegacyConditionSnapshot().Condition!.Type);

        Assert.True(store.SetRuleEnabled("r2", true, out _));
        SlConditionNode? projected = store.GetLegacyConditionSnapshot().Condition;
        Assert.NotNull(projected);
        Assert.Equal(SlConditionTypes.Or, projected!.Type);
        Assert.Equal(2, projected.Children!.Count);

        var single = new SlConditionNode
        {
            Type = SlConditionTypes.Item,
            ContentIds = new List<long> { 200 },
            MinCount = 1
        };
        Assert.True(store.SaveLegacyCondition(single, out GeneralSlConditionDocument? saved, out List<string> errors));
        Assert.Empty(errors);
        Assert.NotNull(saved!.Condition);
        Assert.Single(store.GetSnapshot().Rules);
        Assert.Equal(GeneralSlRulesStore.DefaultLegacyRuleName, store.GetSnapshot().Rules[0].Name);

        GeneralSlConditionDocument cleared = store.ClearLegacyCondition();
        Assert.Null(cleared.Condition);
        Assert.Empty(store.GetSnapshot().Rules);
    }
}
