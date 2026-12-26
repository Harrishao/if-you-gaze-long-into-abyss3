using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public static class AbyssCodeJsonOptions
{
    public static readonly JsonSerializerOptions Compact = CreateOptions(writeIndented: false);
    public static readonly JsonSerializerOptions Indented = CreateOptions(writeIndented: true);

    private static JsonSerializerOptions CreateOptions(bool writeIndented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = writeIndented,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: true));
        return options;
    }
}

public static class AbyssCodeWeightModes
{
    public const string Manual = "manual";
    public const string Adaptive = "adaptive";
}

public sealed class AbyssCodeAdaptiveWeightSetting
{
    public string Mode { get; set; } = AbyssCodeWeightModes.Manual;
    public double Value { get; set; } = 1.0;

    public AbyssCodeAdaptiveWeightSetting Clone() => new()
    {
        Mode = Mode,
        Value = Value
    };
}

public sealed class AbyssCodeSystemWeights
{
    public AbyssCodeAdaptiveWeightSetting Passion { get; set; } = new();
    public AbyssCodeAdaptiveWeightSetting Impact { get; set; } = new();

    public AbyssCodeSystemWeights Clone() => new()
    {
        Passion = (Passion ?? new AbyssCodeAdaptiveWeightSetting()).Clone(),
        Impact = (Impact ?? new AbyssCodeAdaptiveWeightSetting()).Clone()
    };
}

public sealed class AbyssCodePositionWeights
{
    public AbyssCodeAdaptiveWeightSetting Front { get; set; } = new();
    public AbyssCodeAdaptiveWeightSetting Back { get; set; } = new();

    public AbyssCodePositionWeights Clone() => new()
    {
        Front = (Front ?? new AbyssCodeAdaptiveWeightSetting()).Clone(),
        Back = (Back ?? new AbyssCodeAdaptiveWeightSetting()).Clone()
    };
}

public sealed class AbyssCodeErosionWeights
{
    public double Linear { get; set; } = 1.0;
    public double Threshold { get; set; } = 1.0;

    public AbyssCodeErosionWeights Clone() => new()
    {
        Linear = Linear,
        Threshold = Threshold
    };
}

public sealed class AbyssCodeEffectWeights
{
    public double MaxHp { get; set; } = 10.0;
    public double TakenDamageDown { get; set; } = 15.0;
    public double Defence { get; set; } = 12.0;
    public double ChargeMana { get; set; } = 30.0;
    public double SkillChargeRate { get; set; } = 20.0;
    public double SkillCharge { get; set; } = 20.0;
    public double DamageUp { get; set; } = 35.0;
    public double SkillDamageUp { get; set; } = 30.0;
    public double CriticalDamage { get; set; } = 28.0;
    public double Attack { get; set; } = 22.0;
    public double CriticalRate { get; set; } = 18.0;
    public double ComboRate { get; set; } = 18.0;
    public double GrantCrest { get; set; } = 25.0;

    public double? GetWeight(string effectKey) => effectKey switch
    {
        "maxHp" => MaxHp,
        "takenDamageDown" => TakenDamageDown,
        "defence" => Defence,
        "chargeMana" => ChargeMana,
        "skillChargeRate" => SkillChargeRate,
        "skillCharge" => SkillCharge,
        "damageUp" => DamageUp,
        "skillDamageUp" => SkillDamageUp,
        "criticalDamage" => CriticalDamage,
        "attack" => Attack,
        "criticalRate" => CriticalRate,
        "comboRate" => ComboRate,
        "grantCrest" => GrantCrest,
        _ => null
    };

    public AbyssCodeEffectWeights Clone() => new()
    {
        MaxHp = MaxHp,
        TakenDamageDown = TakenDamageDown,
        Defence = Defence,
        ChargeMana = ChargeMana,
        SkillChargeRate = SkillChargeRate,
        SkillCharge = SkillCharge,
        DamageUp = DamageUp,
        SkillDamageUp = SkillDamageUp,
        CriticalDamage = CriticalDamage,
        Attack = Attack,
        CriticalRate = CriticalRate,
        ComboRate = ComboRate,
        GrantCrest = GrantCrest
    };
}

public sealed class AbyssCodeMetaWeights
{
    public double ResearchPoint { get; set; } = 0.0;

    public AbyssCodeMetaWeights Clone() => new()
    {
        ResearchPoint = ResearchPoint
    };
}

public sealed class AbyssCodeAdvancedSettings
{
    public double[] LevelMultipliers { get; set; } = CreateDefaultLevelMultipliers();
    public bool AllowReplaceOnFull { get; set; } = true;
    public double ReplaceMinGainThreshold { get; set; } = 0.0;
    public double RerollThreshold { get; set; } = 0.0;
    public double DeclineThreshold { get; set; } = 0.0;

    public static double[] CreateDefaultLevelMultipliers() => new[] { 1.0, 1.8, 2.6, 3.2 };

    public double GetLevelMultiplier(int level)
    {
        if (LevelMultipliers == null || LevelMultipliers.Length == 0)
        {
            return 1.0;
        }

        int index = Math.Clamp(level - 1, 0, LevelMultipliers.Length - 1);
        return LevelMultipliers[index];
    }

    public AbyssCodeAdvancedSettings Clone() => new()
    {
        LevelMultipliers = LevelMultipliers != null ? (double[])LevelMultipliers.Clone() : Array.Empty<double>(),
        AllowReplaceOnFull = AllowReplaceOnFull,
        ReplaceMinGainThreshold = ReplaceMinGainThreshold,
        RerollThreshold = RerollThreshold,
        DeclineThreshold = DeclineThreshold
    };
}

public sealed class AbyssCodePolicyProfile
{
    public bool Enabled { get; set; }
    public List<int> AllowedCategories { get; set; } = new() { 1, 2, 3, 4 };
    public bool PinOverridesColorGate { get; set; } = true;
    public List<long> PinIds { get; set; } = new();
    public List<long> BanIds { get; set; } = new();
    public AbyssCodeSystemWeights System { get; set; } = new();
    public AbyssCodePositionWeights Position { get; set; } = new();
    public AbyssCodeErosionWeights Erosion { get; set; } = new();
    public AbyssCodeEffectWeights Effects { get; set; } = new();
    public AbyssCodeMetaWeights Meta { get; set; } = new();
    public AbyssCodeAdvancedSettings Advanced { get; set; } = new();

    public AbyssCodePolicyProfile Clone() => new()
    {
        Enabled = Enabled,
        AllowedCategories = AllowedCategories != null ? new List<int>(AllowedCategories) : new List<int>(),
        PinOverridesColorGate = PinOverridesColorGate,
        PinIds = PinIds != null ? new List<long>(PinIds) : new List<long>(),
        BanIds = BanIds != null ? new List<long>(BanIds) : new List<long>(),
        System = (System ?? new AbyssCodeSystemWeights()).Clone(),
        Position = (Position ?? new AbyssCodePositionWeights()).Clone(),
        Erosion = (Erosion ?? new AbyssCodeErosionWeights()).Clone(),
        Effects = (Effects ?? new AbyssCodeEffectWeights()).Clone(),
        Meta = (Meta ?? new AbyssCodeMetaWeights()).Clone(),
        Advanced = (Advanced ?? new AbyssCodeAdvancedSettings()).Clone()
    };

    public void CopyWeightsFrom(AbyssCodePolicyProfile source, bool preserveEnabled = true, bool clearLists = false)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (!preserveEnabled)
        {
            Enabled = source.Enabled;
        }

        AllowedCategories = source.AllowedCategories != null
            ? new List<int>(source.AllowedCategories)
            : new List<int>();
        PinOverridesColorGate = source.PinOverridesColorGate;
        System = (source.System ?? new AbyssCodeSystemWeights()).Clone();
        Position = (source.Position ?? new AbyssCodePositionWeights()).Clone();
        Erosion = (source.Erosion ?? new AbyssCodeErosionWeights()).Clone();
        Effects = (source.Effects ?? new AbyssCodeEffectWeights()).Clone();
        Meta = (source.Meta ?? new AbyssCodeMetaWeights()).Clone();
        Advanced = (source.Advanced ?? new AbyssCodeAdvancedSettings()).Clone();

        if (clearLists)
        {
            PinIds = new List<long>();
            BanIds = new List<long>();
        }
        else
        {
            PinIds ??= new List<long>();
            BanIds ??= new List<long>();
        }
    }
}

public sealed class AbyssCodePolicyPreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? SourceMode { get; set; }
    public AbyssCodePolicyProfile Profile { get; set; } = new();

    public AbyssCodePolicyPreset Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        SourceMode = SourceMode,
        Profile = (Profile ?? new AbyssCodePolicyProfile()).Clone()
    };
}

public sealed class AbyssCodePolicyDocument
{
    public const int CurrentSchemaVersion = 1;
    public const string DefaultPresetId = "preset-default-combat";
    public const long DefaultNether1BanCodeId = 40024L;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Dictionary<string, AbyssCodePolicyProfile> Profiles { get; set; } = new(StringComparer.Ordinal);
    // Missing key: legacy profile. Explicit null: an empty list using the mode defaults.
    public Dictionary<string, string?> ActivePresetIds { get; set; } = new(StringComparer.Ordinal);
    public List<AbyssCodePolicyPreset> Presets { get; set; } = new();

    public AbyssCodePolicyProfile GetProfile(AbyssMode mode)
    {
        Profiles ??= new Dictionary<string, AbyssCodePolicyProfile>(StringComparer.Ordinal);
        string key = mode.ToKey();
        if (!Profiles.TryGetValue(key, out AbyssCodePolicyProfile? profile) || profile == null)
        {
            profile = CreateDefaultProfile(mode);
            Profiles[key] = profile;
        }

        return profile;
    }

    public void SetProfile(AbyssMode mode, AbyssCodePolicyProfile profile)
    {
        if (profile == null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        Profiles ??= new Dictionary<string, AbyssCodePolicyProfile>(StringComparer.Ordinal);
        Profiles[mode.ToKey()] = profile;
    }

    public AbyssCodePolicyDocument Clone()
    {
        var copy = new AbyssCodePolicyDocument
        {
            SchemaVersion = SchemaVersion,
            UpdatedAtUtc = UpdatedAtUtc,
            ActivePresetIds = new Dictionary<string, string?>(ActivePresetIds, StringComparer.Ordinal),
            Profiles = new Dictionary<string, AbyssCodePolicyProfile>(Profiles?.Count ?? 0, StringComparer.Ordinal),
            Presets = new List<AbyssCodePolicyPreset>(Presets?.Count ?? 0)
        };

        if (Profiles != null)
        {
            foreach (KeyValuePair<string, AbyssCodePolicyProfile> kv in Profiles)
            {
                copy.Profiles[kv.Key] = (kv.Value ?? new AbyssCodePolicyProfile()).Clone();
            }
        }

        if (Presets != null)
        {
            for (int i = 0; i < Presets.Count; i++)
            {
                if (Presets[i] != null)
                {
                    copy.Presets.Add(Presets[i].Clone());
                }
            }
        }

        return copy;
    }

    public static AbyssCodePolicyProfile CreateDefaultProfile(AbyssMode mode)
    {
        bool isNether2 = mode == AbyssMode.Nether2;
        string weightMode = isNether2 ? AbyssCodeWeightModes.Adaptive : AbyssCodeWeightModes.Manual;

        return new AbyssCodePolicyProfile
        {
            Enabled = !isNether2,
            AllowedCategories = new List<int> { 1, 2, 3, 4 },
            PinOverridesColorGate = true,
            PinIds = new List<long>(),
            BanIds = isNether2 ? new List<long>() : new List<long> { DefaultNether1BanCodeId },
            System = new AbyssCodeSystemWeights
            {
                Passion = new AbyssCodeAdaptiveWeightSetting { Mode = weightMode, Value = 1.0 },
                Impact = new AbyssCodeAdaptiveWeightSetting { Mode = weightMode, Value = 1.0 }
            },
            Position = new AbyssCodePositionWeights
            {
                Front = new AbyssCodeAdaptiveWeightSetting { Mode = weightMode, Value = 1.0 },
                Back = new AbyssCodeAdaptiveWeightSetting { Mode = weightMode, Value = 1.0 }
            },
            Erosion = new AbyssCodeErosionWeights(),
            Effects = new AbyssCodeEffectWeights(),
            Meta = new AbyssCodeMetaWeights(),
            Advanced = new AbyssCodeAdvancedSettings()
        };
    }

    public static AbyssCodePolicyDocument CreateDefault()
    {
        var doc = new AbyssCodePolicyDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            Profiles = new Dictionary<string, AbyssCodePolicyProfile>(StringComparer.Ordinal)
            {
                [AbyssMode.Nether1.ToKey()] = CreateDefaultProfile(AbyssMode.Nether1),
                [AbyssMode.Nether2.ToKey()] = CreateDefaultProfile(AbyssMode.Nether2)
            },
            Presets = new List<AbyssCodePolicyPreset>
            {
                new()
                {
                    Id = DefaultPresetId,
                    Name = "均衡战力（示例）",
                    Description = "默认均衡权重，适合开荒/常规推层",
                    SourceMode = null,
                    Profile = new AbyssCodePolicyProfile
                    {
                        Enabled = false,
                        AllowedCategories = new List<int> { 1, 2, 3, 4 },
                        PinOverridesColorGate = true,
                        PinIds = new List<long>(),
                        BanIds = new List<long>(),
                        System = new AbyssCodeSystemWeights(),
                        Position = new AbyssCodePositionWeights(),
                        Erosion = new AbyssCodeErosionWeights(),
                        Effects = new AbyssCodeEffectWeights(),
                        Meta = new AbyssCodeMetaWeights(),
                        Advanced = new AbyssCodeAdvancedSettings()
                    }
                }
            }
        };

        return doc;
    }
}
