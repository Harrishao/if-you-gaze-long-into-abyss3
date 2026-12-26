using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class AbyssCodePolicyValidationResult
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool IsValid => Errors.Count == 0;
}

public static class AbyssCodePolicyValidator
{
    public const string Nether1Key = "nether1";
    public const string Nether2Key = "nether2";

    public const double MinMultiplierWeight = 0.0;
    public const double MaxMultiplierWeight = 10.0;
    public const double MinEffectWeight = 0.0;
    public const double MaxEffectWeight = 1000.0;
    public const double MinThreshold = -1000.0;
    public const double MaxThreshold = 1000.0;
    public const int ExpectedLevelMultiplierCount = 4;
    public const double MaxLevelMultiplier = 20.0;
    public const int MinCategory = 1;
    public const int MaxCategory = 4;

    public static bool IsValidModeKey(string? modeKey) =>
        string.Equals(modeKey, Nether1Key, StringComparison.Ordinal) ||
        string.Equals(modeKey, Nether2Key, StringComparison.Ordinal);

    public static bool IsValidWeightMode(string? mode) =>
        string.Equals(mode, AbyssCodeWeightModes.Manual, StringComparison.Ordinal) ||
        string.Equals(mode, AbyssCodeWeightModes.Adaptive, StringComparison.Ordinal);

    public static AbyssCodePolicyDocument NormalizeDocument(AbyssCodePolicyDocument doc)
    {
        if (doc == null)
        {
            throw new ArgumentNullException(nameof(doc));
        }

        var normalized = new AbyssCodePolicyDocument
        {
            SchemaVersion = doc.SchemaVersion,
            UpdatedAtUtc = doc.UpdatedAtUtc,
            ActivePresetIds = new Dictionary<string, string?>(doc.ActivePresetIds ?? new(), StringComparer.Ordinal),
            Profiles = doc.Profiles != null
                ? new Dictionary<string, AbyssCodePolicyProfile>(doc.Profiles.Count, StringComparer.Ordinal)
                : null!,
            Presets = doc.Presets != null
                ? new List<AbyssCodePolicyPreset>(doc.Presets.Count)
                : null!
        };

        if (doc.Profiles != null)
        {
            // Preserve all dictionary keys as-is so invalid keys are caught by validation.
            foreach (KeyValuePair<string, AbyssCodePolicyProfile> kv in doc.Profiles)
            {
                normalized.Profiles[kv.Key] = kv.Value != null ? NormalizeProfile(kv.Value) : null!;
            }
        }

        if (doc.Presets != null)
        {
            for (int i = 0; i < doc.Presets.Count; i++)
            {
                AbyssCodePolicyPreset? preset = doc.Presets[i];
                normalized.Presets.Add(preset != null ? NormalizePreset(preset) : null!);
            }
        }

        return normalized;
    }

    public static AbyssCodePolicyProfile NormalizeProfile(AbyssCodePolicyProfile profile)
    {
        if (profile == null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        AbyssCodePolicyProfile copy = profile.Clone();
        copy.AllowedCategories = profile.AllowedCategories != null
            ? DeduplicatePreservingOrder(profile.AllowedCategories)
            : null!;
        copy.PinIds = profile.PinIds != null
            ? DeduplicatePreservingOrder(profile.PinIds)
            : null!;
        copy.BanIds = profile.BanIds != null
            ? DeduplicatePreservingOrder(profile.BanIds)
            : null!;
        copy.System = profile.System != null ? copy.System : null!;
        copy.Position = profile.Position != null ? copy.Position : null!;
        copy.Erosion = profile.Erosion != null ? copy.Erosion : null!;
        copy.Effects = profile.Effects != null ? copy.Effects : null!;
        copy.Meta = profile.Meta != null ? copy.Meta : null!;
        copy.Advanced = profile.Advanced != null ? copy.Advanced : null!;
        if (profile.Advanced != null && profile.Advanced.LevelMultipliers == null)
        {
            copy.Advanced.LevelMultipliers = null!;
        }

        return copy;
    }

    public static AbyssCodePolicyPreset NormalizePreset(AbyssCodePolicyPreset preset)
    {
        if (preset == null)
        {
            throw new ArgumentNullException(nameof(preset));
        }

        return new AbyssCodePolicyPreset
        {
            Id = preset.Id?.Trim() ?? string.Empty,
            Name = preset.Name?.Trim() ?? string.Empty,
            Description = preset.Description?.Trim() ?? string.Empty,
            // Preserve non-null invalid values so validator rejects them instead of masking them.
            SourceMode = preset.SourceMode,
            Profile = preset.Profile != null ? NormalizeProfile(preset.Profile) : null!
        };
    }

    public static AbyssCodePolicyValidationResult ValidateDocument(
        AbyssCodePolicyDocument? doc,
        AbyssCodeCatalogSnapshot? catalog = null)
    {
        var result = new AbyssCodePolicyValidationResult();
        if (doc == null)
        {
            result.Errors.Add("Policy document must not be null.");
            return result;
        }

        if (doc.SchemaVersion != AbyssCodePolicyDocument.CurrentSchemaVersion)
        {
            result.Errors.Add(
                $"Unsupported schemaVersion: {doc.SchemaVersion} (expected {AbyssCodePolicyDocument.CurrentSchemaVersion}).");
        }

        if (doc.Profiles == null)
        {
            result.Errors.Add("profiles must not be null.");
        }
        else
        {
            foreach (KeyValuePair<string, AbyssCodePolicyProfile> kv in doc.Profiles)
            {
                if (!IsValidModeKey(kv.Key))
                {
                    result.Errors.Add($"profiles contains unsupported mode key '{kv.Key}'.");
                    continue;
                }

                ValidateProfileCore(kv.Key, kv.Value, catalog, $"profiles.{kv.Key}.", result.Errors, result.Warnings);
            }

            if (!doc.Profiles.ContainsKey(Nether1Key))
            {
                result.Errors.Add($"profiles is missing required mode key '{Nether1Key}'.");
            }

            if (!doc.Profiles.ContainsKey(Nether2Key))
            {
                result.Errors.Add($"profiles is missing required mode key '{Nether2Key}'.");
            }
        }

        if (doc.Presets == null)
        {
            result.Errors.Add("presets must not be null.");
        }
        else
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < doc.Presets.Count; i++)
            {
                AbyssCodePolicyPreset? preset = doc.Presets[i];
                string prefix = $"presets[{i}].";
                if (preset == null)
                {
                    result.Errors.Add($"{prefix}preset must not be null.");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(preset.Id) && !seenIds.Add(preset.Id))
                {
                    result.Errors.Add($"{prefix}id '{preset.Id}' is a duplicate preset ID.");
                }

                ValidatePresetCore(preset, catalog, prefix, result.Errors, result.Warnings);
            }

            foreach (var (mode, id) in doc.ActivePresetIds)
            {
                if (!IsValidModeKey(mode) || (id == null
                    ? doc.Presets.Exists(p => p?.SourceMode == mode)
                    : !doc.Presets.Exists(p => p?.SourceMode == mode && p.Id == id)))
                {
                    result.Errors.Add($"activePresetIds.{mode} must select a preset belonging to that mode, or null for an empty list.");
                }
            }
        }

        return result;
    }

    public static AbyssCodePolicyValidationResult ValidateProfile(
        string modeKey,
        AbyssCodePolicyProfile? profile,
        AbyssCodeCatalogSnapshot? catalog = null)
    {
        var result = new AbyssCodePolicyValidationResult();
        if (!IsValidModeKey(modeKey))
        {
            result.Errors.Add($"Unsupported mode key '{modeKey}' (expected '{Nether1Key}' or '{Nether2Key}').");
            ValidateProfileCore(modeKey: null, profile, catalog: null, prefix: string.Empty, result.Errors, result.Warnings);
            return result;
        }

        ValidateProfileCore(modeKey, profile, catalog, prefix: string.Empty, result.Errors, result.Warnings);
        return result;
    }

    public static AbyssCodePolicyValidationResult ValidatePreset(
        AbyssCodePolicyPreset? preset,
        AbyssCodeCatalogSnapshot? catalog = null)
    {
        var result = new AbyssCodePolicyValidationResult();
        ValidatePresetCore(preset, catalog, prefix: string.Empty, result.Errors, result.Warnings);
        return result;
    }

    internal static HashSet<long>? BuildValidModeCodeIds(AbyssCodeCatalogSnapshot? catalog, string modeKey)
    {
        if (catalog == null || !catalog.Available)
        {
            return null;
        }

        string normalizedModeKey = (modeKey ?? string.Empty).Trim();
        var validIds = new HashSet<long>();
        if (catalog.Codes != null)
        {
            // Intentionally inspect ONLY catalog.Codes for the target ModeKey; NEVER CategorySkills (T8).
            for (int i = 0; i < catalog.Codes.Count; i++)
            {
                AbyssCodeEntryDto? entry = catalog.Codes[i];
                if (entry != null &&
                    entry.ModeKey != null &&
                    string.Equals(entry.ModeKey.Trim(), normalizedModeKey, StringComparison.OrdinalIgnoreCase))
                {
                    validIds.Add(entry.Id);
                }
            }
        }

        return validIds;
    }

    internal static List<T> DeduplicatePreservingOrder<T>(IReadOnlyList<T> values)
    {
        var result = new List<T>(values.Count);
        var seen = new HashSet<T>();
        for (int i = 0; i < values.Count; i++)
        {
            T item = values[i];
            if (seen.Add(item))
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static void ValidatePresetCore(
        AbyssCodePolicyPreset? preset,
        AbyssCodeCatalogSnapshot? catalog,
        string prefix,
        List<string> errors,
        List<string> warnings)
    {
        if (preset == null)
        {
            errors.Add($"{prefix}preset must not be null.");
            return;
        }

        if (string.IsNullOrWhiteSpace(preset.Id))
        {
            errors.Add($"{prefix}id must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            errors.Add($"{prefix}name must not be empty.");
        }

        string? validModeKey = null;
        if (preset.SourceMode != null)
        {
            if (IsValidModeKey(preset.SourceMode))
            {
                validModeKey = preset.SourceMode;
            }
            else
            {
                errors.Add($"{prefix}sourceMode '{preset.SourceMode}' must be null, '{Nether1Key}', or '{Nether2Key}'.");
            }
        }

        ValidateProfileCore(
            validModeKey,
            preset.Profile,
            validModeKey != null ? catalog : null,
            prefix + "profile.",
            errors,
            warnings);
    }

    private static void ValidateProfileCore(
        string? modeKey,
        AbyssCodePolicyProfile? profile,
        AbyssCodeCatalogSnapshot? catalog,
        string prefix,
        List<string> errors,
        List<string> warnings)
    {
        if (profile == null)
        {
            errors.Add($"{prefix}profile must not be null.");
            return;
        }

        ValidateAllowedCategories(profile.AllowedCategories, prefix, errors, warnings);
        ValidatePinAndBanLists(modeKey, profile.PinIds, profile.BanIds, catalog, prefix, errors);

        if (profile.System == null)
        {
            errors.Add($"{prefix}system must not be null.");
        }
        else
        {
            ValidateAdaptiveWeight(profile.System.Passion, prefix + "system.passion", errors);
            ValidateAdaptiveWeight(profile.System.Impact, prefix + "system.impact", errors);
        }

        if (profile.Position == null)
        {
            errors.Add($"{prefix}position must not be null.");
        }
        else
        {
            ValidateAdaptiveWeight(profile.Position.Front, prefix + "position.front", errors);
            ValidateAdaptiveWeight(profile.Position.Back, prefix + "position.back", errors);
        }

        if (profile.Erosion == null)
        {
            errors.Add($"{prefix}erosion must not be null.");
        }
        else
        {
            ValidateRange(profile.Erosion.Linear, MinMultiplierWeight, MaxMultiplierWeight, prefix + "erosion.linear", errors);
            ValidateRange(profile.Erosion.Threshold, MinMultiplierWeight, MaxMultiplierWeight, prefix + "erosion.threshold", errors);
        }

        if (profile.Effects == null)
        {
            errors.Add($"{prefix}effects must not be null.");
        }
        else
        {
            ValidateRange(profile.Effects.MaxHp, MinEffectWeight, MaxEffectWeight, prefix + "effects.maxHp", errors);
            ValidateRange(profile.Effects.TakenDamageDown, MinEffectWeight, MaxEffectWeight, prefix + "effects.takenDamageDown", errors);
            ValidateRange(profile.Effects.Defence, MinEffectWeight, MaxEffectWeight, prefix + "effects.defence", errors);
            ValidateRange(profile.Effects.ChargeMana, MinEffectWeight, MaxEffectWeight, prefix + "effects.chargeMana", errors);
            ValidateRange(profile.Effects.SkillChargeRate, MinEffectWeight, MaxEffectWeight, prefix + "effects.skillChargeRate", errors);
            ValidateRange(profile.Effects.SkillCharge, MinEffectWeight, MaxEffectWeight, prefix + "effects.skillCharge", errors);
            ValidateRange(profile.Effects.DamageUp, MinEffectWeight, MaxEffectWeight, prefix + "effects.damageUp", errors);
            ValidateRange(profile.Effects.SkillDamageUp, MinEffectWeight, MaxEffectWeight, prefix + "effects.skillDamageUp", errors);
            ValidateRange(profile.Effects.CriticalDamage, MinEffectWeight, MaxEffectWeight, prefix + "effects.criticalDamage", errors);
            ValidateRange(profile.Effects.Attack, MinEffectWeight, MaxEffectWeight, prefix + "effects.attack", errors);
            ValidateRange(profile.Effects.CriticalRate, MinEffectWeight, MaxEffectWeight, prefix + "effects.criticalRate", errors);
            ValidateRange(profile.Effects.ComboRate, MinEffectWeight, MaxEffectWeight, prefix + "effects.comboRate", errors);
            ValidateRange(profile.Effects.GrantCrest, MinEffectWeight, MaxEffectWeight, prefix + "effects.grantCrest", errors);
        }

        if (profile.Meta == null)
        {
            errors.Add($"{prefix}meta must not be null.");
        }
        else
        {
            ValidateRange(profile.Meta.ResearchPoint, MinEffectWeight, MaxEffectWeight, prefix + "meta.researchPoint", errors);
        }

        if (profile.Advanced == null)
        {
            errors.Add($"{prefix}advanced must not be null.");
        }
        else
        {
            ValidateLevelMultipliers(profile.Advanced.LevelMultipliers, prefix + "advanced.levelMultipliers", errors);
            ValidateRange(profile.Advanced.ReplaceMinGainThreshold, MinThreshold, MaxThreshold, prefix + "advanced.replaceMinGainThreshold", errors);
            ValidateRange(profile.Advanced.RerollThreshold, MinThreshold, MaxThreshold, prefix + "advanced.rerollThreshold", errors);
            ValidateRange(profile.Advanced.DeclineThreshold, MinThreshold, MaxThreshold, prefix + "advanced.declineThreshold", errors);

            if (double.IsFinite(profile.Advanced.RerollThreshold) &&
                double.IsFinite(profile.Advanced.DeclineThreshold) &&
                profile.Advanced.RerollThreshold < profile.Advanced.DeclineThreshold)
            {
                warnings.Add(
                    $"{prefix}advanced.rerollThreshold ({profile.Advanced.RerollThreshold}) is below declineThreshold ({profile.Advanced.DeclineThreshold}); decline may be preferred over reroll in between.");
            }
        }
    }

    private static void ValidateAllowedCategories(
        List<int>? categories,
        string prefix,
        List<string> errors,
        List<string> warnings)
    {
        if (categories == null)
        {
            errors.Add($"{prefix}allowedCategories must not be null.");
            return;
        }

        if (categories.Count == 0)
        {
            warnings.Add($"{prefix}allowedCategories is empty; all non-exempt codes will be filtered out.");
            return;
        }

        var reported = new HashSet<int>();
        for (int i = 0; i < categories.Count; i++)
        {
            int cat = categories[i];
            if ((cat < MinCategory || cat > MaxCategory) && reported.Add(cat))
            {
                errors.Add($"{prefix}allowedCategories contains invalid category {cat} (must be {MinCategory}..{MaxCategory}).");
            }
        }
    }

    private static void ValidatePinAndBanLists(
        string? modeKey,
        List<long>? pinIds,
        List<long>? banIds,
        AbyssCodeCatalogSnapshot? catalog,
        string prefix,
        List<string> errors)
    {
        if (pinIds == null)
        {
            errors.Add($"{prefix}pinIds must not be null.");
        }

        if (banIds == null)
        {
            errors.Add($"{prefix}banIds must not be null.");
        }

        if (pinIds == null || banIds == null)
        {
            return;
        }

        var pinSet = new HashSet<long>(pinIds);
        var banSet = new HashSet<long>(banIds);

        var reportedOverlap = new HashSet<long>();
        for (int i = 0; i < pinIds.Count; i++)
        {
            long id = pinIds[i];
            if (banSet.Contains(id) && reportedOverlap.Add(id))
            {
                errors.Add($"{prefix}pinIds and banIds must not intersect (codeId={id}).");
            }
        }

        HashSet<long>? validModeIds = modeKey != null ? BuildValidModeCodeIds(catalog, modeKey) : null;
        if (validModeIds == null)
        {
            return;
        }

        var reportedInvalidPins = new HashSet<long>();
        for (int i = 0; i < pinIds.Count; i++)
        {
            long id = pinIds[i];
            if (!validModeIds.Contains(id) && reportedInvalidPins.Add(id))
            {
                errors.Add($"{prefix}pinIds contains code ID {id} that does not belong to mode '{modeKey}'.");
            }
        }

        var reportedInvalidBans = new HashSet<long>();
        for (int i = 0; i < banIds.Count; i++)
        {
            long id = banIds[i];
            if (!validModeIds.Contains(id) && reportedInvalidBans.Add(id))
            {
                errors.Add($"{prefix}banIds contains code ID {id} that does not belong to mode '{modeKey}'.");
            }
        }
    }

    private static void ValidateAdaptiveWeight(
        AbyssCodeAdaptiveWeightSetting? setting,
        string path,
        List<string> errors)
    {
        if (setting == null)
        {
            errors.Add($"{path} must not be null.");
            return;
        }

        if (!IsValidWeightMode(setting.Mode))
        {
            errors.Add(
                $"{path}.mode '{setting.Mode}' is invalid (expected '{AbyssCodeWeightModes.Manual}' or '{AbyssCodeWeightModes.Adaptive}').");
        }

        ValidateRange(setting.Value, MinMultiplierWeight, MaxMultiplierWeight, path + ".value", errors);
    }

    private static void ValidateLevelMultipliers(double[]? multipliers, string path, List<string> errors)
    {
        if (multipliers == null || multipliers.Length != ExpectedLevelMultiplierCount)
        {
            int actual = multipliers?.Length ?? 0;
            errors.Add($"{path} must have exactly {ExpectedLevelMultiplierCount} entries (got {actual}).");
            return;
        }

        bool allFinite = true;
        for (int i = 0; i < multipliers.Length; i++)
        {
            double value = multipliers[i];
            if (!double.IsFinite(value))
            {
                errors.Add($"{path}[{i}] must be a finite number.");
                allFinite = false;
                continue;
            }

            if (value <= 0.0 || value > MaxLevelMultiplier)
            {
                errors.Add($"{path}[{i}] ({value}) must satisfy 0 < value <= {MaxLevelMultiplier}.");
            }
        }

        if (!allFinite)
        {
            return;
        }

        for (int i = 1; i < multipliers.Length; i++)
        {
            if (multipliers[i] < multipliers[i - 1])
            {
                errors.Add(
                    $"{path} must be non-decreasing (index {i - 1}={multipliers[i - 1]} > index {i}={multipliers[i]}).");
            }
        }
    }

    private static void ValidateRange(double value, double min, double max, string path, List<string> errors)
    {
        if (!double.IsFinite(value))
        {
            errors.Add($"{path} must be a finite number.");
            return;
        }

        if (value < min || value > max)
        {
            errors.Add($"{path} ({value}) must be between {min} and {max}.");
        }
    }
}
