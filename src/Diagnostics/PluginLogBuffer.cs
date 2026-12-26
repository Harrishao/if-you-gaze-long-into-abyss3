using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public enum PluginLogLevel
{
    Info = 1,
    Warn = 2,
    Error = 3
}

public static class PluginLogLevelExtensions
{
    public static string ToKey(this PluginLogLevel level) => level switch
    {
        PluginLogLevel.Info => "info",
        PluginLogLevel.Warn => "warn",
        PluginLogLevel.Error => "error",
        _ => "info"
    };

    public static bool TryParseLevelToken(string? raw, out PluginLogLevel level)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            level = PluginLogLevel.Info;
            return false;
        }

        string token = raw.Trim();
        if (string.Equals(token, "info", StringComparison.OrdinalIgnoreCase))
        {
            level = PluginLogLevel.Info;
            return true;
        }

        if (string.Equals(token, "warn", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(token, "warning", StringComparison.OrdinalIgnoreCase))
        {
            level = PluginLogLevel.Warn;
            return true;
        }

        if (string.Equals(token, "error", StringComparison.OrdinalIgnoreCase))
        {
            level = PluginLogLevel.Error;
            return true;
        }

        level = PluginLogLevel.Info;
        return false;
    }

    public static bool TryParseLevels(string? raw, out HashSet<PluginLogLevel>? levels)
    {
        if (string.IsNullOrWhiteSpace(raw) ||
            string.Equals(raw.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            levels = null;
            return true;
        }

        string[] parts = raw.Split(',', StringSplitOptions.None);
        var parsed = new HashSet<PluginLogLevel>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (!TryParseLevelToken(parts[i], out PluginLogLevel level))
            {
                levels = null;
                return false;
            }

            parsed.Add(level);
        }

        levels = parsed;
        return true;
    }
}

public sealed class PluginLogEntry
{
    public long Id { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public string Level { get; set; } = "info";
    public string Message { get; set; } = string.Empty;

    public PluginLogEntry Clone() => new()
    {
        Id = Id,
        TimestampUtc = TimestampUtc,
        Level = Level,
        Message = Message
    };
}

public sealed class PluginLogQueryResult
{
    public int Count { get; set; }
    public int TotalBuffered { get; set; }
    public int Capacity { get; set; }
    public long LatestId { get; set; }
    public List<PluginLogEntry> Items { get; set; } = new();
}

public sealed class PluginLogBuffer
{
    public const int DefaultCapacity = 1000;
    public const int DefaultQueryLimit = 200;
    public const int MaxQueryLimit = 1000;

    private readonly object _gate = new();
    private readonly List<PluginLogEntry> _entries = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private long _nextId;

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public long LatestId
    {
        get
        {
            lock (_gate)
            {
                return _nextId;
            }
        }
    }

    public PluginLogBuffer(int capacity = DefaultCapacity, Func<DateTimeOffset>? utcNow = null)
    {
        Capacity = capacity < 1 ? 1 : capacity;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public PluginLogEntry? Append(PluginLogLevel level, string? message, DateTimeOffset? timestampUtc = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        string cleaned = message.TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return null;
        }

        var entry = new PluginLogEntry
        {
            TimestampUtc = timestampUtc ?? _utcNow(),
            Level = level.ToKey(),
            Message = cleaned
        };

        lock (_gate)
        {
            entry.Id = ++_nextId;
            _entries.Add(entry);
            while (_entries.Count > Capacity)
            {
                _entries.RemoveAt(0);
            }

            return entry.Clone();
        }
    }

    public PluginLogQueryResult Query(
        IReadOnlyCollection<PluginLogLevel>? levels = null,
        long? afterId = null,
        string? search = null,
        int limit = DefaultQueryLimit)
    {
        int clampedLimit = Math.Clamp(limit, 1, MaxQueryLimit);
        HashSet<string>? levelKeys = null;
        if (levels != null && levels.Count > 0)
        {
            levelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PluginLogLevel lvl in levels)
            {
                levelKeys.Add(lvl.ToKey());
            }
        }

        bool hasSearch = !string.IsNullOrWhiteSpace(search);
        string needle = hasSearch ? search!.Trim() : string.Empty;

        lock (_gate)
        {
            var items = new List<PluginLogEntry>();

            if (afterId.HasValue)
            {
                long cursor = afterId.Value;
                for (int i = 0; i < _entries.Count && items.Count < clampedLimit; i++)
                {
                    PluginLogEntry entry = _entries[i];
                    if (entry.Id > cursor && Matches(entry, levelKeys, hasSearch, needle))
                    {
                        items.Add(entry.Clone());
                    }
                }
            }
            else
            {
                for (int i = _entries.Count - 1; i >= 0 && items.Count < clampedLimit; i--)
                {
                    PluginLogEntry entry = _entries[i];
                    if (Matches(entry, levelKeys, hasSearch, needle))
                    {
                        items.Add(entry.Clone());
                    }
                }

                items.Reverse();
            }

            return new PluginLogQueryResult
            {
                Count = items.Count,
                TotalBuffered = _entries.Count,
                Capacity = Capacity,
                LatestId = _nextId,
                Items = items
            };
        }
    }

    public PluginLogQueryResult Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            return new PluginLogQueryResult
            {
                Count = 0,
                TotalBuffered = 0,
                Capacity = Capacity,
                LatestId = _nextId,
                Items = new List<PluginLogEntry>()
            };
        }
    }

    private static bool Matches(
        PluginLogEntry entry,
        HashSet<string>? levelKeys,
        bool hasSearch,
        string needle)
    {
        if (levelKeys != null && !levelKeys.Contains(entry.Level))
        {
            return false;
        }

        if (hasSearch && entry.Message.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        return true;
    }
}
