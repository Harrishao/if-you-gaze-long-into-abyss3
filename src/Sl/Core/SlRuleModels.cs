using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public enum AbyssMode
{
    Nether1 = 1,
    Nether2 = 2
}

public static class AbyssModeExtensions
{
    public static string ToKey(this AbyssMode mode) => mode switch
    {
        AbyssMode.Nether1 => "nether1",
        AbyssMode.Nether2 => "nether2",
        _ => "nether1"
    };

    public static bool TryParseMode(string? raw, out AbyssMode mode)
    {
        if (string.Equals(raw, "nether1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "1", StringComparison.Ordinal))
        {
            mode = AbyssMode.Nether1;
            return true;
        }

        if (string.Equals(raw, "nether2", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "2", StringComparison.Ordinal))
        {
            mode = AbyssMode.Nether2;
            return true;
        }

        mode = AbyssMode.Nether1;
        return false;
    }

    public static bool TryFromLootSource(string? source, out AbyssMode mode)
    {
        if (string.Equals(source, nameof(LootSourceKind.Nether1), StringComparison.OrdinalIgnoreCase))
        {
            mode = AbyssMode.Nether1;
            return true;
        }

        if (string.Equals(source, nameof(LootSourceKind.Nether2), StringComparison.OrdinalIgnoreCase))
        {
            mode = AbyssMode.Nether2;
            return true;
        }

        mode = AbyssMode.Nether1;
        return false;
    }
}

public enum SlBattleScope
{
    Any = 0,
    Normal = 1,
    Strong = 2,
    MiniBoss = 3,
    Boss = 4,
    Event = 5
}

public enum SlRarityOperator
{
    AtLeast = 0,
    Exact = 1
}

public static class SlConditionTypes
{
    public const string And = "and";
    public const string Or = "or";
    public const string Not = "not";
    public const string EquipmentBag = "equipment_bag";
    public const string Item = "item";
}

public sealed class SlRuleScope
{
    public int? FloorMin { get; set; }
    public int? FloorMax { get; set; }
    public SlBattleScope BattleScope { get; set; } = SlBattleScope.Any;

    public SlRuleScope Clone() => new()
    {
        FloorMin = FloorMin,
        FloorMax = FloorMax,
        BattleScope = BattleScope
    };
}

public sealed class SlConditionNode
{
    public string Type { get; set; } = SlConditionTypes.EquipmentBag;
    public List<SlConditionNode>? Children { get; set; }
    public SlConditionNode? Child { get; set; }

    // Equipment bag leaf fields
    public int Rarity { get; set; } = (int)LootRarity.SSR;
    public SlRarityOperator RarityOp { get; set; } = SlRarityOperator.AtLeast;
    public List<int>? EquipmentTypes { get; set; }
    public int? MinBagRank { get; set; }
    public int? MaxBagRank { get; set; }

    // Item leaf fields
    public List<long>? ContentIds { get; set; }
    public int? ContentType { get; set; }
    public string? Label { get; set; }

    // Shared leaf field
    public int MinCount { get; set; } = 1;

    public SlConditionNode Clone()
    {
        var copy = new SlConditionNode
        {
            Type = Type,
            Child = Child?.Clone(),
            Rarity = Rarity,
            RarityOp = RarityOp,
            EquipmentTypes = EquipmentTypes != null ? new List<int>(EquipmentTypes) : null,
            MinBagRank = MinBagRank,
            MaxBagRank = MaxBagRank,
            ContentIds = ContentIds != null ? new List<long>(ContentIds) : null,
            ContentType = ContentType,
            Label = Label,
            MinCount = MinCount
        };

        if (Children != null)
        {
            copy.Children = new List<SlConditionNode>(Children.Count);
            for (int i = 0; i < Children.Count; i++)
            {
                if (Children[i] != null)
                {
                    copy.Children.Add(Children[i].Clone());
                }
            }
        }

        return copy;
    }
}

public sealed class SlRule
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public SlRuleScope Scope { get; set; } = new();
    public SlConditionNode? Condition { get; set; }

    public SlRule Clone(string? newId = null, string? newName = null) => new()
    {
        Id = newId ?? Id,
        Name = newName ?? Name,
        Enabled = Enabled,
        Scope = (Scope ?? new SlRuleScope()).Clone(),
        Condition = Condition?.Clone()
    };
}

public sealed class AbyssSlRulesDocument
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<SlRule> Nether1 { get; set; } = new();
    public List<SlRule> Nether2 { get; set; } = new();

    public List<SlRule> GetRules(AbyssMode mode) => mode == AbyssMode.Nether2 ? Nether2 : Nether1;

    public void SetRules(AbyssMode mode, List<SlRule> rules)
    {
        List<SlRule> list = rules ?? new List<SlRule>();
        if (mode == AbyssMode.Nether2)
        {
            Nether2 = list;
        }
        else
        {
            Nether1 = list;
        }
    }

    public AbyssSlRulesDocument Clone()
    {
        var copy = new AbyssSlRulesDocument
        {
            SchemaVersion = SchemaVersion,
            UpdatedAtUtc = UpdatedAtUtc,
            Nether1 = new List<SlRule>(Nether1?.Count ?? 0),
            Nether2 = new List<SlRule>(Nether2?.Count ?? 0)
        };

        if (Nether1 != null)
        {
            for (int i = 0; i < Nether1.Count; i++)
            {
                if (Nether1[i] != null)
                {
                    copy.Nether1.Add(Nether1[i].Clone());
                }
            }
        }

        if (Nether2 != null)
        {
            for (int i = 0; i < Nether2.Count; i++)
            {
                if (Nether2[i] != null)
                {
                    copy.Nether2.Add(Nether2[i].Clone());
                }
            }
        }

        return copy;
    }
}

public static class SlJsonOptions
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
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: true));
        return options;
    }
}
