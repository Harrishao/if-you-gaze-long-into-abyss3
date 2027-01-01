using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public class AbyssCodeFeatureExtractorTests
{
    private static string RealDumpPath => Path.Combine(
        Environment.GetEnvironmentVariable("DOTABYSS_GAME_DIR") is { Length: > 0 } gameDir
            ? gameDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Apps", "dotabyss_x_cl"),
        "BepInEx", "plugins", "IfYouGazeLongIntoAbyss3", "data", "abyss-codes-dump.json");

    private static readonly JsonSerializerOptions DumpJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    [Trait("Category", "RealDump")]
    public void RealDump_ExtractsAll206CodesAnd24CategorySkillsCleanly()
    {
        if (!File.Exists(RealDumpPath))
        {
            return;
        }

        string json = File.ReadAllText(RealDumpPath);
        AbyssCodeCatalogSnapshot? snapshot = JsonSerializer.Deserialize<AbyssCodeCatalogSnapshot>(json, DumpJsonOptions);
        Assert.NotNull(snapshot);

        AbyssCodeCatalogIndex index = AbyssCodeCatalogIndex.FromSnapshot(snapshot);
        Assert.Equal(206, index.CodeCount);
        Assert.Equal(24, index.CategorySkillCount);
        Assert.Equal(20, index.GetMaxCodeCount(AbyssMode.Nether1));
        Assert.Equal(15, index.GetMaxCodeCount(AbyssMode.Nether2));

        var features = snapshot!.Codes
            .Select(code => (Entry: code, Feature: AbyssCodeFeatureExtractor.Extract(code, 1)))
            .ToList();

        Assert.Equal(206, features.Count);
        Assert.Equal(154, features.Count(x => x.Feature.DomainKind == AbyssCodeDomainKind.Combat));
        Assert.Equal(24, features.Count(x => x.Feature.DomainKind == AbyssCodeDomainKind.MetaReward));
        Assert.Equal(4, features.Count(x => x.Feature.DomainKind == AbyssCodeDomainKind.ErosionModifier));
        Assert.Equal(24, features.Count(x => x.Feature.DomainKind == AbyssCodeDomainKind.Happening));
        Assert.Equal(0, features.Count(x => x.Feature.DomainKind == AbyssCodeDomainKind.Unknown || x.Feature.IsUnknownEffect));
        Assert.Equal(0, features.Count(x => x.Feature.IsFeatureIncomplete));

        // T1: 120018 & 120019 map to Passion despite mistranslated localized description
        foreach (long id in new[] { 120018L, 120019L })
        {
            Assert.True(index.TryGetCode(AbyssMode.Nether2, id, out AbyssCodeEntryDto entry));
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);
            Assert.Equal(AbyssCodeDomainKind.Combat, feature.DomainKind);
            Assert.Equal(AbyssCodeSystemKind.Passion, feature.SystemKind);
            Assert.True(feature.HasHardElementRestriction);
            Assert.Equal("grantCrest", feature.EffectKey);
        }

        // T5: All 46 Receive/SpendBuff situations map cleanly with no incomplete flags
        var t5Codes = snapshot.Codes
            .Where(c => c.Ability?.Situations != null && c.Ability.Situations.Any(s =>
                s.TypeName == "BattleSituationReceiveBuff" || s.TypeName == "BattleSituationSpendBuff"))
            .ToList();
        Assert.Equal(46, t5Codes.Sum(c => c.Ability!.Situations.Count(s =>
            s.TypeName == "BattleSituationReceiveBuff" || s.TypeName == "BattleSituationSpendBuff")));
        foreach (AbyssCodeEntryDto code in t5Codes)
        {
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(code);
            Assert.False(feature.IsFeatureIncomplete);
            Assert.NotEqual(AbyssCodeSystemKind.None, feature.SystemKind);
        }

        // SpecifyBuffType == false cards map via Elements with 0 incomplete
        var expectedFcSystem = new Dictionary<long, AbyssCodeSystemKind>
        {
            [120024] = AbyssCodeSystemKind.Passion,
            [120025] = AbyssCodeSystemKind.Passion,
            [110024] = AbyssCodeSystemKind.Impact,
            [110025] = AbyssCodeSystemKind.Impact
        };
        foreach ((long id, AbyssCodeSystemKind expectedSystem) in expectedFcSystem)
        {
            Assert.True(index.TryGetCode(AbyssMode.Nether2, id, out AbyssCodeEntryDto entry));
            Assert.Contains(entry.Ability!.Situations, s => s.SpecifyBuffType == false);
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);
            Assert.Equal(expectedSystem, feature.SystemKind);
            Assert.True(feature.HasHardElementRestriction);
            Assert.False(feature.IsFeatureIncomplete);
        }

        // N1 FC cards (all 6 elements) map to SystemKind.None, HasHardElementRestriction == false
        foreach (long id in new[] { 20026L, 20027L, 10026L, 10027L })
        {
            Assert.True(index.TryGetCode(AbyssMode.Nether1, id, out AbyssCodeEntryDto entry));
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);
            Assert.Equal(AbyssCodeSystemKind.None, feature.SystemKind);
            Assert.False(feature.HasHardElementRestriction);
        }

        // All 14 StackLinkedBuff cards map identically without relying on ExtraDetail
        var stackLinked = snapshot.Codes
            .Where(c => c.Ability?.EffectClass == "AbilityEffectStackLinkedBuff")
            .ToList();
        Assert.Equal(14, stackLinked.Count);
        foreach (AbyssCodeEntryDto code in stackLinked)
        {
            AbyssCodeFeature withExtra = AbyssCodeFeatureExtractor.Extract(code);
            string? originalExtra = code.Ability!.ExtraDetail;
            code.Ability.ExtraDetail = "linkedBuff=CrestImpact;poison=999";
            try
            {
                AbyssCodeFeature withoutExtra = AbyssCodeFeatureExtractor.Extract(code);
                Assert.Equal(withExtra.SystemKind, withoutExtra.SystemKind);
                Assert.Equal(withExtra.EffectKey, withoutExtra.EffectKey);
                Assert.Equal(withExtra.TieBreakerMagnitude, withoutExtra.TieBreakerMagnitude);
                Assert.False(withoutExtra.IsFeatureIncomplete);
                Assert.NotEqual(AbyssCodeSystemKind.None, withoutExtra.SystemKind);
            }
            finally
            {
                code.Ability.ExtraDetail = originalExtra;
            }
        }

        // All 18 purple ErosionLinkedBuff cards have TieBreakerMagnitude > 0
        var purpleErosionLinked = snapshot.Codes
            .Where(c => c.Category == 4 && c.Ability?.EffectClass == "AbilityEffectErosionLinkedBuff")
            .ToList();
        Assert.Equal(18, purpleErosionLinked.Count);
        foreach (AbyssCodeEntryDto code in purpleErosionLinked)
        {
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(code);
            Assert.Equal(AbyssCodeErosionKind.Linear, feature.ErosionKind);
            Assert.True(feature.TieBreakerMagnitude > 0.0, $"Expected > 0 magnitude for {code.Id}");
        }

        // All 8 ChargeMana and 8 SkillCharge cards have TieBreakerMagnitude > 0 (130016 == 30)
        var chargeMana = snapshot.Codes
            .Where(c => c.Ability?.EffectClass == "AbilityEffectChargeMana")
            .ToList();
        Assert.Equal(8, chargeMana.Count);
        Assert.All(chargeMana, c =>
        {
            AbyssCodeFeature f = AbyssCodeFeatureExtractor.Extract(c);
            Assert.Equal("chargeMana", f.EffectKey);
            Assert.True(f.TieBreakerMagnitude > 0.0);
            Assert.False(f.IsFeatureIncomplete);
        });

        var skillCharge = snapshot.Codes
            .Where(c => c.Ability?.EffectClass == "AbilityEffectSkillCharge")
            .ToList();
        Assert.Equal(8, skillCharge.Count);
        Assert.All(skillCharge, c =>
        {
            AbyssCodeFeature f = AbyssCodeFeatureExtractor.Extract(c);
            Assert.Equal("skillCharge", f.EffectKey);
            Assert.True(f.TieBreakerMagnitude > 0.0);
            Assert.False(f.IsFeatureIncomplete);
        });

        Assert.True(index.TryGetCode(AbyssMode.Nether2, 130016, out AbyssCodeEntryDto code130016));
        Assert.Equal(30.0, AbyssCodeFeatureExtractor.Extract(code130016).TieBreakerMagnitude);

        // All 12 grantCrest cards have TieBreakerMagnitude > 0
        var grantCrest = features.Where(x => x.Feature.EffectKey == "grantCrest").ToList();
        Assert.Equal(12, grantCrest.Count);
        Assert.All(grantCrest, x => Assert.True(x.Feature.TieBreakerMagnitude > 0.0));

        // All 24 Happening cards have IsNegatedHappening == true, TieBreakerMagnitude == 0, 110030 -> "attack"
        var happenings = features.Where(x => x.Entry.CodeType == 2).ToList();
        Assert.Equal(24, happenings.Count);
        Assert.All(happenings, x =>
        {
            Assert.Equal(AbyssCodeDomainKind.Happening, x.Feature.DomainKind);
            Assert.True(x.Feature.IsNegatedHappening);
            Assert.Equal(0.0, x.Feature.TieBreakerMagnitude);
            Assert.Equal(AbyssCodeSystemKind.None, x.Feature.SystemKind);
            Assert.Equal(AbyssCodePositionKind.All, x.Feature.PositionKind);
            Assert.Equal(AbyssCodeErosionKind.None, x.Feature.ErosionKind);
        });
        Assert.True(index.TryGetCode(AbyssMode.Nether2, 110030, out AbyssCodeEntryDto code110030));
        Assert.Equal("attack", AbyssCodeFeatureExtractor.Extract(code110030).EffectKey);

        // T8: Separate CategorySkill index; 30000 and 130001 exist in BOTH tables without collision
        Assert.True(index.TryGetCode(AbyssMode.Nether1, 30000, out AbyssCodeEntryDto n1Code30000));
        Assert.True(index.TryGetCategorySkill(AbyssMode.Nether1, 3, 5, out AbyssCodeCategorySkillDto n1Skill30000));
        Assert.Equal(30000, n1Skill30000.Id);
        Assert.NotEqual(n1Code30000.Name, n1Skill30000.Name);

        Assert.True(index.TryGetCode(AbyssMode.Nether2, 130001, out AbyssCodeEntryDto n2Code130001));
        Assert.True(index.TryGetCategorySkill(AbyssMode.Nether2, 3, 5, out AbyssCodeCategorySkillDto n2Skill130001));
        Assert.Equal(130001, n2Skill130001.Id);
        Assert.NotEqual(n2Code130001.Name, n2Skill130001.Name);

        // N2 ordinary cards GetPowerAtLevel returns Lv1 power (100/200/300), NOT top-level (1000/2000/3000)
        var n2Ordinary = snapshot.Codes.Where(c => c.ModeKey == "nether2" && c.CodeType == 1).ToList();
        Assert.Equal(64, n2Ordinary.Count);
        foreach (AbyssCodeEntryDto code in n2Ordinary)
        {
            int lv1Power = AbyssCodeFeatureExtractor.GetPowerAtLevel(code, 1);
            Assert.Contains(lv1Power, new[] { 100, 200, 300 });
            Assert.NotEqual(code.Power, lv1Power);
        }

        // N2 sentinel last two levels (130024 Lv3 vs Lv4)
        Assert.True(index.TryGetCode(AbyssMode.Nether2, 130024, out AbyssCodeEntryDto code130024));
        Assert.True(AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(code130024, 3, 4));
        Assert.False(AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(code130024, 2, 3));
        Assert.Equal(1.0, AbyssCodeFeatureExtractor.Extract(code130024, 1).TieBreakerMagnitude);
        Assert.Equal(3.0, AbyssCodeFeatureExtractor.Extract(code130024, 2).TieBreakerMagnitude);
        Assert.Equal(5.0, AbyssCodeFeatureExtractor.Extract(code130024, 3).TieBreakerMagnitude);
    }

    [Fact]
    public void CatalogIndex_HandlesNullCaseInsensitiveLookupAndFallbacks()
    {
        AbyssCodeCatalogIndex empty = AbyssCodeCatalogIndex.FromSnapshot(null);
        Assert.Equal(0, empty.CodeCount);
        Assert.Equal(0, empty.CategorySkillCount);
        Assert.Equal(20, empty.GetMaxCodeCount(AbyssMode.Nether1));
        Assert.Equal(15, empty.GetMaxCodeCount(AbyssMode.Nether2));
        Assert.False(empty.ContainsCode(AbyssMode.Nether1, 1));
        Assert.Empty(empty.GetCodes(AbyssMode.Nether1));
        Assert.Empty(empty.GetCategorySkills(AbyssMode.Nether2));

        var snapshot = new AbyssCodeCatalogSnapshot
        {
            Nethers = new List<AbyssNetherDefinitionDto>
            {
                new() { Id = 1, Type = 1, ModeKey = "NETHER1", MaxCodeCount = 24 }
            },
            Codes = new List<AbyssCodeEntryDto>
            {
                new() { Id = 500, ModeKey = " Nether1 ", Category = 3 },
                new() { Id = 500, ModeKey = "NETHER2", Category = 1 }
            },
            CategorySkills = new List<AbyssCodeCategorySkillDto>
            {
                new() { Id = 500, ModeKey = "Nether1", Category = 3, Counter = 5 }
            }
        };

        AbyssCodeCatalogIndex index = AbyssCodeCatalogIndex.FromSnapshot(snapshot);
        Assert.Equal(2, index.CodeCount);
        Assert.Equal(1, index.CategorySkillCount);
        Assert.Equal(24, index.GetMaxCodeCount(AbyssMode.Nether1));
        Assert.Equal(15, index.GetMaxCodeCount(AbyssMode.Nether2));
        Assert.True(index.TryGetCode("NETHER1", 500, out AbyssCodeEntryDto c1));
        Assert.Equal(3, c1.Category);
        Assert.True(index.TryGetCode(AbyssMode.Nether2, 500, out AbyssCodeEntryDto c2));
        Assert.Equal(1, c2.Category);
        Assert.True(index.TryGetCategorySkill("nether1", 3, 5, out AbyssCodeCategorySkillDto s1));
        Assert.Equal(500, s1.Id);
        Assert.False(index.TryGetCategorySkill("nether2", 3, 5, out _));
        Assert.Single(index.GetCodes(AbyssMode.Nether1));
        Assert.Single(index.GetCategorySkills(AbyssMode.Nether1));
        Assert.Empty(index.GetCategorySkills(AbyssMode.Nether2));
        Assert.True(index.CodesByModeAndId.ContainsKey(("nether1", 500)));
        Assert.True(index.CodesByModeAndId.ContainsKey(("NETHER1", 500)));
        Assert.True(index.CategorySkillsByKey.ContainsKey(("nether1", 3, 5)));
        Assert.True(index.NethersByModeKey.ContainsKey("nether1"));
    }

    [Theory]
    [InlineData("AbilityScopeEnemySide", 10, "takenDamageDown")]
    [InlineData("AbilityScopeEnemySide", 20, "attack")]
    [InlineData("AbilityScopePlayerSide", 11, "attack")]
    [InlineData("AbilityScopePlayerSide", 21, "defence")]
    [InlineData("AbilityScopePlayerSide", 31, "criticalRate")]
    [InlineData("AbilityScopePlayerSide", 81, "maxHp")]
    public void Extract_Happening_MapsAllSixStructuredPairs(string scopeType, int buffType, string expectedKey)
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 9001,
            ModeKey = "nether2",
            CodeType = 2,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                ScopeType = scopeType,
                EffectClass = "AbilityEffectParameterBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = buffType, RatePerMille = 300 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeDomainKind.Happening, feature.DomainKind);
        Assert.Equal(expectedKey, feature.EffectKey);
        Assert.True(feature.IsNegatedHappening);
        Assert.Equal(0.0, feature.TieBreakerMagnitude);
        Assert.False(feature.IsUnknownEffect);
        Assert.False(feature.IsFeatureIncomplete);
    }

    [Theory]
    [InlineData("AbilityScopeEnemySide", 11)]
    [InlineData("AbilityScopePlayerSide", 10)]
    [InlineData("AbilityScopeUnknown", 10)]
    [InlineData("AbilityScopePlayerSide", 999)]
    public void Extract_Happening_UnmatchedScopeOrBuff_ReturnsUnknown(string scopeType, int buffType)
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 9002,
            ModeKey = "nether2",
            CodeType = 2,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                ScopeType = scopeType,
                EffectClass = "AbilityEffectParameterBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = buffType, RatePerMille = 200 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeDomainKind.Unknown, feature.DomainKind);
        Assert.True(feature.IsUnknownEffect);
        Assert.Equal(string.Empty, feature.EffectKey);
        Assert.NotEmpty(feature.Diagnostics);
    }

    [Fact]
    public void Extract_Happening_ConflictingMultiBuffOrMissingAbility_ReturnsUnknown()
    {
        var conflicting = new AbyssCodeEntryDto
        {
            Id = 9003,
            CodeType = 2,
            Ability = new AbyssCodeAbilityDetailDto
            {
                ScopeType = "AbilityScopeEnemySide",
                EffectClass = "AbilityEffectParameterBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 100 },
                    new() { BuffTypeValue = 20, RatePerMille = 200 }
                }
            }
        };
        var missingAbility = new AbyssCodeEntryDto { Id = 9004, CodeType = 2, Ability = null };

        AbyssCodeFeature f1 = AbyssCodeFeatureExtractor.Extract(conflicting);
        AbyssCodeFeature f2 = AbyssCodeFeatureExtractor.Extract(missingAbility);

        Assert.Equal(AbyssCodeDomainKind.Unknown, f1.DomainKind);
        Assert.True(f1.IsUnknownEffect);
        Assert.NotEmpty(f1.Diagnostics);

        Assert.Equal(AbyssCodeDomainKind.Unknown, f2.DomainKind);
        Assert.True(f2.IsUnknownEffect);
        Assert.NotEmpty(f2.Diagnostics);
    }

    [Fact]
    public void Extract_UnknownEffectType_And_UnknownCombatBuffs_ReturnUnknown()
    {
        var unknownEffectType = new AbyssCodeEntryDto
        {
            Id = 1,
            CodeType = 1,
            EffectType = 99,
            Ability = null
        };
        var unmappedBuff = new AbyssCodeEntryDto
        {
            Id = 2,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 777, RatePerMille = 100 }
                }
            }
        };
        var conflictingCombatBuffs = new AbyssCodeEntryDto
        {
            Id = 3,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 100 },
                    new() { BuffTypeValue = 20, RatePerMille = 100 }
                }
            }
        };
        var unknownEffectClassNoBuff = new AbyssCodeEntryDto
        {
            Id = 4,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectSomethingNew"
            }
        };

        foreach (AbyssCodeEntryDto entry in new[] { unknownEffectType, unmappedBuff, conflictingCombatBuffs, unknownEffectClassNoBuff })
        {
            AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);
            Assert.Equal(AbyssCodeDomainKind.Unknown, feature.DomainKind);
            Assert.True(feature.IsUnknownEffect);
            Assert.Equal(string.Empty, feature.EffectKey);
            Assert.NotEmpty(feature.Diagnostics);
        }
    }

    [Fact]
    public void Extract_EffectType12_IgnoresEffectTypeNameAndUsesLevelParam2()
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 120026,
            ModeKey = "nether2",
            CodeType = 1,
            EffectType = 12,
            EffectTypeName = "ArbitraryUnrelatedName",
            Param2 = 150,
            LevelEffects = new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 12, Param2 = 30 },
                new() { Level = 2, EffectType = 12, Param2 = 40 }
            }
        };

        AbyssCodeFeature lv1 = AbyssCodeFeatureExtractor.Extract(entry, 1);
        AbyssCodeFeature lv2 = AbyssCodeFeatureExtractor.Extract(entry, 2);

        Assert.Equal(AbyssCodeDomainKind.MetaReward, lv1.DomainKind);
        Assert.Equal("researchPoint", lv1.EffectKey);
        Assert.Equal(30.0, lv1.TieBreakerMagnitude);
        Assert.Equal(40.0, lv2.TieBreakerMagnitude);
    }

    [Fact]
    public void Extract_ErosionModifier_MapsTypes6And7UsingAbsLevelParam1()
    {
        var down = new AbyssCodeEntryDto
        {
            Id = 130024,
            EffectType = 7,
            Param1 = 5,
            LevelEffects = new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 7, Param1 = -3 }
            }
        };
        var up = new AbyssCodeEntryDto
        {
            Id = 140024,
            EffectType = 6,
            Param1 = -7
        };

        AbyssCodeFeature fDown = AbyssCodeFeatureExtractor.Extract(down, 1);
        AbyssCodeFeature fUp = AbyssCodeFeatureExtractor.Extract(up, 1);

        Assert.Equal(AbyssCodeDomainKind.ErosionModifier, fDown.DomainKind);
        Assert.Equal("erosionAdditionDown", fDown.EffectKey);
        Assert.Equal(3.0, fDown.TieBreakerMagnitude);

        Assert.Equal(AbyssCodeDomainKind.ErosionModifier, fUp.DomainKind);
        Assert.Equal("erosionAdditionUp", fUp.EffectKey);
        Assert.Equal(7.0, fUp.TieBreakerMagnitude);
    }

    [Theory]
    [InlineData("BattleSituationReceiveBuff")]
    [InlineData("BattleSituationSpendBuff")]
    public void Extract_OldDumpSituationWithNullSpecifyBuffType_MarksIncomplete(string situationType)
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 5001,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                Situations = new List<AbyssCodeSituationDto>
                {
                    new() { TypeName = situationType, SpecifyBuffType = null, BuffTypeValue = 10000001 }
                },
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 100 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeDomainKind.Combat, feature.DomainKind);
        Assert.Equal(AbyssCodeSystemKind.None, feature.SystemKind);
        Assert.True(feature.IsFeatureIncomplete);
        Assert.NotEmpty(feature.Diagnostics);
    }

    [Fact]
    public void Extract_SpecifyBuffTypeFalse_DoesNotMisclassifyOrMarkIncomplete()
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 5002,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                Situations = new List<AbyssCodeSituationDto>
                {
                    new()
                    {
                        TypeName = "BattleSituationReceiveBuff",
                        SpecifyBuffType = false,
                        BuffTypeValue = 10000001
                    }
                },
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 32, FixedPermille = 30 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeSystemKind.None, feature.SystemKind);
        Assert.False(feature.IsFeatureIncomplete);
        Assert.Equal("criticalDamage", feature.EffectKey);
        Assert.Equal(30.0, feature.TieBreakerMagnitude);
    }

    [Fact]
    public void Extract_ConflictingPassionAndImpactSignals_MarksIncomplete()
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 5003,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                PlayerScope = new AbyssCodeScopeFilterDto
                {
                    Elements = new List<string> { "Fire", "Water", "Earth" }
                },
                LinkedBuffTypeValue = 10000002,
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 100 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.True(feature.IsFeatureIncomplete);
        Assert.NotEmpty(feature.Diagnostics);
    }

    [Fact]
    public void Extract_ChargeManaAndSkillCharge_WithNullNativeValues_MarkIncomplete()
    {
        var chargeMana = new AbyssCodeEntryDto
        {
            Id = 6001,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectChargeMana",
                ExtraDetail = "energy=99",
                ManaEnergy = null
            }
        };
        var skillCharge = new AbyssCodeEntryDto
        {
            Id = 6002,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectSkillCharge",
                ExtraDetail = "charge=88",
                SkillChargePermille = null
            }
        };

        AbyssCodeFeature fMana = AbyssCodeFeatureExtractor.Extract(chargeMana);
        AbyssCodeFeature fSkill = AbyssCodeFeatureExtractor.Extract(skillCharge);

        Assert.Equal("chargeMana", fMana.EffectKey);
        Assert.Equal(0.0, fMana.TieBreakerMagnitude);
        Assert.True(fMana.IsFeatureIncomplete);
        Assert.NotEmpty(fMana.Diagnostics);

        Assert.Equal("skillCharge", fSkill.EffectKey);
        Assert.Equal(0.0, fSkill.TieBreakerMagnitude);
        Assert.True(fSkill.IsFeatureIncomplete);
        Assert.NotEmpty(fSkill.Diagnostics);
    }

    [Fact]
    public void Extract_IgnoresPoisonedExtraDetailAndLocalizedText()
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 7001,
            CodeType = 1,
            EffectType = 1,
            Name = "纹章：冲击 前排 侵蚀100% 研究点",
            Description = "纹章：冲击，仅限前排，侵蚀率高于100%时攻击力+999%",
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectStackLinkedBuff",
                ExtraDetail = "linkedBuff=CrestImpact;energy=999;charge=999",
                LinkedBuffTypeValue = 10000001,
                PlayerScope = new AbyssCodeScopeFilterDto
                {
                    PartyPositions = new List<string> { "Back" },
                    Elements = new List<string> { "Artifact", "Fire", "Water", "Earth", "Light", "Dark" }
                },
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 50 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeDomainKind.Combat, feature.DomainKind);
        Assert.Equal(AbyssCodeSystemKind.Passion, feature.SystemKind);
        Assert.False(feature.HasHardElementRestriction);
        Assert.Equal(AbyssCodePositionKind.Back, feature.PositionKind);
        Assert.Equal(AbyssCodeErosionKind.None, feature.ErosionKind);
        Assert.Equal("attack", feature.EffectKey);
        Assert.Equal(50.0, feature.TieBreakerMagnitude);
        Assert.False(feature.IsFeatureIncomplete);
    }

    [Theory]
    [InlineData(80, "maxHp")]
    [InlineData(52, "takenDamageDown")]
    [InlineData(20, "defence")]
    [InlineData(120, "skillChargeRate")]
    [InlineData(41, "damageUp")]
    [InlineData(140, "skillDamageUp")]
    [InlineData(32, "criticalDamage")]
    [InlineData(10, "attack")]
    [InlineData(30, "criticalRate")]
    [InlineData(90, "comboRate")]
    [InlineData(10000001, "grantCrest")]
    [InlineData(10000002, "grantCrest")]
    public void Extract_MapsAllTwelveCombatBuffTypes(int buffType, string expectedKey)
    {
        var entry = new AbyssCodeEntryDto
        {
            Id = 8000 + buffType % 1000,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                CrestGrantCount = buffType >= 10000001 ? 2 : null,
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = buffType, AbnormalPermille = 123 }
                }
            }
        };

        AbyssCodeFeature feature = AbyssCodeFeatureExtractor.Extract(entry);

        Assert.Equal(AbyssCodeDomainKind.Combat, feature.DomainKind);
        Assert.Equal(expectedKey, feature.EffectKey);
        Assert.Equal(buffType >= 10000001 ? 2.0 : 123.0, feature.TieBreakerMagnitude);
    }

    [Fact]
    public void Extract_ErosionLinkedBuff_UsesMaxAcrossAllBuffs_AndDetectsThreshold()
    {
        var linear = new AbyssCodeEntryDto
        {
            Id = 8501,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectErosionLinkedBuff",
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 0 },
                    new() { BuffTypeValue = 10, FixedValue = -450 }
                }
            }
        };
        var threshold = new AbyssCodeEntryDto
        {
            Id = 8502,
            CodeType = 1,
            EffectType = 1,
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                Situations = new List<AbyssCodeSituationDto>
                {
                    new() { TypeName = "BattleSituationAboveErosion", Percent = 50 }
                },
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10, RatePerMille = 250 }
                }
            }
        };

        AbyssCodeFeature fLinear = AbyssCodeFeatureExtractor.Extract(linear);
        AbyssCodeFeature fThreshold = AbyssCodeFeatureExtractor.Extract(threshold);

        Assert.Equal(AbyssCodeErosionKind.Linear, fLinear.ErosionKind);
        Assert.Equal(450.0, fLinear.TieBreakerMagnitude);
        Assert.Equal(AbyssCodeErosionKind.Threshold, fThreshold.ErosionKind);
        Assert.Equal(250.0, fThreshold.TieBreakerMagnitude);
    }

    [Fact]
    public void Extract_GrantCrestMagnitudeFallbackChain()
    {
        AbyssCodeEntryDto Make(int? crestCount, int? grantStack, long levelParam2) => new()
        {
            Id = 8600,
            CodeType = 1,
            EffectType = 1,
            LevelEffects = new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Param2 = levelParam2 }
            },
            Ability = new AbyssCodeAbilityDetailDto
            {
                EffectClass = "AbilityEffectParameterBuff",
                CrestGrantCount = crestCount,
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = 10000001, GrantStackCount = grantStack }
                }
            }
        };

        Assert.Equal(3.0, AbyssCodeFeatureExtractor.Extract(Make(3, 2, 1)).TieBreakerMagnitude);
        Assert.Equal(2.0, AbyssCodeFeatureExtractor.Extract(Make(null, 2, 1)).TieBreakerMagnitude);
        Assert.Equal(1.0, AbyssCodeFeatureExtractor.Extract(Make(null, null, 1)).TieBreakerMagnitude);
        Assert.Equal(0.0, AbyssCodeFeatureExtractor.Extract(Make(null, null, 0)).TieBreakerMagnitude);
    }

    [Fact]
    public void LevelHelpers_ClampFallbackAndStripTrailingSentinelRows()
    {
        var withSentinel = new AbyssCodeEntryDto
        {
            Id = 8701,
            Power = 9999,
            RuntimeMaxLevel = null,
            LevelEffects = new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 1, Param1 = 10, Param2 = 100, Power = 100, Description = "lv1" },
                new() { Level = 2, EffectType = 1, Param1 = 10, Param2 = 200, Power = 200, Description = "lv2" },
                new() { Level = 3, EffectType = 1, Param1 = 10, Param2 = 300, Power = 300, Description = "lv3" },
                new() { Level = 4, EffectType = 1, Param1 = 10, Param2 = 300, Power = 300, Description = "lv4 different text" }
            }
        };

        Assert.Equal(3, AbyssCodeFeatureExtractor.GetEffectiveRuntimeMaxLevel(withSentinel));
        Assert.Equal(100, AbyssCodeFeatureExtractor.GetPowerAtLevel(withSentinel, 0));
        Assert.Equal(300, AbyssCodeFeatureExtractor.GetPowerAtLevel(withSentinel, 10));
        Assert.True(AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(withSentinel, 3, 4));
        Assert.False(AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(withSentinel, 2, 3));
        Assert.False(AbyssCodeFeatureExtractor.HasSameNumericLevelEffect(withSentinel, 4, 5));

        withSentinel.RuntimeMaxLevel = 2;
        Assert.Equal(2, AbyssCodeFeatureExtractor.GetEffectiveRuntimeMaxLevel(withSentinel));

        var emptyLevels = new AbyssCodeEntryDto { Id = 8702, Power = 450, RuntimeMaxLevel = 0 };
        Assert.Null(AbyssCodeFeatureExtractor.GetLevelEffect(emptyLevels, 1));
        Assert.Equal(450, AbyssCodeFeatureExtractor.GetPowerAtLevel(emptyLevels, 1));
        Assert.Equal(1, AbyssCodeFeatureExtractor.GetEffectiveRuntimeMaxLevel(emptyLevels));
    }
}
