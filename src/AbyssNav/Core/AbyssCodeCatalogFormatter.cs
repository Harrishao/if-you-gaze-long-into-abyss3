using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public static class AbyssCodeCatalogFormatter
{
    private sealed class TaxonomyCounter
    {
        public int Total;
        public int Nether1;
        public int Nether2;

        public void Add(string modeKey)
        {
            Total++;
            if (string.Equals(modeKey, "nether1", StringComparison.OrdinalIgnoreCase))
            {
                Nether1++;
            }
            else if (string.Equals(modeKey, "nether2", StringComparison.OrdinalIgnoreCase))
            {
                Nether2++;
            }
        }
    }

    public static string FormatMarkdown(AbyssCodeCatalogSnapshot? snapshot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# 深渊代码全量清单（Abyss Code Catalog）");
        sb.AppendLine();

        if (snapshot == null || !snapshot.Available)
        {
            string reason = string.IsNullOrWhiteSpace(snapshot?.Error)
                ? "代码主表尚未就绪或读取失败。"
                : snapshot!.Error!;
            sb.AppendLine($"> 导出不可用：{EscapeCell(reason)}");
            return sb.ToString();
        }

        sb.AppendLine("## 概览");
        sb.AppendLine();
        sb.AppendLine($"- 采集时间（UTC）：`{snapshot.CapturedAtUtc:O}`");
        sb.AppendLine($"- 总代码数：`{snapshot.TotalCodes}`（条目数 `{snapshot.Codes.Count}`）");
        sb.AppendLine($"- Ability 结构化解析命中：`{snapshot.AbilityResolvedCount}` / `{snapshot.Codes.Count}`");
        sb.AppendLine($"- AbilityStoreReady：`{snapshot.AbilityStoreReady}`");
        sb.AppendLine($"- 分类技能数：`{snapshot.CategorySkills.Count}`");
        if (!string.IsNullOrWhiteSpace(snapshot.ExportedJsonPath))
        {
            sb.AppendLine($"- JSON 路径：`{snapshot.ExportedJsonPath}`");
        }
        if (!string.IsNullOrWhiteSpace(snapshot.ExportedMarkdownPath))
        {
            sb.AppendLine($"- Markdown 路径：`{snapshot.ExportedMarkdownPath}`");
        }

        if (snapshot.Nethers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### 深渊定义（`MNethers`）");
            sb.AppendLine();
            sb.AppendLine("| ID | Type | ModeKey | 标题 | 最大携带数 |");
            sb.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (AbyssNetherDefinitionDto n in snapshot.Nethers.OrderBy(x => ModeOrder(x.ModeKey)).ThenBy(x => x.Id))
            {
                sb.Append("| ").Append(n.Id)
                  .Append(" | ").Append(n.Type)
                  .Append(" | ").Append(EscapeCell(n.ModeKey))
                  .Append(" | ").Append(EscapeCell(n.Title))
                  .Append(" | ").Append(n.MaxCodeCount)
                  .AppendLine(" |");
            }
        }

        sb.AppendLine();
        AppendCategorySkills(sb, snapshot.CategorySkills);
        sb.AppendLine();
        AppendTaxonomy(sb, snapshot.Codes);
        sb.AppendLine();
        AppendCodeDetails(sb, snapshot.Codes);

        return sb.ToString();
    }

    private static void AppendCategorySkills(StringBuilder sb, IReadOnlyList<AbyssCodeCategorySkillDto> skills)
    {
        sb.AppendLine("## 第一部分：分类技能（`MNetherCodeCategorySkills`）");
        sb.AppendLine();

        if (skills.Count == 0)
        {
            sb.AppendLine("_暂无分类技能数据。_");
            return;
        }

        var groups = skills
            .GroupBy(s => (ModeKey: NormalizeModeKey(s.ModeKey), s.Category))
            .OrderBy(g => ModeOrder(g.Key.ModeKey))
            .ThenBy(g => g.Key.ModeKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.Category);

        foreach (var group in groups)
        {
            string catLabel = ResolveCategoryLabel(group.Key.Category, group.First().CategoryLabel);
            sb.AppendLine($"### {group.Key.ModeKey} · {catLabel}");
            sb.AppendLine();
            sb.AppendLine("| ID | 颜色 | 触发计数(Counter) | 名称 | EffectType | 参数 | 结构化效果 | 描述 |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");

            foreach (AbyssCodeCategorySkillDto s in group.OrderBy(x => x.Counter).ThenBy(x => x.Id))
            {
                string effectTypeText = FormatEffectType(s.EffectType, s.EffectTypeName);
                string paramText = $"{s.Param1}, {s.Param2}, {s.Param3}";
                string abilityText = s.Ability != null ? FormatAbilityEffectCompact(s.Ability) : "-";

                sb.Append("| ").Append(s.Id)
                  .Append(" | ").Append(EscapeCell(ResolveCategoryLabel(s.Category, s.CategoryLabel)))
                  .Append(" | ").Append(s.Counter)
                  .Append(" | ").Append(EscapeCell(s.Name))
                  .Append(" | ").Append(EscapeCell(effectTypeText))
                  .Append(" | ").Append(EscapeCell(paramText))
                  .Append(" | ").Append(EscapeCell(abilityText))
                  .Append(" | ").Append(EscapeCell(s.Description))
                  .AppendLine(" |");
            }

            sb.AppendLine();
        }
    }

    private static void AppendTaxonomy(StringBuilder sb, IReadOnlyList<AbyssCodeEntryDto> codes)
    {
        sb.AppendLine("## 第二部分：观测到的内置字段维度汇总（Field Taxonomy）");
        sb.AppendLine();

        if (codes.Count == 0)
        {
            sb.AppendLine("_暂无代码条目可供统计。_");
            return;
        }

        var effectTypes = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopeTypes = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopePartyPositions = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopeElements = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopeManaTypes = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopeUnions = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var scopeWeapons = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var situations = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var effectClasses = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);
        var buffTypes = new Dictionary<string, TaxonomyCounter>(StringComparer.Ordinal);

        for (int i = 0; i < codes.Count; i++)
        {
            AbyssCodeEntryDto code = codes[i];
            string modeKey = NormalizeModeKey(code.ModeKey);

            Increment(effectTypes, FormatEffectType(code.EffectType, code.EffectTypeName), modeKey);

            AbyssCodeAbilityDetailDto? ab = code.Ability;
            if (ab == null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(ab.ScopeType))
            {
                Increment(scopeTypes, ab.ScopeType, modeKey);
            }

            CollectScopeDims(ab.PlayerScope, "Player", modeKey, scopePartyPositions, scopeElements, scopeManaTypes, scopeUnions, scopeWeapons);
            CollectScopeDims(ab.EnemyScope, "Enemy", modeKey, scopePartyPositions, scopeElements, scopeManaTypes, scopeUnions, scopeWeapons);

            if (ab.Situations != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int s = 0; s < ab.Situations.Count; s++)
                {
                    string name = ab.Situations[s]?.TypeName ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
                    {
                        Increment(situations, name, modeKey);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(ab.EffectClass))
            {
                Increment(effectClasses, ab.EffectClass, modeKey);
            }

            if (ab.Buffs != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int b = 0; b < ab.Buffs.Count; b++)
                {
                    AbyssCodeBuffParamDto buff = ab.Buffs[b];
                    if (buff == null)
                    {
                        continue;
                    }

                    string label = string.IsNullOrWhiteSpace(buff.BuffTypeName)
                        ? $"Unknown({buff.BuffTypeValue})"
                        : $"{buff.BuffTypeName} ({buff.BuffTypeValue})";
                    if (seen.Add(label))
                    {
                        Increment(buffTypes, label, modeKey);
                    }
                }
            }
        }

        AppendTaxonomyTable(sb, "EffectType（主表）", effectTypes);
        AppendTaxonomyTable(sb, "ScopeType（作用范围类型）", scopeTypes);
        AppendTaxonomyTable(sb, "Scope - 站位（PartyPosition）", scopePartyPositions);
        AppendTaxonomyTable(sb, "Scope - 属性（Element）", scopeElements);
        AppendTaxonomyTable(sb, "Scope - 纹章类型（ManaType）", scopeManaTypes);
        AppendTaxonomyTable(sb, "Scope - 阵营（Union）", scopeUnions);
        AppendTaxonomyTable(sb, "Scope - 武器（Weapon）", scopeWeapons);
        AppendTaxonomyTable(sb, "Situation（触发条件类型）", situations);
        AppendTaxonomyTable(sb, "EffectClass（能力效果类）", effectClasses);
        AppendTaxonomyTable(sb, "BuffType（增益/减益类型）", buffTypes);
    }

    private static void CollectScopeDims(
        AbyssCodeScopeFilterDto? scope,
        string side,
        string modeKey,
        Dictionary<string, TaxonomyCounter> partyPositions,
        Dictionary<string, TaxonomyCounter> elements,
        Dictionary<string, TaxonomyCounter> manaTypes,
        Dictionary<string, TaxonomyCounter> unions,
        Dictionary<string, TaxonomyCounter> weapons)
    {
        if (scope == null)
        {
            return;
        }

        AddScopeList(partyPositions, side, scope.PartyPositions, modeKey);
        AddScopeList(elements, side, scope.Elements, modeKey);
        AddScopeList(manaTypes, side, scope.ManaTypes, modeKey);
        AddScopeList(unions, side, scope.Unions, modeKey);
        AddScopeList(weapons, side, scope.Weapons, modeKey);
    }

    private static void AddScopeList(
        Dictionary<string, TaxonomyCounter> map,
        string side,
        List<string>? values,
        string modeKey)
    {
        if (values == null || values.Count == 0)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < values.Count; i++)
        {
            string v = values[i];
            if (!string.IsNullOrWhiteSpace(v))
            {
                string key = $"{side}:{v}";
                if (seen.Add(key))
                {
                    Increment(map, key, modeKey);
                }
            }
        }
    }

    private static void AppendTaxonomyTable(StringBuilder sb, string title, Dictionary<string, TaxonomyCounter> counts)
    {
        sb.AppendLine($"### {title}");
        sb.AppendLine();

        if (counts.Count == 0)
        {
            sb.AppendLine("_无记录。_");
            sb.AppendLine();
            return;
        }

        sb.AppendLine("| 取值 | 总计 | Nether1 | Nether2 |");
        sb.AppendLine("| --- | --- | --- | --- |");

        foreach (var kv in counts.OrderByDescending(x => x.Value.Total).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("| ").Append(EscapeCell(kv.Key))
              .Append(" | ").Append(kv.Value.Total)
              .Append(" | ").Append(kv.Value.Nether1)
              .Append(" | ").Append(kv.Value.Nether2)
              .AppendLine(" |");
        }

        sb.AppendLine();
    }

    private static void AppendCodeDetails(StringBuilder sb, IReadOnlyList<AbyssCodeEntryDto> codes)
    {
        sb.AppendLine("## 第三部分：全量深渊代码明细表");
        sb.AppendLine();

        if (codes.Count == 0)
        {
            sb.AppendLine("_无代码条目。_");
            return;
        }

        var groups = codes
            .GroupBy(c => (ModeKey: NormalizeModeKey(c.ModeKey), c.Category))
            .OrderBy(g => ModeOrder(g.Key.ModeKey))
            .ThenBy(g => g.Key.ModeKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.Category);

        foreach (var group in groups)
        {
            string catLabel = ResolveCategoryLabel(group.Key.Category, group.First().CategoryLabel);
            sb.AppendLine($"### {group.Key.ModeKey} · {catLabel}（{group.Count()} 项）");
            sb.AppendLine();
            sb.AppendLine("| ID | 稀有度 | 类型 | 名称 | Power | MaxLv | EffectType(Param1..3) | Scope(对象) | Situations(条件) | Effect & Buffs(结构化) | 原始描述 |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");

            foreach (AbyssCodeEntryDto c in group.OrderBy(x => x.Id))
            {
                string rarity = !string.IsNullOrWhiteSpace(c.RarityLabel) ? c.RarityLabel : c.Rarity.ToString();
                string codeType = !string.IsNullOrWhiteSpace(c.CodeTypeName) ? c.CodeTypeName : c.CodeType.ToString();
                string effectTypeText = $"{FormatEffectType(c.EffectType, c.EffectTypeName)} ({c.Param1}, {c.Param2}, {c.Param3})";
                string scopeText = c.Ability != null ? FormatScope(c.Ability) : "-";
                string situationText = c.Ability != null ? FormatSituations(c.Ability.Situations) : "-";
                string effectText = c.Ability != null ? FormatAbilityEffectCompact(c.Ability) : "-";

                string maxLvText = c.RuntimeMaxLevel.HasValue && c.RuntimeMaxLevel.Value != c.MaxLevel
                    ? $"{c.MaxLevel} (rt:{c.RuntimeMaxLevel.Value})"
                    : c.MaxLevel.ToString();

                sb.Append("| ").Append(c.Id)
                  .Append(" | ").Append(EscapeCell(rarity))
                  .Append(" | ").Append(EscapeCell(codeType))
                  .Append(" | ").Append(EscapeCell(c.Name))
                  .Append(" | ").Append(c.Power)
                  .Append(" | ").Append(maxLvText)
                  .Append(" | ").Append(EscapeCell(effectTypeText))
                  .Append(" | ").Append(EscapeCell(scopeText))
                  .Append(" | ").Append(EscapeCell(situationText))
                  .Append(" | ").Append(EscapeCell(effectText))
                  .Append(" | ").Append(EscapeCell(c.Description))
                  .AppendLine(" |");
            }

            sb.AppendLine();
        }
    }

    private static string FormatScope(AbyssCodeAbilityDetailDto ab)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(ab.ScopeType))
        {
            parts.Add(ab.ScopeType);
        }

        if (ab.PlayerScope != null)
        {
            string p = FormatScopeFilter(ab.PlayerScope);
            parts.Add(string.IsNullOrEmpty(p) ? "Player:All" : $"Player:{p}");
        }

        if (ab.EnemyScope != null)
        {
            string e = FormatScopeFilter(ab.EnemyScope);
            parts.Add(string.IsNullOrEmpty(e) ? "Enemy:All" : $"Enemy:{e}");
        }

        if (!string.IsNullOrWhiteSpace(ab.TargetType))
        {
            parts.Add($"Target={ab.TargetType}");
        }

        return parts.Count > 0 ? string.Join("; ", parts) : "-";
    }

    private static string FormatScopeFilter(AbyssCodeScopeFilterDto scope)
    {
        if (!string.IsNullOrWhiteSpace(scope.RawSummary))
        {
            return scope.RawSummary;
        }

        var items = new List<string>();
        if (scope.IgnoreDeadUnit) items.Add("IgnoreDead");
        if (scope.PartyPositions.Count > 0) items.Add($"Pos={string.Join("/", scope.PartyPositions)}");
        if (scope.Elements.Count > 0) items.Add($"Elem={string.Join("/", scope.Elements)}");
        if (scope.ManaTypes.Count > 0) items.Add($"Mana={string.Join("/", scope.ManaTypes)}");
        if (scope.Unions.Count > 0) items.Add($"Union={string.Join("/", scope.Unions)}");
        if (scope.JobGroups.Count > 0) items.Add($"Job={string.Join("/", scope.JobGroups)}");
        if (scope.JobSpecies.Count > 0) items.Add($"Species={string.Join("/", scope.JobSpecies)}");
        if (scope.Weapons.Count > 0) items.Add($"Weapon={string.Join("/", scope.Weapons)}");
        return string.Join(", ", items);
    }

    private static string FormatSituations(IReadOnlyList<AbyssCodeSituationDto>? situations)
    {
        if (situations == null || situations.Count == 0)
        {
            return "-";
        }

        var parts = new List<string>(situations.Count);
        for (int i = 0; i < situations.Count; i++)
        {
            AbyssCodeSituationDto s = situations[i];
            if (s == null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(s.Summary))
            {
                parts.Add(s.Summary);
                continue;
            }

            var detail = new List<string>();
            if (s.Percent.HasValue) detail.Add($"{s.Percent}%");
            if (s.Threshold.HasValue) detail.Add($"th={s.Threshold}");
            if (s.DurationMs.HasValue) detail.Add($"{s.DurationMs}ms");
            if (s.Count.HasValue) detail.Add($"cnt={s.Count}");
            if (s.ProbabilityPerMille.HasValue && s.ProbabilityPerMille.Value != 1000)
            {
                detail.Add($"p={s.ProbabilityPerMille}‰");
            }
            if (s.SpecifyBuffType == true)
            {
                string buffLabel = !string.IsNullOrWhiteSpace(s.BuffTypeName)
                    ? s.BuffTypeName
                    : (s.BuffTypeValue.HasValue ? s.BuffTypeValue.Value.ToString() : "?");
                detail.Add($"buff={buffLabel}");
            }
            else if (s.SpecifyBuffType == false)
            {
                detail.Add("buff=any");
            }
            if (s.StackCount.HasValue && s.StackCount.Value > 0)
            {
                detail.Add($"stack={s.StackCount.Value}");
            }

            parts.Add(detail.Count > 0 ? $"{s.TypeName}({string.Join(", ", detail)})" : s.TypeName);
        }

        return parts.Count > 0 ? string.Join("; ", parts) : "-";
    }

    private static string FormatAbilityEffectCompact(AbyssCodeAbilityDetailDto ab)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(ab.EffectClass))
        {
            parts.Add(ab.EffectClass);
        }

        if (!string.IsNullOrWhiteSpace(ab.ExtraDetail))
        {
            parts.Add(ab.ExtraDetail);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(ab.LinkedBuffTypeName) || ab.LinkedBuffTypeValue.HasValue)
            {
                string linked = !string.IsNullOrWhiteSpace(ab.LinkedBuffTypeName)
                    ? ab.LinkedBuffTypeName
                    : ab.LinkedBuffTypeValue!.Value.ToString();
                parts.Add($"linkedBuff={linked}");
            }
            if (ab.ManaEnergy.HasValue)
            {
                parts.Add($"energy={ab.ManaEnergy.Value:0.##}");
            }
            if (ab.SkillChargePermille.HasValue)
            {
                parts.Add($"charge={ab.SkillChargePermille.Value}‰");
            }
            if (ab.CrestGrantCount.HasValue && (ab.Buffs == null || ab.Buffs.Count == 0))
            {
                parts.Add($"crestStack={ab.CrestGrantCount.Value}");
            }
        }

        if (ab.Buffs != null && ab.Buffs.Count > 0)
        {
            var buffParts = new List<string>(ab.Buffs.Count);
            for (int i = 0; i < ab.Buffs.Count; i++)
            {
                AbyssCodeBuffParamDto b = ab.Buffs[i];
                if (b == null)
                {
                    continue;
                }

                string name = !string.IsNullOrWhiteSpace(b.BuffTypeName)
                    ? b.BuffTypeName
                    : $"Buff({b.BuffTypeValue})";

                var nums = new List<string>();
                if (b.RatePerMille.HasValue) nums.Add($"rate={b.RatePerMille}‰");
                if (b.FixedPermille.HasValue) nums.Add($"fix={b.FixedPermille}‰");
                if (b.FixedValue.HasValue) nums.Add($"val={b.FixedValue}");
                if (b.AbnormalPermille.HasValue) nums.Add($"abn={b.AbnormalPermille}‰");
                if (b.GrantStackCount.HasValue) nums.Add($"stack={b.GrantStackCount.Value}");
                if (!string.IsNullOrWhiteSpace(b.RangeSummary)) nums.Add($"range=[{b.RangeSummary}]");
                if (!string.IsNullOrWhiteSpace(b.TargetFilterSummary)) nums.Add($"filter={b.TargetFilterSummary}");

                buffParts.Add(nums.Count > 0 ? $"{name}({string.Join(", ", nums)})" : name);
            }
            if (buffParts.Count > 0)
            {
                parts.Add(string.Join(", ", buffParts));
            }
        }

        if (ab.EffectTags != null && ab.EffectTags.Count > 0)
        {
            parts.Add($"tags=[{string.Join(",", ab.EffectTags)}]");
        }

        return parts.Count > 0 ? string.Join(" | ", parts) : "-";
    }

    private static string FormatEffectType(int value, string? name) =>
        string.IsNullOrWhiteSpace(name) ? $"Unknown({value})" : $"{name}({value})";

    private static string ResolveCategoryLabel(int category, string? provided)
    {
        if (!string.IsNullOrWhiteSpace(provided))
        {
            return provided;
        }

        return category switch
        {
            1 => "红/Technique",
            2 => "黄/Strength",
            3 => "蓝/ErosionResistance",
            4 => "紫/ErosionEnhancement",
            _ => $"Category({category})"
        };
    }

    private static string NormalizeModeKey(string? modeKey) =>
        string.IsNullOrWhiteSpace(modeKey) ? "unknown" : modeKey.Trim();

    private static int ModeOrder(string? modeKey)
    {
        if (string.Equals(modeKey, "nether1", StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.Equals(modeKey, "nether2", StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }

    private static void Increment(Dictionary<string, TaxonomyCounter> map, string key, string modeKey)
    {
        if (!map.TryGetValue(key, out TaxonomyCounter? counter))
        {
            counter = new TaxonomyCounter();
            map[key] = counter;
        }

        counter.Add(modeKey);
    }

    private static string EscapeCell(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        return raw
            .Replace("\r\n", " ")
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Replace("|", "\\|")
            .Trim();
    }
}
