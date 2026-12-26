using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Core;

public sealed class AbyssCodePolicyStore
{
    private readonly object _sync = new();
    private AbyssCodePolicyDocument _document = AbyssCodePolicyDocument.CreateDefault();
    private string? _lastBackupPath;
    private string? _lastLoadWarning;

    public string FilePath { get; }

    public string? LastBackupPath
    {
        get
        {
            lock (_sync)
            {
                return _lastBackupPath;
            }
        }
    }

    public string? LastLoadWarning
    {
        get
        {
            lock (_sync)
            {
                return _lastLoadWarning;
            }
        }
    }

    public AbyssCodePolicyStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Policy store file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public AbyssCodePolicyDocument Load(Action<string>? logWarning = null)
    {
        lock (_sync)
        {
            _lastBackupPath = null;
            _lastLoadWarning = null;

            if (!File.Exists(FilePath))
            {
                _document = AbyssCodePolicyDocument.CreateDefault();
                return _document.Clone();
            }

            try
            {
                string json = File.ReadAllText(FilePath, LootJsonOptions.Utf8NoBom);
                AbyssCodePolicyDocument? loaded = JsonSerializer.Deserialize<AbyssCodePolicyDocument>(
                    json,
                    AbyssCodeJsonOptions.Indented);

                if (loaded == null)
                {
                    FallbackWithBackupLocked(
                        $"Deserialized null policy document from {FilePath}",
                        logWarning);
                    return _document.Clone();
                }

                AbyssCodePolicyDocument normalized = AbyssCodePolicyValidator.NormalizeDocument(loaded);
                AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateDocument(normalized);
                if (!validation.IsValid)
                {
                    string reason = $"Invalid policy document in {FilePath}: {string.Join("; ", validation.Errors)}";
                    FallbackWithBackupLocked(reason, logWarning);
                    return _document.Clone();
                }

                for (int i = 0; i < validation.Warnings.Count; i++)
                {
                    logWarning?.Invoke($"[AbyssCodePolicy] Warning loading {FilePath}: {validation.Warnings[i]}");
                }

                RefreshProfiles(normalized);
                _document = normalized;
                return _document.Clone();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                FallbackWithBackupLocked(
                    $"Failed to parse policy JSON from {FilePath}: {ex.Message}",
                    logWarning);
                return _document.Clone();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string message = $"[AbyssCodePolicy] Failed to read policy file {FilePath}: {ex.Message}; falling back to defaults.";
                _lastLoadWarning = message;
                logWarning?.Invoke(message);
                _document = AbyssCodePolicyDocument.CreateDefault();
                return _document.Clone();
            }
        }
    }

    public AbyssCodePolicyDocument GetSnapshot()
    {
        lock (_sync)
        {
            return _document.Clone();
        }
    }

    public AbyssCodePolicyProfile GetProfileSnapshot(AbyssMode mode)
    {
        lock (_sync)
        {
            return _document.GetProfile(mode).Clone();
        }
    }

    // Presets drive the picker. Keep profiles available for legacy readers.
    private static void RefreshProfiles(AbyssCodePolicyDocument doc)
    {
        foreach (var (key, id) in doc.ActivePresetIds)
        {
            var mode = key == AbyssCodePolicyValidator.Nether1Key ? AbyssMode.Nether1 : AbyssMode.Nether2;
            var selected = id == null
                ? AbyssCodePolicyDocument.CreateDefaultProfile(mode)
                : doc.Presets[FindPresetIndex(doc.Presets, id)].Profile.Clone();
            selected.Enabled = doc.GetProfile(mode).Enabled;
            doc.SetProfile(mode, selected);
        }
    }

    public bool SaveDocument(
        AbyssCodePolicyDocument doc,
        AbyssCodeCatalogSnapshot? catalog,
        out List<string> errors,
        out List<string> warnings,
        Action<string>? logWarning = null)
    {
        errors = new List<string>();
        warnings = new List<string>();
        if (doc == null)
        {
            errors.Add("Policy document must not be null.");
            return false;
        }

        AbyssCodePolicyDocument normalized = AbyssCodePolicyValidator.NormalizeDocument(doc);
        AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateDocument(normalized, catalog);
        errors.AddRange(validation.Errors);
        warnings.AddRange(validation.Warnings);
        if (!validation.IsValid)
        {
            return false;
        }

        lock (_sync)
        {
            if (normalized.ActivePresetIds.Count != 0 && normalized.UpdatedAtUtc != _document.UpdatedAtUtc)
            {
                errors.Add("代码预设已在其他位置更新，请重新载入后再编辑。");
                return false;
            }
            return CommitLocked(normalized, errors, logWarning);
        }
    }

    public bool UpdateProfile(
        AbyssMode mode,
        AbyssCodePolicyProfile profile,
        AbyssCodeCatalogSnapshot? catalog,
        out List<string> errors,
        out List<string> warnings,
        Action<string>? logWarning = null)
    {
        errors = new List<string>();
        warnings = new List<string>();
        if (!Enum.IsDefined(typeof(AbyssMode), mode))
        {
            errors.Add($"Unsupported abyss mode: {mode}.");
            return false;
        }

        if (profile == null)
        {
            errors.Add("Profile must not be null.");
            return false;
        }

        AbyssCodePolicyProfile normalized = AbyssCodePolicyValidator.NormalizeProfile(profile);
        AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateProfile(
            mode.ToKey(),
            normalized,
            catalog);
        errors.AddRange(validation.Errors);
        warnings.AddRange(validation.Warnings);
        if (!validation.IsValid)
        {
            return false;
        }

        lock (_sync)
        {
            AbyssCodePolicyDocument next = _document.Clone();
            next.SetProfile(mode, normalized);
            next.ActivePresetIds.Remove(mode.ToKey());
            return CommitLocked(next, errors, logWarning);
        }
    }

    public bool CopyProfileWeights(
        AbyssMode sourceMode,
        AbyssMode targetMode,
        bool clearLists,
        out List<string> errors,
        out List<string> warnings,
        Action<string>? logWarning = null)
    {
        errors = new List<string>();
        warnings = new List<string>();
        if (!Enum.IsDefined(typeof(AbyssMode), sourceMode))
        {
            errors.Add($"Unsupported source abyss mode: {sourceMode}.");
            return false;
        }

        if (!Enum.IsDefined(typeof(AbyssMode), targetMode))
        {
            errors.Add($"Unsupported target abyss mode: {targetMode}.");
            return false;
        }

        if (sourceMode == targetMode)
        {
            errors.Add("sourceMode and targetMode must differ.");
            return false;
        }

        lock (_sync)
        {
            AbyssCodePolicyDocument next = _document.Clone();
            AbyssCodePolicyProfile source = next.GetProfile(sourceMode);
            AbyssCodePolicyProfile target = next.GetProfile(targetMode);

            // Always preserve target Enabled; preserve target PinIds/BanIds unless clearLists is true.
            target.CopyWeightsFrom(source, preserveEnabled: true, clearLists: clearLists);

            AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateProfile(
                targetMode.ToKey(),
                target);
            errors.AddRange(validation.Errors);
            warnings.AddRange(validation.Warnings);
            if (!validation.IsValid)
            {
                return false;
            }

            next.ActivePresetIds.Remove(targetMode.ToKey());
            return CommitLocked(next, errors, logWarning);
        }
    }

    public List<AbyssCodePolicyPreset> ListPresets()
    {
        lock (_sync)
        {
            var result = new List<AbyssCodePolicyPreset>(_document.Presets?.Count ?? 0);
            if (_document.Presets != null)
            {
                for (int i = 0; i < _document.Presets.Count; i++)
                {
                    if (_document.Presets[i] != null)
                    {
                        result.Add(_document.Presets[i].Clone());
                    }
                }
            }

            return result;
        }
    }

    public bool CreatePreset(
        AbyssCodePolicyPreset preset,
        AbyssCodeCatalogSnapshot? catalog,
        out AbyssCodePolicyPreset? created,
        out List<string> errors,
        out List<string> warnings,
        Action<string>? logWarning = null)
    {
        created = null;
        errors = new List<string>();
        warnings = new List<string>();
        if (preset == null)
        {
            errors.Add("Preset must not be null.");
            return false;
        }

        AbyssCodePolicyPreset normalized = AbyssCodePolicyValidator.NormalizePreset(preset);
        AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidatePreset(normalized, catalog);
        errors.AddRange(validation.Errors);
        warnings.AddRange(validation.Warnings);
        if (!validation.IsValid)
        {
            return false;
        }

        lock (_sync)
        {
            if (FindPresetIndex(_document.Presets, normalized.Id) >= 0)
            {
                errors.Add($"Preset ID '{normalized.Id}' already exists (duplicate ID).");
                return false;
            }

            AbyssCodePolicyDocument next = _document.Clone();
            next.Presets.Add(normalized.Clone());
            if (!CommitLocked(next, errors, logWarning))
            {
                return false;
            }

            created = normalized.Clone();
            return true;
        }
    }

    public bool UpdatePreset(
        string presetId,
        AbyssCodePolicyPreset preset,
        AbyssCodeCatalogSnapshot? catalog,
        out AbyssCodePolicyPreset? saved,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound,
        Action<string>? logWarning = null)
    {
        saved = null;
        notFound = false;
        errors = new List<string>();
        warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(presetId))
        {
            errors.Add("Preset ID must not be empty.");
            return false;
        }

        if (preset == null)
        {
            errors.Add("Preset must not be null.");
            return false;
        }

        AbyssCodePolicyPreset normalized = AbyssCodePolicyValidator.NormalizePreset(preset);
        normalized.Id = presetId;
        AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidatePreset(normalized, catalog);
        errors.AddRange(validation.Errors);
        warnings.AddRange(validation.Warnings);
        if (!validation.IsValid)
        {
            return false;
        }

        lock (_sync)
        {
            int idx = FindPresetIndex(_document.Presets, presetId);
            if (idx < 0)
            {
                notFound = true;
                errors.Add($"Preset '{presetId}' not found.");
                return false;
            }

            AbyssCodePolicyDocument next = _document.Clone();
            next.Presets[idx] = normalized.Clone();
            if (!CommitLocked(next, errors, logWarning))
            {
                return false;
            }

            saved = normalized.Clone();
            return true;
        }
    }

    public bool DeletePreset(string presetId, Action<string>? logWarning = null)
    {
        if (string.IsNullOrWhiteSpace(presetId))
        {
            return false;
        }

        lock (_sync)
        {
            int idx = FindPresetIndex(_document.Presets, presetId);
            if (idx < 0)
            {
                return false;
            }

            AbyssCodePolicyDocument next = _document.Clone();
            next.Presets.RemoveAt(idx);
            var errors = new List<string>();
            return CommitLocked(next, errors, logWarning);
        }
    }

    public bool ApplyPresetToMode(
        string presetId,
        AbyssMode targetMode,
        AbyssCodeCatalogSnapshot? catalog,
        bool clearLists,
        out AbyssCodePolicyProfile? applied,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound,
        Action<string>? logWarning = null)
    {
        applied = null;
        notFound = false;
        errors = new List<string>();
        warnings = new List<string>();

        if (!Enum.IsDefined(typeof(AbyssMode), targetMode))
        {
            errors.Add($"Unsupported target abyss mode: {targetMode}.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(presetId))
        {
            errors.Add("Preset ID must not be empty.");
            return false;
        }

        string targetKey = targetMode.ToKey();
        HashSet<long>? validModeIds = AbyssCodePolicyValidator.BuildValidModeCodeIds(catalog, targetKey);

        lock (_sync)
        {
            int idx = FindPresetIndex(_document.Presets, presetId);
            if (idx < 0)
            {
                notFound = true;
                errors.Add($"Preset '{presetId}' not found.");
                return false;
            }

            AbyssCodePolicyPreset preset = _document.Presets[idx];
            AbyssCodePolicyDocument next = _document.Clone();
            AbyssCodePolicyProfile target = next.GetProfile(targetMode);

            // Always preserve target Enabled; reusable weights/categories/advanced are deep-copied.
            target.CopyWeightsFrom(preset.Profile, preserveEnabled: true, clearLists: clearLists);

            if (!clearLists)
            {
                if (preset.SourceMode == null)
                {
                    // Mode-agnostic preset keeps target's existing pin/ban lists (filtering incompatible IDs if catalog is available).
                    FilterListByCatalog(target.PinIds, validModeIds, "pinIds", targetKey, warnings);
                    FilterListByCatalog(target.BanIds, validModeIds, "banIds", targetKey, warnings);
                }
                else if (!string.Equals(preset.SourceMode, targetKey, StringComparison.Ordinal))
                {
                    // Cross-mode preset NEVER copies incompatible source IDs into targetMode.
                    int skippedPins = preset.Profile.PinIds?.Count ?? 0;
                    int skippedBans = preset.Profile.BanIds?.Count ?? 0;
                    if (skippedPins > 0 || skippedBans > 0)
                    {
                        warnings.Add(
                            $"Skipped preset '{preset.Id}' pinIds/banIds ({skippedPins}/{skippedBans}) from '{preset.SourceMode}' when applying to '{targetKey}'; preserved target lists.");
                    }

                    FilterListByCatalog(target.PinIds, validModeIds, "pinIds", targetKey, warnings);
                    FilterListByCatalog(target.BanIds, validModeIds, "banIds", targetKey, warnings);
                }
                else
                {
                    // Same-mode preset applies preset pin/ban lists (deduped and filtered against target catalog when available).
                    target.PinIds = preset.Profile.PinIds != null
                        ? AbyssCodePolicyValidator.DeduplicatePreservingOrder(preset.Profile.PinIds)
                        : new List<long>();
                    target.BanIds = preset.Profile.BanIds != null
                        ? AbyssCodePolicyValidator.DeduplicatePreservingOrder(preset.Profile.BanIds)
                        : new List<long>();

                    FilterListByCatalog(target.PinIds, validModeIds, "pinIds", targetKey, warnings);
                    FilterListByCatalog(target.BanIds, validModeIds, "banIds", targetKey, warnings);
                }
            }

            AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateProfile(
                targetKey,
                target,
                catalog);
            errors.AddRange(validation.Errors);
            warnings.AddRange(validation.Warnings);
            if (!validation.IsValid)
            {
                return false;
            }

            next.ActivePresetIds.Remove(targetKey);
            if (!CommitLocked(next, errors, logWarning))
            {
                return false;
            }

            applied = target.Clone();
            return true;
        }
    }

    private static void FilterListByCatalog(
        List<long> ids,
        HashSet<long>? validModeIds,
        string fieldName,
        string targetKey,
        List<string> warnings)
    {
        if (validModeIds == null || ids.Count == 0)
        {
            return;
        }

        List<long>? dropped = null;
        for (int i = ids.Count - 1; i >= 0; i--)
        {
            if (!validModeIds.Contains(ids[i]))
            {
                dropped ??= new List<long>();
                dropped.Add(ids[i]);
                ids.RemoveAt(i);
            }
        }

        if (dropped != null && dropped.Count > 0)
        {
            dropped.Reverse();
            warnings.Add(
                $"Filtered incompatible {fieldName} not belonging to '{targetKey}': [{string.Join(", ", dropped)}].");
        }
    }

    private static int FindPresetIndex(List<AbyssCodePolicyPreset>? list, string presetId)
    {
        if (list == null)
        {
            return -1;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null && string.Equals(list[i].Id, presetId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void FallbackWithBackupLocked(string reason, Action<string>? logWarning)
    {
        string? backupPath = TryBackupCorruptFile();
        _lastBackupPath = backupPath;

        string message = backupPath != null
            ? $"[AbyssCodePolicy] {reason}. Backed up original file to {backupPath}; falling back to defaults."
            : $"[AbyssCodePolicy] {reason}. Backup could not be created; falling back to defaults.";
        _lastLoadWarning = message;
        logWarning?.Invoke(message);
        _document = AbyssCodePolicyDocument.CreateDefault();
    }

    private string? TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            string stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
            string candidate = $"{FilePath}.corrupt.{stamp}.bak";
            int suffix = 1;
            while (File.Exists(candidate))
            {
                candidate = $"{FilePath}.corrupt.{stamp}_{suffix}.bak";
                suffix++;
            }

            File.Copy(FilePath, candidate, overwrite: false);
            return candidate;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool CommitLocked(AbyssCodePolicyDocument next, List<string> errors, Action<string>? logWarning)
    {
        // Legacy preset CRUD can move/delete the selection or add to an empty list.
        // Detach the old selection without losing the effective profile.
        foreach (var key in new List<string>(next.ActivePresetIds.Keys))
        {
            var id = next.ActivePresetIds[key];
            if (id == null ? next.Presets.Exists(p => p.SourceMode == key)
                           : !next.Presets.Exists(p => p.Id == id && p.SourceMode == key))
            {
                next.ActivePresetIds.Remove(key);
            }
        }
        RefreshProfiles(next);
        var now = DateTimeOffset.UtcNow;
        next.UpdatedAtUtc = now > _document.UpdatedAtUtc ? now : _document.UpdatedAtUtc.AddTicks(1);
        AbyssCodePolicyDocument previous = _document;
        _document = next;
        if (SaveLocked(logWarning, out string? ioError))
        {
            return true;
        }

        _document = previous;
        errors.Add(ioError ?? $"Failed to save policy document to {FilePath}.");
        return false;
    }

    private bool SaveLocked(Action<string>? logWarning, out string? error)
    {
        error = null;
        string tmpPath = FilePath + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(_document, AbyssCodeJsonOptions.Indented);
            File.WriteAllText(tmpPath, json, LootJsonOptions.Utf8NoBom);
            File.Move(tmpPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"Failed to save policy to {FilePath}: {ex.Message}";
            logWarning?.Invoke($"[AbyssCodePolicy] {error}");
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

            return false;
        }
    }
}
