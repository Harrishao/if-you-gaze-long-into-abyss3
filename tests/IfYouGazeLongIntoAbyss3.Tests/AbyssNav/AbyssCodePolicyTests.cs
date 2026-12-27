using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssCodePolicyTests : IDisposable
{
    private readonly string _tempDir;

    public AbyssCodePolicyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AbyssCodePolicyTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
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
            // Ignore temp cleanup errors.
        }
    }

    private string TempFile(string name = "abyss-code-policy.json") => Path.Combine(_tempDir, name);

    private static AbyssCodeCatalogSnapshot CreateTestCatalog() => new()
    {
        Available = true,
        Codes = new List<AbyssCodeEntryDto>
        {
            new() { Id = 20001, ModeKey = "nether1", Category = 1 },
            new() { Id = 30024, ModeKey = "nether1", Category = 3 },
            new() { Id = 40024, ModeKey = "nether1", Category = 4 },
            new() { Id = 120001, ModeKey = "nether2", Category = 1 },
            new() { Id = 130024, ModeKey = "nether2", Category = 3 },
            new() { Id = 140024, ModeKey = "nether2", Category = 4 }
        },
        CategorySkills = new List<AbyssCodeCategorySkillDto>
        {
            // Intentional ID collision / cross-mode trap: category skills MUST NOT be used for ownership validation.
            new() { Id = 30000, ModeKey = "nether1", Category = 3, Counter = 5 },
            new() { Id = 130001, ModeKey = "nether2", Category = 3, Counter = 5 },
            new() { Id = 999999, ModeKey = "nether1", Category = 3, Counter = 10 }
        }
    };

    [Fact]
    public void CreateDefault_SelectsResearchFirstForEachAbyssAndIsolatesTheTemplates()
    {
        AbyssCodePolicyDocument doc = AbyssCodePolicyDocument.CreateDefault();

        Assert.Equal(1, doc.SchemaVersion);
        Assert.True(doc.Profiles.ContainsKey("nether1"));
        Assert.True(doc.Profiles.ContainsKey("nether2"));
        Assert.Equal(2, doc.Profiles.Count);

        AbyssCodePolicyProfile n1 = doc.GetProfile(AbyssMode.Nether1);
        Assert.True(n1.Enabled);
        Assert.Equal(new[] { 1, 2, 3, 4 }, n1.AllowedCategories);
        Assert.True(n1.PinOverridesColorGate);
        Assert.Equal(new[] { 30024L }, n1.PinIds);
        Assert.Equal(new[] { 40024L }, n1.BanIds);
        Assert.Equal(1.0, n1.System.Passion.Value);
        Assert.Equal(1.0, n1.Erosion.Linear);
        Assert.Equal(new[] { 1.0, 1.8, 2.6, 3.2 }, n1.Advanced.LevelMultipliers);
        Assert.True(n1.Advanced.AllowReplaceOnFull);
        Assert.Equal(0.0, n1.Advanced.ReplaceMinGainThreshold);
        Assert.Equal(0.0, n1.Advanced.RerollThreshold);
        Assert.Equal(0.0, n1.Advanced.DeclineThreshold);

        AbyssCodePolicyProfile n2 = doc.GetProfile(AbyssMode.Nether2);
        Assert.False(n2.Enabled);
        Assert.Empty(n2.PinIds);
        Assert.Empty(n2.BanIds);
        foreach (var mode in new[] { AbyssMode.Nether1, AbyssMode.Nether2 })
        {
            var profile = doc.GetProfile(mode);
            var selected = doc.Presets.Single(p => p.Id == doc.ActivePresetIds[mode.ToKey()]);
            Assert.Equal(mode.ToKey(), selected.SourceMode);
            Assert.Equal("优先研究点，随后战力优先", selected.Name);
            Assert.Equal(100, profile.Meta.ResearchPoint);
            Assert.Equal(0.1, profile.Erosion.Threshold);
            Assert.Equal(50, profile.Effects.DamageUp);
            Assert.Equal(30, profile.Effects.Attack);
            Assert.All(new[] { profile.System.Passion, profile.System.Impact, profile.Position.Front, profile.Position.Back },
                weight => Assert.Equal(AbyssCodeWeightModes.Adaptive, weight.Mode));
            var template = selected.Profile.Clone();
            template.Enabled = profile.Enabled;
            Assert.Equal(JsonSerializer.Serialize(template), JsonSerializer.Serialize(profile));
            Assert.Equal(JsonSerializer.Serialize(profile), JsonSerializer.Serialize(AbyssCodePolicyDocument.CreateDefaultProfile(mode)));
        }

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateDocument(doc, CreateTestCatalog());
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Empty(result.Warnings);
        n1.PinIds.Clear();
        Assert.Equal(new[] { 30024L }, AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1).PinIds);
    }

    [Fact]
    public void JsonRoundTrip_MatchesSection51Schema()
    {
        AbyssCodePolicyDocument doc = AbyssCodePolicyDocument.CreateDefault();
        doc.UpdatedAtUtc = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        string json = JsonSerializer.Serialize(doc, AbyssCodeJsonOptions.Indented);
        using JsonDocument parsed = JsonDocument.Parse(json);
        JsonElement root = parsed.RootElement;

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.True(root.TryGetProperty("updatedAtUtc", out _));
        JsonElement profiles = root.GetProperty("profiles");
        Assert.True(profiles.TryGetProperty("nether1", out JsonElement n1El));
        Assert.True(profiles.TryGetProperty("nether2", out JsonElement n2El));
        Assert.True(n1El.GetProperty("enabled").GetBoolean());
        Assert.False(n2El.GetProperty("enabled").GetBoolean());
        Assert.Equal(40024L, n1El.GetProperty("banIds")[0].GetInt64());
        Assert.Equal("adaptive", n1El.GetProperty("system").GetProperty("passion").GetProperty("mode").GetString());
        Assert.Equal("adaptive", n2El.GetProperty("system").GetProperty("passion").GetProperty("mode").GetString());
        Assert.Equal("adaptive", n2El.GetProperty("position").GetProperty("back").GetProperty("mode").GetString());
        Assert.True(n1El.GetProperty("pinOverridesColorGate").GetBoolean());
        Assert.True(n1El.GetProperty("effects").TryGetProperty("takenDamageDown", out _));
        Assert.True(n1El.GetProperty("effects").TryGetProperty("grantCrest", out _));
        Assert.True(n1El.GetProperty("meta").TryGetProperty("researchPoint", out _));
        Assert.Equal(4, n1El.GetProperty("advanced").GetProperty("levelMultipliers").GetArrayLength());

        JsonElement presets = root.GetProperty("presets");
        Assert.Equal(5, presets.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, presets[0].GetProperty("sourceMode").ValueKind);
        Assert.Contains("均衡战力（示例）", json); // UnsafeRelaxedJsonEscaping keeps CJK unescaped

        AbyssCodePolicyDocument? roundTripped = JsonSerializer.Deserialize<AbyssCodePolicyDocument>(json, AbyssCodeJsonOptions.Compact);
        Assert.NotNull(roundTripped);
        Assert.Equal(doc.SchemaVersion, roundTripped!.SchemaVersion);
        Assert.Equal(doc.UpdatedAtUtc, roundTripped.UpdatedAtUtc);
        Assert.Equal(new[] { 40024L }, roundTripped.GetProfile(AbyssMode.Nether1).BanIds);
        Assert.Equal(AbyssCodeWeightModes.Adaptive, roundTripped.GetProfile(AbyssMode.Nether2).System.Impact.Mode);
        Assert.Equal("preset-default-combat", roundTripped.Presets[0].Id);
        Assert.Null(roundTripped.Presets[0].SourceMode);
    }

    [Fact]
    public void DocumentClone_AndSetProfile_AreDeepAndIsolated()
    {
        AbyssCodePolicyDocument doc = AbyssCodePolicyDocument.CreateDefault();
        AbyssCodePolicyDocument clone = doc.Clone();

        clone.GetProfile(AbyssMode.Nether1).BanIds.Add(20001);
        clone.GetProfile(AbyssMode.Nether1).Effects.Attack = 999.0;
        clone.GetProfile(AbyssMode.Nether1).Advanced.LevelMultipliers[0] = 2.0;
        clone.Presets[0].Name = "Modified";
        clone.Presets[0].Profile.Effects.MaxHp = 50.0;

        Assert.Equal(new[] { 40024L }, doc.GetProfile(AbyssMode.Nether1).BanIds);
        Assert.Equal(30.0, doc.GetProfile(AbyssMode.Nether1).Effects.Attack);
        Assert.Equal(1.0, doc.GetProfile(AbyssMode.Nether1).Advanced.LevelMultipliers[0]);
        Assert.Equal("均衡战力（示例）", doc.Presets[0].Name);
        Assert.Equal(10.0, doc.Presets[0].Profile.Effects.MaxHp);

        var replacement = new AbyssCodePolicyProfile { Enabled = true };
        doc.SetProfile(AbyssMode.Nether2, replacement);
        Assert.True(doc.GetProfile(AbyssMode.Nether2).Enabled);
    }

    [Theory]
    [InlineData("maxHp", 10.0)]
    [InlineData("takenDamageDown", 15.0)]
    [InlineData("defence", 12.0)]
    [InlineData("chargeMana", 30.0)]
    [InlineData("skillChargeRate", 20.0)]
    [InlineData("skillCharge", 20.0)]
    [InlineData("damageUp", 35.0)]
    [InlineData("skillDamageUp", 30.0)]
    [InlineData("criticalDamage", 28.0)]
    [InlineData("attack", 22.0)]
    [InlineData("criticalRate", 18.0)]
    [InlineData("comboRate", 18.0)]
    [InlineData("grantCrest", 25.0)]
    public void EffectWeights_GetWeight_MapsAll13Keys(string key, double expected)
    {
        var weights = new AbyssCodeEffectWeights();
        Assert.Equal(expected, weights.GetWeight(key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("MaxHp")]
    [InlineData("researchPoint")]
    public void EffectWeights_GetWeight_ReturnsNullForUnknownKeys(string key)
    {
        var weights = new AbyssCodeEffectWeights();
        Assert.Null(weights.GetWeight(key));
    }

    [Theory]
    [InlineData(-5, 1.0)]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.0)]
    [InlineData(2, 1.8)]
    [InlineData(3, 2.6)]
    [InlineData(4, 3.2)]
    [InlineData(5, 3.2)]
    [InlineData(99, 3.2)]
    public void AdvancedSettings_GetLevelMultiplier_ClampsIndexSafely(int level, double expected)
    {
        var adv = new AbyssCodeAdvancedSettings();
        Assert.Equal(expected, adv.GetLevelMultiplier(level));
    }

    [Fact]
    public void AdvancedSettings_GetLevelMultiplier_NullOrEmptyReturnsOne()
    {
        var nullArr = new AbyssCodeAdvancedSettings { LevelMultipliers = null! };
        var emptyArr = new AbyssCodeAdvancedSettings { LevelMultipliers = Array.Empty<double>() };

        Assert.Equal(1.0, nullArr.GetLevelMultiplier(1));
        Assert.Equal(1.0, emptyArr.GetLevelMultiplier(3));
    }

    [Fact]
    public void Validator_RejectsNonFiniteWeightsMultipliersAndThresholds()
    {
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        p.System.Passion.Value = double.NaN;
        p.Position.Front.Value = double.PositiveInfinity;
        p.Erosion.Linear = double.NegativeInfinity;
        p.Effects.DamageUp = double.NaN;
        p.Meta.ResearchPoint = double.PositiveInfinity;
        p.Advanced.LevelMultipliers = new[] { 1.0, double.NaN, 2.6, double.PositiveInfinity };
        p.Advanced.ReplaceMinGainThreshold = double.NaN;
        p.Advanced.RerollThreshold = double.PositiveInfinity;
        p.Advanced.DeclineThreshold = double.NegativeInfinity;

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether1", p);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("system.passion.value", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("position.front.value", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("erosion.linear", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("effects.damageUp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("meta.researchPoint", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("levelMultipliers", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("replaceMinGainThreshold", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("rerollThreshold", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("declineThreshold", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_RejectsInvalidModesAndOutOfRangeValues()
    {
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        p.System.Passion.Mode = "auto";
        p.System.Impact.Mode = "Manual";
        p.Position.Front.Mode = "";
        p.Position.Back.Value = 10.1;
        p.System.Passion.Value = -0.1;
        p.Erosion.Threshold = 11.0;
        p.Effects.Attack = -1.0;
        p.Effects.SkillDamageUp = 1000.1;
        p.Meta.ResearchPoint = 1001.0;
        p.Advanced.ReplaceMinGainThreshold = -1000.1;
        p.Advanced.RerollThreshold = 1000.1;
        p.Advanced.DeclineThreshold = -1001.0;

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether1", p);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("system.passion.mode", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("system.impact.mode", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("position.front.mode", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("position.back.value", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("system.passion.value", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("erosion.threshold", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("effects.attack", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("effects.skillDamageUp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("meta.researchPoint", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("replaceMinGainThreshold", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("rerollThreshold", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("declineThreshold", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_EmitsWarningsForRerollBelowDeclineAndEmptyCategories()
    {
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        p.AllowedCategories = new List<int>();
        p.Advanced.RerollThreshold = -5.0;
        p.Advanced.DeclineThreshold = 1.0;

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether1", p);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Contains(result.Warnings, w => w.Contains("allowedCategories", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.Contains("rerollThreshold", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_NormalizesDuplicatesWithoutMaskingInvalidValues()
    {
        AbyssCodePolicyProfile raw = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        raw.AllowedCategories = new List<int> { 3, 1, 3, 5, 1, 0 };
        raw.PinIds = new List<long> { 30024, 20001, 30024 };
        raw.BanIds = new List<long> { 40024, 30024, 40024 };

        AbyssCodePolicyProfile normalized = AbyssCodePolicyValidator.NormalizeProfile(raw);

        Assert.Equal(new[] { 3, 1, 5, 0 }, normalized.AllowedCategories);
        Assert.Equal(new[] { 30024L, 20001L }, normalized.PinIds);
        Assert.Equal(new[] { 40024L, 30024L }, normalized.BanIds);

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether1", normalized);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("allowedCategories", StringComparison.OrdinalIgnoreCase) && e.Contains("5"));
        Assert.Contains(result.Errors, e => e.Contains("allowedCategories", StringComparison.OrdinalIgnoreCase) && e.Contains("0"));
        Assert.Contains(result.Errors, e => e.Contains("30024") && e.Contains("intersect", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_ChecksCatalogOwnershipByModeKeyAndIgnoresCategorySkills()
    {
        AbyssCodeCatalogSnapshot catalog = CreateTestCatalog();
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        p.PinIds = new List<long> { 30024, 120001, 30000, 999999 };
        p.BanIds = new List<long> { 40024, 130001 };

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether1", p, catalog);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("120001"));
        Assert.Contains(result.Errors, e => e.Contains("30000"));
        Assert.Contains(result.Errors, e => e.Contains("999999"));
        Assert.Contains(result.Errors, e => e.Contains("130001"));
        Assert.DoesNotContain(result.Errors, e => e.Contains("30024"));
        Assert.DoesNotContain(result.Errors, e => e.Contains("40024"));

        // Unavailable catalog skips ownership check.
        catalog.Available = false;
        AbyssCodePolicyValidationResult skipped = AbyssCodePolicyValidator.ValidateProfile("nether1", p, catalog);
        Assert.True(skipped.IsValid, string.Join("; ", skipped.Errors));
    }

    [Fact]
    public void Validator_CatalogOwnership_NormalizesEntryModeKeyCaseAndWhitespace()
    {
        var catalog = new AbyssCodeCatalogSnapshot
        {
            Available = true,
            Codes = new List<AbyssCodeEntryDto>
            {
                new() { Id = 20001, ModeKey = "  Nether1 ", Category = 1 },
                new() { Id = 40024, ModeKey = "NETHER1", Category = 4 },
                new() { Id = 120001, ModeKey = "  Nether2\t", Category = 1 }
            }
        };

        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        p.PinIds = new List<long> { 20001 };
        p.BanIds = new List<long> { 40024 };

        AbyssCodePolicyValidationResult valid = AbyssCodePolicyValidator.ValidateProfile("nether1", p, catalog);
        Assert.True(valid.IsValid, string.Join("; ", valid.Errors));

        // Cross-mode entry with mixed case / whitespace is still rejected for nether1.
        p.PinIds.Add(120001);
        AbyssCodePolicyValidationResult invalid = AbyssCodePolicyValidator.ValidateProfile("nether1", p, catalog);
        Assert.False(invalid.IsValid);
        Assert.Contains(invalid.Errors, e => e.Contains("120001"));

        // Store ApplyPresetToMode shares BuildValidModeCodeIds and keeps/filters using the same normalization.
        var store = new AbyssCodePolicyStore(TempFile("norm-catalog.json"));
        AbyssCodePolicyProfile n2 = store.GetSnapshot().GetProfile(AbyssMode.Nether2);
        n2.PinIds = new List<long> { 120001, 20001 };
        Assert.True(store.UpdateProfile(AbyssMode.Nether2, n2, catalog: null, out _, out _));

        Assert.True(
            store.ApplyPresetToMode(
                AbyssCodePolicyDocument.DefaultPresetId,
                AbyssMode.Nether2,
                catalog,
                clearLists: false,
                out AbyssCodePolicyProfile? appliedN2,
                out List<string> applyErrors,
                out List<string> applyWarnings,
                out bool notFound),
            string.Join("; ", applyErrors));
        Assert.False(notFound);
        Assert.Equal(new[] { 120001L }, appliedN2!.PinIds);
        Assert.NotEmpty(applyWarnings);
    }

    [Theory]
    [InlineData(new[] { 1.0, 2.0, 3.0 })]
    [InlineData(new[] { 1.0, 2.0, 3.0, 4.0, 5.0 })]
    [InlineData(new[] { 0.0, 1.0, 2.0, 3.0 })]
    [InlineData(new[] { -1.0, 1.0, 2.0, 3.0 })]
    [InlineData(new[] { 1.0, 2.5, 2.0, 3.0 })]
    [InlineData(new[] { 1.0, 2.0, 3.0, 20.1 })]
    public void Validator_RejectsInvalidLevelMultipliers(double[] multipliers)
    {
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        p.Advanced.LevelMultipliers = multipliers;

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether2", p);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("levelMultipliers", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_AcceptsNonDecreasingBoundaryLevelMultipliers()
    {
        AbyssCodePolicyProfile p = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        p.Advanced.LevelMultipliers = new[] { 0.1, 0.1, 20.0, 20.0 };

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateProfile("nether2", p);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void Validator_RejectsInvalidDocumentModeKeysAndPresetConstraints()
    {
        AbyssCodePolicyDocument doc = AbyssCodePolicyDocument.CreateDefault();
        doc.Profiles["nether3"] = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        doc.Presets.Add(new AbyssCodePolicyPreset
        {
            Id = "preset-default-combat", // duplicate
            Name = "   ", // empty
            SourceMode = "nether3", // invalid
            Profile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1)
        });
        doc.Presets.Add(new AbyssCodePolicyPreset
        {
            Id = "",
            Name = "Bad",
            SourceMode = "nether1",
            Profile = new AbyssCodePolicyProfile { PinIds = new List<long> { 120001 } }
        });

        AbyssCodePolicyValidationResult result = AbyssCodePolicyValidator.ValidateDocument(doc, CreateTestCatalog());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("nether3"));
        Assert.Contains(result.Errors, e => e.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("sourceMode", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("120001"));
    }

    [Fact]
    public void ActivePresetsAreIndependentAndSurviveReloadAndLegacyEdits()
    {
        var store = new AbyssCodePolicyStore(TempFile());
        var doc = store.Load();
        Assert.Equal(2, doc.ActivePresetIds.Count);
        foreach (var mode in new[] { AbyssMode.Nether1, AbyssMode.Nether2 })
        {
            string key = mode.ToKey();
            var preset = new AbyssCodePolicyPreset
            {
                Id = "preset-" + key, Name = key, SourceMode = key,
                Profile = doc.GetProfile(mode).Clone()
            };
            preset.Profile.AllowedCategories = new() { mode == AbyssMode.Nether1 ? 2 : 3 };
            doc.Presets.Add(preset);
            doc.ActivePresetIds[key] = preset.Id;
        }
        Assert.True(store.SaveDocument(doc, null, out _, out _));
        var reloaded = new AbyssCodePolicyStore(TempFile()).Load();
        Assert.Equal(new[] { 2 }, reloaded.GetProfile(AbyssMode.Nether1).AllowedCategories);
        Assert.Equal(new[] { 3 }, reloaded.GetProfile(AbyssMode.Nether2).AllowedCategories);
        Assert.Equal("preset-nether1", reloaded.ActivePresetIds["nether1"]);
        var snapshot = store.GetSnapshot();
        snapshot.ActivePresetIds.Clear();
        Assert.Equal(2, store.GetSnapshot().ActivePresetIds.Count);

        var changed = reloaded.Presets.Single(p => p.Id == "preset-nether2");
        changed.Profile.AllowedCategories = new() { 1 };
        Assert.True(store.UpdatePreset(changed.Id, changed, null, out _, out _, out _, out _));
        Assert.Equal(new[] { 1 }, store.GetSnapshot().GetProfile(AbyssMode.Nether2).AllowedCategories);
        Assert.True(store.DeletePreset(changed.Id));
        Assert.False(store.GetSnapshot().ActivePresetIds.ContainsKey("nether2"));
        Assert.Equal("preset-nether1", store.GetSnapshot().ActivePresetIds["nether1"]);
    }

    [Fact]
    public void ActivePresetMustBelongToModeAndStaleEditorCannotOverwriteNewSelection()
    {
        var store = new AbyssCodePolicyStore(TempFile());
        var doc = store.Load();
        var preset = doc.Presets.Single(p => p.Id == doc.ActivePresetIds["nether1"]);
        doc.ActivePresetIds["nether2"] = preset.Id;
        Assert.False(store.SaveDocument(doc, null, out var errors, out _));
        Assert.Contains(errors, s => s.Contains("activePresetIds"));
        doc.Presets.RemoveAll(p => p.SourceMode == "nether2");
        doc.ActivePresetIds["nether2"] = null;
        doc.Profiles["nether2"].Meta.ResearchPoint = 0;
        doc.ActivePresetIds["nether1"] = preset.Id;
        Assert.True(store.SaveDocument(doc, null, out _, out _));
        Assert.False(store.SaveDocument(doc, null, out _, out _));
        var saved = new AbyssCodePolicyStore(TempFile()).Load();
        Assert.Null(saved.ActivePresetIds["nether2"]);
        Assert.DoesNotContain(saved.Presets, p => p.SourceMode == "nether2");
        Assert.Equal(100, saved.Profiles["nether2"].Meta.ResearchPoint);
        Assert.Equal(preset.Id, saved.ActivePresetIds["nether1"]);
    }

    [Fact]
    public void Store_ThrowsOnEmptyFilePath()
    {
        Assert.Throws<ArgumentException>(() => new AbyssCodePolicyStore(""));
        Assert.Throws<ArgumentException>(() => new AbyssCodePolicyStore("   "));
    }

    [Fact]
    public void Store_LoadMissingReturnsDefaultWithoutCreatingFile()
    {
        string path = TempFile("missing.json");
        var store = new AbyssCodePolicyStore(path);

        AbyssCodePolicyDocument loaded = store.Load();

        Assert.False(File.Exists(path));
        Assert.Null(store.LastBackupPath);
        Assert.Null(store.LastLoadWarning);
        Assert.Equal(2, loaded.ActivePresetIds.Count);
        Assert.Equal(100, loaded.GetProfile(AbyssMode.Nether2).Meta.ResearchPoint);
        Assert.True(loaded.GetProfile(AbyssMode.Nether1).Enabled);
        Assert.Equal(new[] { 40024L }, loaded.GetProfile(AbyssMode.Nether1).BanIds);
        Assert.False(loaded.GetProfile(AbyssMode.Nether2).Enabled);
    }

    [Fact]
    public void Store_AtomicSaveAndReload_PersistsChangesAndLeavesNoTmpFile()
    {
        string path = TempFile();
        var store = new AbyssCodePolicyStore(path);
        AbyssCodeCatalogSnapshot catalog = CreateTestCatalog();

        AbyssCodePolicyProfile updated = store.GetSnapshot().GetProfile(AbyssMode.Nether1);
        updated.Enabled = false;
        updated.Effects.Attack = 44.5;
        updated.PinIds = new List<long> { 30024, 30024, 20001 };
        updated.BanIds = new List<long> { 40024 };

        bool ok = store.UpdateProfile(AbyssMode.Nether1, updated, catalog, out List<string> errors, out List<string> warnings);

        Assert.True(ok, string.Join("; ", errors));
        Assert.Empty(warnings);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var reloadedStore = new AbyssCodePolicyStore(path);
        AbyssCodePolicyDocument reloaded = reloadedStore.Load();

        Assert.Null(reloadedStore.LastBackupPath);
        Assert.False(reloaded.GetProfile(AbyssMode.Nether1).Enabled);
        Assert.Equal(44.5, reloaded.GetProfile(AbyssMode.Nether1).Effects.Attack);
        Assert.Equal(new[] { 30024L, 20001L }, reloaded.GetProfile(AbyssMode.Nether1).PinIds);
    }

    [Fact]
    public void Store_SaveDocument_RejectsInvalidAndPreservesPreviousState()
    {
        string path = TempFile();
        var store = new AbyssCodePolicyStore(path);
        AbyssCodePolicyDocument bad = store.GetSnapshot();
        bad.GetProfile(AbyssMode.Nether1).Effects.DamageUp = double.NaN;

        bool ok = store.SaveDocument(bad, CreateTestCatalog(), out List<string> errors, out _);

        Assert.False(ok);
        Assert.NotEmpty(errors);
        Assert.False(File.Exists(path));
        Assert.Equal(50.0, store.GetSnapshot().GetProfile(AbyssMode.Nether1).Effects.DamageUp);
    }

    [Fact]
    public void Store_LoadCorruptedJsonAndUnknownSchemaVersion_BacksUpAndFallsBackToDefault()
    {
        // Case 1: corrupted JSON
        string corruptPath = TempFile("corrupt.json");
        File.WriteAllText(corruptPath, "{ not valid json", LootJsonOptions.Utf8NoBom);

        var warnings1 = new List<string>();
        var store1 = new AbyssCodePolicyStore(corruptPath);
        AbyssCodePolicyDocument loaded1 = store1.Load(warnings1.Add);

        Assert.NotNull(store1.LastBackupPath);
        Assert.True(File.Exists(store1.LastBackupPath));
        Assert.Equal("{ not valid json", File.ReadAllText(store1.LastBackupPath!, LootJsonOptions.Utf8NoBom));
        Assert.Contains(".corrupt.", store1.LastBackupPath!, StringComparison.Ordinal);
        Assert.EndsWith(".bak", store1.LastBackupPath!, StringComparison.Ordinal);
        Assert.NotNull(store1.LastLoadWarning);
        Assert.NotEmpty(warnings1);
        Assert.True(loaded1.GetProfile(AbyssMode.Nether1).Enabled);

        // Second corrupt load in the same second should not overwrite first backup.
        string firstBackup = store1.LastBackupPath!;
        File.WriteAllText(corruptPath, "{ broken again", LootJsonOptions.Utf8NoBom);
        store1.Load();
        Assert.NotNull(store1.LastBackupPath);
        Assert.NotEqual(firstBackup, store1.LastBackupPath);
        Assert.Equal("{ not valid json", File.ReadAllText(firstBackup, LootJsonOptions.Utf8NoBom));
        Assert.Equal("{ broken again", File.ReadAllText(store1.LastBackupPath!, LootJsonOptions.Utf8NoBom));

        // Case 2: unknown schemaVersion
        string versionPath = TempFile("version.json");
        AbyssCodePolicyDocument future = AbyssCodePolicyDocument.CreateDefault();
        future.SchemaVersion = 99;
        string futureJson = JsonSerializer.Serialize(future, AbyssCodeJsonOptions.Indented);
        File.WriteAllText(versionPath, futureJson, LootJsonOptions.Utf8NoBom);

        var warnings2 = new List<string>();
        var store2 = new AbyssCodePolicyStore(versionPath);
        AbyssCodePolicyDocument loaded2 = store2.Load(warnings2.Add);

        Assert.NotNull(store2.LastBackupPath);
        Assert.True(File.Exists(store2.LastBackupPath));
        Assert.Contains("99", store2.LastLoadWarning!, StringComparison.Ordinal);
        Assert.NotEmpty(warnings2);
        Assert.Equal(1, loaded2.SchemaVersion);
        Assert.Equal(new[] { 40024L }, loaded2.GetProfile(AbyssMode.Nether1).BanIds);

        // Case 3: fatally invalid document payload
        string invalidPath = TempFile("invalid.json");
        AbyssCodePolicyDocument invalidDoc = AbyssCodePolicyDocument.CreateDefault();
        invalidDoc.GetProfile(AbyssMode.Nether2).Advanced.LevelMultipliers = new[] { 3.0, 2.0, 1.0, 4.0 };
        File.WriteAllText(invalidPath, JsonSerializer.Serialize(invalidDoc, AbyssCodeJsonOptions.Indented), LootJsonOptions.Utf8NoBom);

        var store3 = new AbyssCodePolicyStore(invalidPath);
        AbyssCodePolicyDocument loaded3 = store3.Load();
        Assert.NotNull(store3.LastBackupPath);
        Assert.True(File.Exists(store3.LastBackupPath));
        Assert.Equal(new[] { 1.0, 1.8, 2.6, 3.2 }, loaded3.GetProfile(AbyssMode.Nether2).Advanced.LevelMultipliers);
    }

    [Fact]
    public void Store_CopyProfileWeights_IsolatesEnabledAndIdsAndRejectsSameMode()
    {
        var store = new AbyssCodePolicyStore(TempFile());
        AbyssCodeCatalogSnapshot catalog = CreateTestCatalog();

        AbyssCodePolicyProfile n1 = store.GetSnapshot().GetProfile(AbyssMode.Nether1);
        n1.Enabled = true;
        n1.AllowedCategories = new List<int> { 1, 3 };
        n1.PinOverridesColorGate = false;
        n1.PinIds = new List<long> { 30024 };
        n1.BanIds = new List<long> { 40024 };
        n1.Effects.Attack = 88.0;
        n1.Meta.ResearchPoint = 15.0;
        n1.System.Passion = new AbyssCodeAdaptiveWeightSetting { Mode = AbyssCodeWeightModes.Manual, Value = 2.5 };
        n1.Advanced.LevelMultipliers = new[] { 1.0, 1.5, 2.0, 2.5 };
        n1.Advanced.AllowReplaceOnFull = false;
        Assert.True(store.UpdateProfile(AbyssMode.Nether1, n1, catalog, out _, out _));

        AbyssCodePolicyProfile n2 = store.GetSnapshot().GetProfile(AbyssMode.Nether2);
        n2.Enabled = false;
        n2.PinIds = new List<long> { 130024 };
        n2.BanIds = new List<long> { 140024 };
        Assert.True(store.UpdateProfile(AbyssMode.Nether2, n2, catalog, out _, out _));

        // Same-mode copy must be rejected.
        Assert.False(store.CopyProfileWeights(AbyssMode.Nether1, AbyssMode.Nether1, clearLists: false, out List<string> sameErrors, out _));
        Assert.NotEmpty(sameErrors);

        // Cross-mode copy with clearLists: false preserves target Enabled, PinIds, BanIds.
        Assert.True(store.CopyProfileWeights(AbyssMode.Nether1, AbyssMode.Nether2, clearLists: false, out List<string> errors, out _), string.Join("; ", errors));
        AbyssCodePolicyProfile copiedKeep = store.GetSnapshot().GetProfile(AbyssMode.Nether2);
        Assert.False(copiedKeep.Enabled);
        Assert.Equal(new[] { 130024L }, copiedKeep.PinIds);
        Assert.Equal(new[] { 140024L }, copiedKeep.BanIds);
        Assert.Equal(new[] { 1, 3 }, copiedKeep.AllowedCategories);
        Assert.False(copiedKeep.PinOverridesColorGate);
        Assert.Equal(88.0, copiedKeep.Effects.Attack);
        Assert.Equal(15.0, copiedKeep.Meta.ResearchPoint);
        Assert.Equal(2.5, copiedKeep.System.Passion.Value);
        Assert.Equal(new[] { 1.0, 1.5, 2.0, 2.5 }, copiedKeep.Advanced.LevelMultipliers);
        Assert.False(copiedKeep.Advanced.AllowReplaceOnFull);

        // Cross-mode copy with clearLists: true clears target PinIds/BanIds while still preserving Enabled.
        Assert.True(store.CopyProfileWeights(AbyssMode.Nether1, AbyssMode.Nether2, clearLists: true, out errors, out _), string.Join("; ", errors));
        AbyssCodePolicyProfile copiedClear = store.GetSnapshot().GetProfile(AbyssMode.Nether2);
        Assert.False(copiedClear.Enabled);
        Assert.Empty(copiedClear.PinIds);
        Assert.Empty(copiedClear.BanIds);
    }

    [Fact]
    public void Store_PresetCrud_AndCrossModeApplySafety()
    {
        var store = new AbyssCodePolicyStore(TempFile());
        AbyssCodeCatalogSnapshot catalog = CreateTestCatalog();

        // Seeded default combat preset exists.
        int initialCount = store.ListPresets().Count;
        Assert.True(initialCount > 0);

        // Create nether1-specific preset.
        var n1PresetProfile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        n1PresetProfile.Enabled = true;
        n1PresetProfile.Effects.DamageUp = 77.0;
        n1PresetProfile.PinIds = new List<long> { 30024 };
        n1PresetProfile.BanIds = new List<long> { 40024, 20001 };

        var preset = new AbyssCodePolicyPreset
        {
            Id = "n1-rush",
            Name = "N1 速刷",
            Description = "专注伤害",
            SourceMode = "nether1",
            Profile = n1PresetProfile
        };

        Assert.True(store.CreatePreset(preset, catalog, out AbyssCodePolicyPreset? created, out List<string> errors, out _), string.Join("; ", errors));
        Assert.NotNull(created);
        Assert.Equal(initialCount + 1, store.ListPresets().Count);

        // Duplicate ID rejected.
        Assert.False(store.CreatePreset(preset, catalog, out _, out errors, out _));
        Assert.Contains(errors, e => e.Contains("duplicate", StringComparison.OrdinalIgnoreCase) || e.Contains("exists", StringComparison.OrdinalIgnoreCase));

        // Update missing returns notFound=true.
        Assert.False(store.UpdatePreset("does-not-exist", preset, catalog, out _, out _, out _, out bool notFound));
        Assert.True(notFound);

        // Update existing preset.
        preset.Name = "N1 速刷 v2";
        preset.Profile.Effects.DamageUp = 99.0;
        Assert.True(store.UpdatePreset("n1-rush", preset, catalog, out AbyssCodePolicyPreset? saved, out errors, out _, out notFound), string.Join("; ", errors));
        Assert.False(notFound);
        Assert.Equal("N1 速刷 v2", saved!.Name);
        Assert.Equal(99.0, saved.Profile.Effects.DamageUp);

        // Prepare nether2 with Enabled=false and its own Pin/Ban IDs.
        AbyssCodePolicyProfile n2 = store.GetSnapshot().GetProfile(AbyssMode.Nether2);
        n2.Enabled = false;
        n2.PinIds = new List<long> { 130024 };
        n2.BanIds = new List<long> { 140024 };
        Assert.True(store.UpdateProfile(AbyssMode.Nether2, n2, catalog, out _, out _));

        // Apply nether1 preset to nether2 (cross-mode, clearLists=false):
        // preserves Enabled=false and nether2's PinIds/BanIds; NEVER copies 30024/40024/20001!
        Assert.True(store.ApplyPresetToMode("n1-rush", AbyssMode.Nether2, catalog, clearLists: false, out AbyssCodePolicyProfile? appliedCross, out errors, out List<string> crossWarnings, out notFound), string.Join("; ", errors));
        Assert.False(notFound);
        Assert.NotNull(appliedCross);
        Assert.False(appliedCross!.Enabled);
        Assert.Equal(99.0, appliedCross.Effects.DamageUp);
        Assert.Equal(new[] { 130024L }, appliedCross.PinIds);
        Assert.Equal(new[] { 140024L }, appliedCross.BanIds);
        Assert.NotEmpty(crossWarnings);

        // Apply nether1 preset to nether2 with clearLists=true clears target lists.
        Assert.True(store.ApplyPresetToMode("n1-rush", AbyssMode.Nether2, catalog, clearLists: true, out AbyssCodePolicyProfile? appliedCrossClear, out errors, out _, out notFound), string.Join("; ", errors));
        Assert.False(notFound);
        Assert.False(appliedCrossClear!.Enabled);
        Assert.Empty(appliedCrossClear.PinIds);
        Assert.Empty(appliedCrossClear.BanIds);

        // Apply sourceMode=null preset to nether1 preserves nether1 Enabled and PinIds/BanIds.
        AbyssCodePolicyProfile n1Before = store.GetSnapshot().GetProfile(AbyssMode.Nether1);
        n1Before.Enabled = true;
        n1Before.PinIds = new List<long> { 30024 };
        n1Before.BanIds = new List<long> { 40024 };
        Assert.True(store.UpdateProfile(AbyssMode.Nether1, n1Before, catalog, out _, out _));

        Assert.True(store.ApplyPresetToMode("preset-default-combat", AbyssMode.Nether1, catalog, clearLists: false, out AbyssCodePolicyProfile? appliedNull, out errors, out _, out notFound), string.Join("; ", errors));
        Assert.False(notFound);
        Assert.True(appliedNull!.Enabled);
        Assert.Equal(35.0, appliedNull.Effects.DamageUp);
        Assert.Equal(new[] { 30024L }, appliedNull.PinIds);
        Assert.Equal(new[] { 40024L }, appliedNull.BanIds);

        // Apply same-mode preset filters any incompatible IDs when catalog is provided.
        AbyssCodePolicyProfile n1WithStale = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        n1WithStale.PinIds = new List<long> { 30024, 777777 };
        n1WithStale.BanIds = new List<long> { 40024, 888888 };
        var stalePreset = new AbyssCodePolicyPreset
        {
            Id = "n1-stale",
            Name = "N1 含过期ID",
            SourceMode = "nether1",
            Profile = n1WithStale
        };
        Assert.True(store.CreatePreset(stalePreset, catalog: null, out _, out errors, out _), string.Join("; ", errors));
        Assert.True(store.ApplyPresetToMode("n1-stale", AbyssMode.Nether1, catalog, clearLists: false, out AbyssCodePolicyProfile? appliedSameFiltered, out errors, out List<string> sameWarnings, out notFound), string.Join("; ", errors));
        Assert.False(notFound);
        Assert.True(appliedSameFiltered!.Enabled);
        Assert.Equal(new[] { 30024L }, appliedSameFiltered.PinIds);
        Assert.Equal(new[] { 40024L }, appliedSameFiltered.BanIds);
        Assert.NotEmpty(sameWarnings);

        // Apply missing preset returns notFound=true.
        Assert.False(store.ApplyPresetToMode("missing", AbyssMode.Nether1, catalog, clearLists: false, out _, out _, out _, out notFound));
        Assert.True(notFound);

        // Delete preset.
        Assert.True(store.DeletePreset("n1-rush"));
        Assert.False(store.DeletePreset("n1-rush"));
        Assert.Equal(initialCount + 1, store.ListPresets().Count);
    }

    [Fact]
    public void CopyWeightsFrom_PreservesEnabledAndListsUnlessRequested()
    {
        AbyssCodePolicyProfile source = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        source.Enabled = true;
        source.PinIds = new List<long> { 30024 };
        source.BanIds = new List<long> { 40024 };
        source.Effects.ChargeMana = 99.0;

        AbyssCodePolicyProfile target = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        target.Enabled = false;
        target.PinIds = new List<long> { 130024 };
        target.BanIds = new List<long> { 140024 };

        target.CopyWeightsFrom(source, preserveEnabled: true, clearLists: false);
        Assert.False(target.Enabled);
        Assert.Equal(new[] { 130024L }, target.PinIds);
        Assert.Equal(new[] { 140024L }, target.BanIds);
        Assert.Equal(99.0, target.Effects.ChargeMana);

        // Mutating source after copy does not affect target.
        source.Effects.ChargeMana = 1.0;
        Assert.Equal(99.0, target.Effects.ChargeMana);

        target.CopyWeightsFrom(source, preserveEnabled: false, clearLists: true);
        Assert.True(target.Enabled);
        Assert.Empty(target.PinIds);
        Assert.Empty(target.BanIds);
        Assert.Equal(1.0, target.Effects.ChargeMana);
    }
}
