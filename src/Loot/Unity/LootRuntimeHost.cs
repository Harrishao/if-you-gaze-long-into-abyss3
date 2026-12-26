using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public sealed record PendingHookCapture(
    DateTimeOffset CapturedAtUtc,
    int QuestType,
    long QuestId,
    int StageType,
    IReadOnlyList<RawBattleDrop> Drops,
    string CaptureTag,
    NetherParamSignal? LiveNetherParam = null);

public static class LootRuntimeHost
{
    private static readonly ConcurrentQueue<PendingHookCapture> PendingQueue = new();

    private static bool _initialized;
    private static LootCaptureStore? _captureStore;
    private static LootStatsStore? _statsStore;
    private static LootStatsAggregator? _statsAggregator;
    private static ItemMetadataResolver? _metadataResolver;

    public static LootPipeline? Pipeline { get; private set; }
    public static string DataDirectory { get; private set; } = string.Empty;

    public static event Action<LootCaptureRecord, string>? OnCaptureProcessed;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        string configuredDir = PluginConfig.LootDataDirectory.Value?.Trim() ?? string.Empty;
        string dataDir = string.IsNullOrEmpty(configuredDir)
            ? Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data")
            : configuredDir;
        DataDirectory = dataDir;

        int maxHistory = Math.Max(1, PluginConfig.MaxCaptureHistory.Value);

        _captureStore = new LootCaptureStore(
            Path.Combine(dataDir, "loot-captures.jsonl"),
            maxHistory: maxHistory,
            compactionSlack: 100);
        _statsStore = new LootStatsStore(Path.Combine(dataDir, "loot-stats.json"));
        _statsAggregator = new LootStatsAggregator();
        _metadataResolver = new ItemMetadataResolver();

        _metadataResolver.LoadTranslations();
        _captureStore.Load(LogWarning);
        _statsAggregator.LoadFrom(_statsStore.Load(LogWarning));

        Pipeline = new LootPipeline(
            _metadataResolver,
            _captureStore,
            _statsAggregator,
            _statsStore,
            () => PluginConfig.EnableLootCapture.Value,
            () => PluginConfig.EnableLootStats.Value);

        _initialized = true;

        Plugin.Log.LogInfo(
            $"[Loot] Loaded recent={_captureStore.RecentCount}/{_captureStore.MaxHistory} captures, " +
            $"stats nether1={_statsAggregator.Document.Buckets.Nether1.TotalBattles} " +
            $"nether2={_statsAggregator.Document.Buckets.Nether2.TotalBattles} battles.");

        BattleLootCaptureHooks.Install();
    }

    public static void EnqueueRawCapture(PendingHookCapture pending)
    {
        if (pending == null)
        {
            return;
        }

        PendingQueue.Enqueue(pending);
    }

    public static void PumpMainThread()
    {
        LootPipeline? pipeline = Pipeline;
        if (pipeline == null)
        {
            return;
        }

        while (PendingQueue.TryDequeue(out PendingHookCapture? pending))
        {
            try
            {
                NetherContextSnapshot context = pending.QuestType is 110 or 111
                    ? NetherContextReader.Read(pending.QuestType, pending.QuestId, pending.LiveNetherParam)
                    : new NetherContextSnapshot(null, null, LootBattleCategory.Unknown, "NonNether");

                var input = new RawBattleCaptureInput(
                    pending.CapturedAtUtc,
                    pending.QuestType,
                    pending.QuestId,
                    pending.StageType,
                    context.FloorLevel,
                    context.FloorIndex,
                    context.BattleCategory,
                    pending.Drops,
                    pending.CaptureTag);

                LootCaptureRecord? record = pipeline.ProcessBattleCapture(input, LogWarning);
                if (record != null)
                {
                    if (PluginConfig.LogCaptureSummary.Value)
                    {
                        string summary = LootPipeline.FormatConciseSummary(record);
                        if (!string.IsNullOrEmpty(context.ResolutionSource))
                        {
                            summary = $"{summary} ctx={context.ResolutionSource}";
                        }

                        Plugin.Log.LogInfo(summary);
                    }

                    if ((pending.QuestType is 110 or 111) &&
                        context.BattleCategory == LootBattleCategory.Unknown &&
                        !string.IsNullOrEmpty(context.Diagnostic))
                    {
                        LogWarning($"[LootCapture] Nether battleCategory unresolved for #{record.CaptureId}: {context.Diagnostic}");
                    }

                    OnCaptureProcessed?.Invoke(record, pending.CaptureTag);
                }
            }
            catch (Exception ex)
            {
                LogWarning($"[LootCapture] Failed to process pending capture: {ex.Message}");
            }
        }
    }

    public static IReadOnlyList<LootCaptureRecord> GetRecentCaptures() =>
        _captureStore != null ? _captureStore.GetRecent() : Array.Empty<LootCaptureRecord>();

    public static LootStatsDocument GetStatsSnapshot() =>
        _statsAggregator != null ? _statsAggregator.CreateSnapshot() : new LootStatsDocument();

    public static NetherLootStatsBucket GetCombinedStats() =>
        _statsAggregator != null ? _statsAggregator.BuildCombinedBucket() : new NetherLootStatsBucket();

    public static void ClearStats(string? bucket = null)
    {
        if (_statsAggregator == null || _statsStore == null)
        {
            return;
        }

        _statsAggregator.Clear(bucket);
        _statsStore.Save(_statsAggregator.CreateSnapshot(), LogWarning);
    }

    public static ResolvedItemMetadata ResolveItemMetadata(int contentType, long contentId)
    {
        if (_metadataResolver == null)
        {
            return new ResolvedItemMetadata(string.Empty, LootRarity.None);
        }

        return _metadataResolver.Resolve(contentType, contentId, dropRarityLevel: 0);
    }

    public static ResolvedItemMetadata ResolveItemMetadataWithProbe(
        long contentId,
        int? contentType,
        out int resolvedContentType)
    {
        if (_metadataResolver == null)
        {
            resolvedContentType = contentType is > 0 ? contentType.Value : LootItemClassifier.NetherItemContentType;
            return new ResolvedItemMetadata(string.Empty, LootRarity.None);
        }

        return LootItemClassifier.ResolveWithAutoProbe(_metadataResolver, contentId, contentType, out resolvedContentType);
    }

    public static void Shutdown()
    {
        if (!_initialized)
        {
            return;
        }

        PumpMainThread();
    }

    private static void LogWarning(string message) => Plugin.Log.LogWarning(message);
}
