using System;
using System.Collections.Generic;
using System.IO;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Sl;

public class AbyssSlRulesStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _rulesPath;

    public AbyssSlRulesStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "iyglia3-sl-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _rulesPath = Path.Combine(_tempDir, "abyss-sl-rules.json");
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

    private static SlRule SampleRule(string name = "SSR Bow") => new()
    {
        Name = name,
        Enabled = true,
        Scope = new SlRuleScope { FloorMin = 91, BattleScope = SlBattleScope.Strong },
        Condition = new SlConditionNode
        {
            Type = SlConditionTypes.EquipmentBag,
            Rarity = (int)LootRarity.SSR,
            EquipmentTypes = new List<int> { (int)LootEquipmentType.Bow },
            MinCount = 1
        }
    };

    [Fact]
    public void AddSaveLoadRoundtrip_PreservesRuleContent()
    {
        var store = new AbyssSlRulesStore(_rulesPath);
        Assert.True(store.AddRule(AbyssMode.Nether1, SampleRule(), out SlRule? created, out List<string> errors));
        Assert.Empty(errors);
        Assert.NotNull(created);

        var reloaded = new AbyssSlRulesStore(_rulesPath);
        AbyssSlRulesDocument doc = reloaded.Load();

        Assert.Single(doc.Nether1);
        Assert.Empty(doc.Nether2);
        Assert.Equal(created!.Id, doc.Nether1[0].Id);
        Assert.Equal(91, doc.Nether1[0].Scope.FloorMin);
        Assert.Equal(SlBattleScope.Strong, doc.Nether1[0].Scope.BattleScope);
        Assert.Equal(new[] { (int)LootEquipmentType.Bow }, doc.Nether1[0].Condition!.EquipmentTypes);
    }

    [Fact]
    public void CorruptFile_RecoversToEmptyWithWarning()
    {
        File.WriteAllText(_rulesPath, "{not-valid-json");
        var warnings = new List<string>();
        var store = new AbyssSlRulesStore(_rulesPath);

        AbyssSlRulesDocument doc = store.Load(warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Empty(doc.Nether1);
        Assert.Empty(doc.Nether2);
    }

    [Fact]
    public void SetRuleEnabled_DoesNotLoseRuleConditionOrScope()
    {
        var store = new AbyssSlRulesStore(_rulesPath);
        Assert.True(store.AddRule(AbyssMode.Nether1, SampleRule("Keep Lens"), out SlRule? created, out _));

        Assert.True(store.SetRuleEnabled(AbyssMode.Nether1, created!.Id, false, out SlRule? disabled));
        Assert.False(disabled!.Enabled);
        Assert.Equal(91, disabled.Scope.FloorMin);
        Assert.Equal(SlConditionTypes.EquipmentBag, disabled.Condition!.Type);
        Assert.Equal(new[] { (int)LootEquipmentType.Bow }, disabled.Condition.EquipmentTypes);

        Assert.True(store.SetRuleEnabled(AbyssMode.Nether1, created.Id, true, out SlRule? reenabled));
        Assert.True(reenabled!.Enabled);
        Assert.Equal(new[] { (int)LootEquipmentType.Bow }, reenabled.Condition!.EquipmentTypes);
    }

    [Fact]
    public void CopyRule_SameSetAndCrossSet_CreatesDeepCloneWithNewId()
    {
        var store = new AbyssSlRulesStore(_rulesPath);
        Assert.True(store.AddRule(AbyssMode.Nether1, SampleRule("Original"), out SlRule? original, out _));

        Assert.True(store.CopyRule(AbyssMode.Nether1, original!.Id, AbyssMode.Nether1, null, out SlRule? sameCopy));
        Assert.NotNull(sameCopy);
        Assert.NotEqual(original.Id, sameCopy!.Id);
        Assert.Equal("Original (副本)", sameCopy.Name);

        Assert.True(store.CopyRule(AbyssMode.Nether1, original.Id, AbyssMode.Nether2, "N2 Copy", out SlRule? crossCopy));
        Assert.NotNull(crossCopy);
        Assert.NotEqual(original.Id, crossCopy!.Id);
        Assert.Equal("N2 Copy", crossCopy.Name);

        // Mutating copy snapshot must not affect original stored rule.
        crossCopy.Condition!.EquipmentTypes!.Add((int)LootEquipmentType.Staff);
        AbyssSlRulesDocument doc = store.GetSnapshot();
        Assert.Equal(2, doc.Nether1.Count);
        Assert.Single(doc.Nether2);
        Assert.Single(doc.Nether1[0].Condition!.EquipmentTypes!);
        Assert.Single(doc.Nether2[0].Condition!.EquipmentTypes!);
    }

    [Fact]
    public void UpdateAndDeleteAndReplace_WorkIndependentlyPerMode()
    {
        var store = new AbyssSlRulesStore(_rulesPath);
        Assert.True(store.AddRule(AbyssMode.Nether1, SampleRule("R1"), out SlRule? created, out _));

        SlRule updated = SampleRule("R1 Updated");
        updated.Enabled = false;
        Assert.True(store.UpdateRule(AbyssMode.Nether1, created!.Id, updated, out SlRule? saved, out _, out bool notFound));
        Assert.False(notFound);
        Assert.Equal("R1 Updated", saved!.Name);
        Assert.False(saved.Enabled);

        Assert.True(store.ReplaceRules(AbyssMode.Nether2, new[] { SampleRule("N2 Only") }, out List<string> errors));
        Assert.Empty(errors);
        Assert.Single(store.GetSnapshot().Nether1);
        Assert.Single(store.GetSnapshot().Nether2);

        Assert.True(store.DeleteRule(AbyssMode.Nether1, created.Id));
        Assert.Empty(store.GetSnapshot().Nether1);
        Assert.Single(store.GetSnapshot().Nether2);
    }
}
