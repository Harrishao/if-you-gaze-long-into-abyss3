using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public class AbyssCodeCatalogFormatterTests
{
    [Fact]
    public void FormatMarkdown_UnavailableSnapshot_DegradesGracefully()
    {
        var snap = new AbyssCodeCatalogSnapshot
        {
            Available = false,
            Error = "MNetherCodes 尚未加载|请稍后重试"
        };

        string md = AbyssCodeCatalogFormatter.FormatMarkdown(snap);

        Assert.Contains("导出不可用", md);
        Assert.Contains("MNetherCodes 尚未加载\\|请稍后重试", md);
    }

    [Fact]
    public void FormatMarkdown_FullSnapshot_FormatsOrderEscapingSkillsAndTaxonomy()
    {
        var snap = new AbyssCodeCatalogSnapshot
        {
            Available = true,
            AbilityStoreReady = true,
            CapturedAtUtc = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero),
            TotalCodes = 3,
            AbilityResolvedCount = 2,
            ExportedJsonPath = "data/abyss-codes-dump.json",
            ExportedMarkdownPath = "data/abyss-codes-dump.md",
            Nethers = new List<AbyssNetherDefinitionDto>
            {
                new() { Id = 2, Type = 2, ModeKey = "nether2", Title = "第二深渊", MaxCodeCount = 12 },
                new() { Id = 1, Type = 1, ModeKey = "nether1", Title = "第一深渊", MaxCodeCount = 10 }
            },
            CategorySkills = new List<AbyssCodeCategorySkillDto>
            {
                new()
                {
                    Id = 301,
                    NetherId = 1,
                    ModeKey = "nether1",
                    Category = 3,
                    CategoryLabel = "蓝/ErosionResistance",
                    Counter = 5,
                    Name = "侵蚀抑制",
                    Description = "侵蚀上升时-5|下降时+5",
                    EffectType = 7,
                    EffectTypeName = "ErosionAdditionDown",
                    Param1 = 5,
                    Param2 = 0,
                    Param3 = 0
                }
            },
            Codes = new List<AbyssCodeEntryDto>
            {
                new()
                {
                    Id = 20001,
                    NetherId = 2,
                    ModeKey = "nether2",
                    Category = 2,
                    CategoryLabel = "黄/Strength",
                    CodeType = 1,
                    CodeTypeName = "Normal",
                    Rarity = 3,
                    RarityLabel = "SSR",
                    Name = "高侵蚀强攻",
                    Description = "侵蚀高于80%时\n攻击力|大幅提升",
                    EffectType = 1,
                    EffectTypeName = "NetherAbility",
                    Param1 = 9001,
                    Power = 120,
                    MaxLevel = 3,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        AbilityEffectId = 9001,
                        AbilityLevel = 1,
                        Source = "NetherCodeModel",
                        ScopeType = "AbilityScopePlayerSide",
                        PlayerScope = new AbyssCodeScopeFilterDto
                        {
                            PartyPositions = new List<string> { "Front" },
                            Elements = new List<string> { "Fire" }
                        },
                        Situations = new List<AbyssCodeSituationDto>
                        {
                            new() { TypeName = "BattleSituationAboveErosion", Percent = 80 }
                        },
                        EffectClass = "AbilityEffectErosionLinkedBuff",
                        Buffs = new List<AbyssCodeBuffParamDto>
                        {
                            new() { BuffTypeValue = 10, BuffTypeName = "AttackUp1", RatePerMille = 200, RangeSummary = "0‰->800‰" },
                            new() { BuffTypeValue = 10, BuffTypeName = "AttackUp1", RatePerMille = 300, RangeSummary = "800‰->1000‰" }
                        }
                    }
                },
                new()
                {
                    Id = 10028,
                    NetherId = 1,
                    ModeKey = "nether1",
                    Category = 1,
                    CategoryLabel = "红/Technique",
                    CodeType = 1,
                    CodeTypeName = "Normal",
                    Rarity = 2,
                    RarityLabel = "SR",
                    Name = "研究点提升",
                    Description = "研究点+10%",
                    EffectType = 12,
                    EffectTypeName = string.Empty,
                    Param1 = 100,
                    Power = 50,
                    MaxLevel = 1,
                    Ability = null
                },
                new()
                {
                    Id = 10001,
                    NetherId = 1,
                    ModeKey = "nether1",
                    Category = 1,
                    CategoryLabel = "红/Technique",
                    CodeType = 1,
                    CodeTypeName = "Normal",
                    Rarity = 3,
                    RarityLabel = "SSR",
                    Name = "前排强攻",
                    Description = "前排攻击力提升",
                    EffectType = 1,
                    EffectTypeName = "NetherAbility",
                    Param1 = 8001,
                    Power = 100,
                    MaxLevel = 5,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        AbilityEffectId = 8001,
                        AbilityLevel = 1,
                        Source = "NetherCodeModel",
                        ScopeType = "AbilityScopePlayerSide",
                        PlayerScope = new AbyssCodeScopeFilterDto
                        {
                            PartyPositions = new List<string> { "Front" }
                        },
                        Situations = new List<AbyssCodeSituationDto>
                        {
                            new() { TypeName = "BattleSituationStartBattle" },
                            new() { TypeName = "BattleSituationStartBattle" }
                        },
                        EffectClass = "AbilityEffectPassiveBuff",
                        Buffs = new List<AbyssCodeBuffParamDto>
                        {
                            new() { BuffTypeValue = 10, BuffTypeName = "AttackUp1", RatePerMille = 150 }
                        },
                        EffectTags = new List<string> { "attack" }
                    }
                }
            }
        };

        string md = AbyssCodeCatalogFormatter.FormatMarkdown(snap);

        // Overview & sections
        Assert.Contains("总代码数：`3`", md);
        Assert.Contains("Ability 结构化解析命中：`2` / `3`", md);
        Assert.Contains("第一部分：分类技能", md);
        Assert.Contains("第二部分：观测到的内置字段维度汇总", md);
        Assert.Contains("第三部分：全量深渊代码明细表", md);

        // Category skill row with escaped pipe
        Assert.Contains("| 301 | 蓝/ErosionResistance | 5 | 侵蚀抑制 | ErosionAdditionDown(7) | 5, 0, 0 | - | 侵蚀上升时-5\\|下降时+5 |", md);

        // Unknown effect_type preserved as Unknown(12)
        Assert.Contains("Unknown(12)", md);

        // Escaped newline and pipe in code description
        Assert.Contains("侵蚀高于80%时 攻击力\\|大幅提升", md);

        // Taxonomy deduplicates within each code (e.g. BattleSituationStartBattle counted once, AttackUp1 counted once per code)
        Assert.Contains("| Player:Front | 2 | 1 | 1 |", md);
        Assert.Contains("| AttackUp1 (10) | 2 | 1 | 1 |", md);
        Assert.Contains("| BattleSituationStartBattle | 1 | 1 | 0 |", md);
        Assert.Contains("| BattleSituationAboveErosion | 1 | 0 | 1 |", md);

        // Ordering: nether1 before nether2, and within nether1 id 10001 before 10028
        int idxNether1 = md.IndexOf("### nether1 · 红/Technique", StringComparison.Ordinal);
        int idxNether2 = md.IndexOf("### nether2 · 黄/Strength", StringComparison.Ordinal);
        Assert.True(idxNether1 >= 0 && idxNether2 > idxNether1);

        int idx10001 = md.IndexOf("| 10001 |", idxNether1, StringComparison.Ordinal);
        int idx10028 = md.IndexOf("| 10028 |", idxNether1, StringComparison.Ordinal);
        Assert.True(idx10001 >= 0 && idx10028 > idx10001);
    }

    [Fact]
    public void FormatMarkdown_StructuredSituationRuntimeMaxLevelAndNumericFallbacks_RenderCorrectly()
    {
        var snap = new AbyssCodeCatalogSnapshot
        {
            Available = true,
            TotalCodes = 4,
            AbilityResolvedCount = 4,
            Codes = new List<AbyssCodeEntryDto>
            {
                new()
                {
                    Id = 120001,
                    NetherId = 2,
                    ModeKey = "nether2",
                    Category = 1,
                    CodeType = 1,
                    Rarity = 1,
                    Name = "点火驱动",
                    EffectType = 1,
                    MaxLevel = 5,
                    RuntimeMaxLevel = 4,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        ScopeType = "AbilityScopePlayerSide",
                        Situations = new List<AbyssCodeSituationDto>
                        {
                            new()
                            {
                                TypeName = "BattleSituationReceiveBuff",
                                SpecifyBuffType = true,
                                BuffTypeValue = 10000001,
                                BuffTypeName = "CrestPassion",
                                StackCount = 1
                            },
                            new()
                            {
                                TypeName = "BattleSituationSpendBuff",
                                SpecifyBuffType = false,
                                BuffTypeValue = 10000001,
                                BuffTypeName = "CrestPassion"
                            }
                        },
                        EffectClass = "AbilityEffectParameterBuff",
                        Buffs = new List<AbyssCodeBuffParamDto>
                        {
                            new()
                            {
                                BuffTypeValue = 10000001,
                                BuffTypeName = "CrestPassion",
                                GrantStackCount = 2
                            }
                        }
                    }
                },
                new()
                {
                    Id = 120014,
                    NetherId = 2,
                    ModeKey = "nether2",
                    Category = 1,
                    CodeType = 1,
                    Rarity = 2,
                    Name = "烈焰之刃・改",
                    EffectType = 1,
                    MaxLevel = 3,
                    RuntimeMaxLevel = 3,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        ScopeType = "AbilityScopePlayerSide",
                        EffectClass = "AbilityEffectStackLinkedBuff",
                        ExtraDetail = null,
                        LinkedBuffTypeValue = 10000001,
                        LinkedBuffTypeName = "CrestPassion"
                    }
                },
                new()
                {
                    Id = 30022,
                    NetherId = 1,
                    ModeKey = "nether1",
                    Category = 3,
                    CodeType = 1,
                    Rarity = 3,
                    Name = "法力创世・真",
                    EffectType = 1,
                    MaxLevel = 2,
                    RuntimeMaxLevel = null,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        ScopeType = "AbilityScopePlayerSide",
                        EffectClass = "AbilityEffectChargeMana",
                        ExtraDetail = null,
                        ManaEnergy = 4f
                    }
                },
                new()
                {
                    Id = 130016,
                    NetherId = 2,
                    ModeKey = "nether2",
                    Category = 3,
                    CodeType = 1,
                    Rarity = 2,
                    Name = "纯净触发・改",
                    EffectType = 1,
                    MaxLevel = 5,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        ScopeType = "AbilityScopePlayerSide",
                        EffectClass = "AbilityEffectSkillCharge",
                        ExtraDetail = null,
                        SkillChargePermille = 30
                    }
                }
            }
        };

        string md = AbyssCodeCatalogFormatter.FormatMarkdown(snap);

        // RuntimeMaxLevel rendered only when different from MaxLevel
        Assert.Contains("| 5 (rt:4) |", md);
        Assert.Contains("| 3 |", md);
        Assert.DoesNotContain("rt:3", md);

        // Situations respect SpecifyBuffType
        Assert.Contains("BattleSituationReceiveBuff(buff=CrestPassion, stack=1)", md);
        Assert.Contains("BattleSituationSpendBuff(buff=any)", md);

        // Buff GrantStackCount
        Assert.Contains("CrestPassion(stack=2)", md);

        // Structured fallbacks when ExtraDetail is null
        Assert.Contains("linkedBuff=CrestPassion", md);
        Assert.Contains("energy=4", md);
        Assert.Contains("charge=30‰", md);
    }
}
