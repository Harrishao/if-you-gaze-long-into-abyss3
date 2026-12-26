using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class AbyssCodeCatalogSnapshot
{
    public bool Available { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool AbilityStoreReady { get; set; }
    public int TotalCodes { get; set; }
    public int AbilityResolvedCount { get; set; }
    public string? ExportedJsonPath { get; set; }
    public string? ExportedMarkdownPath { get; set; }
    public List<AbyssNetherDefinitionDto> Nethers { get; set; } = new();
    public List<AbyssCodeEntryDto> Codes { get; set; } = new();
    public List<AbyssCodeCategorySkillDto> CategorySkills { get; set; } = new();
}

public sealed class AbyssNetherDefinitionDto
{
    public long Id { get; set; }
    public int Type { get; set; }
    public string ModeKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int MaxCodeCount { get; set; }
}

public sealed class AbyssCodeEntryDto
{
    public long Id { get; set; }
    public long NetherId { get; set; }
    public string ModeKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int CodeType { get; set; }
    public string CodeTypeName { get; set; } = string.Empty;
    public int Rarity { get; set; }
    public string RarityLabel { get; set; } = string.Empty;
    public int Category { get; set; }
    public string CategoryLabel { get; set; } = string.Empty;
    public int EffectType { get; set; }
    public string EffectTypeName { get; set; } = string.Empty;
    public long Param1 { get; set; }
    public long Param2 { get; set; }
    public long Param3 { get; set; }
    public int Power { get; set; }
    public string AssetId { get; set; } = string.Empty;
    public int MaxLevel { get; set; }
    public int? RuntimeMaxLevel { get; set; }
    public List<AbyssCodeLevelEffectDto> LevelEffects { get; set; } = new();
    public AbyssCodeAbilityDetailDto? Ability { get; set; }
}

public sealed class AbyssCodeLevelEffectDto
{
    public int Level { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int EffectType { get; set; }
    public long Param1 { get; set; }
    public long Param2 { get; set; }
    public long Param3 { get; set; }
    public int Power { get; set; }
}

public sealed class AbyssCodeAbilityDetailDto
{
    public long AbilityEffectId { get; set; }
    public int AbilityLevel { get; set; }
    public string Source { get; set; } = string.Empty;
    public string ScopeType { get; set; } = string.Empty;
    public AbyssCodeScopeFilterDto? PlayerScope { get; set; }
    public AbyssCodeScopeFilterDto? EnemyScope { get; set; }
    public string TargetType { get; set; } = string.Empty;
    public List<AbyssCodeSituationDto> Situations { get; set; } = new();
    public string EffectClass { get; set; } = string.Empty;
    public List<AbyssCodeBuffParamDto> Buffs { get; set; } = new();
    public List<string> EffectTags { get; set; } = new();
    public string? ExtraDetail { get; set; }
    public int? LinkedBuffTypeValue { get; set; }
    public string? LinkedBuffTypeName { get; set; }
    public float? ManaEnergy { get; set; }
    public int? SkillChargePermille { get; set; }
    public int? CrestGrantCount { get; set; }
}

public sealed class AbyssCodeScopeFilterDto
{
    public bool IgnoreDeadUnit { get; set; }
    public List<string> PartyPositions { get; set; } = new();
    public List<string> Elements { get; set; } = new();
    public List<string> ManaTypes { get; set; } = new();
    public List<string> Unions { get; set; } = new();
    public List<string> JobGroups { get; set; } = new();
    public List<string> JobSpecies { get; set; } = new();
    public List<string> Weapons { get; set; } = new();
    public string RawSummary { get; set; } = string.Empty;
}

public sealed class AbyssCodeSituationDto
{
    public string TypeName { get; set; } = string.Empty;
    public int? Percent { get; set; }
    public int? Threshold { get; set; }
    public int? DurationMs { get; set; }
    public int? Count { get; set; }
    public int? ProbabilityPerMille { get; set; }
    public string Summary { get; set; } = string.Empty;
    public bool? SpecifyBuffType { get; set; }
    public int? BuffTypeValue { get; set; }
    public string? BuffTypeName { get; set; }
    public int? StackCount { get; set; }
}

public sealed class AbyssCodeBuffParamDto
{
    public int BuffTypeValue { get; set; }
    public string BuffTypeName { get; set; } = string.Empty;
    public int? RatePerMille { get; set; }
    public int? FixedPermille { get; set; }
    public int? FixedValue { get; set; }
    public int? AbnormalPermille { get; set; }
    public int? GrantStackCount { get; set; }
    public string? TargetFilterSummary { get; set; }
    public string? RangeSummary { get; set; }
}

public sealed class AbyssCodeCategorySkillDto
{
    public long Id { get; set; }
    public long NetherId { get; set; }
    public string ModeKey { get; set; } = string.Empty;
    public int Category { get; set; }
    public string CategoryLabel { get; set; } = string.Empty;
    public int Counter { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int EffectType { get; set; }
    public string EffectTypeName { get; set; } = string.Empty;
    public long Param1 { get; set; }
    public long Param2 { get; set; }
    public long Param3 { get; set; }
    public AbyssCodeAbilityDetailDto? Ability { get; set; }
}
