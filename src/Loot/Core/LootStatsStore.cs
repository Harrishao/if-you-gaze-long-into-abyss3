using System;
using System.IO;
using System.Text.Json;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public sealed class LootStatsStore
{
    public string FilePath { get; }

    public LootStatsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Stats store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public LootStatsDocument Load(Action<string>? logWarning = null)
    {
        if (!File.Exists(FilePath))
        {
            return new LootStatsDocument();
        }

        try
        {
            string json = File.ReadAllText(FilePath, LootJsonOptions.Utf8NoBom);
            LootStatsDocument? doc = JsonSerializer.Deserialize<LootStatsDocument>(json, LootJsonOptions.Indented);
            if (doc == null)
            {
                logWarning?.Invoke($"[LootStats] Deserialized null from {FilePath}; starting fresh.");
                return new LootStatsDocument();
            }

            return doc;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logWarning?.Invoke($"[LootStats] Failed to load {FilePath}: {ex.Message}; starting fresh.");
            return new LootStatsDocument();
        }
    }

    public void Save(LootStatsDocument document, Action<string>? logWarning = null)
    {
        if (document == null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        string tmpPath = FilePath + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(document, LootJsonOptions.Indented);
            File.WriteAllText(tmpPath, json, LootJsonOptions.Utf8NoBom);
            File.Move(tmpPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logWarning?.Invoke($"[LootStats] Failed to save {FilePath}: {ex.Message}");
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
