using System;
using System.Collections.Generic;

namespace IfYouGazeLongIntoAbyss3.Automation.Core;

public sealed class AutomationActivityEntry
{
    public long Id { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public string Kind { get; set; } = "status";
    public string? Flow { get; set; }
    public string? Task { get; set; }
    public string Message { get; set; } = string.Empty;

    public AutomationActivityEntry Clone() => new()
    {
        Id = Id,
        TimestampUtc = TimestampUtc,
        Kind = Kind,
        Flow = Flow,
        Task = Task,
        Message = Message
    };
}

public sealed class AutomationActivityLog
{
    public const int DefaultCapacity = 100;

    private readonly object _gate = new();
    private readonly List<AutomationActivityEntry> _entries = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private long _nextId;

    public int Capacity { get; }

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

    public AutomationActivityLog(int capacity = DefaultCapacity, Func<DateTimeOffset>? utcNow = null)
    {
        Capacity = capacity < 1 ? 1 : capacity;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public AutomationActivityEntry? Append(
        string kind,
        string? message,
        TaskFlowKind? flow = null,
        TaskKind? task = null,
        bool deduplicateConsecutive = true)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        string normalizedKind = string.IsNullOrWhiteSpace(kind) ? "status" : kind.Trim();
        string trimmedMessage = message.Trim();
        string? flowName = flow?.ToString();
        string? taskName = task?.ToString();

        lock (_gate)
        {
            if (deduplicateConsecutive && _entries.Count > 0)
            {
                AutomationActivityEntry tail = _entries[_entries.Count - 1];
                if (string.Equals(tail.Kind, normalizedKind, StringComparison.Ordinal) &&
                    string.Equals(tail.Flow, flowName, StringComparison.Ordinal) &&
                    string.Equals(tail.Task, taskName, StringComparison.Ordinal) &&
                    string.Equals(tail.Message, trimmedMessage, StringComparison.Ordinal))
                {
                    return null;
                }
            }

            var entry = new AutomationActivityEntry
            {
                Id = ++_nextId,
                TimestampUtc = _utcNow(),
                Kind = normalizedKind,
                Flow = flowName,
                Task = taskName,
                Message = trimmedMessage
            };

            _entries.Add(entry);
            while (_entries.Count > Capacity)
            {
                _entries.RemoveAt(0);
            }

            return entry.Clone();
        }
    }

    public List<AutomationActivityEntry> GetRecent(int limit = 50, long? afterId = null)
    {
        int clampedLimit = Math.Clamp(limit, 1, Capacity);

        lock (_gate)
        {
            var result = new List<AutomationActivityEntry>();

            if (afterId.HasValue)
            {
                long cursor = afterId.Value;
                for (int i = 0; i < _entries.Count && result.Count < clampedLimit; i++)
                {
                    if (_entries[i].Id > cursor)
                    {
                        result.Add(_entries[i].Clone());
                    }
                }

                return result;
            }

            int start = Math.Max(0, _entries.Count - clampedLimit);
            for (int i = start; i < _entries.Count; i++)
            {
                result.Add(_entries[i].Clone());
            }

            return result;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }
}

public sealed class AutomationStatusTracker
{
    private int _lastSummaryNoteCount;
    private AutomationRunStatus _lastStatus = AutomationRunStatus.Idle;
    private string _lastMessage = string.Empty;
    private TaskKind? _lastTask;
    private string? _lastEmittedText;

    public AutomationActivityLog Log { get; }

    public AutomationStatusTracker(AutomationActivityLog? log = null)
    {
        Log = log ?? new AutomationActivityLog();
    }

    public void OnFlowStarted(DailyRoutineCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        _lastSummaryNoteCount = 0;
        SyncSummaryNotes(coordinator);

        string kind = coordinator.Status == AutomationRunStatus.Running ? "flow_start" : "flow_done";
        AutomationActivityEntry? emitted = Log.Append(
            kind,
            coordinator.StatusMessage,
            coordinator.LastFlow,
            coordinator.CurrentTask,
            deduplicateConsecutive: false);

        if (emitted != null)
        {
            _lastEmittedText = emitted.Message;
        }

        _lastStatus = coordinator.Status;
        _lastMessage = coordinator.StatusMessage ?? string.Empty;
        _lastTask = coordinator.CurrentTask;
    }

    public void OnFlowResumed(DailyRoutineCoordinator coordinator, int previousSummaryNoteCount)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        _lastSummaryNoteCount = Math.Clamp(previousSummaryNoteCount, 0, coordinator.SummaryNotes.Count);
        SyncSummaryNotes(coordinator);

        string kind = coordinator.Status == AutomationRunStatus.Running ? "flow_resumed" : "flow_done";
        AutomationActivityEntry? emitted = Log.Append(
            kind,
            coordinator.StatusMessage,
            coordinator.LastFlow,
            coordinator.CurrentTask,
            deduplicateConsecutive: false);

        if (emitted != null)
        {
            _lastEmittedText = emitted.Message;
        }

        _lastStatus = coordinator.Status;
        _lastMessage = (coordinator.StatusMessage ?? string.Empty).Trim();
        _lastTask = coordinator.CurrentTask;
    }

    public void RecordCheckpointDiscarded(DailyRoutineCoordinator coordinator, string? message)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        string effectiveMessage = string.IsNullOrWhiteSpace(message) ? "已放弃日常断点" : message.Trim();
        AutomationActivityEntry? emitted = Log.Append(
            "checkpoint_discarded",
            effectiveMessage,
            TaskFlowKind.DailyRoutine,
            task: null,
            deduplicateConsecutive: false);

        if (emitted != null)
        {
            _lastEmittedText = emitted.Message;
        }

        _lastStatus = coordinator.Status;
        _lastMessage = (coordinator.StatusMessage ?? string.Empty).Trim();
        _lastTask = coordinator.CurrentTask;
    }

    public void Observe(DailyRoutineCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        string? lastNoteInFrame = SyncSummaryNotes(coordinator);
        string currentMessage = (coordinator.StatusMessage ?? string.Empty).Trim();

        bool statusChanged = _lastStatus != coordinator.Status;
        string? terminalKind = statusChanged
            ? coordinator.Status switch
            {
                AutomationRunStatus.Completed => "flow_done",
                AutomationRunStatus.Halted => "flow_halted",
                AutomationRunStatus.Stopped => "flow_stopped",
                _ => null
            }
            : null;

        bool messageChanged = !string.Equals(currentMessage, _lastMessage, StringComparison.Ordinal);
        bool taskChanged = _lastTask != coordinator.CurrentTask;

        if (!string.IsNullOrEmpty(currentMessage) &&
            !string.Equals(currentMessage, lastNoteInFrame, StringComparison.Ordinal))
        {
            if (terminalKind != null)
            {
                AutomationActivityEntry? emitted = Log.Append(
                    terminalKind,
                    currentMessage,
                    coordinator.LastFlow,
                    coordinator.CurrentTask,
                    deduplicateConsecutive: false);
                if (emitted != null)
                {
                    _lastEmittedText = emitted.Message;
                }
            }
            else if (messageChanged || (taskChanged && !string.Equals(currentMessage, _lastEmittedText, StringComparison.Ordinal)))
            {
                AutomationActivityEntry? emitted = Log.Append(
                    "status",
                    currentMessage,
                    coordinator.LastFlow,
                    coordinator.CurrentTask,
                    deduplicateConsecutive: true);
                if (emitted != null)
                {
                    _lastEmittedText = emitted.Message;
                }
            }
        }

        _lastStatus = coordinator.Status;
        _lastMessage = currentMessage;
        _lastTask = coordinator.CurrentTask;
    }

    public void RecordPopupDismissed(string? message)
    {
        AutomationActivityEntry? emitted = Log.Append(
            "popup_dismiss",
            message,
            flow: null,
            task: null,
            deduplicateConsecutive: false);
        if (emitted != null)
        {
            _lastEmittedText = emitted.Message;
        }
    }

    private string? SyncSummaryNotes(DailyRoutineCoordinator coordinator)
    {
        IReadOnlyList<string> notes = coordinator.SummaryNotes;
        if (notes.Count < _lastSummaryNoteCount)
        {
            _lastSummaryNoteCount = 0;
        }

        string? lastNoteText = null;
        for (int i = _lastSummaryNoteCount; i < notes.Count; i++)
        {
            AutomationActivityEntry? emitted = Log.Append(
                "note",
                notes[i],
                coordinator.LastFlow,
                task: null,
                deduplicateConsecutive: false);
            if (emitted != null)
            {
                lastNoteText = emitted.Message;
                _lastEmittedText = emitted.Message;
            }
        }

        _lastSummaryNoteCount = notes.Count;
        return lastNoteText;
    }
}
