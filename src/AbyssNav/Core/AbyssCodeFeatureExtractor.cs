using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public enum AbyssCodeDomainKind
{
    Unknown = 0,
    Combat = 1,
    MetaReward = 2,
    ErosionModifier = 3,
    Happening = 4
}

public enum AbyssCodeSystemKind
{
    None = 0,
    Passion = 1,
    Impact = 2
}

public enum AbyssCodePositionKind
{
    All = 0,
    Front = 1,
    Back = 2
}

public enum AbyssCodeErosionKind
{
    None = 0,
    Linear = 1,
    Threshold = 2
}

public sealed class AbyssCodeCatalogIndex
{
    private const int DefaultNether1MaxCodeCount = 20;
    private const int DefaultNether2MaxCodeCount = 15;

    private readonly Dictionary<(string ModeKey, long CodeId), AbyssCodeEntryDto> _codesByModeAndId;
    private readonly Dictionary<(string ModeKey, int Category, int Counter), AbyssCodeCategorySkillDto> _categorySkillsByKey;
    private readonly Dictionary<string, AbyssNetherDefinitionDto> _nethersByModeKey;
    private readonly Dictionary<string, IReadOnlyList<AbyssCodeEntryDto>> _codesByMode;
    private readonly Dictionary<string, IReadOnlyList<AbyssCodeCategorySkillDto>> _categorySkillsByMode;

    private AbyssCodeCatalogIndex(
        Dictionary<(string ModeKey, long CodeId), AbyssCodeEntryDto> codesByModeAndId,
        Dictionary<(string ModeKey, int Category, int Counter), AbyssCodeCategorySkillDto> categorySkillsByKey,
        Dictionary<string, AbyssNetherDefinitionDto> nethersByModeKey,
        Dictionary<string, IReadOnlyList<AbyssCodeEntryDto>> codesByMode,
        Dictionary<string, IReadOnlyList<AbyssCodeCategorySkillDto>> categorySkillsByMode)
    {
        _codesByModeAndId = codesByModeAndId;
        _categorySkillsByKey = categorySkillsByKey;
        _nethersByModeKey = nethersByModeKey;
        _codesByMode = codesByMode;
        _categorySkillsByMode = categorySkillsByMode;
    }

    public IReadOnlyDictionary<(string ModeKey, long CodeId), AbyssCodeEntryDto> CodesByModeAndId => _codesByModeAndId;

    public IReadOnlyDictionary<(string ModeKey, int Category, int Counter), AbyssCodeCategorySkillDto> CategorySkillsByKey => _categorySkillsByKey;

    public IReadOnlyDictionary<string, AbyssNetherDefinitionDto> NethersByModeKey => _nethersByModeKey;

    public int CodeCount => _codesByModeAndId.Count;

    public int CategorySkillCount => _categorySkillsByKey.Count;

    public static string NormalizeModeKey(string? modeKey)
    {
        return string.IsNullOrWhiteSpace(modeKey)
            ? string.Empty
            : modeKey.Trim().ToLowerInvariant();
    }

    public static AbyssCodeCatalogIndex FromSnapshot(AbyssCodeCatalogSnapshot? snapshot)
    {
        var codesByModeAndId = new Dictionary<(string ModeKey, long CodeId), AbyssCodeEntryDto>(ModeAndCodeIdComparer.Instance);
        var categorySkillsByKey = new Dictionary<(string ModeKey, int Category, int Counter), AbyssCodeCategorySkillDto>(CategorySkillKeyComparer.Instance);
        var nethersByModeKey = new Dictionary<string, AbyssNetherDefinitionDto>(StringComparer.OrdinalIgnoreCase);
        var mutableCodesByMode = new Dictionary<string, List<AbyssCodeEntryDto>>(StringComparer.OrdinalIgnoreCase);
        var mutableSkillsByMode = new Dictionary<string, List<AbyssCodeCategorySkillDto>>(StringComparer.OrdinalIgnoreCase);

        if (snapshot != null)
        {
            if (snapshot.Nethers != null)
            {
                for (int i = 0; i < snapshot.Nethers.Count; i++)
                {
                    AbyssNetherDefinitionDto? nether = snapshot.Nethers[i];
                    if (nether == null)
                    {
                        continue;
                    }

                    string modeKey = NormalizeModeKey(nether.ModeKey);
                    if (modeKey.Length == 0)
                    {
                        continue;
                    }

                    nethersByModeKey[modeKey] = nether;
                }
            }

            if (snapshot.Codes != null)
            {
                for (int i = 0; i < snapshot.Codes.Count; i++)
                {
                    AbyssCodeEntryDto? entry = snapshot.Codes[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    string modeKey = NormalizeModeKey(entry.ModeKey);
                    if (modeKey.Length == 0)
                    {
                        continue;
                    }

                    codesByModeAndId[(modeKey, entry.Id)] = entry;
                }
            }

            if (snapshot.CategorySkills != null)
            {
                for (int i = 0; i < snapshot.CategorySkills.Count; i++)
                {
                    AbyssCodeCategorySkillDto? skill = snapshot.CategorySkills[i];
                    if (skill == null)
                    {
                        continue;
                    }

                    string modeKey = NormalizeModeKey(skill.ModeKey);
                    if (modeKey.Length == 0)
                    {
                        continue;
                    }

                    categorySkillsByKey[(modeKey, skill.Category, skill.Counter)] = skill;
                }
            }
        }

        foreach (KeyValuePair<(string ModeKey, long CodeId), AbyssCodeEntryDto> pair in codesByModeAndId)
        {
            if (!mutableCodesByMode.TryGetValue(pair.Key.ModeKey, out List<AbyssCodeEntryDto>? list))
            {
                list = new List<AbyssCodeEntryDto>();
                mutableCodesByMode[pair.Key.ModeKey] = list;
            }

            list.Add(pair.Value);
        }

        var codesByMode = new Dictionary<string, IReadOnlyList<AbyssCodeEntryDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<AbyssCodeEntryDto>> pair in mutableCodesByMode)
        {
            pair.Value.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            codesByMode[pair.Key] = pair.Value;
        }

        foreach (KeyValuePair<(string ModeKey, int Category, int Counter), AbyssCodeCategorySkillDto> pair in categorySkillsByKey)
        {
            if (!mutableSkillsByMode.TryGetValue(pair.Key.ModeKey, out List<AbyssCodeCategorySkillDto>? list))
            {
                list = new List<AbyssCodeCategorySkillDto>();
                mutableSkillsByMode[pair.Key.ModeKey] = list;
            }

            list.Add(pair.Value);
        }

        var categorySkillsByMode = new Dictionary<string, IReadOnlyList<AbyssCodeCategorySkillDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<AbyssCodeCategorySkillDto>> pair in mutableSkillsByMode)
        {
            pair.Value.Sort(static (a, b) =>
            {
                int cmp = a.Category.CompareTo(b.Category);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.Counter.CompareTo(b.Counter);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });
            categorySkillsByMode[pair.Key] = pair.Value;
        }

        return new AbyssCodeCatalogIndex(
            codesByModeAndId,
            categorySkillsByKey,
            nethersByModeKey,
            codesByMode,
            categorySkillsByMode);
    }

    public bool TryGetCode(AbyssMode mode, long codeId, out AbyssCodeEntryDto entry)
    {
        return TryGetCode(mode.ToKey(), codeId, out entry);
    }

    public bool TryGetCode(string modeKey, long codeId, out AbyssCodeEntryDto entry)
    {
        string normalized = NormalizeModeKey(modeKey);
        if (normalized.Length > 0 && _codesByModeAndId.TryGetValue((normalized, codeId), out AbyssCodeEntryDto? found))
        {
            entry = found;
            return true;
        }

        entry = null!;
        return false;
    }

    public bool TryGetCategorySkill(AbyssMode mode, int category, int counter, out AbyssCodeCategorySkillDto skill)
    {
        return TryGetCategorySkill(mode.ToKey(), category, counter, out skill);
    }

    public bool TryGetCategorySkill(string modeKey, int category, int counter, out AbyssCodeCategorySkillDto skill)
    {
        string normalized = NormalizeModeKey(modeKey);
        if (normalized.Length > 0 && _categorySkillsByKey.TryGetValue((normalized, category, counter), out AbyssCodeCategorySkillDto? found))
        {
            skill = found;
            return true;
        }

        skill = null!;
        return false;
    }

    public int GetMaxCodeCount(AbyssMode mode)
    {
        string modeKey = mode.ToKey();
        if (_nethersByModeKey.TryGetValue(modeKey, out AbyssNetherDefinitionDto? def) && def.MaxCodeCount > 0)
        {
            return def.MaxCodeCount;
        }

        return mode == AbyssMode.Nether2 ? DefaultNether2MaxCodeCount : DefaultNether1MaxCodeCount;
    }

    public bool ContainsCode(AbyssMode mode, long codeId)
    {
        return TryGetCode(mode, codeId, out _);
    }

    public IReadOnlyList<AbyssCodeEntryDto> GetCodes(AbyssMode mode)
    {
        return _codesByMode.TryGetValue(mode.ToKey(), out IReadOnlyList<AbyssCodeEntryDto>? list)
            ? list
            : Array.Empty<AbyssCodeEntryDto>();
    }

    public IReadOnlyList<AbyssCodeCategorySkillDto> GetCategorySkills(AbyssMode mode)
    {
        return _categorySkillsByMode.TryGetValue(mode.ToKey(), out IReadOnlyList<AbyssCodeCategorySkillDto>? list)
            ? list
            : Array.Empty<AbyssCodeCategorySkillDto>();
    }

    private sealed class ModeAndCodeIdComparer : IEqualityComparer<(string ModeKey, long CodeId)>
    {
        public static readonly ModeAndCodeIdComparer Instance = new();

        public bool Equals((string ModeKey, long CodeId) x, (string ModeKey, long CodeId) y)
        {
            return x.CodeId == y.CodeId &&
                   StringComparer.OrdinalIgnoreCase.Equals(x.ModeKey, y.ModeKey);
        }

        public int GetHashCode((string ModeKey, long CodeId) obj)
        {
            return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ModeKey ?? string.Empty), obj.CodeId);
        }
    }

    private sealed class CategorySkillKeyComparer : IEqualityComparer<(string ModeKey, int Category, int Counter)>
    {
        public static readonly CategorySkillKeyComparer Instance = new();

        public bool Equals((string ModeKey, int Category, int Counter) x, (string ModeKey, int Category, int Counter) y)
        {
            return x.Category == y.Category &&
                   x.Counter == y.Counter &&
                   StringComparer.OrdinalIgnoreCase.Equals(x.ModeKey, y.ModeKey);
        }

        public int GetHashCode((string ModeKey, int Category, int Counter) obj)
        {
            return HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ModeKey ?? string.Empty),
                obj.Category,
                obj.Counter);
        }
    }
}

public sealed class AbyssCodeFeature
{
    public long CodeId { get; set; }
    public string ModeKey { get; set; } = string.Empty;
    public int Category { get; set; }
    public AbyssCodeDomainKind DomainKind { get; set; } = AbyssCodeDomainKind.Unknown;
    public AbyssCodeSystemKind SystemKind { get; set; } = AbyssCodeSystemKind.None;
    public bool HasHardElementRestriction { get; set; }
    public AbyssCodePositionKind PositionKind { get; set; } = AbyssCodePositionKind.All;
    public AbyssCodeErosionKind ErosionKind { get; set; } = AbyssCodeErosionKind.None;
    public string EffectKey { get; set; } = string.Empty;
    public bool IsNegatedHappening { get; set; }
    public double TieBreakerMagnitude { get; set; }
    public int EffectiveRuntimeMaxLevel { get; set; } = 1;
    public bool IsUnknownEffect { get; set; }
    public bool IsFeatureIncomplete { get; set; }
    public List<string> Diagnostics { get; set; } = new();
}

public static class AbyssCodeFeatureExtractor
{
    private const int HappeningCodeType = 2;
    private const int ErosionAdditionUpEffectType = 6;
    private const int ErosionAdditionDownEffectType = 7;
    private const int MetaResearchPointEffectType = 12;

    private const int CrestPassionBuffType = 10000001;
    private const int CrestImpactBuffType = 10000002;

    private const string EnemySideScope = "AbilityScopeEnemySide";
    private const string PlayerSideScope = "AbilityScopePlayerSide";

    private const string ErosionLinkedEffectClass = "AbilityEffectErosionLinkedBuff";
    private const string ChargeManaEffectClass = "AbilityEffectChargeMana";
    private const string SkillChargeEffectClass = "AbilityEffectSkillCharge";

    private const string ReceiveBuffSituation = "BattleSituationReceiveBuff";
    private const string SpendBuffSituation = "BattleSituationSpendBuff";
    private const string AboveErosionSituation = "BattleSituationAboveErosion";
    private const string BelowErosionSituation = "BattleSituationBelowErosion";

    private const string FrontPosition = "Front";
    private const string BackPosition = "Back";

    private static readonly HashSet<string> PassionElements = new(StringComparer.Ordinal)
    {
        "Fire",
        "Water",
        "Earth"
    };

    private static readonly HashSet<string> ImpactElements = new(StringComparer.Ordinal)
    {
        "Artifact",
        "Light",
        "Dark"
    };

    private static readonly Dictionary<int, string> CombatBuffEffectKeys = new()
    {
        [80] = "maxHp",
        [52] = "takenDamageDown",
        [20] = "defence",
        [120] = "skillChargeRate",
        [41] = "damageUp",
        [140] = "skillDamageUp",
        [32] = "criticalDamage",
        [10] = "attack",
        [30] = "criticalRate",
        [90] = "comboRate",
        [CrestPassionBuffType] = "grantCrest",
        [CrestImpactBuffType] = "grantCrest"
    };

    private static readonly Dictionary<(string ScopeType, int BuffTypeValue), string> HappeningEffectKeys = new()
    {
        [(EnemySideScope, 10)] = "takenDamageDown",
        [(EnemySideScope, 20)] = "attack",
        [(PlayerSideScope, 11)] = "attack",
        [(PlayerSideScope, 21)] = "defence",
        [(PlayerSideScope, 31)] = "criticalRate",
        [(PlayerSideScope, 81)] = "maxHp"
    };

    public static AbyssCodeFeature Extract(AbyssCodeEntryDto entry, int targetLevel = 1)
    {
        if (entry == null)
        {
            throw new ArgumentNullException(nameof(entry));
        }

        var feature = new AbyssCodeFeature
        {
            CodeId = entry.Id,
            ModeKey = AbyssCodeCatalogIndex.NormalizeModeKey(entry.ModeKey),
            Category = entry.Category,
            EffectKey = string.Empty,
            EffectiveRuntimeMaxLevel = GetEffectiveRuntimeMaxLevel(entry)
        };

        // 1. Happening (CodeType == 2) MUST be evaluated before ordinary BuffType mapping.
        if (entry.CodeType == HappeningCodeType)
        {
            ExtractHappening(entry, feature);
            return feature;
        }

        // 2. MetaReward (numeric EffectType == 12; never inspect EffectTypeName).
        if (entry.EffectType == MetaResearchPointEffectType)
        {
            AbyssCodeLevelEffectDto? levelRow = GetLevelEffect(entry, targetLevel);
            feature.DomainKind = AbyssCodeDomainKind.MetaReward;
            feature.EffectKey = "researchPoint";
            feature.TieBreakerMagnitude = levelRow != null ? levelRow.Param2 : entry.Param2;
            return feature;
        }

        // 3. ErosionModifier (numeric EffectType == 6 or 7).
        if (entry.EffectType == ErosionAdditionUpEffectType || entry.EffectType == ErosionAdditionDownEffectType)
        {
            AbyssCodeLevelEffectDto? levelRow = GetLevelEffect(entry, targetLevel);
            feature.DomainKind = AbyssCodeDomainKind.ErosionModifier;
            feature.EffectKey = entry.EffectType == ErosionAdditionDownEffectType
                ? "erosionAdditionDown"
                : "erosionAdditionUp";
            feature.TieBreakerMagnitude = Math.Abs((double)(levelRow != null ? levelRow.Param1 : entry.Param1));
            return feature;
        }

        // 4. Combat ability code.
        if (entry.Ability != null && !string.IsNullOrEmpty(entry.Ability.EffectClass))
        {
            ExtractCombat(entry, entry.Ability, targetLevel, feature);
            return feature;
        }

        // 5. Unknown fallback.
        MarkUnknown(feature, $"Unrecognized code {entry.Id}: CodeType={entry.CodeType}, EffectType={entry.EffectType}, EffectClass={entry.Ability?.EffectClass ?? "<null>"}.");
        return feature;
    }

    public static AbyssCodeLevelEffectDto? GetLevelEffect(AbyssCodeEntryDto entry, int level)
    {
        if (entry == null || entry.LevelEffects == null || entry.LevelEffects.Count == 0)
        {
            return null;
        }

        AbyssCodeLevelEffectDto? minRow = null;
        AbyssCodeLevelEffectDto? maxRow = null;
        AbyssCodeLevelEffectDto? floorRow = null;

        for (int i = 0; i < entry.LevelEffects.Count; i++)
        {
            AbyssCodeLevelEffectDto? row = entry.LevelEffects[i];
            if (row == null)
            {
                continue;
            }

            if (row.Level == level)
            {
                return row;
            }

            if (minRow == null || row.Level < minRow.Level)
            {
                minRow = row;
            }

            if (maxRow == null || row.Level > maxRow.Level)
            {
                maxRow = row;
            }

            if (row.Level <= level && (floorRow == null || row.Level > floorRow.Level))
            {
                floorRow = row;
            }
        }

        if (minRow == null)
        {
            return null;
        }

        if (level < minRow.Level)
        {
            return minRow;
        }

        if (level > maxRow!.Level)
        {
            return maxRow;
        }

        return floorRow ?? minRow;
    }

    public static int GetPowerAtLevel(AbyssCodeEntryDto entry, int level)
    {
        if (entry == null)
        {
            return 0;
        }

        AbyssCodeLevelEffectDto? row = GetLevelEffect(entry, level);
        return row != null ? row.Power : entry.Power;
    }

    public static bool HasSameNumericLevelEffect(AbyssCodeEntryDto entry, int fromLevel, int toLevel)
    {
        if (entry == null || entry.LevelEffects == null || entry.LevelEffects.Count == 0)
        {
            return false;
        }

        AbyssCodeLevelEffectDto? fromRow = FindExactLevelEffect(entry.LevelEffects, fromLevel);
        AbyssCodeLevelEffectDto? toRow = FindExactLevelEffect(entry.LevelEffects, toLevel);
        if (fromRow == null || toRow == null)
        {
            return false;
        }

        return HaveSameNumericValues(fromRow, toRow);
    }

    public static int GetEffectiveRuntimeMaxLevel(AbyssCodeEntryDto entry)
    {
        if (entry == null)
        {
            return 1;
        }

        if (entry.RuntimeMaxLevel.HasValue && entry.RuntimeMaxLevel.Value > 0)
        {
            return entry.RuntimeMaxLevel.Value;
        }

        if (entry.LevelEffects == null || entry.LevelEffects.Count == 0)
        {
            return 1;
        }

        var rows = new List<AbyssCodeLevelEffectDto>(entry.LevelEffects.Count);
        for (int i = 0; i < entry.LevelEffects.Count; i++)
        {
            AbyssCodeLevelEffectDto? row = entry.LevelEffects[i];
            if (row != null)
            {
                rows.Add(row);
            }
        }

        if (rows.Count == 0)
        {
            return 1;
        }

        rows.Sort(static (a, b) => a.Level.CompareTo(b.Level));

        int last = rows.Count - 1;
        while (last > 0 && HaveSameNumericValues(rows[last - 1], rows[last]))
        {
            last--;
        }

        return rows[last].Level > 0 ? rows[last].Level : 1;
    }

    private static void ExtractHappening(AbyssCodeEntryDto entry, AbyssCodeFeature feature)
    {
        feature.SystemKind = AbyssCodeSystemKind.None;
        feature.PositionKind = AbyssCodePositionKind.All;
        feature.ErosionKind = AbyssCodeErosionKind.None;
        feature.TieBreakerMagnitude = 0.0;

        AbyssCodeAbilityDetailDto? ability = entry.Ability;
        if (ability == null || ability.Buffs == null || ability.Buffs.Count == 0)
        {
            MarkUnknown(feature, $"Happening code {entry.Id} missing ability or buffs.");
            return;
        }

        if (!TryGetUniformBuffType(ability.Buffs, out int buffTypeValue, out string buffError))
        {
            MarkUnknown(feature, $"Happening code {entry.Id}: {buffError}");
            return;
        }

        string scopeType = ability.ScopeType ?? string.Empty;
        if (!HappeningEffectKeys.TryGetValue((scopeType, buffTypeValue), out string? effectKey))
        {
            MarkUnknown(feature, $"Unmapped Happening code {entry.Id}: ScopeType={scopeType}, BuffTypeValue={buffTypeValue}.");
            return;
        }

        feature.DomainKind = AbyssCodeDomainKind.Happening;
        feature.IsNegatedHappening = true;
        feature.EffectKey = effectKey;
    }

    private static void ExtractCombat(
        AbyssCodeEntryDto entry,
        AbyssCodeAbilityDetailDto ability,
        int targetLevel,
        AbyssCodeFeature feature)
    {
        feature.DomainKind = AbyssCodeDomainKind.Combat;

        ExtractSystem(entry.Id, ability, feature);
        feature.PositionKind = ExtractPosition(ability);
        feature.ErosionKind = ExtractErosion(ability);

        if (ability.Buffs != null && ability.Buffs.Count > 0)
        {
            if (!TryGetUniformBuffType(ability.Buffs, out int buffTypeValue, out string buffError))
            {
                MarkUnknown(feature, $"Combat code {entry.Id}: {buffError}");
                return;
            }

            if (!CombatBuffEffectKeys.TryGetValue(buffTypeValue, out string? effectKey))
            {
                MarkUnknown(feature, $"Unmapped Combat code {entry.Id}: BuffTypeValue={buffTypeValue}.");
                return;
            }

            feature.EffectKey = effectKey;
            if (string.Equals(effectKey, "grantCrest", StringComparison.Ordinal))
            {
                AbyssCodeLevelEffectDto? levelRow = GetLevelEffect(entry, targetLevel);
                long rawCount = ability.CrestGrantCount
                    ?? ability.Buffs[0]?.GrantStackCount
                    ?? levelRow?.Param2
                    ?? 0;
                feature.TieBreakerMagnitude = Math.Abs((double)rawCount);
            }
            else
            {
                feature.TieBreakerMagnitude = GetMaxBuffMagnitude(ability.Buffs);
            }

            return;
        }

        if (string.Equals(ability.EffectClass, ChargeManaEffectClass, StringComparison.Ordinal))
        {
            feature.EffectKey = "chargeMana";
            if (ability.ManaEnergy.HasValue)
            {
                feature.TieBreakerMagnitude = Math.Abs((double)ability.ManaEnergy.Value);
            }
            else
            {
                feature.TieBreakerMagnitude = 0.0;
                feature.IsFeatureIncomplete = true;
                feature.Diagnostics.Add($"Combat code {entry.Id}: ChargeMana missing structured ManaEnergy.");
            }

            return;
        }

        if (string.Equals(ability.EffectClass, SkillChargeEffectClass, StringComparison.Ordinal))
        {
            feature.EffectKey = "skillCharge";
            if (ability.SkillChargePermille.HasValue)
            {
                feature.TieBreakerMagnitude = Math.Abs((double)ability.SkillChargePermille.Value);
            }
            else
            {
                feature.TieBreakerMagnitude = 0.0;
                feature.IsFeatureIncomplete = true;
                feature.Diagnostics.Add($"Combat code {entry.Id}: SkillCharge missing structured SkillChargePermille.");
            }

            return;
        }

        MarkUnknown(feature, $"Unmapped Combat code {entry.Id}: EffectClass={ability.EffectClass} with no buffs.");
    }

    private static void ExtractSystem(long codeId, AbyssCodeAbilityDetailDto ability, AbyssCodeFeature feature)
    {
        bool hasPassion = false;
        bool hasImpact = false;

        List<string>? elements = ability.PlayerScope?.Elements;
        if (elements != null && elements.Count > 0)
        {
            if (AllInSet(elements, PassionElements))
            {
                hasPassion = true;
                feature.HasHardElementRestriction = true;
            }
            else if (AllInSet(elements, ImpactElements))
            {
                hasImpact = true;
                feature.HasHardElementRestriction = true;
            }
            else
            {
                feature.HasHardElementRestriction = false;
            }
        }

        if (ability.Buffs != null)
        {
            for (int i = 0; i < ability.Buffs.Count; i++)
            {
                AbyssCodeBuffParamDto? buff = ability.Buffs[i];
                if (buff == null)
                {
                    continue;
                }

                ApplyCrestSystemSignal(buff.BuffTypeValue, ref hasPassion, ref hasImpact);
            }
        }

        if (ability.LinkedBuffTypeValue.HasValue)
        {
            ApplyCrestSystemSignal(ability.LinkedBuffTypeValue.Value, ref hasPassion, ref hasImpact);
        }

        if (ability.Situations != null)
        {
            for (int i = 0; i < ability.Situations.Count; i++)
            {
                AbyssCodeSituationDto? situation = ability.Situations[i];
                if (situation == null)
                {
                    continue;
                }

                if (situation.SpecifyBuffType == true)
                {
                    if (situation.BuffTypeValue.HasValue)
                    {
                        ApplyCrestSystemSignal(situation.BuffTypeValue.Value, ref hasPassion, ref hasImpact);
                    }
                }
                else if (situation.SpecifyBuffType == null &&
                         (string.Equals(situation.TypeName, ReceiveBuffSituation, StringComparison.Ordinal) ||
                          string.Equals(situation.TypeName, SpendBuffSituation, StringComparison.Ordinal)))
                {
                    feature.IsFeatureIncomplete = true;
                    feature.Diagnostics.Add($"Combat code {codeId}: {situation.TypeName} missing SpecifyBuffType (old catalog dump).");
                }
            }
        }

        if (hasPassion && hasImpact)
        {
            feature.SystemKind = AbyssCodeSystemKind.None;
            feature.IsFeatureIncomplete = true;
            feature.Diagnostics.Add($"Combat code {codeId}: Conflicting Passion and Impact system signals.");
        }
        else if (hasPassion)
        {
            feature.SystemKind = AbyssCodeSystemKind.Passion;
        }
        else if (hasImpact)
        {
            feature.SystemKind = AbyssCodeSystemKind.Impact;
        }
        else
        {
            feature.SystemKind = AbyssCodeSystemKind.None;
        }
    }

    private static AbyssCodePositionKind ExtractPosition(AbyssCodeAbilityDetailDto ability)
    {
        List<string>? positions = ability.PlayerScope?.PartyPositions;
        if (positions == null || positions.Count == 0)
        {
            return AbyssCodePositionKind.All;
        }

        if (AllEqual(positions, FrontPosition))
        {
            return AbyssCodePositionKind.Front;
        }

        if (AllEqual(positions, BackPosition))
        {
            return AbyssCodePositionKind.Back;
        }

        return AbyssCodePositionKind.All;
    }

    private static AbyssCodeErosionKind ExtractErosion(AbyssCodeAbilityDetailDto ability)
    {
        if (string.Equals(ability.EffectClass, ErosionLinkedEffectClass, StringComparison.Ordinal))
        {
            return AbyssCodeErosionKind.Linear;
        }

        if (ability.Situations != null)
        {
            for (int i = 0; i < ability.Situations.Count; i++)
            {
                AbyssCodeSituationDto? situation = ability.Situations[i];
                if (situation == null)
                {
                    continue;
                }

                if (string.Equals(situation.TypeName, AboveErosionSituation, StringComparison.Ordinal) ||
                    string.Equals(situation.TypeName, BelowErosionSituation, StringComparison.Ordinal))
                {
                    return AbyssCodeErosionKind.Threshold;
                }
            }
        }

        return AbyssCodeErosionKind.None;
    }

    private static double GetMaxBuffMagnitude(List<AbyssCodeBuffParamDto> buffs)
    {
        double max = 0.0;
        for (int i = 0; i < buffs.Count; i++)
        {
            AbyssCodeBuffParamDto? buff = buffs[i];
            if (buff == null)
            {
                continue;
            }

            int raw = buff.RatePerMille
                ?? buff.FixedPermille
                ?? buff.FixedValue
                ?? buff.AbnormalPermille
                ?? 0;
            double magnitude = Math.Abs((double)raw);
            if (magnitude > max)
            {
                max = magnitude;
            }
        }

        return max;
    }

    private static bool TryGetUniformBuffType(
        List<AbyssCodeBuffParamDto> buffs,
        out int buffTypeValue,
        out string error)
    {
        buffTypeValue = 0;
        if (buffs.Count == 0)
        {
            error = "Buff list is empty.";
            return false;
        }

        AbyssCodeBuffParamDto? first = buffs[0];
        if (first == null)
        {
            error = "Buff list contains null entry.";
            return false;
        }

        buffTypeValue = first.BuffTypeValue;
        for (int i = 1; i < buffs.Count; i++)
        {
            AbyssCodeBuffParamDto? buff = buffs[i];
            if (buff == null)
            {
                error = $"Buff list contains null entry at index {i}.";
                return false;
            }

            if (buff.BuffTypeValue != buffTypeValue)
            {
                error = $"Conflicting BuffTypeValue entries: {buffTypeValue} vs {buff.BuffTypeValue}.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    private static void ApplyCrestSystemSignal(int buffTypeValue, ref bool hasPassion, ref bool hasImpact)
    {
        if (buffTypeValue == CrestPassionBuffType)
        {
            hasPassion = true;
        }
        else if (buffTypeValue == CrestImpactBuffType)
        {
            hasImpact = true;
        }
    }

    private static bool AllInSet(List<string> values, HashSet<string> allowed)
    {
        for (int i = 0; i < values.Count; i++)
        {
            string? value = values[i];
            if (string.IsNullOrEmpty(value) || !allowed.Contains(value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AllEqual(List<string> values, string expected)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (!string.Equals(values[i], expected, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static AbyssCodeLevelEffectDto? FindExactLevelEffect(List<AbyssCodeLevelEffectDto> levelEffects, int level)
    {
        for (int i = 0; i < levelEffects.Count; i++)
        {
            AbyssCodeLevelEffectDto? row = levelEffects[i];
            if (row != null && row.Level == level)
            {
                return row;
            }
        }

        return null;
    }

    private static bool HaveSameNumericValues(AbyssCodeLevelEffectDto a, AbyssCodeLevelEffectDto b)
    {
        return a.EffectType == b.EffectType &&
               a.Param1 == b.Param1 &&
               a.Param2 == b.Param2 &&
               a.Param3 == b.Param3 &&
               a.Power == b.Power;
    }

    private static void MarkUnknown(AbyssCodeFeature feature, string diagnostic)
    {
        feature.DomainKind = AbyssCodeDomainKind.Unknown;
        feature.IsNegatedHappening = false;
        feature.IsUnknownEffect = true;
        feature.EffectKey = string.Empty;
        feature.TieBreakerMagnitude = 0.0;
        feature.Diagnostics.Add(diagnostic);
    }
}
