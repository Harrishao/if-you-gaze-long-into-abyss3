using System;
using System.Collections.Generic;
using BepInEx.Logging;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public sealed class PluginLogCaptureListener : ILogListener
{
    private readonly ILogSource _targetSource;
    private readonly PluginLogBuffer _buffer;

    public LogLevel LogLevelFilter =>
        LogLevel.Fatal | LogLevel.Error | LogLevel.Warning | LogLevel.Message | LogLevel.Info;

    public PluginLogCaptureListener(ILogSource targetSource, PluginLogBuffer buffer)
    {
        _targetSource = targetSource ?? throw new ArgumentNullException(nameof(targetSource));
        _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
    }

    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
        if (eventArgs == null || !ReferenceEquals(eventArgs.Source, _targetSource))
        {
            return;
        }

        try
        {
            LogLevel rawLevel = eventArgs.Level;
            PluginLogLevel mapped;
            if ((rawLevel & (LogLevel.Fatal | LogLevel.Error)) != LogLevel.None)
            {
                mapped = PluginLogLevel.Error;
            }
            else if ((rawLevel & LogLevel.Warning) != LogLevel.None)
            {
                mapped = PluginLogLevel.Warn;
            }
            else if ((rawLevel & (LogLevel.Message | LogLevel.Info)) != LogLevel.None)
            {
                mapped = PluginLogLevel.Info;
            }
            else
            {
                return;
            }

            string? text = eventArgs.Data?.ToString();
            _buffer.Append(mapped, text);
        }
        catch
        {
            // Never throw from a BepInEx log listener callback.
        }
    }

    public void Dispose()
    {
    }
}

public static class PluginLogRuntimeHost
{
    private static readonly object LifecycleLock = new();
    private static PluginLogCaptureListener? _listener;

    public static PluginLogBuffer Buffer { get; } = new(PluginLogBuffer.DefaultCapacity);

    public static void Initialize(ILogSource pluginLogSource)
    {
        if (pluginLogSource == null)
        {
            return;
        }

        lock (LifecycleLock)
        {
            if (_listener != null)
            {
                return;
            }

            _listener = new PluginLogCaptureListener(pluginLogSource, Buffer);
            Logger.Listeners.Add(_listener);
        }
    }

    public static void Shutdown()
    {
        PluginLogCaptureListener? listener;
        lock (LifecycleLock)
        {
            listener = _listener;
            _listener = null;
        }

        if (listener == null)
        {
            return;
        }

        try
        {
            Logger.Listeners.Remove(listener);
        }
        catch
        {
            // Ignore shutdown errors.
        }

        listener.Dispose();
    }

    public static PluginLogQueryResult Query(
        IReadOnlyCollection<PluginLogLevel>? levels = null,
        long? afterId = null,
        string? search = null,
        int limit = PluginLogBuffer.DefaultQueryLimit) =>
        Buffer.Query(levels, afterId, search, limit);

    public static PluginLogQueryResult Clear() => Buffer.Clear();
}
