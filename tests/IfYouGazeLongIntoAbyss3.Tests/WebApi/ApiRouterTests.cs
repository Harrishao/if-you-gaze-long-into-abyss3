using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.WebApi.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.WebApi;

public class ApiRouterTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FakeBackend _backend;
    private readonly ApiRouter _router;

    public ApiRouterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "iyglia3-api-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _backend = new FakeBackend(Path.Combine(_tempDir, "rules.json"));
        _router = new ApiRouter(_backend);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private static Dictionary<string, string> EmptyQuery() => new(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void OptionsHealthAndCatalog_WorkAsExpected()
    {
        ApiResponse opt = _router.Handle(new ApiRequest("OPTIONS", "/api/v1/status", EmptyQuery(), ""));
        Assert.Equal(204, opt.StatusCode);

        ApiResponse health = _router.Handle(new ApiRequest("GET", "/api/v1/health", EmptyQuery(), ""));
        Assert.Equal(200, health.StatusCode);
        Assert.Contains("\"ok\":true", health.BodyJson);

        ApiResponse catalogResp = _router.Handle(new ApiRequest("GET", "/api/v1/catalog", EmptyQuery(), ""));
        Assert.Equal(200, catalogResp.StatusCode);
        var catalog = JsonSerializer.Deserialize<CatalogResponse>(catalogResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(2, catalog.Modes.Count);
        Assert.Equal(12, catalog.EquipmentTypes.Count);
        Assert.Equal(3, catalog.BattleScopes.Count);
        Assert.DoesNotContain("rarityOp", catalogResp.BodyJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("minBagRank", catalogResp.BodyJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RulesCrudToggleAndCrossSetCopy_FlowEndToEnd()
    {
        string createBody = """
        {
          "name": "SSR 弓",
          "enabled": true,
          "scope": { "floorMin": 91, "battleScope": "strong" },
          "condition": { "type": "equipment_bag", "rarity": 3, "equipmentTypes": [1040], "minCount": 1 }
        }
        """;

        ApiResponse createResp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-sl/rules/nether1", EmptyQuery(), createBody));
        Assert.Equal(201, createResp.StatusCode);
        SlRule created = JsonSerializer.Deserialize<SlRule>(createResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(string.IsNullOrWhiteSpace(created.Id));

        // Disable rule without losing condition
        ApiResponse toggleResp = _router.Handle(new ApiRequest("PATCH", $"/api/v1/abyss-sl/rules/nether1/{created.Id}/enabled", EmptyQuery(), "{\"enabled\":false}"));
        Assert.Equal(200, toggleResp.StatusCode);
        SlRule toggled = JsonSerializer.Deserialize<SlRule>(toggleResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(toggled.Enabled);
        Assert.Equal(new[] { 1040 }, toggled.Condition!.EquipmentTypes);

        // Cross-set copy nether1 -> nether2
        ApiResponse copyResp = _router.Handle(new ApiRequest("POST", $"/api/v1/abyss-sl/rules/nether1/{created.Id}/copy", EmptyQuery(), "{\"targetMode\":\"nether2\",\"newName\":\"二深渊弓\"}"));
        Assert.Equal(201, copyResp.StatusCode);
        SlRule copied = JsonSerializer.Deserialize<SlRule>(copyResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.NotEqual(created.Id, copied.Id);
        Assert.Equal("二深渊弓", copied.Name);

        // Verify document lists
        ApiResponse listResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-sl/rules", EmptyQuery(), ""));
        AbyssSlRulesDocument doc = JsonSerializer.Deserialize<AbyssSlRulesDocument>(listResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Single(doc.Nether1);
        Assert.Single(doc.Nether2);

        // Delete original
        ApiResponse delResp = _router.Handle(new ApiRequest("DELETE", $"/api/v1/abyss-sl/rules/nether1/{created.Id}", EmptyQuery(), ""));
        Assert.Equal(200, delResp.StatusCode);
        Assert.Empty(_backend.GetRulesDocument().Nether1);
        Assert.Single(_backend.GetRulesDocument().Nether2);
    }

    [Fact]
    public void SettingsPreviewAndLootClear_ReturnValidResponses()
    {
        ApiResponse settingsResp = _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-sl/settings", EmptyQuery(), "{\"enabled\":true,\"defeatProtectionEnabled\":false}"));
        Assert.Equal(200, settingsResp.StatusCode);
        AbyssSlStatusDto status = JsonSerializer.Deserialize<AbyssSlStatusDto>(settingsResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.True(status.Enabled);
        Assert.False(status.DefeatProtectionEnabled);

        string previewBody = """
        {
          "mode": "nether1",
          "floorLevel": 95,
          "battleCategory": "Boss",
          "drops": [{ "contentType": 31, "contentId": 110001, "amount": 1, "rarity": 3, "isAppraisalLens": true, "name": "鉴定透镜" }],
          "rules": [{ "id": "p1", "name": "Lens", "enabled": true, "scope": { "battleScope": "strong" }, "condition": { "type": "item", "contentIds": [110001], "minCount": 1 } }]
        }
        """;
        ApiResponse previewResp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-sl/evaluate-preview", EmptyQuery(), previewBody));
        Assert.Equal(200, previewResp.StatusCode);
        SlEvaluationResult eval = JsonSerializer.Deserialize<SlEvaluationResult>(previewResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(SlDecisionKind.Keep, eval.Decision);

        ApiResponse badMode = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-sl/rules/nether9", EmptyQuery(), "{}"));
        Assert.Equal(400, badMode.StatusCode);

        ApiResponse clearResp = _router.Handle(new ApiRequest("POST", "/api/v1/loot/stats/clear", EmptyQuery(), "{\"bucket\":\"nether1\"}"));
        Assert.Equal(200, clearResp.StatusCode);
        Assert.Equal("nether1", _backend.LastClearedBucket);
    }

    [Fact]
    public void InvalidRulePayload_Returns400WithDetails()
    {
        string badRule = """{ "name": "Bad", "enabled": true, "condition": { "type": "equipment_bag", "rarity": 99, "minCount": 0 } }""";
        ApiResponse resp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-sl/rules/nether1", EmptyQuery(), badRule));
        Assert.Equal(400, resp.StatusCode);
        ApiErrorBody err = JsonSerializer.Deserialize<ApiErrorBody>(resp.BodyJson, SlJsonOptions.Compact)!;
        Assert.NotNull(err.Details);
        Assert.True(err.Details!.Count >= 2);
    }

    [Fact]
    public void Status_IncludesAbyssNavSnapshot()
    {
        ApiResponse resp = _router.Handle(new ApiRequest("GET", "/api/v1/status", EmptyQuery(), ""));
        Assert.Equal(200, resp.StatusCode);

        using JsonDocument doc = JsonDocument.Parse(resp.BodyJson);
        Assert.True(doc.RootElement.TryGetProperty("abyssNav", out JsonElement nav));
        Assert.Equal(JsonValueKind.Object, nav.ValueKind);
        Assert.Equal(90, nav.GetProperty("tripleTicketStartFloor").GetInt32());
        Assert.True(nav.GetProperty("enableSmartTripleTicket").GetBoolean());

        PluginStatusResponse parsed = JsonSerializer.Deserialize<PluginStatusResponse>(resp.BodyJson, SlJsonOptions.Compact)!;
        Assert.NotNull(parsed.AbyssNav);
        Assert.Equal(90, parsed.AbyssNav.TripleTicketStartFloor);
    }

    [Fact]
    public void AbyssNavStatus_ReturnsSnapshotAndRejectsNonGet()
    {
        ApiResponse ok = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/status", EmptyQuery(), ""));
        Assert.Equal(200, ok.StatusCode);
        AbyssNavStatusSnapshot snap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(ok.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(snap.Enabled);
        Assert.Equal(90, snap.TripleTicketStartFloor);
        Assert.True(snap.EnableSmartTripleTicket);
        Assert.Null(snap.TargetFloorLimit);

        ApiResponse methodNotAllowed = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/status", EmptyQuery(), ""));
        Assert.Equal(405, methodNotAllowed.StatusCode);
    }

    [Fact]
    public void AbyssNavSettings_DistinguishesAbsentVsNullTargetFloorLimitAndValidates()
    {
        ApiResponse updateResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"enabled":true,"tripleTicketStartFloor":95,"enableSmartTripleTicket":false,"targetFloorLimit":120}"""));
        Assert.Equal(200, updateResp.StatusCode);
        AbyssNavStatusSnapshot updated = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(updateResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.True(updated.Enabled);
        Assert.Equal(95, updated.TripleTicketStartFloor);
        Assert.False(updated.EnableSmartTripleTicket);
        Assert.Equal(120, updated.TargetFloorLimit);
        Assert.False(_backend.LastClearTargetFloorLimit);

        // Absent targetFloorLimit must preserve existing value (clearTargetFloorLimit = false).
        ApiResponse partialResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"enabled":false}"""));
        Assert.Equal(200, partialResp.StatusCode);
        AbyssNavStatusSnapshot partial = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(partialResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(partial.Enabled);
        Assert.Equal(120, partial.TargetFloorLimit);
        Assert.False(_backend.LastClearTargetFloorLimit);

        // Explicit null targetFloorLimit must clear existing value (clearTargetFloorLimit = true).
        ApiResponse clearResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"targetFloorLimit":null}"""));
        Assert.Equal(200, clearResp.StatusCode);
        AbyssNavStatusSnapshot cleared = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(clearResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Null(cleared.TargetFloorLimit);
        Assert.True(_backend.LastClearTargetFloorLimit);

        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"tripleTicketStartFloor":0}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"tripleTicketStartFloor":501}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"targetFloorLimit":0}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"targetFloorLimit":501}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"enabled":"yes"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"tripleTicketStartFloor":90.5}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), "[]")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), "null")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), "{invalid")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/settings", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssNavPause_SupportsDefaultAndCustomReason()
    {
        ApiResponse defaultResp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/pause", EmptyQuery(), ""));
        Assert.Equal(200, defaultResp.StatusCode);
        AbyssNavStatusSnapshot defaultSnap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(defaultResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("通过 API 暂停自动寻路", _backend.LastPauseReason);
        Assert.Equal("通过 API 暂停自动寻路", defaultSnap.StatusMessage);

        ApiResponse emptyObjResp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/pause", EmptyQuery(), "{}"));
        Assert.Equal(200, emptyObjResp.StatusCode);
        Assert.Equal("通过 API 暂停自动寻路", _backend.LastPauseReason);

        ApiResponse customResp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/pause", EmptyQuery(), """{"reason":"手动接管"}"""));
        Assert.Equal(200, customResp.StatusCode);
        AbyssNavStatusSnapshot customSnap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(customResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("手动接管", _backend.LastPauseReason);
        Assert.Equal("手动接管", customSnap.StatusMessage);

        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/pause", EmptyQuery(), "{invalid")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/pause", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssNavMap_ValidatesModeQueryAndRejectsNonGet()
    {
        ApiResponse noMode = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/map", EmptyQuery(), ""));
        Assert.Equal(200, noMode.StatusCode);
        Assert.Null(_backend.LastMapRequestedMode);

        var q1 = EmptyQuery();
        q1["mode"] = "nether1";
        ApiResponse m1 = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/map", q1, ""));
        Assert.Equal(200, m1.StatusCode);
        Assert.Equal(AbyssMode.Nether1, _backend.LastMapRequestedMode);
        AbyssMapSnapshot snap1 = JsonSerializer.Deserialize<AbyssMapSnapshot>(m1.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(AbyssMode.Nether1, snap1.Mode);

        var q2 = EmptyQuery();
        q2["mode"] = "nether2";
        ApiResponse m2 = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/map", q2, ""));
        Assert.Equal(200, m2.StatusCode);
        Assert.Equal(AbyssMode.Nether2, _backend.LastMapRequestedMode);
        AbyssMapSnapshot snap2 = JsonSerializer.Deserialize<AbyssMapSnapshot>(m2.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(AbyssMode.Nether2, snap2.Mode);

        var badQ = EmptyQuery();
        badQ["mode"] = "nether9";
        Assert.Equal(400, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/map", badQ, "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/map", EmptyQuery(), "")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/unknown", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssCodeCatalog_SupportsOptionalExportFlagAndRejectsNonGet()
    {
        ApiResponse defaultResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", EmptyQuery(), ""));
        Assert.Equal(200, defaultResp.StatusCode);
        Assert.False(_backend.LastCatalogExportToDisk);
        AbyssCodeCatalogSnapshot snap = JsonSerializer.Deserialize<AbyssCodeCatalogSnapshot>(defaultResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.True(snap.Available);
        Assert.Equal(1, snap.TotalCodes);

        var qTrue = EmptyQuery();
        qTrue["export"] = "true";
        ApiResponse exportTrueResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", qTrue, ""));
        Assert.Equal(200, exportTrueResp.StatusCode);
        Assert.True(_backend.LastCatalogExportToDisk);

        var qOne = EmptyQuery();
        qOne["export"] = "1";
        ApiResponse exportOneResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", qOne, ""));
        Assert.Equal(200, exportOneResp.StatusCode);
        Assert.True(_backend.LastCatalogExportToDisk);

        var qFalse = EmptyQuery();
        qFalse["export"] = "false";
        ApiResponse exportFalseResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", qFalse, ""));
        Assert.Equal(200, exportFalseResp.StatusCode);
        Assert.False(_backend.LastCatalogExportToDisk);

        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/catalog", EmptyQuery(), "")).StatusCode);
    }

    private sealed class FakeBackend : IApiBackend
    {
        private readonly AbyssSlRulesStore _store;
        private readonly LootStatsAggregator _stats = new();
        private bool _enabled;
        private bool _defeatProtection = true;
        private bool _navEnabled;
        private int _tripleTicketStartFloor = 90;
        private bool _enableSmartTripleTicket = true;
        private int? _targetFloorLimit;
        private string _navStatusMessage = string.Empty;
        public string? LastClearedBucket { get; private set; }
        public bool LastClearTargetFloorLimit { get; private set; }
        public string? LastPauseReason { get; private set; }
        public AbyssMode? LastMapRequestedMode { get; private set; }
        public bool LastCatalogExportToDisk { get; private set; }

        public FakeBackend(string rulesPath)
        {
            _store = new AbyssSlRulesStore(rulesPath);
        }

        public HealthResponse GetHealth() => new() { PluginName = "Test", Version = "0.1.0" };
        public PluginStatusResponse GetStatus() => new() { ActiveScene = "Home", AbyssSl = BuildSlStatus(), AbyssNav = BuildNavStatus() };
        public ResolvedItemDto ResolveItem(long contentId, int? contentType) => new() { ContentId = contentId, ContentType = contentType ?? 31, Name = "鉴定透镜" };

        public AbyssSlStatusDto UpdateAbyssSlSettings(bool? enabled, bool? defeatProtectionEnabled)
        {
            if (enabled.HasValue) _enabled = enabled.Value;
            if (defeatProtectionEnabled.HasValue) _defeatProtection = defeatProtectionEnabled.Value;
            return BuildSlStatus();
        }

        public AbyssSlStatusDto AbortAbyssSl() => BuildSlStatus();

        public AbyssNavStatusSnapshot GetAbyssNavStatus() => BuildNavStatus();

        public AbyssNavStatusSnapshot UpdateAbyssNavSettings(
            bool? enabled,
            int? tripleTicketStartFloor,
            bool? enableSmartTripleTicket,
            int? targetFloorLimit,
            bool clearTargetFloorLimit)
        {
            if (enabled.HasValue) _navEnabled = enabled.Value;
            if (tripleTicketStartFloor.HasValue) _tripleTicketStartFloor = tripleTicketStartFloor.Value;
            if (enableSmartTripleTicket.HasValue) _enableSmartTripleTicket = enableSmartTripleTicket.Value;
            LastClearTargetFloorLimit = clearTargetFloorLimit;
            if (clearTargetFloorLimit)
            {
                _targetFloorLimit = null;
            }
            else if (targetFloorLimit.HasValue)
            {
                _targetFloorLimit = targetFloorLimit.Value;
            }

            return BuildNavStatus();
        }

        public AbyssNavStatusSnapshot PauseAbyssNav(string? reason)
        {
            _navEnabled = false;
            LastPauseReason = reason;
            _navStatusMessage = reason ?? string.Empty;
            return BuildNavStatus();
        }

        public AbyssMapSnapshot GetAbyssNavMap(AbyssMode? mode)
        {
            LastMapRequestedMode = mode;
            return new AbyssMapSnapshot
            {
                Available = true,
                Mode = mode ?? AbyssMode.Nether1
            };
        }

        public AbyssCodeCatalogSnapshot GetAbyssCodeCatalog(bool exportToDisk)
        {
            LastCatalogExportToDisk = exportToDisk;
            return new AbyssCodeCatalogSnapshot
            {
                Available = true,
                TotalCodes = 1,
                ExportedJsonPath = exportToDisk ? "data/abyss-codes-dump.json" : null,
                ExportedMarkdownPath = exportToDisk ? "data/abyss-codes-dump.md" : null
            };
        }
        public AbyssSlRulesDocument GetRulesDocument() => _store.GetSnapshot();
        public bool ReplaceRules(AbyssMode mode, IReadOnlyList<SlRule> rules, out List<string> errors) => _store.ReplaceRules(mode, rules, out errors);
        public bool AddRule(AbyssMode mode, SlRule rule, out SlRule? created, out List<string> errors) => _store.AddRule(mode, rule, out created, out errors);
        public bool UpdateRule(AbyssMode mode, string ruleId, SlRule rule, out SlRule? saved, out List<string> errors, out bool notFound) => _store.UpdateRule(mode, ruleId, rule, out saved, out errors, out notFound);
        public bool SetRuleEnabled(AbyssMode mode, string ruleId, bool enabled, out SlRule? saved) => _store.SetRuleEnabled(mode, ruleId, enabled, out saved);
        public bool DeleteRule(AbyssMode mode, string ruleId) => _store.DeleteRule(mode, ruleId);
        public bool CopyRule(AbyssMode sourceMode, string ruleId, AbyssMode targetMode, string? newName, out SlRule? copied) => _store.CopyRule(sourceMode, ruleId, targetMode, newName, out copied);

        public SlEvaluationResult? EvaluatePreview(
            AbyssMode? mode,
            int? floorLevel,
            string? battleCategory,
            IReadOnlyList<LootDropEntry>? drops,
            IReadOnlyList<SlRule>? overrideRules,
            long? captureId,
            out string? error)
        {
            error = null;
            AbyssMode resolvedMode = mode ?? AbyssMode.Nether1;
            var doc = _store.GetSnapshot();
            if (overrideRules != null)
            {
                doc.SetRules(resolvedMode, new List<SlRule>(overrideRules));
            }

            var rec = new LootCaptureRecord
            {
                CaptureId = captureId ?? 0,
                Source = resolvedMode == AbyssMode.Nether2 ? "Nether2" : "Nether1",
                FloorLevel = floorLevel,
                BattleCategory = battleCategory ?? "Unknown",
                Drops = drops != null ? new List<LootDropEntry>(drops) : new List<LootDropEntry>()
            };
            return AbyssSlRuleEvaluator.Evaluate(rec, doc);
        }

        public IReadOnlyList<LootCaptureRecord> GetRecentLoot(int limit, string? source) => Array.Empty<LootCaptureRecord>();
        public LootStatsDocument GetLootStatsSnapshot() => _stats.CreateSnapshot();
        public NetherLootStatsBucket GetCombinedLootStats() => _stats.BuildCombinedBucket();
        public void ClearLootStats(string? bucket) { LastClearedBucket = bucket; _stats.Clear(bucket); }

        private AbyssSlStatusDto BuildSlStatus() => new() { Enabled = _enabled, DefeatProtectionEnabled = _defeatProtection };

        private AbyssNavStatusSnapshot BuildNavStatus() => new()
        {
            Enabled = _navEnabled,
            State = AbyssNavState.Idle,
            StatusMessage = _navStatusMessage,
            TripleTicketStartFloor = _tripleTicketStartFloor,
            EnableSmartTripleTicket = _enableSmartTripleTicket,
            TargetFloorLimit = _targetFloorLimit
        };
    }
}

public class HttpWireCodecTests
{
    [Fact]
    public void TryParseRequest_HandlesUtf8BodyByByteLengthAndQueryParams()
    {
        string jsonBody = "{\"name\":\"SSR 弓袋\"}";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
        string headers =
            "POST /api/v1/abyss-sl/rules/nether1?foo=bar+baz&id=42 HTTP/1.1\r\n" +
            "Host: 127.0.0.1:4396\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        byte[] full = new byte[headerBytes.Length + bodyBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, full, 0, headerBytes.Length);
        Buffer.BlockCopy(bodyBytes, 0, full, headerBytes.Length, bodyBytes.Length);

        using var ms = new MemoryStream(full);
        ApiRequest? req = HttpWireCodec.TryParseRequest(ms, out string? error);

        Assert.Null(error);
        Assert.NotNull(req);
        Assert.Equal("POST", req!.Method);
        Assert.Equal("/api/v1/abyss-sl/rules/nether1", req.Path);
        Assert.Equal("bar baz", req.Query["foo"]);
        Assert.Equal("42", req.Query["id"]);
        Assert.Equal(jsonBody, req.Body);
    }

    [Fact]
    public void FormatResponse_SetsByteLengthAndCorsHeaders()
    {
        string body = "{\"name\":\"鉴定透镜\"}";
        byte[] wire = HttpWireCodec.FormatResponse(new ApiResponse(201, body));
        string text = Encoding.UTF8.GetString(wire);

        Assert.StartsWith("HTTP/1.1 201 Created\r\n", text);
        Assert.Contains($"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n", text);
        Assert.Contains("Access-Control-Allow-Origin: *\r\n", text);
        Assert.EndsWith(body, text);
    }
}
