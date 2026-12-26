using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public sealed class GeneralSlConditionStore
{
    private readonly object _sync = new();
    private GeneralSlConditionDocument _document = new();

    public string FilePath { get; }

    public GeneralSlConditionStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Condition store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public GeneralSlConditionDocument Load(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            if (!File.Exists(FilePath))
            {
                _document = new GeneralSlConditionDocument
                {
                    SchemaVersion = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Condition = null
                };
                return _document.Clone();
            }

            try
            {
                string json = File.ReadAllText(FilePath, LootJsonOptions.Utf8NoBom);
                GeneralSlConditionDocument? loaded = JsonSerializer.Deserialize<GeneralSlConditionDocument>(json, SlJsonOptions.Indented);
                if (loaded == null)
                {
                    logWarning?.Invoke($"[GeneralSL] Deserialized null condition from {FilePath}; starting empty.");
                    _document = new GeneralSlConditionDocument();
                }
                else
                {
                    _document = new GeneralSlConditionDocument
                    {
                        SchemaVersion = loaded.SchemaVersion <= 0 ? 1 : loaded.SchemaVersion,
                        UpdatedAtUtc = loaded.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : loaded.UpdatedAtUtc,
                        Condition = loaded.Condition != null ? SlRuleValidator.NormalizeNode(loaded.Condition) : null
                    };
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logWarning?.Invoke($"[GeneralSL] Failed to load condition from {FilePath}: {ex.Message}; starting empty.");
                _document = new GeneralSlConditionDocument();
            }

            return _document.Clone();
        }
    }

    public GeneralSlConditionDocument GetSnapshot()
    {
        lock (_sync)
        {
            return _document.Clone();
        }
    }

    public bool SaveCondition(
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
            _document.SchemaVersion = _document.SchemaVersion <= 0 ? 1 : _document.SchemaVersion;
            _document.Condition = normalized;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            saved = _document.Clone();
            return true;
        }
    }

    public GeneralSlConditionDocument ClearCondition(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            _document.SchemaVersion = _document.SchemaVersion <= 0 ? 1 : _document.SchemaVersion;
            _document.Condition = null;
            _document.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveLocked(logWarning);
            return _document.Clone();
        }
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
            logWarning?.Invoke($"[GeneralSL] Failed to save condition to {FilePath}: {ex.Message}");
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
