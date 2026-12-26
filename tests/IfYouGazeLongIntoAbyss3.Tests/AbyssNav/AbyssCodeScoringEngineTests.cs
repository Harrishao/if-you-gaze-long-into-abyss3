using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public class AbyssCodeScoringEngineTests
{
    private const string RealDumpPath =
        @"C:\Users\Harrishao\Apps\dotabyss_x_cl\BepInEx\plugins\IfYouGazeLongIntoAbyss3\data\abyss-codes-dump.json";

    private static readonly JsonSerializerOptions DumpJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    #region Helpers

    private static AbyssCodeEntryDto MakeCombatEntry(
        long id,
        AbyssMode mode = AbyssMode.Nether1,
        int category = 1,
        int rarity = 1,
        int buffTypeValue = 10,
        int ratePerMille = 100,
        string effectClass = "AbilityEffectParameterBuff",
        List<string>? elements = null,
        List<string>? positions = null,
        List<AbyssCodeSituationDto>? situations = null,
        int topLevelPower = 100,
        List<AbyssCodeLevelEffectDto>? levelEffects = null,
        int? runtimeMaxLevel = null,
        float? manaEnergy = null,
        int? skillChargePermille = null,
        List<AbyssCodeBuffParamDto>? customBuffs = null)
    {
        List<AbyssCodeBuffParamDto> buffs = customBuffs ?? (buffTypeValue > 0
            ? new List<AbyssCodeBuffParamDto>
            {
                new()
                {
                    BuffTypeValue = buffTypeValue,
                    RatePerMille = ratePerMille
                }
            }
            : new List<AbyssCodeBuffParamDto>());

        return new AbyssCodeEntryDto
        {
            Id = id,
            NetherId = mode == AbyssMode.Nether2 ? 2 : 1,
            ModeKey = mode.ToKey(),
            Name = $"Code_{id}",
            CodeType = 1,
            Rarity = rarity,
            Category = category,
            EffectType = 1,
            Power = topLevelPower,
            RuntimeMaxLevel = runtimeMaxLevel,
            LevelEffects = levelEffects ?? new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 1, Param1 = 1, Param2 = 1, Power = topLevelPower }
            },
            Ability = new AbyssCodeAbilityDetailDto
            {
                ScopeType = "AbilityScopePlayerSide",
                EffectClass = effectClass,
                PlayerScope = new AbyssCodeScopeFilterDto
                {
                    Elements = elements ?? new List<string> { "Artifact", "Fire", "Water", "Earth", "Light", "Dark" },
                    PartyPositions = positions ?? new List<string> { "Front", "Back", "Supporter" }
                },
                Situations = situations ?? new List<AbyssCodeSituationDto>(),
                Buffs = buffs,
                ManaEnergy = manaEnergy,
                SkillChargePermille = skillChargePermille
            }
        };
    }

    private static AbyssCodeEntryDto MakeMetaEntry(
        long id,
        AbyssMode mode = AbyssMode.Nether1,
        int category = 3,
        int rarity = 1,
        long param2 = 50,
        int power = 100,
        List<AbyssCodeLevelEffectDto>? levelEffects = null)
    {
        return new AbyssCodeEntryDto
        {
            Id = id,
            NetherId = mode == AbyssMode.Nether2 ? 2 : 1,
            ModeKey = mode.ToKey(),
            Name = $"Meta_{id}",
            CodeType = 1,
            Rarity = rarity,
            Category = category,
            EffectType = 12,
            EffectTypeName = string.Empty,
            Param2 = param2,
            Power = power,
            LevelEffects = levelEffects ?? new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 12, Param2 = param2, Power = power }
            }
        };
    }

    private static AbyssCodeEntryDto MakeErosionModifierEntry(
        long id,
        AbyssMode mode = AbyssMode.Nether1,
        int category = 3,
        int effectType = 7,
        long param1 = 5,
        int power = 300,
        List<AbyssCodeLevelEffectDto>? levelEffects = null)
    {
        return new AbyssCodeEntryDto
        {
            Id = id,
            NetherId = mode == AbyssMode.Nether2 ? 2 : 1,
            ModeKey = mode.ToKey(),
            Name = $"Erosion_{id}",
            CodeType = 1,
            Rarity = 3,
            Category = category,
            EffectType = effectType,
            Param1 = param1,
            Power = power,
            LevelEffects = levelEffects ?? new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = effectType, Param1 = param1, Power = power }
            }
        };
    }

    private static AbyssCodeEntryDto MakeHappeningEntry(
        long id,
        int category = 2,
        string scopeType = "AbilityScopeEnemySide",
        int buffTypeValue = 20,
        int ratePerMille = 300,
        int power = -1000)
    {
        return new AbyssCodeEntryDto
        {
            Id = id,
            NetherId = 2,
            ModeKey = AbyssMode.Nether2.ToKey(),
            Name = $"Happening_{id}",
            CodeType = 2,
            Rarity = 1,
            Category = category,
            EffectType = 1,
            Power = power,
            LevelEffects = new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 1, Power = power },
                new() { Level = 2, EffectType = 1, Power = power }
            },
            Ability = new AbyssCodeAbilityDetailDto
            {
                ScopeType = scopeType,
                EffectClass = "AbilityEffectParameterBuff",
                Situations = new List<AbyssCodeSituationDto>
                {
                    new() { TypeName = "BattleSituationGameStart" }
                },
                Buffs = new List<AbyssCodeBuffParamDto>
                {
                    new() { BuffTypeValue = buffTypeValue, RatePerMille = ratePerMille }
                }
            }
        };
    }

    private static AbyssCodeEntryDto MakeUnknownEntry(long id, AbyssMode mode = AbyssMode.Nether1, int category = 1)
    {
        return new AbyssCodeEntryDto
        {
            Id = id,
            NetherId = mode == AbyssMode.Nether2 ? 2 : 1,
            ModeKey = mode.ToKey(),
            Name = $"Unknown_{id}",
            CodeType = 1,
            Category = category,
            EffectType = 999,
            Power = 500
        };
    }

    private static AbyssCodeCatalogIndex BuildCatalog(params AbyssCodeEntryDto[] entries)
    {
        var snapshot = new AbyssCodeCatalogSnapshot
        {
            Available = true,
            Nethers = new List<AbyssNetherDefinitionDto>
            {
                new() { Id = 1, Type = 1, ModeKey = "nether1", MaxCodeCount = 20 },
                new() { Id = 2, Type = 2, ModeKey = "nether2", MaxCodeCount = 15 }
            },
            Codes = entries.ToList()
        };
        return AbyssCodeCatalogIndex.FromSnapshot(snapshot);
    }

    private static AbyssCodePolicyProfile CreateManualProfile(AbyssMode mode = AbyssMode.Nether1)
    {
        AbyssCodePolicyProfile profile = AbyssCodePolicyDocument.CreateDefaultProfile(mode);
        profile.Enabled = true;
        profile.BanIds = new List<long>();
        profile.PinIds = new List<long>();
        profile.System.Passion.Mode = AbyssCodeWeightModes.Manual;
        profile.System.Passion.Value = 1.0;
        profile.System.Impact.Mode = AbyssCodeWeightModes.Manual;
        profile.System.Impact.Value = 1.0;
        profile.Position.Front.Mode = AbyssCodeWeightModes.Manual;
        profile.Position.Front.Value = 1.0;
        profile.Position.Back.Mode = AbyssCodeWeightModes.Manual;
        profile.Position.Back.Value = 1.0;
        return profile;
    }

    private static AbyssPartyMemberSnapshot MakeMember(
        long charId,
        int partyPos,
        int elementType,
        int manaType = 0,
        bool isAlive = true,
        double? hpPercent = 1.0)
    {
        return new AbyssPartyMemberSnapshot
        {
            PartyIndex = (int)charId,
            CharacterId = charId,
            PartyPosition = partyPos,
            ElementType = elementType,
            ManaType = manaType,
            IsAlive = isAlive,
            HpPercent = hpPercent
        };
    }

    #endregion

    #region Suite #4: Two formulas, rarity irrelevant, 1e-9 float tolerance

    [Fact]
    public void TwoFormulas_RarityIrrelevant_AndZeroMetaIsKnownZeroNotUnknown()
    {
        AbyssCodeEntryDto rCard = MakeCombatEntry(
            1,
            rarity: 1,
            buffTypeValue: 10, // attack = 22
            elements: new List<string> { "Fire", "Water", "Earth" }, // Passion
            positions: new List<string> { "Front" },
            situations: new List<AbyssCodeSituationDto> { new() { TypeName = "BattleSituationAboveErosion" } },
            topLevelPower: 100);
        AbyssCodeEntryDto ssrCard = MakeCombatEntry(
            2,
            rarity: 3,
            buffTypeValue: 10, // attack = 22
            elements: new List<string> { "Fire", "Water", "Earth" }, // Passion
            positions: new List<string> { "Front" },
            situations: new List<AbyssCodeSituationDto> { new() { TypeName = "BattleSituationAboveErosion" } },
            topLevelPower: 100);
        AbyssCodeEntryDto metaCard = MakeMetaEntry(3, param2: 50, power: 100);
        AbyssCodeEntryDto erosionCard = MakeErosionModifierEntry(4, effectType: 7, param1: 5, power: 300);

        AbyssCodeCatalogIndex catalog = BuildCatalog(rCard, ssrCard, metaCard, erosionCard);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.System.Passion.Value = 1.5;
        profile.Position.Front.Value = 0.5;
        profile.Erosion.Threshold = 2.0;
        profile.Meta.ResearchPoint = 0.0;

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 20,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 2 },
                new() { SlotIndex = 2, CodeId = 3 },
                new() { SlotIndex = 3, CodeId = 4 }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);

        double expectedCombat = 22.0 * 1.5 * 0.5 * 2.0; // 33.0
        Assert.Equal(expectedCombat, result.Candidates[0].BaseScore, 9);
        Assert.Equal(expectedCombat, result.Candidates[1].BaseScore, 9);
        Assert.Equal(0.0, result.Candidates[2].BaseScore, 9);
        Assert.True(result.Candidates[2].IsKnownZeroScore);
        Assert.False(result.Candidates[2].IsUnknownEffect);
        Assert.Equal(0.0, result.Candidates[3].BaseScore, 9);
        Assert.True(result.Candidates[3].IsKnownZeroScore);
        Assert.False(result.Candidates[3].IsUnknownEffect);
        Assert.Equal(AbyssCodeDecisionKind.Select, result.Decision.DecisionKind);
        Assert.Equal(0, result.Decision.SelectedIndex); // SlotIndex tie-break
        Assert.Equal(1, result.Decision.SelectedCodeId);
        Assert.Equal(expectedCombat, result.Decision.NetGain!.Value, 9);
    }

    [Fact]
    public void MetaReward_UsesMetaResearchPointFormulaWithoutMultipliers()
    {
        AbyssCodeEntryDto meta = MakeMetaEntry(10, param2: 150, power: 200);
        AbyssCodeCatalogIndex catalog = BuildCatalog(meta);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.System.Passion.Value = 5.0;
        profile.Position.Front.Value = 5.0;
        profile.Erosion.Linear = 5.0;
        profile.Meta.ResearchPoint = 17.5;

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 10 } }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(17.5, result.Candidates[0].BaseScore, 9);
        Assert.Equal(1.0, result.Candidates[0].SystemMultiplier, 9);
        Assert.Equal(1.0, result.Candidates[0].PositionMultiplier, 9);
        Assert.Equal(1.0, result.Candidates[0].ErosionMultiplier, 9);
        Assert.False(result.Candidates[0].IsKnownZeroScore);
    }

    [Fact]
    public void ScoreTieTolerance_Treats20Times3_2Minus2_6AsTiedWith12Times1_0()
    {
        // IEEE 754: 20.0 * (3.2 - 2.6) == 12.000000000000004 != 12.0
        double upgradeVal = 20.0 * (3.2 - 2.6);
        Assert.NotEqual(12.0, upgradeVal);
        Assert.True(Math.Abs(upgradeVal - 12.0) <= AbyssCodeScoringEngine.ScoreTieTolerance);

        AbyssCodeEntryDto skillChargeUpgrade = MakeCombatEntry(
            101,
            mode: AbyssMode.Nether2,
            buffTypeValue: 120, // skillChargeRate = 20
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Power = 100 },
                new() { Level = 2, Power = 200 },
                new() { Level = 3, Power = 300 },
                new() { Level = 4, Power = 400 }
            });
        AbyssCodeEntryDto defNew = MakeCombatEntry(
            102,
            mode: AbyssMode.Nether2,
            buffTypeValue: 20, // defence = 12
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Power = 500 } // higher PowerDelta wins the tie!
            });

        AbyssCodeCatalogIndex catalog = BuildCatalog(skillChargeUpgrade, defNew);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.Effects.SkillChargeRate = 20.0;
        profile.Effects.Defence = 12.0;
        profile.Advanced.LevelMultipliers = new[] { 1.0, 1.8, 2.6, 3.2 };

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            MaxCodeCount = 15,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 101, OwnedLevel = 3, GrantPreviewLevel = 4, CanLevelUp = true },
                new() { SlotIndex = 1, CodeId = 102, OwnedLevel = 0, GrantPreviewLevel = 1, CanLevelUp = false }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(upgradeVal, result.Candidates[0].NetGain, 12);
        Assert.Equal(12.0, result.Candidates[1].NetGain, 12);
        Assert.Equal(100, result.Candidates[0].PowerDelta);
        Assert.Equal(500, result.Candidates[1].PowerDelta);
        // Without 1e-9 tolerance, 101 would wrongly win by 3.55e-15! With tolerance, 102 wins on PowerDelta.
        Assert.Equal(1, result.Decision.SelectedIndex);
        Assert.Equal(102, result.Decision.SelectedCodeId);
    }

    #endregion

    #region Suite #5: UnknownEffect / IsFeatureIncomplete

    [Fact]
    public void UnknownAndIncomplete_NeverTreatedAsZero_AndDoNotReplaceHappening()
    {
        AbyssCodeEntryDto unknown = MakeUnknownEntry(901, AbyssMode.Nether2);
        AbyssCodeEntryDto incomplete = MakeCombatEntry(
            902,
            mode: AbyssMode.Nether2,
            buffTypeValue: 0,
            effectClass: "AbilityEffectChargeMana",
            manaEnergy: null); // IsFeatureIncomplete == true
        AbyssCodeEntryDto ownedHappening = MakeHappeningEntry(910, buffTypeValue: 11, scopeType: "AbilityScopePlayerSide"); // -22

        AbyssCodeCatalogIndex catalog = BuildCatalog(unknown, incomplete, ownedHappening);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.PinIds = new List<long> { 901 }; // Even pinning unknown must not force-select it!

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            MaxCodeCount = 1,
            AllowHappeningAsReplaceSource = true,
            IsForcedGrant = true,
            CanReroll = false,
            CanDecline = false,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 901 },
                new() { SlotIndex = 1, CodeId = 902 },
                new() { SlotIndex = 2, CodeId = 999999 } // missing from catalog
            },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 910, Level = 1, IsHappening = true, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 1, ModelIndex = 0 }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);

        Assert.All(result.Candidates, c => Assert.False(c.IsKnownZeroScore));
        Assert.True(result.Candidates[0].IsUnknownEffect);
        Assert.True(result.Candidates[1].IsFeatureIncomplete);
        Assert.True(result.Candidates[2].IsUnknownEffect);
        Assert.Equal(AbyssCodeDecisionKind.Pause, result.Decision.DecisionKind);
        Assert.True(result.Decision.ShouldPause);
        Assert.Equal(5, result.FallbackTierUsed);
        Assert.True(result.UsedForcedFallback);
        Assert.NotEmpty(result.Decision.Diagnostics);
    }

    [Fact]
    public void UnknownOwnedCode_ExcludedFromVoluntarySwapTargets()
    {
        AbyssCodeEntryDto newCard = MakeCombatEntry(10, mode: AbyssMode.Nether1, buffTypeValue: 10); // +22
        AbyssCodeEntryDto ownedUnknown = MakeUnknownEntry(20, AbyssMode.Nether1);
        AbyssCodeEntryDto ownedKnown = MakeCombatEntry(30, mode: AbyssMode.Nether1, buffTypeValue: 80); // +10

        AbyssCodeCatalogIndex catalog = BuildCatalog(newCard, ownedUnknown, ownedKnown);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 2,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 10 } },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 20, Level = 1, CanRemoveOnReplace = true, IsInteractable = true },
                new() { CodeId = 30, Level = 1, CanRemoveOnReplace = true, IsInteractable = true }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, result.Decision.DecisionKind);
        Assert.Equal(30, result.Decision.ReplaceRemoveCodeId); // unknown 20 skipped!
        Assert.Equal(12.0, result.Decision.NetGain!.Value, 9);
        Assert.Single(result.EligibleRemoveTargets);
        Assert.Equal(30, result.EligibleRemoveTargets[0].CodeId);
    }

    #endregion

    #region Suite #6: Party adaptive proportions & Joint Zero-Coverage Guard

    [Fact]
    public void PartyAdaptive_ExcludesAssistNone_IgnoresDeath_UsesManaFallback_AndIndependentModes()
    {
        AbyssCodeEntryDto passionCard = MakeCombatEntry(
            1,
            mode: AbyssMode.Nether2,
            buffTypeValue: 10, // 22
            elements: new List<string> { "Fire", "Water", "Earth" },
            positions: new List<string> { "Front" });
        AbyssCodeEntryDto impactCard = MakeCombatEntry(
            2,
            mode: AbyssMode.Nether2,
            buffTypeValue: 10, // 22
            elements: new List<string> { "Artifact", "Light", "Dark" },
            positions: new List<string> { "Back" });

        AbyssCodeCatalogIndex catalog = BuildCatalog(passionCard, impactCard);
        AbyssCodePolicyProfile profile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        profile.System.Passion.Mode = AbyssCodeWeightModes.Adaptive;
        profile.System.Impact.Mode = AbyssCodeWeightModes.Manual;
        profile.System.Impact.Value = 2.0;
        profile.Position.Front.Mode = AbyssCodeWeightModes.Adaptive;
        profile.Position.Back.Mode = AbyssCodeWeightModes.Adaptive;

        // 4 main members (ignoring IsAlive=false!):
        // 1: Front, Fire (Passion), DEAD
        // 2: Front, Element=0 -> ManaType=2 (Passion fallback)
        // 3: Back, Element=99 -> ManaType=3 (Impact fallback)
        // 4: Back, Element=0, ManaType=0 (unresolved -> counts toward MainMemberCount only)
        // Excluded: Assist(3) and None(0)
        var members = new List<AbyssPartyMemberSnapshot>
        {
            MakeMember(1, partyPos: 1, elementType: 2, isAlive: false, hpPercent: 0.0),
            MakeMember(2, partyPos: 1, elementType: 0, manaType: 2),
            MakeMember(3, partyPos: 2, elementType: 99, manaType: 3),
            MakeMember(4, partyPos: 2, elementType: 0, manaType: 0),
            MakeMember(5, partyPos: 3, elementType: 5), // Assist -> excluded
            MakeMember(6, partyPos: 0, elementType: 2), // None -> excluded
            MakeMember(0, partyPos: 1, elementType: 2)  // CharacterId == 0 -> excluded
        };

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            PartyMembers = members,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 2 }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);

        Assert.True(result.PartyCoverage.IsSnapshotValid);
        Assert.Equal(4, result.PartyCoverage.MainMemberCount);
        Assert.Equal(2, result.PartyCoverage.PassionCount);
        Assert.Equal(1, result.PartyCoverage.ImpactCount);
        Assert.Equal(2, result.PartyCoverage.FrontCount);
        Assert.Equal(2, result.PartyCoverage.BackCount);
        Assert.Equal(0.5, result.PartyCoverage.EffectivePassion, 9);
        Assert.Equal(2.0, result.PartyCoverage.EffectiveImpact, 9); // manual!
        Assert.Equal(0.5, result.PartyCoverage.EffectiveFront, 9);
        Assert.Equal(0.5, result.PartyCoverage.EffectiveBack, 9);
        Assert.NotEmpty(result.PartyCoverage.Diagnostics); // Mana fallback + unresolved diagnostics

        // Card 1: 22 * 0.5 (Passion adaptive) * 0.5 (Front adaptive) = 5.5
        Assert.Equal(5.5, result.Candidates[0].BaseScore, 9);
        // Card 2: 22 * 2.0 (Impact manual) * 0.5 (Back adaptive) = 22.0
        Assert.Equal(22.0, result.Candidates[1].BaseScore, 9);
        Assert.False(result.Candidates[0].IsJointZeroCoverageTriggered);
        Assert.False(result.Candidates[1].IsJointZeroCoverageTriggered);
    }

    [Fact]
    public void PartyAdaptive_ZeroMainMembersOrNull_FallbacksTo1_0()
    {
        AbyssCodeEntryDto card = MakeCombatEntry(
            1,
            mode: AbyssMode.Nether2,
            buffTypeValue: 10,
            elements: new List<string> { "Fire", "Water", "Earth" },
            positions: new List<string> { "Front" });
        AbyssCodeCatalogIndex catalog = BuildCatalog(card);
        AbyssCodePolicyProfile profile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);

        var snapshotNull = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            PartyMembers = null,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } }
        };
        AbyssCodeEvaluationResult resNull = AbyssCodeScoringEngine.Evaluate(snapshotNull, profile, catalog);
        Assert.False(resNull.PartyCoverage.IsSnapshotValid);
        Assert.Equal(1.0, resNull.PartyCoverage.EffectivePassion, 9);
        Assert.Equal(1.0, resNull.PartyCoverage.EffectiveFront, 9);
        Assert.Equal(22.0, resNull.Candidates[0].BaseScore, 9);
        Assert.False(resNull.Candidates[0].IsJointZeroCoverageTriggered);
        Assert.NotEmpty(resNull.PartyCoverage.Diagnostics);

        var snapshotAssistOnly = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            PartyMembers = new List<AbyssPartyMemberSnapshot> { MakeMember(1, partyPos: 3, elementType: 2) },
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } }
        };
        AbyssCodeEvaluationResult resAssist = AbyssCodeScoringEngine.Evaluate(snapshotAssistOnly, profile, catalog);
        Assert.False(resAssist.PartyCoverage.IsSnapshotValid);
        Assert.Equal(0, resAssist.PartyCoverage.MainMemberCount);
        Assert.Equal(22.0, resAssist.Candidates[0].BaseScore, 9);
    }

    [Fact]
    public void JointZeroCoverageGuard_2ImpactFrontAnd2PassionBackFacing120018_ForcesZero()
    {
        AbyssCodeEntryDto card120018 = MakeCombatEntry(
            120018,
            mode: AbyssMode.Nether2,
            category: 1,
            rarity: 2,
            buffTypeValue: 10000001, // grantCrest = 25
            elements: new List<string> { "Fire", "Water", "Earth" }, // Passion
            positions: new List<string> { "Front" });
        AbyssCodeCatalogIndex catalog = BuildCatalog(card120018);

        var party = new List<AbyssPartyMemberSnapshot>
        {
            MakeMember(1, partyPos: 1, elementType: 1), // Impact Front
            MakeMember(2, partyPos: 1, elementType: 5), // Impact Front
            MakeMember(3, partyPos: 2, elementType: 2), // Passion Back
            MakeMember(4, partyPos: 2, elementType: 3)  // Passion Back
        };

        AbyssCodePolicyProfile adaptiveProfile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            PartyMembers = party,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 120018 } }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, adaptiveProfile, catalog);
        Assert.True(result.PartyCoverage.IsSnapshotValid);
        Assert.Equal(0.5, result.PartyCoverage.EffectivePassion, 9);
        Assert.Equal(0.5, result.PartyCoverage.EffectiveFront, 9);
        Assert.True(result.Candidates[0].IsJointZeroCoverageTriggered);
        Assert.Equal(0.0, result.Candidates[0].BaseScore, 9);
        Assert.Equal(0.0, result.Candidates[0].NetGain, 9);
        Assert.True(result.Candidates[0].IsKnownZeroScore);

        // When one of the two weights is switched to manual, guard must NOT trigger!
        AbyssCodePolicyProfile mixedProfile = adaptiveProfile.Clone();
        mixedProfile.Position.Front.Mode = AbyssCodeWeightModes.Manual;
        mixedProfile.Position.Front.Value = 1.0;
        AbyssCodeEvaluationResult mixedResult = AbyssCodeScoringEngine.Evaluate(snapshot, mixedProfile, catalog);
        Assert.False(mixedResult.Candidates[0].IsJointZeroCoverageTriggered);
        Assert.Equal(25.0 * 0.5 * 1.0, mixedResult.Candidates[0].BaseScore, 9);
    }

    #endregion

    #region Suite #7: Happening 6-category negation & tie-breaker

    [Fact]
    public void Happening_All6CategoriesNegatedWithoutMultipliers_AndSkipsTieBreakerMagnitude()
    {
        AbyssCodeEntryDto h1 = MakeHappeningEntry(110029, scopeType: "AbilityScopeEnemySide", buffTypeValue: 10, ratePerMille: 200); // -takenDamageDown = -15
        AbyssCodeEntryDto h2 = MakeHappeningEntry(110030, scopeType: "AbilityScopeEnemySide", buffTypeValue: 20, ratePerMille: 300); // -attack = -22
        AbyssCodeEntryDto h3 = MakeHappeningEntry(110031, scopeType: "AbilityScopePlayerSide", buffTypeValue: 11, ratePerMille: 200); // -attack = -22
        AbyssCodeEntryDto h4 = MakeHappeningEntry(110032, scopeType: "AbilityScopePlayerSide", buffTypeValue: 21, ratePerMille: 300); // -defence = -12
        AbyssCodeEntryDto h5 = MakeHappeningEntry(110033, scopeType: "AbilityScopePlayerSide", buffTypeValue: 31, ratePerMille: 200); // -criticalRate = -18
        AbyssCodeEntryDto h6 = MakeHappeningEntry(110034, scopeType: "AbilityScopePlayerSide", buffTypeValue: 81, ratePerMille: 200); // -maxHp = -10

        AbyssCodeCatalogIndex catalog = BuildCatalog(h1, h2, h3, h4, h5, h6);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.System.Passion.Value = 5.0;
        profile.System.Impact.Value = 5.0;
        profile.Position.Front.Value = 5.0;
        profile.Position.Back.Value = 5.0;
        profile.Erosion.Linear = 5.0;
        profile.Erosion.Threshold = 5.0;

        var snapshotAll = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 110029, IsHappening = true },
                new() { SlotIndex = 1, CodeId = 110030, IsHappening = true },
                new() { SlotIndex = 2, CodeId = 110031, IsHappening = true },
                new() { SlotIndex = 3, CodeId = 110032, IsHappening = true },
                new() { SlotIndex = 4, CodeId = 110033, IsHappening = true },
                new() { SlotIndex = 5, CodeId = 110034, IsHappening = true }
            }
        };

        AbyssCodeEvaluationResult resAll = AbyssCodeScoringEngine.Evaluate(snapshotAll, profile, catalog);
        Assert.Equal(-15.0, resAll.Candidates[0].BaseScore, 9);
        Assert.Equal(-22.0, resAll.Candidates[1].BaseScore, 9);
        Assert.Equal(-22.0, resAll.Candidates[2].BaseScore, 9);
        Assert.Equal(-12.0, resAll.Candidates[3].BaseScore, 9);
        Assert.Equal(-18.0, resAll.Candidates[4].BaseScore, 9);
        Assert.Equal(-10.0, resAll.Candidates[5].BaseScore, 9);
        Assert.All(resAll.Candidates, c =>
        {
            Assert.True(c.IsNegatedHappening);
            Assert.Equal(1.0, c.SystemMultiplier, 9);
            Assert.Equal(1.0, c.PositionMultiplier, 9);
            Assert.Equal(1.0, c.ErosionMultiplier, 9);
            Assert.Equal(1.0, c.LevelMultiplierApplied, 9);
        });
        Assert.Equal(110034, resAll.Decision.SelectedCodeId); // least negative (-10)

        // Compare 110031 (slot 0, 200‰, -22) vs 110030 (slot 1, 300‰, -22): TieBreakerMagnitude MUST be skipped -> slot 0 wins!
        var snapshotTie = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 110031, IsHappening = true },
                new() { SlotIndex = 1, CodeId = 110030, IsHappening = true }
            }
        };
        AbyssCodeEvaluationResult resTie = AbyssCodeScoringEngine.Evaluate(snapshotTie, profile, catalog);
        Assert.Equal(0, resTie.Decision.SelectedIndex);
        Assert.Equal(110031, resTie.Decision.SelectedCodeId);

        // And with PowerDelta difference, higher PowerDelta wins over SlotIndex.
        var snapshotPower = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 110031, IsHappening = true, RuntimePowerDelta = -1000 },
                new() { SlotIndex = 1, CodeId = 110030, IsHappening = true, RuntimePowerDelta = -500 }
            }
        };
        AbyssCodeEvaluationResult resPower = AbyssCodeScoringEngine.Evaluate(snapshotPower, profile, catalog);
        Assert.Equal(1, resPower.Decision.SelectedIndex);
        Assert.Equal(110030, resPower.Decision.SelectedCodeId);
    }

    #endregion

    #region Suite #8: Color gate, pinOverridesColorGate, multiple Pins order

    [Fact]
    public void ColorGate_AndPinOverridesColorGate_AndMultiplePinOrder()
    {
        AbyssCodeEntryDto redHigh = MakeCombatEntry(1, category: 1, buffTypeValue: 41); // damageUp = 35
        AbyssCodeEntryDto blueLow = MakeCombatEntry(2, category: 3, buffTypeValue: 80); // maxHp = 10
        AbyssCodeEntryDto blueMid = MakeCombatEntry(3, category: 3, buffTypeValue: 10); // attack = 22
        AbyssCodeEntryDto yellowNormal = MakeCombatEntry(4, category: 2, buffTypeValue: 20); // defence = 12

        AbyssCodeCatalogIndex catalog = BuildCatalog(redHigh, blueLow, blueMid, yellowNormal);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.AllowedCategories = new List<int> { 2 }; // Yellow only
        profile.PinIds = new List<long> { 2, 3 }; // Pin #0 = id 2 (score 10), Pin #1 = id 3 (score 22)
        profile.PinOverridesColorGate = true;

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            CanReroll = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 3 }, // PinOrderIndex 1
                new() { SlotIndex = 2, CodeId = 2 }, // PinOrderIndex 0 (lower score but earlier in PinIds!)
                new() { SlotIndex = 3, CodeId = 4 }
            }
        };

        AbyssCodeEvaluationResult overrideTrue = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.True(overrideTrue.Candidates[0].IsBlockedByColorGate);
        Assert.True(overrideTrue.Candidates[1].IsBlockedByColorGate);
        Assert.True(overrideTrue.Candidates[2].IsBlockedByColorGate);
        Assert.False(overrideTrue.Candidates[3].IsBlockedByColorGate);
        Assert.Equal(AbyssCodeDecisionKind.Select, overrideTrue.Decision.DecisionKind);
        Assert.Equal(2, overrideTrue.Decision.SelectedCodeId); // Pin list order wins!
        Assert.Equal(2, overrideTrue.Decision.SelectedIndex);
        Assert.Equal("必抓(Pin)", overrideTrue.Candidates[2].StatusLabel);

        // With pinOverridesColorGate == false, pinned blue cards are blocked by color gate -> yellowNormal wins!
        profile.PinOverridesColorGate = false;
        AbyssCodeEvaluationResult overrideFalse = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Select, overrideFalse.Decision.DecisionKind);
        Assert.Equal(4, overrideFalse.Decision.SelectedCodeId);
        Assert.Equal("必抓(被颜色门禁拦截)", overrideFalse.Candidates[2].StatusLabel);
    }

    #endregion

    #region Suite #9: 6-layer priority chain

    [Fact]
    public void AllowReplaceOnFullFalse_BlocksVoluntaryPinReplace_ButAllowsUpgrade()
    {
        AbyssCodeEntryDto pinNew = MakeCombatEntry(201, mode: AbyssMode.Nether2, buffTypeValue: 41); // 35
        AbyssCodeEntryDto ownedLow = MakeCombatEntry(202, mode: AbyssMode.Nether2, buffTypeValue: 80); // 10
        AbyssCodeEntryDto upgradeCard = MakeCombatEntry(
            203,
            mode: AbyssMode.Nether2,
            buffTypeValue: 10, // 22
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Power = 100 },
                new() { Level = 2, Power = 250 }
            });

        AbyssCodeCatalogIndex catalog = BuildCatalog(pinNew, ownedLow, upgradeCard);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.PinIds = new List<long> { 201 };
        profile.Advanced.AllowReplaceOnFull = false;

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            MaxCodeCount = 1,
            CanDecline = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 201, OwnedLevel = 0, GrantPreviewLevel = 1 },
                new() { SlotIndex = 1, CodeId = 203, OwnedLevel = 1, GrantPreviewLevel = 2, CanLevelUp = true }
            },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 202, Level = 1, CanRemoveOnReplace = true, IsInteractable = true }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.True(result.Candidates[0].IsPinned);
        Assert.True(result.Candidates[0].IsBlockedByAllowReplaceOnFull);
        Assert.Equal(AbyssCodeDecisionKind.Upgrade, result.Decision.DecisionKind);
        Assert.Equal(203, result.Decision.SelectedCodeId);
        Assert.False(result.Decision.RequiresReplace);
        Assert.Equal(150, result.Decision.PowerDelta);
    }

    [Fact]
    public void OwnedPinProtection_Protects30024Voluntarily_AndRelaxesOnlyInTier4()
    {
        AbyssCodeEntryDto card30024 = MakeErosionModifierEntry(30024, AbyssMode.Nether1, category: 3, effectType: 7, param1: 5);
        AbyssCodeEntryDto weakNormal = MakeCombatEntry(100, AbyssMode.Nether1, buffTypeValue: 80); // 10
        AbyssCodeEntryDto newCard = MakeCombatEntry(200, AbyssMode.Nether1, buffTypeValue: 10); // 22

        AbyssCodeCatalogIndex catalog = BuildCatalog(card30024, weakNormal, newCard);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.PinIds = new List<long> { 30024 };

        // Case 1: Both 30024 (pinned, 0) and weakNormal (10) owned -> voluntary replace MUST pick weakNormal!
        var snapBoth = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 2,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 200 } },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 30024, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 2, ModelIndex = 0 },
                new() { CodeId = 100, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 0, ModelIndex = 1 }
            }
        };
        AbyssCodeEvaluationResult resBoth = AbyssCodeScoringEngine.Evaluate(snapBoth, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resBoth.Decision.DecisionKind);
        Assert.Equal(100, resBoth.Decision.ReplaceRemoveCodeId);
        Assert.Equal(12.0, resBoth.Decision.NetGain!.Value, 9);
        Assert.False(resBoth.UsedForcedFallback);

        // Case 2: Only 30024 owned, canDecline=true -> voluntary replace blocked, declines cleanly without touching 30024!
        var snapOnlyPinCanDecline = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 1,
            CanDecline = true,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 200 } },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 30024, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 2, ModelIndex = 0 }
            }
        };
        AbyssCodeEvaluationResult resDecline = AbyssCodeScoringEngine.Evaluate(snapOnlyPinCanDecline, profile, catalog);
        Assert.True(resDecline.Candidates[0].IsBlockedByNoReplaceTarget);
        Assert.Equal(AbyssCodeDecisionKind.Decline, resDecline.Decision.DecisionKind);

        // Case 3: Only 30024 owned, forced (no reroll, no decline) -> Tier 4 relaxes owned-Pin protection!
        var snapOnlyPinForced = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 1,
            CanReroll = false,
            CanDecline = false,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 200 } },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 30024, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 2, ModelIndex = 0 }
            }
        };
        AbyssCodeEvaluationResult resTier4 = AbyssCodeScoringEngine.Evaluate(snapOnlyPinForced, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resTier4.Decision.DecisionKind);
        Assert.Equal(30024, resTier4.Decision.ReplaceRemoveCodeId);
        Assert.Equal(22.0, resTier4.Decision.NetGain!.Value, 9);
        Assert.Equal(4, resTier4.FallbackTierUsed);
        Assert.True(resTier4.UsedForcedFallback);
        Assert.Equal(4, resTier4.Candidates[0].UsedFallbackTier);
    }

    [Fact]
    public void AllowHappeningAsReplaceSource_PrioritizesRemovingHappeningWithPlus42Gain()
    {
        AbyssCodeEntryDto newCard = MakeCombatEntry(1, mode: AbyssMode.Nether2, buffTypeValue: 6 * 0 + 120); // skillChargeRate = 20
        AbyssCodeEntryDto ownedHappening = MakeHappeningEntry(110031, scopeType: "AbilityScopePlayerSide", buffTypeValue: 11); // -attack = -22
        AbyssCodeEntryDto ownedNormal = MakeCombatEntry(2, mode: AbyssMode.Nether2, buffTypeValue: 80); // maxHp = 10

        AbyssCodeCatalogIndex catalog = BuildCatalog(newCard, ownedHappening, ownedNormal);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);

        var snapAllowed = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            MaxCodeCount = 2,
            AllowHappeningAsReplaceSource = true,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 110031, Level = 1, IsHappening = true, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 1, ModelIndex = 0 },
                new() { CodeId = 2, Level = 1, IsHappening = false, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 0, ModelIndex = 1 }
            }
        };

        AbyssCodeEvaluationResult resAllowed = AbyssCodeScoringEngine.Evaluate(snapAllowed, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resAllowed.Decision.DecisionKind);
        Assert.Equal(110031, resAllowed.Decision.ReplaceRemoveCodeId);
        Assert.Equal(42.0, resAllowed.Decision.NetGain!.Value, 9); // 20 - (-22) = +42

        snapAllowed.AllowHappeningAsReplaceSource = false;
        AbyssCodeEvaluationResult resDisallowed = AbyssCodeScoringEngine.Evaluate(snapAllowed, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resDisallowed.Decision.DecisionKind);
        Assert.Equal(2, resDisallowed.Decision.ReplaceRemoveCodeId);
        Assert.Equal(10.0, resDisallowed.Decision.NetGain!.Value, 9); // 20 - 10 = +10
    }

    [Fact]
    public void ForcedFallbackTiers_EscalateInExactOrder_1_2_3_4_5()
    {
        AbyssCodeEntryDto cLowGain = MakeCombatEntry(1, category: 1, buffTypeValue: 80); // 10
        AbyssCodeEntryDto cColorBlocked = MakeCombatEntry(2, category: 2, buffTypeValue: 10); // 22
        AbyssCodeEntryDto cBanned = MakeCombatEntry(3, category: 3, buffTypeValue: 41); // 35
        AbyssCodeEntryDto owned10 = MakeCombatEntry(10, category: 1, buffTypeValue: 80); // 10

        AbyssCodeCatalogIndex catalog = BuildCatalog(cLowGain, cColorBlocked, cBanned, owned10);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.AllowedCategories = new List<int> { 1 };
        profile.BanIds = new List<long> { 3 };
        profile.Advanced.AllowReplaceOnFull = false;
        profile.Advanced.ReplaceMinGainThreshold = 5.0;

        var owned = new List<AbyssOwnedCodeSnapshot>
        {
            new() { CodeId = 10, Level = 1, CanRemoveOnReplace = true, IsInteractable = true }
        };

        // Tier 1: relaxes allowReplaceOnFull & replaceMinGainThreshold -> picks cLowGain (1), NOT color-blocked (2) or banned (3)
        var s1 = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            MaxCodeCount = 1,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 2 },
                new() { SlotIndex = 2, CodeId = 3 }
            },
            OwnedCodes = owned
        };
        AbyssCodeEvaluationResult r1 = AbyssCodeScoringEngine.Evaluate(s1, profile, catalog);
        Assert.Equal(1, r1.FallbackTierUsed);
        Assert.Equal(1, r1.Decision.SelectedCodeId);

        // Tier 2: only color-blocked (2) and banned (3) -> picks color-blocked (2)
        s1.Candidates = new List<AbyssCodeCandidateSnapshot>
        {
            new() { SlotIndex = 0, CodeId = 2 },
            new() { SlotIndex = 1, CodeId = 3 }
        };
        AbyssCodeEvaluationResult r2 = AbyssCodeScoringEngine.Evaluate(s1, profile, catalog);
        Assert.Equal(2, r2.FallbackTierUsed);
        Assert.Equal(2, r2.Decision.SelectedCodeId);

        // Tier 3: only banned (3) -> picks banned (3)
        s1.Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 3 } };
        AbyssCodeEvaluationResult r3 = AbyssCodeScoringEngine.Evaluate(s1, profile, catalog);
        Assert.Equal(3, r3.FallbackTierUsed);
        Assert.Equal(3, r3.Decision.SelectedCodeId);

        // Tier 5: non-removable owned code -> Pause
        s1.OwnedCodes = new List<AbyssOwnedCodeSnapshot>
        {
            new() { CodeId = 10, Level = 1, CanRemoveOnReplace = false, IsInteractable = true }
        };
        AbyssCodeEvaluationResult r5 = AbyssCodeScoringEngine.Evaluate(s1, profile, catalog);
        Assert.Equal(5, r5.FallbackTierUsed);
        Assert.Equal(AbyssCodeDecisionKind.Pause, r5.Decision.DecisionKind);
    }

    [Fact]
    public void CorruptProfileWithPinAndBanOverlap_HonorsBanUntilTier3()
    {
        AbyssCodeEntryDto overlap = MakeCombatEntry(1, buffTypeValue: 41); // 35
        AbyssCodeEntryDto normal = MakeCombatEntry(2, buffTypeValue: 80); // 10
        AbyssCodeCatalogIndex catalog = BuildCatalog(overlap, normal);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.PinIds = new List<long> { 1 };
        profile.BanIds = new List<long> { 1 };

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 2 }
            }
        };

        AbyssCodeEvaluationResult res = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.True(res.Candidates[0].IsBanned);
        Assert.Equal(2, res.Decision.SelectedCodeId);
    }

    #endregion

    #region Suite #10: Nether2 multiplier clamping, sentinel level, max-level guard

    [Fact]
    public void Nether2_SentinelUpgradeNetGainIsZero_AndMaxLevelCheckRequiresOwnedLevelGt0()
    {
        AbyssCodeEntryDto sentinelCard = MakeCombatEntry(
            130020,
            mode: AbyssMode.Nether2,
            buffTypeValue: 10, // attack = 22
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 1, Param1 = 100, Param2 = 1, Power = 100 },
                new() { Level = 2, EffectType = 1, Param1 = 100, Param2 = 2, Power = 250 },
                new() { Level = 3, EffectType = 1, Param1 = 100, Param2 = 3, Power = 500 },
                new() { Level = 4, EffectType = 1, Param1 = 100, Param2 = 3, Power = 500 } // sentinel identical to Lv3!
            });
        AbyssCodeEntryDto unownedNoLevelUp = MakeCombatEntry(
            130099,
            mode: AbyssMode.Nether2,
            buffTypeValue: 80, // maxHp = 10
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, EffectType = 1, Power = 100 }
            });

        AbyssCodeCatalogIndex catalog = BuildCatalog(sentinelCard, unownedNoLevelUp);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);

        // Multiplier clamping checks
        Assert.Equal(1.0, profile.Advanced.GetLevelMultiplier(0));
        Assert.Equal(3.2, profile.Advanced.GetLevelMultiplier(99));

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            CanReroll = false,
            CanDecline = false,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 130020, OwnedLevel = 3, GrantPreviewLevel = 4, CanLevelUp = true },
                // OwnedLevel == 0 && CanLevelUp == false MUST NOT be skipped!
                new() { SlotIndex = 1, CodeId = 130099, OwnedLevel = 0, GrantPreviewLevel = 1, CanLevelUp = false },
                // OwnedLevel > 0 && CanLevelUp == false MUST be skipped!
                new() { SlotIndex = 2, CodeId = 130020, OwnedLevel = 4, GrantPreviewLevel = 4, CanLevelUp = false }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(0.0, result.Candidates[0].NetGain, 9);
        Assert.False(result.Candidates[1].IsMaxLevelBlocked);
        Assert.Equal(10.0, result.Candidates[1].NetGain, 9);
        Assert.True(result.Candidates[2].IsMaxLevelBlocked);
        Assert.Equal(130099, result.Decision.SelectedCodeId);
    }

    #endregion

    #region Suite #11: Zero-score prefers Reroll + 144-combo boundary matrix

    [Fact]
    public void ZeroScore_PrefersRerollOverDecline_HonoringCanRerollFlagDirectly()
    {
        AbyssCodeEntryDto metaZero = MakeMetaEntry(10, mode: AbyssMode.Nether1, param2: 50);
        AbyssCodeCatalogIndex catalog = BuildCatalog(metaZero);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.Meta.ResearchPoint = 0.0;
        profile.Advanced.RerollThreshold = 0.0;
        profile.Advanced.DeclineThreshold = 0.0;

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            CanReroll = true,
            RemainingReroll = 0, // Honor CanReroll flag directly!
            CanDecline = true,
            IsForcedGrant = false,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 10 } }
        };

        AbyssCodeEvaluationResult resReroll = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Reroll, resReroll.Decision.DecisionKind);

        snapshot.CanReroll = false;
        AbyssCodeEvaluationResult resDecline = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Decline, resDecline.Decision.DecisionKind);
    }

    public static IEnumerable<object[]> Get144BoundaryCombinations()
    {
        // 3 (PoolState) x 3 (SlotScenario) x 2 (CanReroll) x 2 (CanDecline) x 2 (IsForcedGrant) x 2 (AllowReplaceOnFull) = 144
        string[] poolStates = { "ValidPositive", "ZeroOnly", "NegativeHappeningOnly" };
        string[] slotScenarios = { "NotFull", "FullWithTarget", "FullWithoutTarget" };
        bool[] bools = { false, true };

        foreach (string poolState in poolStates)
        foreach (string slotScenario in slotScenarios)
        foreach (bool canReroll in bools)
        foreach (bool canDecline in bools)
        foreach (bool isForcedGrant in bools)
        foreach (bool allowReplaceOnFull in bools)
        {
            yield return new object[] { poolState, slotScenario, canReroll, canDecline, isForcedGrant, allowReplaceOnFull };
        }
    }

    [Fact]
    public void BoundaryMatrix_HasExactly144Combinations()
    {
        Assert.Equal(144, Get144BoundaryCombinations().Count());
    }

    [Theory]
    [MemberData(nameof(Get144BoundaryCombinations))]
    public void DecisionFunnel_144BoundaryCombinations_ZeroDeadEndsAndNoNegativeLeak(
        string poolState,
        string slotScenario,
        bool canReroll,
        bool canDecline,
        bool isForcedGrant,
        bool allowReplaceOnFull)
    {
        AbyssCodeEntryDto posCard = MakeCombatEntry(1, mode: AbyssMode.Nether2, buffTypeValue: 10); // +22
        AbyssCodeEntryDto zeroCard = MakeMetaEntry(2, mode: AbyssMode.Nether2, param2: 50); // 0
        AbyssCodeEntryDto negCard = MakeHappeningEntry(110031, scopeType: "AbilityScopePlayerSide", buffTypeValue: 11); // -22
        AbyssCodeEntryDto ownedTarget = MakeCombatEntry(10, mode: AbyssMode.Nether2, buffTypeValue: 80); // +10

        AbyssCodeCatalogIndex catalog = BuildCatalog(posCard, zeroCard, negCard, ownedTarget);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.Meta.ResearchPoint = 0.0;
        profile.Advanced.AllowReplaceOnFull = allowReplaceOnFull;
        profile.Advanced.ReplaceMinGainThreshold = 0.0;
        profile.Advanced.RerollThreshold = 0.0;
        profile.Advanced.DeclineThreshold = 0.0;

        long candId = poolState switch
        {
            "ValidPositive" => 1,
            "ZeroOnly" => 2,
            "NegativeHappeningOnly" => 110031,
            _ => throw new ArgumentOutOfRangeException(nameof(poolState))
        };

        var candidates = new List<AbyssCodeCandidateSnapshot>
        {
            new() { SlotIndex = 0, CodeId = candId, IsHappening = poolState == "NegativeHappeningOnly" }
        };

        int maxCodeCount = slotScenario == "NotFull" ? 15 : 1;
        List<AbyssOwnedCodeSnapshot> owned = slotScenario switch
        {
            "NotFull" => new List<AbyssOwnedCodeSnapshot>(),
            "FullWithTarget" => new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 10, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 0, ModelIndex = 0 }
            },
            "FullWithoutTarget" => new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 10, Level = 1, CanRemoveOnReplace = false, IsInteractable = true, TabIndex = 0, ModelIndex = 0 }
            },
            _ => throw new ArgumentOutOfRangeException(nameof(slotScenario))
        };

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsReady = true,
            IsTouchGuardActive = false,
            CanReroll = canReroll,
            CanDecline = canDecline,
            IsForcedGrant = isForcedGrant,
            MaxCodeCount = maxCodeCount,
            Candidates = candidates,
            OwnedCodes = owned
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        AbyssCodeDecisionKind kind = result.Decision.DecisionKind;
        bool effectiveCanDecline = canDecline && !isForcedGrant;

        // Zero dead-ends: never Wait when popup is ready & touch guard inactive
        Assert.NotEqual(AbyssCodeDecisionKind.Wait, kind);

        if (slotScenario == "FullWithoutTarget")
        {
            if (canReroll)
            {
                Assert.Equal(AbyssCodeDecisionKind.Reroll, kind);
            }
            else if (effectiveCanDecline)
            {
                Assert.Equal(AbyssCodeDecisionKind.Decline, kind);
            }
            else
            {
                Assert.Equal(AbyssCodeDecisionKind.Pause, kind);
                Assert.True(result.Decision.ShouldPause);
            }
            return;
        }

        // Compute candidate NetGain for NotFull / FullWithTarget
        double expectedNetGain = (poolState, slotScenario) switch
        {
            ("ValidPositive", "NotFull") => 22.0,
            ("ValidPositive", "FullWithTarget") => 12.0,
            ("ZeroOnly", "NotFull") => 0.0,
            ("ZeroOnly", "FullWithTarget") => -10.0,
            ("NegativeHappeningOnly", "NotFull") => -22.0,
            ("NegativeHappeningOnly", "FullWithTarget") => -32.0,
            _ => throw new InvalidOperationException()
        };

        bool inNormalPool = slotScenario == "NotFull" || (allowReplaceOnFull && expectedNetGain > 0.0);

        if (!inNormalPool)
        {
            if (canReroll)
            {
                Assert.Equal(AbyssCodeDecisionKind.Reroll, kind);
            }
            else if (effectiveCanDecline)
            {
                Assert.Equal(AbyssCodeDecisionKind.Decline, kind);
            }
            else
            {
                AbyssCodeDecisionKind expectedPick = slotScenario == "NotFull"
                    ? AbyssCodeDecisionKind.Select
                    : AbyssCodeDecisionKind.Replace;
                Assert.Equal(expectedPick, kind);
                Assert.True(result.UsedForcedFallback);
                Assert.Equal(1, result.FallbackTierUsed);
            }
        }
        else if (canReroll && expectedNetGain <= AbyssCodeScoringEngine.ScoreTieTolerance)
        {
            Assert.Equal(AbyssCodeDecisionKind.Reroll, kind);
        }
        else if (effectiveCanDecline && expectedNetGain <= AbyssCodeScoringEngine.ScoreTieTolerance)
        {
            Assert.Equal(AbyssCodeDecisionKind.Decline, kind);
        }
        else
        {
            AbyssCodeDecisionKind expectedPick = slotScenario == "NotFull"
                ? AbyssCodeDecisionKind.Select
                : AbyssCodeDecisionKind.Replace;
            Assert.Equal(expectedPick, kind);
            Assert.Equal(candId, result.Decision.SelectedCodeId);
            Assert.Equal(expectedNetGain, result.Decision.NetGain!.Value, 9);
            Assert.False(result.UsedForcedFallback);
        }

        // No negative Happening picked when reroll or non-forced decline is available
        if (poolState == "NegativeHappeningOnly" && (canReroll || effectiveCanDecline))
        {
            Assert.True(kind is AbyssCodeDecisionKind.Reroll or AbyssCodeDecisionKind.Decline);
        }
    }

    #endregion

    #region Suite #12: ErosionLinkedBuff peak, same-EffectKey tie-break, level-aware PowerDelta

    [Fact]
    public void TieBreaker_ErosionLinkedPurplePeak_AndOnlyComparesMatchingEffectKey()
    {
        // Purple ErosionLinkedBuff: Buffs[0] == 0, Buffs[1] == 150 vs 250
        AbyssCodeEntryDto purpleWeak = MakeCombatEntry(
            1,
            category: 4,
            buffTypeValue: 0,
            effectClass: "AbilityEffectErosionLinkedBuff",
            customBuffs: new List<AbyssCodeBuffParamDto>
            {
                new() { BuffTypeValue = 10, RatePerMille = 0 },
                new() { BuffTypeValue = 10, RatePerMille = 150 }
            });
        AbyssCodeEntryDto purpleStrong = MakeCombatEntry(
            2,
            category: 4,
            buffTypeValue: 0,
            effectClass: "AbilityEffectErosionLinkedBuff",
            customBuffs: new List<AbyssCodeBuffParamDto>
            {
                new() { BuffTypeValue = 10, RatePerMille = 0 },
                new() { BuffTypeValue = 10, RatePerMille = 250 }
            });

        // Different EffectKey with huge TieBreakerMagnitude must NOT beat earlier slot on equal NetGain
        AbyssCodeEntryDto attackCard = MakeCombatEntry(3, buffTypeValue: 10, ratePerMille: 100); // attack = 22
        AbyssCodeEntryDto chargeManaCard = MakeCombatEntry(
            4,
            buffTypeValue: 0,
            effectClass: "AbilityEffectChargeMana",
            manaEnergy: 9999.0f); // set weight to 22 too!

        AbyssCodeCatalogIndex catalog = BuildCatalog(purpleWeak, purpleStrong, attackCard, chargeManaCard);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);
        profile.Effects.ChargeMana = 22.0;

        var snapPurple = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 1 },
                new() { SlotIndex = 1, CodeId = 2 }
            }
        };
        AbyssCodeEvaluationResult resPurple = AbyssCodeScoringEngine.Evaluate(snapPurple, profile, catalog);
        Assert.Equal(150.0, resPurple.Candidates[0].TieBreakerMagnitude, 9);
        Assert.Equal(250.0, resPurple.Candidates[1].TieBreakerMagnitude, 9);
        Assert.Equal(2, resPurple.Decision.SelectedCodeId); // higher peak breaks tie!

        var snapDiffKey = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether1,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 3 },
                new() { SlotIndex = 1, CodeId = 4 }
            }
        };
        AbyssCodeEvaluationResult resDiff = AbyssCodeScoringEngine.Evaluate(snapDiffKey, profile, catalog);
        Assert.Equal(100.0, resDiff.Candidates[0].TieBreakerMagnitude, 9);
        Assert.Equal(9999.0, resDiff.Candidates[1].TieBreakerMagnitude, 9);
        // Different EffectKey skips TieBreakerMagnitude -> same PowerDelta -> lower SlotIndex (3) wins!
        Assert.Equal(3, resDiff.Decision.SelectedCodeId);
    }

    [Fact]
    public void LevelAwarePowerDelta_UsesLevelEffectsPowerNotTopLevelPower()
    {
        // N2 R upgrade Lv1(100)->Lv2(450) => PowerDelta = 350, top-level is 1000
        // N2 SSR new Lv1(300) => PowerDelta = 300, top-level is 3000
        AbyssCodeEntryDto rCard = MakeCombatEntry(
            1,
            mode: AbyssMode.Nether2,
            rarity: 1,
            buffTypeValue: 10, // attack = 22
            topLevelPower: 1000,
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Power = 100 },
                new() { Level = 2, Power = 450 }
            });
        AbyssCodeEntryDto ssrCard = MakeCombatEntry(
            2,
            mode: AbyssMode.Nether2,
            rarity: 3,
            buffTypeValue: 10, // attack = 22
            topLevelPower: 3000,
            levelEffects: new List<AbyssCodeLevelEffectDto>
            {
                new() { Level = 1, Power = 300 },
                new() { Level = 2, Power = 1200 }
            });

        AbyssCodeCatalogIndex catalog = BuildCatalog(rCard, ssrCard);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        // Adjust L2 = 2.0 so upgrade NetGain = 22*(2.0-1.0) = 22 == SSR new NetGain = 22*1.0 = 22!
        profile.Advanced.LevelMultipliers = new[] { 1.0, 2.0, 2.6, 3.2 };

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 2, OwnedLevel = 0, GrantPreviewLevel = 1, CanLevelUp = false },
                new() { SlotIndex = 1, CodeId = 1, OwnedLevel = 1, GrantPreviewLevel = 2, CanLevelUp = true }
            }
        };

        AbyssCodeEvaluationResult result = AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalog);
        Assert.Equal(300, result.Candidates[0].PowerDelta); // NOT 3000!
        Assert.Equal(350, result.Candidates[1].PowerDelta); // 450 - 100, NOT 1000!
        // Equal NetGain (22) and equal TieBreakerMagnitude (100) -> R upgrade wins on level-aware PowerDelta (350 > 300)!
        Assert.Equal(AbyssCodeDecisionKind.Upgrade, result.Decision.DecisionKind);
        Assert.Equal(1, result.Decision.SelectedCodeId);
        Assert.Equal(350, result.Decision.PowerDelta);
    }

    #endregion

    #region Wait, EvaluateReplaceOnly, and WeightedAbyssCodePicker

    [Fact]
    public void Evaluate_NotReadyOrTouchGuard_ReturnsWait()
    {
        AbyssCodeCatalogIndex catalog = BuildCatalog(MakeCombatEntry(1));
        AbyssCodePolicyProfile profile = CreateManualProfile();

        var snapNotReady = new AbyssCodeSelectPopupSnapshot
        {
            IsReady = false,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } }
        };
        Assert.Equal(AbyssCodeDecisionKind.Wait, AbyssCodeScoringEngine.Evaluate(snapNotReady, profile, catalog).Decision.DecisionKind);

        var snapGuard = new AbyssCodeSelectPopupSnapshot
        {
            IsReady = true,
            IsTouchGuardActive = true,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } }
        };
        Assert.Equal(AbyssCodeDecisionKind.Wait, AbyssCodeScoringEngine.Evaluate(snapGuard, profile, catalog).Decision.DecisionKind);
    }

    [Fact]
    public void EvaluateReplaceOnly_HandlesHappeningOwnedPinAndCancelablePause()
    {
        AbyssCodeEntryDto afterCard = MakeCombatEntry(1, mode: AbyssMode.Nether2, buffTypeValue: 10, topLevelPower: 2000,
            levelEffects: new List<AbyssCodeLevelEffectDto> { new() { Level = 1, Power = 200 } }); // 22
        AbyssCodeEntryDto ownedHappening = MakeHappeningEntry(110031, scopeType: "AbilityScopePlayerSide", buffTypeValue: 11, power: -1000); // -22
        AbyssCodeEntryDto ownedPin = MakeErosionModifierEntry(130024, AbyssMode.Nether2, effectType: 7, param1: 1, power: 300); // 0, pinned

        AbyssCodeCatalogIndex catalog = BuildCatalog(afterCard, ownedHappening, ownedPin);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether2);
        profile.PinIds = new List<long> { 130024 };

        // Happening allowed -> picks happening (-22) over protected pin (0)
        var ctxHappening = new AbyssCodeReplaceContext
        {
            Mode = AbyssMode.Nether2,
            AfterCodeId = 1,
            AfterGrantLevel = 1,
            CanCancelReplace = false,
            AllowHappeningAsReplaceSource = true,
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 110031, Level = 1, IsHappening = true, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 1, ModelIndex = 2 },
                new() { CodeId = 130024, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 2, ModelIndex = 0 }
            }
        };
        AbyssCodeEvaluationResult resHap = AbyssCodeScoringEngine.EvaluateReplaceOnly(ctxHappening, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resHap.Decision.DecisionKind);
        Assert.Equal(1, resHap.Decision.SelectedCodeId);
        Assert.Equal(110031, resHap.Decision.ReplaceRemoveCodeId);
        Assert.Equal(1, resHap.Decision.ReplaceRemoveTabIndex);
        Assert.Equal(2, resHap.Decision.ReplaceRemoveModelIndex);
        Assert.Equal(44.0, resHap.Decision.NetGain!.Value, 9);
        Assert.Equal(1200, resHap.Decision.PowerDelta); // 200 - (-1000)

        // Only owned pin, CanCancelReplace == true -> pause cleanly
        var ctxCancelable = new AbyssCodeReplaceContext
        {
            Mode = AbyssMode.Nether2,
            AfterCodeId = 1,
            CanCancelReplace = true,
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 130024, Level = 1, CanRemoveOnReplace = true, IsInteractable = true, TabIndex = 2, ModelIndex = 0 }
            }
        };
        AbyssCodeEvaluationResult resCancel = AbyssCodeScoringEngine.EvaluateReplaceOnly(ctxCancelable, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Pause, resCancel.Decision.DecisionKind);
        Assert.True(resCancel.Decision.ShouldPause);

        // Only owned pin, CanCancelReplace == false -> Tier 4 relaxes owned-Pin protection
        ctxCancelable.CanCancelReplace = false;
        AbyssCodeEvaluationResult resForced = AbyssCodeScoringEngine.EvaluateReplaceOnly(ctxCancelable, profile, catalog);
        Assert.Equal(AbyssCodeDecisionKind.Replace, resForced.Decision.DecisionKind);
        Assert.Equal(130024, resForced.Decision.ReplaceRemoveCodeId);
        Assert.Equal(4, resForced.FallbackTierUsed);
        Assert.True(resForced.UsedForcedFallback);
    }

    [Fact]
    public void WeightedAbyssCodePicker_PausesWhenMissingInputs_AndDelegatesWhenPresent()
    {
        AbyssCodeEntryDto card = MakeCombatEntry(1, mode: AbyssMode.Nether1, buffTypeValue: 10);
        AbyssCodeCatalogIndex catalog = BuildCatalog(card);
        AbyssCodePolicyProfile profile = CreateManualProfile(AbyssMode.Nether1);

        var pickerNoSnapshot = new WeightedAbyssCodePicker(_ => profile, () => catalog);
        Assert.Equal(AbyssCodeDecisionKind.Pause, pickerNoSnapshot.PickCode(new AbyssCodePickContext()).DecisionKind);

        var pickerNoProfile = new WeightedAbyssCodePicker(_ => null, () => catalog);
        var validCtx = new AbyssCodePickContext
        {
            Mode = AbyssMode.Nether1,
            SelectSnapshot = new AbyssCodeSelectPopupSnapshot
            {
                Mode = AbyssMode.Nether1,
                Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 1 } }
            }
        };
        Assert.Equal(AbyssCodeDecisionKind.Pause, pickerNoProfile.PickCode(validCtx).DecisionKind);
        Assert.Equal(AbyssCodeDecisionKind.Pause, pickerNoProfile.PickReplaceTarget(new AbyssCodeReplaceContext()).DecisionKind);

        var pickerNoCatalog = new WeightedAbyssCodePicker(_ => profile, () => null);
        Assert.Equal(AbyssCodeDecisionKind.Pause, pickerNoCatalog.PickCode(validCtx).DecisionKind);
        Assert.Equal(AbyssCodeDecisionKind.Pause, pickerNoCatalog.PickReplaceTarget(new AbyssCodeReplaceContext()).DecisionKind);

        // PolicyStore overload
        string tmpFile = Path.Combine(Path.GetTempPath(), $"abyss-code-policy-{Guid.NewGuid():N}.json");
        try
        {
            var store = new AbyssCodePolicyStore(tmpFile);
            store.Load();
            var storePicker = new WeightedAbyssCodePicker(store, () => catalog);
            AbyssCodePickDecision decision = storePicker.PickCode(validCtx);
            Assert.Equal(AbyssCodeDecisionKind.Select, decision.DecisionKind);
            Assert.Equal(1, decision.SelectedCodeId);
            Assert.Equal(22.0, decision.NetGain!.Value, 9);
        }
        finally
        {
            if (File.Exists(tmpFile))
            {
                File.Delete(tmpFile);
            }
        }
    }

    #endregion

    #region Real-dump integration

    [Fact]
    public void RealDump_JointZeroCoverage_HappeningTieBreak_AndSentinelUpgrade()
    {
        if (!File.Exists(RealDumpPath))
        {
            return;
        }

        string json = File.ReadAllText(RealDumpPath);
        AbyssCodeCatalogSnapshot? dump = JsonSerializer.Deserialize<AbyssCodeCatalogSnapshot>(json, DumpJsonOptions);
        Assert.NotNull(dump);
        AbyssCodeCatalogIndex catalog = AbyssCodeCatalogIndex.FromSnapshot(dump);

        // 1. Real N2 120018 (Fire/Water/Earth Front) with 2 Impact Front + 2 Passion Back => BaseScore 0.0
        AbyssCodePolicyProfile n2Profile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether2);
        var party = new List<AbyssPartyMemberSnapshot>
        {
            MakeMember(1, partyPos: 1, elementType: 1),
            MakeMember(2, partyPos: 1, elementType: 5),
            MakeMember(3, partyPos: 2, elementType: 2),
            MakeMember(4, partyPos: 2, elementType: 3)
        };
        var snap120018 = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            PartyMembers = party,
            Candidates = new List<AbyssCodeCandidateSnapshot> { new() { SlotIndex = 0, CodeId = 120018 } }
        };
        AbyssCodeEvaluationResult res120018 = AbyssCodeScoringEngine.Evaluate(snap120018, n2Profile, catalog);
        Assert.True(res120018.Candidates[0].IsJointZeroCoverageTriggered);
        Assert.Equal(0.0, res120018.Candidates[0].BaseScore, 9);

        // 2. Real N2 110031 (slot 0, 200‰) vs 110030 (slot 1, 300‰) both -22 => skips magnitude, slot 0 wins
        var snapHap = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 110031, IsHappening = true },
                new() { SlotIndex = 1, CodeId = 110030, IsHappening = true }
            }
        };
        AbyssCodeEvaluationResult resHap = AbyssCodeScoringEngine.Evaluate(snapHap, n2Profile, catalog);
        Assert.Equal(-22.0, resHap.Candidates[0].BaseScore, 9);
        Assert.Equal(-22.0, resHap.Candidates[1].BaseScore, 9);
        Assert.Equal(0, resHap.Decision.SelectedIndex);
        Assert.Equal(110031, resHap.Decision.SelectedCodeId);

        // 3. Real N2 130024 sentinel Lv3->Lv4 upgrade => NetGain == 0.0
        var snapSentinel = new AbyssCodeSelectPopupSnapshot
        {
            Mode = AbyssMode.Nether2,
            IsForcedGrant = true,
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 130024, OwnedLevel = 3, GrantPreviewLevel = 4, CanLevelUp = true }
            }
        };
        AbyssCodeEvaluationResult resSentinel = AbyssCodeScoringEngine.Evaluate(snapSentinel, n2Profile, catalog);
        Assert.Equal(0.0, resSentinel.Candidates[0].NetGain, 9);
    }

    #endregion
}
