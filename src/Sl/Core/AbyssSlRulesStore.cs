using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public sealed class AbyssSlRulesStore
{
    private readonly object _sync = new();
    private AbyssSlRulesDocument _document = new();

    public string FilePath { get; }

    public AbyssSlRulesStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Rules store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public AbyssSlRulesDocument Load(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            if (!File.Exists(FilePath))
            {
                _document = new AbyssSlRulesDocument
                {
                    SchemaVersion = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };
                return _document.Clone();
            }

            try
            {
                string json = File.ReadAllText(FilePath, LootJsonOptions.Utf8NoBom);
                AbyssSlRulesDocument? loaded = JsonSerializer.Deserialize<AbyssSlRulesDocument>(json, SlJsonOptions.Indented);
                if (loaded == null)
                {
                    logWarning?.Invoke($"[AbyssSL] Deserialized null rules from {FilePath}; starting empty.");
                    _document = new AbyssSlRulesDocument();
                }
                else
                {
                    _document = SlRuleValidator.NormalizeDocument(loaded);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logWarning?.Invoke($"[AbyssSL] Failed to load rules from {FilePath}: {ex.Message}; starting empty.");
                _document = new AbyssSlRulesDocument();
            }

            return _document.Clone();
        }
    }

    public AbyssSlRulesDocument GetSnapshot()
    {
        lock (_sync)
        {
            return _document.Clone();
        }
    }

    public bool ReplaceRules(
        AbyssMode mode,
        IReadOnlyList<SlRule>? rules,
        out List<string> errors,
        Action<string>? logWarning = null)
    {
        errors = new List<string>();
        var rawList = new List<SlRule>(rules?.Count ?? 0);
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

        List<SlRule> normalized = SlRuleValidator.NormalizeRuleList(rawList);
        for (int i = 0; i < normalized.Count; i++)
        {
            List<string> ruleErrors = SlRuleValidator.ValidateRule(normalized[i]);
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
            _document.SetRules(mode, normalized);
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return true;
        }
    }

    public bool AddRule(
        AbyssMode mode,
        SlRule? rule,
        out SlRule? created,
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

        SlRule normalized = SlRuleValidator.NormalizeRule(rule, assignNewIdIfEmpty: true);
        errors = SlRuleValidator.ValidateRule(normalized);
        if (errors.Count > 0)
        {
            return false;
        }

        lock (_sync)
        {
            List<SlRule> list = _document.GetRules(mode);
            while (FindRuleIndex(list, normalized.Id) >= 0)
            {
                normalized.Id = SlRuleValidator.GenerateRuleId();
            }

            list.Add(normalized);
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            created = normalized.Clone();
            return true;
        }
    }

    public bool UpdateRule(
        AbyssMode mode,
        string ruleId,
        SlRule? rule,
        out SlRule? saved,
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

        SlRule normalized = SlRuleValidator.NormalizeRule(rule, assignNewIdIfEmpty: false);
        normalized.Id = ruleId;
        errors = SlRuleValidator.ValidateRule(normalized);
        if (errors.Count > 0)
        {
            return false;
        }

        lock (_sync)
        {
            List<SlRule> list = _document.GetRules(mode);
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                notFound = true;
                errors.Add($"Rule '{ruleId}' not found in {mode.ToKey()}.");
                return false;
            }

            list[idx] = normalized;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            saved = normalized.Clone();
            return true;
        }
    }

    public bool SetRuleEnabled(
        AbyssMode mode,
        string ruleId,
        bool enabled,
        out SlRule? saved,
        Action<string>? logWarning = null)
    {
        saved = null;
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<SlRule> list = _document.GetRules(mode);
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                return false;
            }

            // Strictly toggles Enabled without altering scope or condition.
            list[idx].Enabled = enabled;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            saved = list[idx].Clone();
            return true;
        }
    }

    public bool DeleteRule(AbyssMode mode, string ruleId, Action<string>? logWarning = null)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<SlRule> list = _document.GetRules(mode);
            int idx = FindRuleIndex(list, ruleId);
            if (idx < 0)
            {
                return false;
            }

            list.RemoveAt(idx);
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return true;
        }
    }

    public bool CopyRule(
        AbyssMode sourceMode,
        string ruleId,
        AbyssMode targetMode,
        string? newName,
        out SlRule? copied,
        Action<string>? logWarning = null)
    {
        copied = null;
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_sync)
        {
            List<SlRule> sourceList = _document.GetRules(sourceMode);
            int idx = FindRuleIndex(sourceList, ruleId);
            if (idx < 0)
            {
                return false;
            }

            SlRule original = sourceList[idx];
            List<SlRule> targetList = _document.GetRules(targetMode);

            string resolvedName = !string.IsNullOrWhiteSpace(newName)
                ? newName.Trim()
                : sourceMode == targetMode
                    ? $"{original.Name} (副本)"
                    : original.Name;

            string freshId = SlRuleValidator.GenerateRuleId();
            while (FindRuleIndex(targetList, freshId) >= 0)
            {
                freshId = SlRuleValidator.GenerateRuleId();
            }

            SlRule clone = original.Clone(newId: freshId, newName: resolvedName);
            targetList.Add(clone);
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            copied = clone.Clone();
            return true;
        }
    }

    private static int FindRuleIndex(List<SlRule> list, string ruleId)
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
            logWarning?.Invoke($"[AbyssSL] Failed to save rules to {FilePath}: {ex.Message}");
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
