using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public sealed class GeneralSlRulesStore
{
    public const string DefaultLegacyRuleName = "默认放行条件";

    private readonly object _sync = new();
    private GeneralSlRulesDocument _document = new();

    public string FilePath { get; }
    public string? LegacyConditionFilePath { get; }

    public GeneralSlRulesStore(string filePath, string? legacyConditionFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Rules store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
        LegacyConditionFilePath = string.IsNullOrWhiteSpace(legacyConditionFilePath) ? null : legacyConditionFilePath;
    }

    public GeneralSlRulesDocument Load(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            if (File.Exists(FilePath))
            {
                try
                {
                    string json = File.ReadAllText(FilePath, LootJsonOptions.Utf8NoBom);
                    GeneralSlRulesDocument? loaded = JsonSerializer.Deserialize<GeneralSlRulesDocument>(json, SlJsonOptions.Indented);
                    if (loaded == null)
                    {
                        logWarning?.Invoke($"[GeneralSL] Deserialized null rules from {FilePath}; starting empty.");
                        _document = CreateEmptyDocument();
                    }
                    else
                    {
                        _document = SlRuleValidator.NormalizeGeneralDocument(loaded);
                    }
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    logWarning?.Invoke($"[GeneralSL] Failed to load rules from {FilePath}: {ex.Message}; starting empty.");
                    _document = CreateEmptyDocument();
                }

                return _document.Clone();
            }

            if (LegacyConditionFilePath != null && File.Exists(LegacyConditionFilePath))
            {
                TryMigrateFromLegacy(LegacyConditionFilePath, logWarning);
                return _document.Clone();
            }

            _document = CreateEmptyDocument();
            return _document.Clone();
        }
    }

    public GeneralSlRulesDocument GetSnapshot()
    {
        lock (_sync)
        {
            return _document.Clone();
        }
    }

    public bool ReplaceRules(
        IReadOnlyList<GeneralSlRule>? rules,
        out List<string> errors,
        Action<string>? logWarning = null)
    {
        errors = new List<string>();
        var rawList = new List<GeneralSlRule>(rules?.Count ?? 0);
        if (rules != null)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i] != null)
                {
                    rawList.Add(rules[i]);
                }
            }
        }

        List<GeneralSlRule> normalized = SlRuleValidator.NormalizeGeneralRuleList(rawList);
        for (int i = 0; i < normalized.Count; i++)
        {
            List<string> ruleErrors = SlRuleValidator.ValidateGeneralRule(normalized[i]);
            for (int j = 0; j < ruleErrors.Count; j++)
            {
                errors.Add($"rules[{i}] ({normalized[i].Name}): {ruleErrors[j]}");
            }
        }

        if (errors.Count > 0)
        {
            return false;
        }

        lock (_sync)
        {
            _document.SchemaVersion = 2;
            _document.Rules = normalized;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return true;
        }
    }

    public bool AddRule(
        GeneralSlRule? rule,
        out GeneralSlRule? created,
        out List<string> errors,
        Action<string>? logWarning = null)
    {
        created = null;
        errors = new List<string>();
        if (rule == null)
        {
            errors.Add("Rule must not be null.");
            return false;
        }

        GeneralSlRule normalized = SlRuleValidator.NormalizeGeneralRule(rule, assignNewIdIfEmpty: true);
        errors = SlRuleValidator.ValidateGeneralRule(normalized);
        if (errors.Count > 0)
        {
            return false;
        }

        lock (_sync)
        {
            List<GeneralSlRule> list = _document.Rules;
            while (FindRuleIndex(list, normalized.Id) >= 0)
            {
                normalized.Id = SlRuleValidator.GenerateRuleId();
            }

            list.Add(normalized);
            _document.SchemaVersion = 2;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            created = normalized.Clone();
            return true;
        }
    }

    public bool UpdateRule(
        string ruleId,
        GeneralSlRule? rule,
        out GeneralSlRule? saved,
        out List<string> errors,
        out bool notFound,
        Action<string>? logWarning = null)
    {
        saved = null;
        notFound = false;
        errors = new List<string>();

        if (string.IsNullOrWhiteSpace(ruleId))
        {
            errors.Add("Rule ID must not be empty.");
            return false;
        }

        if (rule == null)
        {
            errors.Add("Rule must not be null.");
            return false;
        }

        GeneralSlRule normalized = SlRuleValidator.NormalizeGeneralRule(rule, assignNewIdIfEmpty: false);
        normalized.Id = ruleId;
        errors = SlRuleValidator.ValidateGeneralRule(normalized);
        if (errors.Count > 0)
        {
            return false;
        }

        lock (_sync)
        {
            List<GeneralSlRule> list = _document.Rules;
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                notFound = true;
                errors.Add($"Rule '{ruleId}' not found.");
                return false;
            }

            list[idx] = normalized;
            _document.SchemaVersion = 2;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            saved = normalized.Clone();
            return true;
        }
    }

    public bool SetRuleEnabled(
        string ruleId,
        bool enabled,
        out GeneralSlRule? saved,
        Action<string>? logWarning = null)
    {
        saved = null;
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<GeneralSlRule> list = _document.Rules;
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                return false;
            }

            list[idx].Enabled = enabled;
            _document.SchemaVersion = 2;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            saved = list[idx].Clone();
            return true;
        }
    }

    public bool DeleteRule(string ruleId, Action<string>? logWarning = null)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<GeneralSlRule> list = _document.Rules;
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                return false;
            }

            list.RemoveAt(idx);
            _document.SchemaVersion = 2;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return true;
        }
    }

    public bool CopyRule(
        string ruleId,
        string? newName,
        out GeneralSlRule? copied,
        Action<string>? logWarning = null)
    {
        copied = null;
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<GeneralSlRule> list = _document.Rules;
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                return false;
            }

            GeneralSlRule original = list[idx];
            string resolvedName = !string.IsNullOrWhiteSpace(newName)
                ? newName.Trim()
                : $"{original.Name} (副本)";

            string freshId = SlRuleValidator.GenerateRuleId();
            while (FindRuleIndex(list, freshId) >= 0)
            {
                freshId = SlRuleValidator.GenerateRuleId();
            }

            GeneralSlRule clone = original.Clone(newId: freshId, newName: resolvedName);
            list.Add(clone);
            _document.SchemaVersion = 2;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            copied = clone.Clone();
            return true;
        }
    }

    public GeneralSlConditionDocument GetLegacyConditionSnapshot()
    {
        lock (_sync)
        {
            var enabledConditions = new List<SlConditionNode>();
            for (int i = 0; i < _document.Rules.Count; i++)
            {
                GeneralSlRule? rule = _document.Rules[i];
                if (rule != null && rule.Enabled && rule.Condition != null)
                {
                    enabledConditions.Add(rule.Condition.Clone());
                }
            }

            SlConditionNode? projected = enabledConditions.Count switch
            {
                0 => null,
                1 => enabledConditions[0],
                _ => new SlConditionNode
                {
                    Type = SlConditionTypes.Or,
                    Children = enabledConditions
                }
            };

            return new GeneralSlConditionDocument
            {
                SchemaVersion = 1,
                UpdatedAtUtc = _document.UpdatedAtUtc,
                Condition = projected
            };
        }
    }

    public bool SaveLegacyCondition(
        SlConditionNode? condition,
        out GeneralSlConditionDocument? saved,
        out List<string> errors,
        Action<string>? logWarning = null)
    {
        saved = null;
        errors = new List<string>();

        SlConditionNode? normalized = null;
        if (condition != null)
        {
            normalized = SlRuleValidator.NormalizeNode(condition);
            SlRuleValidator.ValidateCondition(normalized, errors, depth: 0);
            if (errors.Count > 0)
            {
                return false;
            }
        }

        lock (_sync)
        {
            _document.SchemaVersion = 2;
            _document.Rules = normalized == null
                ? new List<GeneralSlRule>()
                : new List<GeneralSlRule>
                {
                    new()
                    {
                        Id = SlRuleValidator.GenerateRuleId(),
                        Name = DefaultLegacyRuleName,
                        Enabled = true,
                        Condition = normalized
                    }
                };
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);

            saved = new GeneralSlConditionDocument
            {
                SchemaVersion = 1,
                UpdatedAtUtc = _document.UpdatedAtUtc,
                Condition = normalized?.Clone()
            };
            return true;
        }
    }

    public GeneralSlConditionDocument ClearLegacyCondition(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            _document.SchemaVersion = 2;
            _document.Rules = new List<GeneralSlRule>();
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return new GeneralSlConditionDocument
            {
                SchemaVersion = 1,
                UpdatedAtUtc = _document.UpdatedAtUtc,
                Condition = null
            };
        }
    }

    private void TryMigrateFromLegacy(string legacyPath, Action<string>? logWarning)
    {
        try
        {
            string json = File.ReadAllText(legacyPath, LootJsonOptions.Utf8NoBom);
            GeneralSlConditionDocument? legacy = JsonSerializer.Deserialize<GeneralSlConditionDocument>(json, SlJsonOptions.Indented);
            if (legacy?.Condition == null)
            {
                _document = CreateEmptyDocument();
                return;
            }

            SlConditionNode normalized = SlRuleValidator.NormalizeNode(legacy.Condition);
            var errors = new List<string>();
            SlRuleValidator.ValidateCondition(normalized, errors, depth: 0);
            if (errors.Count > 0)
            {
                logWarning?.Invoke($"[GeneralSL] Legacy condition in {legacyPath} is invalid ({errors[0]}); starting empty.");
                _document = CreateEmptyDocument();
                return;
            }

            _document = new GeneralSlRulesDocument
            {
                SchemaVersion = 2,
                UpdatedAtUtc = legacy.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : legacy.UpdatedAtUtc,
                Rules = new List<GeneralSlRule>
                {
                    new()
                    {
                        Id = SlRuleValidator.GenerateRuleId(),
                        Name = DefaultLegacyRuleName,
                        Enabled = true,
                        Condition = normalized
                    }
                }
            };
            SaveLocked(logWarning);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logWarning?.Invoke($"[GeneralSL] Failed to migrate legacy condition from {legacyPath}: {ex.Message}; starting empty.");
            _document = CreateEmptyDocument();
        }
    }

    private static GeneralSlRulesDocument CreateEmptyDocument() => new()
    {
        SchemaVersion = 2,
        UpdatedAtUtc = DateTimeOffset.UtcNow,
        Rules = new List<GeneralSlRule>()
    };

    private static int FindRuleIndex(List<GeneralSlRule> list, string ruleId)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, ruleId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void SaveLocked(Action<string>? logWarning)
    {
        string tmpPath = FilePath + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(_document, SlJsonOptions.Indented);
            File.WriteAllText(tmpPath, json, LootJsonOptions.Utf8NoBom);
            File.Move(tmpPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logWarning?.Invoke($"[GeneralSL] Failed to save rules to {FilePath}: {ex.Message}");
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
                // Ignore cleanup errors during warning path.
            }
        }
    }
}
