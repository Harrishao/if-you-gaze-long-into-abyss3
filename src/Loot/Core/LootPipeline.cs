using System;
using System.Collections.Generic;
using System.Text;

namespace IfYouGazeLongIntoAbyss3.Loot.Core;

public sealed class LootPipeline
{
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(2);

    private readonly IItemMetadataLookup _metadataLookup;
    private readonly LootCaptureStore _captureStore;
    private readonly LootStatsAggregator _statsAggregator;
    private readonly LootStatsStore _statsStore;
    private readonly Func<bool> _isCaptureEnabled;
    private readonly Func<bool> _isStatsEnabled;

    private string _lastCaptureTag = string.Empty;
    private string _lastPayloadSignature = string.Empty;
    private DateTimeOffset _lastCaptureAtUtc = DateTimeOffset.MinValue;

    public event Action<LootCaptureRecord>? OnLootCaptured;

    public LootPipeline(
        IItemMetadataLookup metadataLookup,
        LootCaptureStore captureStore,
        LootStatsAggregator statsAggregator,
        LootStatsStore statsStore,
        Func<bool> isCaptureEnabled,
        Func<bool> isStatsEnabled)
    {
        _metadataLookup = metadataLookup ?? throw new ArgumentNullException(nameof(metadataLookup));
        _captureStore = captureStore ?? throw new ArgumentNullException(nameof(captureStore));
        _statsAggregator = statsAggregator ?? throw new ArgumentNullException(nameof(statsAggregator));
        _statsStore = statsStore ?? throw new ArgumentNullException(nameof(statsStore));
        _isCaptureEnabled = isCaptureEnabled ?? throw new ArgumentNullException(nameof(isCaptureEnabled));
        _isStatsEnabled = isStatsEnabled ?? throw new ArgumentNullException(nameof(isStatsEnabled));
    }

    public LootCaptureRecord? ProcessBattleCapture(RawBattleCaptureInput input, Action<string>? logWarning = null)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        if (!_isCaptureEnabled())
        {
            return null;
        }

        List<RawBattleDrop> dedupedDrops = LootItemClassifier.DeduplicateDrops(input.Drops);
        string payloadSignature = BuildPayloadSignature(input.QuestType, input.QuestId, input.StageType, dedupedDrops);

        if (IsDuplicate(input.CaptureTag, payloadSignature, input.CapturedAtUtc))
        {
            return null;
        }

        _lastCaptureTag = input.CaptureTag ?? string.Empty;
        _lastPayloadSignature = payloadSignature;
        _lastCaptureAtUtc = input.CapturedAtUtc;

        LootSourceKind source = LootSourceClassifier.FromQuestType(input.QuestType, input.StageType);
        var entries = new List<LootDropEntry>(dedupedDrops.Count);
        for (int i = 0; i < dedupedDrops.Count; i++)
        {
            RawBattleDrop raw = dedupedDrops[i];
            ResolvedItemMetadata metadata = _metadataLookup.Resolve(raw.ContentType, raw.ContentId, raw.DropRarityLevel);

            bool isLens = LootItemClassifier.IsAppraisalLens(raw.ContentType, raw.ContentId);
            bool isBag = !isLens && LootItemClassifier.IsEquipmentBag(
                raw.ContentType,
                raw.ContentId,
                metadata.IsEquipmentBagFromMaster);
            LootEquipmentType? equipType = LootItemClassifier.ResolveEquipmentType(
                isBag,
                raw.ContentId,
                metadata.EquipmentTypeFromMaster);
            LootRarity rarity = LootItemClassifier.ResolveEffectiveRarity(
                raw.ContentType,
                raw.ContentId,
                raw.DropRarityLevel,
                metadata.Rarity,
                isBag);
            int? bagRank = LootItemClassifier.InferBagRank(isBag, raw.ContentId);
            string displayName = !string.IsNullOrWhiteSpace(metadata.Name)
                ? metadata.Name
                : LootItemClassifier.BuildFallbackName(raw.ContentType, raw.ContentId, rarity, isBag, equipType);

            entries.Add(new LootDropEntry
            {
                Sid = raw.Sid,
                ContentType = raw.ContentType,
                ContentId = raw.ContentId,
                Amount = raw.Amount,
                Rarity = (int)rarity,
                DropRarityLevel = raw.DropRarityLevel,
                IsRareDrop = raw.IsRareDrop,
                IsEquipmentBag = isBag,
                EquipmentType = equipType.HasValue ? (int)equipType.Value : null,
                BagRank = bagRank,
                IsAppraisalLens = isLens,
                Name = displayName
            });
        }

        var record = new LootCaptureRecord
        {
            SchemaVersion = 1,
            CapturedAtUtc = input.CapturedAtUtc,
            Source = source.ToString(),
            QuestType = input.QuestType,
            QuestId = input.QuestId,
            StageType = input.StageType,
            FloorLevel = input.FloorLevel,
            FloorIndex = input.FloorIndex,
            BattleCategory = input.BattleCategory.ToString(),
            Drops = entries
        };

        _captureStore.Append(record, logWarning);

        if (_isStatsEnabled() && _statsAggregator.RecordCapture(record))
        {
            _statsStore.Save(_statsAggregator.CreateSnapshot(), logWarning);
        }

        OnLootCaptured?.Invoke(record);
        return record;
    }

    public static string FormatConciseSummary(LootCaptureRecord record)
    {
        int bagCount = 0;
        int maxBagRarity = 0;
        int lensCount = 0;

        if (record.Drops != null)
        {
            for (int i = 0; i < record.Drops.Count; i++)
            {
                LootDropEntry drop = record.Drops[i];
                if (drop.IsEquipmentBag)
                {
                    bagCount++;
                    if (drop.Rarity > maxBagRarity)
                    {
                        maxBagRarity = drop.Rarity;
                    }
                }

                if (drop.IsAppraisalLens)
                {
                    lensCount += Math.Max(1, drop.Amount);
                }
            }
        }

        string floorText = record.FloorLevel.HasValue ? record.FloorLevel.Value.ToString() : "-";
        string maxBagText = bagCount > 0 ? LootItemClassifier.FormatRarityLabel(maxBagRarity) : "None";
        return $"[LootCapture] #{record.CaptureId} source={record.Source} floor={floorText} cat={record.BattleCategory} drops={record.Drops?.Count ?? 0} bags={bagCount}(max={maxBagText}) lens={lensCount}";
    }

    private bool IsDuplicate(string? captureTag, string payloadSignature, DateTimeOffset timestamp)
    {
        TimeSpan elapsed = timestamp - _lastCaptureAtUtc;
        if (elapsed < TimeSpan.Zero || elapsed >= DuplicateWindow)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(captureTag))
        {
            return string.Equals(captureTag, _lastCaptureTag, StringComparison.Ordinal);
        }

        return string.IsNullOrEmpty(_lastCaptureTag) &&
               string.Equals(payloadSignature, _lastPayloadSignature, StringComparison.Ordinal);
    }

    private static string BuildPayloadSignature(
        int questType,
        long questId,
        int stageType,
        IReadOnlyList<RawBattleDrop> drops)
    {
        var sb = new StringBuilder();
        sb.Append(questType).Append(':').Append(questId).Append(':').Append(stageType).Append('|');
        for (int i = 0; i < drops.Count; i++)
        {
            RawBattleDrop d = drops[i];
            sb.Append(d.Sid).Append(',').Append(d.ContentType).Append(',').Append(d.ContentId).Append(',').Append(d.Amount).Append(';');
        }

        return sb.ToString();
    }
}
