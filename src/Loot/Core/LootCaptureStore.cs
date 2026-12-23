using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public sealed class LootCaptureStore
{
    private readonly object _sync = new();
    private readonly List<LootCaptureRecord> _recent = new();

    public string FilePath { get; }
    public int MaxHistory { get; }
    public int CompactionSlack { get; }
    public int CompactionThreshold { get; }

    public int RecentCount
    {
        get
        {
            lock (_sync)
            {
                return _recent.Count;
            }
        }
    }

    public int DiskLineCount { get; private set; }
    public long NextCaptureId { get; private set; } = 1;

    public LootCaptureStore(string filePath, int maxHistory = 500, int compactionSlack = 100)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Capture store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
        MaxHistory = Math.Max(1, maxHistory);
        CompactionSlack = Math.Max(1, compactionSlack);
        CompactionThreshold = MaxHistory + CompactionSlack;
    }

    public void Load(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            _recent.Clear();
            DiskLineCount = 0;
            NextCaptureId = 1;

            if (!File.Exists(FilePath))
            {
                return;
            }

            long maxId = 0;
            int corruptCount = 0;
            int physicalLines = 0;

            try
            {
                foreach (string rawLine in File.ReadLines(FilePath, LootJsonOptions.Utf8NoBom))
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                    {
                        continue;
                    }

                    physicalLines++;

                    try
                    {
                        LootCaptureRecord? record = JsonSerializer.Deserialize<LootCaptureRecord>(rawLine, LootJsonOptions.Compact);
                        if (record == null)
                        {
                            corruptCount++;
                            continue;
                        }

                        record.Drops ??= new List<LootDropEntry>();
                        if (record.CaptureId > maxId)
                        {
                            maxId = record.CaptureId;
                        }

                        AddToRecentLocked(record);
                    }
                    catch (JsonException)
                    {
                        corruptCount++;
                    }
                }
            }
            catch (IOException ex)
            {
                logWarning?.Invoke($"[LootCapture] Failed to read {FilePath}: {ex.Message}");
            }

            DiskLineCount = physicalLines;
            NextCaptureId = maxId + 1;

            if (corruptCount > 0)
            {
                logWarning?.Invoke($"[LootCapture] Skipped {corruptCount} corrupted JSONL line(s) in {FilePath}.");
            }

            if (DiskLineCount >= CompactionThreshold)
            {
                CompactLocked(logWarning);
            }
        }
    }

    public void Append(LootCaptureRecord record, Action<string>? logWarning = null)
    {
        if (record == null)
        {
            throw new ArgumentNullException(nameof(record));
        }

        lock (_sync)
        {
            if (record.CaptureId <= 0)
            {
                record.CaptureId = NextCaptureId++;
            }
            else if (record.CaptureId >= NextCaptureId)
            {
                NextCaptureId = record.CaptureId + 1;
            }

            record.Drops ??= new List<LootDropEntry>();
            AddToRecentLocked(record);

            try
            {
                EnsureDirectoryExists();
                string jsonLine = JsonSerializer.Serialize(record, LootJsonOptions.Compact);
                File.AppendAllText(FilePath, jsonLine + "\n", LootJsonOptions.Utf8NoBom);
                DiskLineCount++;

                if (DiskLineCount >= CompactionThreshold)
                {
                    CompactLocked(logWarning);
                }
            }
            catch (IOException ex)
            {
                logWarning?.Invoke($"[LootCapture] Failed to append to {FilePath}: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                logWarning?.Invoke($"[LootCapture] Access denied appending to {FilePath}: {ex.Message}");
            }
        }
    }

    public IReadOnlyList<LootCaptureRecord> GetRecent()
    {
        lock (_sync)
        {
            return _recent.ToArray();
        }
    }

    private void AddToRecentLocked(LootCaptureRecord record)
    {
        _recent.Add(record);
        if (_recent.Count > MaxHistory)
        {
            _recent.RemoveRange(0, _recent.Count - MaxHistory);
        }
    }

    private void CompactLocked(Action<string>? logWarning)
    {
        string tmpPath = FilePath + ".tmp";
        try
        {
            EnsureDirectoryExists();
            var builder = new StringBuilder(_recent.Count * 256);
            for (int i = 0; i < _recent.Count; i++)
            {
                builder.Append(JsonSerializer.Serialize(_recent[i], LootJsonOptions.Compact));
                builder.Append('\n');
            }

            File.WriteAllText(tmpPath, builder.ToString(), LootJsonOptions.Utf8NoBom);
            File.Move(tmpPath, FilePath, overwrite: true);
            DiskLineCount = _recent.Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logWarning?.Invoke($"[LootCapture] Failed to compact {FilePath}: {ex.Message}");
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

    private void EnsureDirectoryExists()
    {
        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
