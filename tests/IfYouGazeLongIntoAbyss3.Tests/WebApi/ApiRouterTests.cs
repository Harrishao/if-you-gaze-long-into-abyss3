using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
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
        _backend = new FakeBackend(
            Path.Combine(_tempDir, "rules.json"),
            Path.Combine(_tempDir, "code-policy.json"),
            Path.Combine(_tempDir, "general-sl-condition.json"));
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

    [Theory]
    [InlineData("http://tauri.localhost", 200)]
    [InlineData("http://127.0.0.1:1430", 200)]
    [InlineData("https://example.com", 403)]
    [InlineData("null", 403)]
    public void ReappraisalBrowserOrigin(string origin, int expected)
    {
        var bytes = Encoding.ASCII.GetBytes($"GET /api/v1/reappraisal/status HTTP/1.1\r\nOrigin: {origin}\r\n\r\n");
        using var stream = new MemoryStream(bytes);
        var request = HttpWireCodec.TryParseRequest(stream, out _);
        Assert.Equal(expected, _router.Handle(request!).StatusCode);
    }

    [Fact]
    public void ReappraisalRoutesRequireExplicitStartAndRejectStaleTarget()
    {
        ApiResponse Send(string action, string method = "POST", string body = "") =>
            _router.Handle(new ApiRequest(method, "/api/v1/reappraisal/" + action, EmptyQuery(), body));
        Assert.Equal(200, Send("status", "GET").StatusCode);
        Assert.Equal(405, Send("start", "GET").StatusCode);
        Assert.Equal(400, Send("start", body: "{}").StatusCode);
        var plan = new WashPlan("stale", new[] {111}, 2, 3, 0);
        Assert.Equal(409, Send("start", body: JsonSerializer.Serialize(plan, SlJsonOptions.Compact)).StatusCode);
        Assert.Contains("\"active\":true", Send("start", body: JsonSerializer.Serialize(plan with {Key="ok"}, SlJsonOptions.Compact)).BodyJson);
        Assert.Contains("\"active\":false", Send("stop").BodyJson);
    }

    [Fact]
    public void EventClearingRoutes_CoverStatusEventsSettingsStartStopAndConflicts()
    {
        ApiResponse statusResp = _router.Handle(new ApiRequest("GET", "/api/v1/status", EmptyQuery(), ""));
        Assert.Equal(200, statusResp.StatusCode);
        Assert.Contains("\"eventClearing\"", statusResp.BodyJson);

        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/status", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/events", EmptyQuery(), "")).StatusCode);

        ApiResponse eventsResp = _router.Handle(new ApiRequest("GET", "/api/v1/event-clearing/events", EmptyQuery(), ""));
        Assert.Equal(200, eventsResp.StatusCode);
        Assert.Contains("\"events\"", eventsResp.BodyJson);

        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/event-clearing/settings", EmptyQuery(), "{\"skipStory\":\"yes\"}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/event-clearing/settings", EmptyQuery(), "[]")).StatusCode);
        ApiResponse setResp = _router.Handle(new ApiRequest("PUT", "/api/v1/event-clearing/settings", EmptyQuery(), "{\"skipStory\":true}"));
        Assert.Equal(200, setResp.StatusCode);
        Assert.Contains("\"skipStory\":true", setResp.BodyJson);

        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":0}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":\"300008\"}")).StatusCode);

        _backend.SimulateEventClearingOutcome = EventClearingStartResultKind.BlockedByGeneralSl;
        ApiResponse slConflict = _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":300008}"));
        Assert.Equal(409, slConflict.StatusCode);
        Assert.Contains("通用 SL", slConflict.BodyJson);

        _backend.SimulateEventClearingOutcome = EventClearingStartResultKind.AlreadyRunning;
        Assert.Equal(409, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":300008}")).StatusCode);

        _backend.SimulateEventClearingOutcome = EventClearingStartResultKind.InvalidEvent;
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":999999}")).StatusCode);

        _backend.SimulateEventClearingOutcome = EventClearingStartResultKind.NotReady;
        Assert.Equal(503, _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":300008}")).StatusCode);

        _backend.SimulateEventClearingOutcome = EventClearingStartResultKind.Started;
        ApiResponse startOk = _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/start", EmptyQuery(), "{\"eventId\":300008,\"skipStory\":false}"));
        Assert.Equal(200, startOk.StatusCode);
        Assert.Contains("\"status\":\"Running\"", startOk.BodyJson);
        Assert.Contains("\"skipStory\":false", startOk.BodyJson);

        ApiResponse stopOk = _router.Handle(new ApiRequest("POST", "/api/v1/event-clearing/stop", EmptyQuery(), "{\"reason\":\"manual\"}"));
        Assert.Equal(200, stopOk.StatusCode);
        Assert.Contains("\"status\":\"Stopped\"", stopOk.BodyJson);
    }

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
        Assert.Equal(
            new[] { "homeGifts", "idleRewards", "freeGems", "unionRequest", "encounterQuest", "disaster" },
            catalog.DailyTasks.ConvertAll(t => t.Key));
        Assert.Equal(
            new[] { "mission", "presentBox" },
            catalog.RewardTasks.ConvertAll(t => t.Key));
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
        Assert.NotNull(parsed.GeneralSl);
        Assert.True(doc.RootElement.TryGetProperty("generalSl", out JsonElement generalSl));
        Assert.Equal(JsonValueKind.Object, generalSl.ValueKind);
        Assert.NotNull(parsed.Automation);
        Assert.NotNull(parsed.Automation.Tasks);
        Assert.NotNull(parsed.Automation.RecentActivities);
    }

    [Fact]
    public void GeneralSlEndpoints_CoverStatusSettingsConditionAbortPreviewAndValidation()
    {
        // Status & method checks
        ApiResponse statusResp = _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/status", EmptyQuery(), ""));
        Assert.Equal(200, statusResp.StatusCode);
        GeneralSlStatusDto initial = JsonSerializer.Deserialize<GeneralSlStatusDto>(statusResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(initial.Enabled);
        Assert.False(initial.HasCondition);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/status", EmptyQuery(), "")).StatusCode);

        // Settings
        ApiResponse enableResp = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/settings", EmptyQuery(), """{"enabled":true}"""));
        Assert.Equal(200, enableResp.StatusCode);
        Assert.True(JsonSerializer.Deserialize<GeneralSlStatusDto>(enableResp.BodyJson, SlJsonOptions.Compact)!.Enabled);
        Assert.Equal(200, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/settings", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/settings", EmptyQuery(), """{"enabled":"yes"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/settings", EmptyQuery(), "[]")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/settings", EmptyQuery(), "")).StatusCode);

        // Abort
        ApiResponse abortResp = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/abort", EmptyQuery(), """{"reason":"手动停"}"""));
        Assert.Equal(200, abortResp.StatusCode);
        Assert.Equal("手动停", _backend.LastGeneralSlAbortReason);
        ApiResponse abortDefault = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/abort", EmptyQuery(), ""));
        Assert.Equal(200, abortDefault.StatusCode);
        Assert.Equal("通过 API 手动中止通用 SL", _backend.LastGeneralSlAbortReason);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/abort", EmptyQuery(), "")).StatusCode);

        // Condition GET / PUT (bare node) / PUT (wrapped) / PUT null / DELETE
        ApiResponse condGet0 = _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/condition", EmptyQuery(), ""));
        Assert.Equal(200, condGet0.StatusCode);
        Assert.Null(JsonSerializer.Deserialize<GeneralSlConditionDocument>(condGet0.BodyJson, SlJsonOptions.Compact)!.Condition);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/condition", EmptyQuery(), "{}")).StatusCode);

        string bareNode = """{"type":"item","contentIds":[14000500],"contentType":0,"minCount":1}""";
        ApiResponse putBare = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), bareNode));
        Assert.Equal(200, putBare.StatusCode);
        GeneralSlConditionDocument bareDoc = JsonSerializer.Deserialize<GeneralSlConditionDocument>(putBare.BodyJson, SlJsonOptions.Compact)!;
        Assert.NotNull(bareDoc.Condition);
        Assert.Null(bareDoc.Condition!.ContentType);
        Assert.True(JsonSerializer.Deserialize<GeneralSlStatusDto>(
            _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/status", EmptyQuery(), "")).BodyJson,
            SlJsonOptions.Compact)!.HasCondition);

        string wrappedNode = """{"condition":{"type":"or","children":[{"type":"item","contentIds":[14000500],"minCount":1}]}}""";
        ApiResponse putWrapped = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), wrappedNode));
        Assert.Equal(200, putWrapped.StatusCode);
        Assert.Equal(SlConditionTypes.Or, JsonSerializer.Deserialize<GeneralSlConditionDocument>(putWrapped.BodyJson, SlJsonOptions.Compact)!.Condition!.Type);

        // Invalid PUT payloads
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), "[]")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), """{"foo":1}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), """{"condition":"bad"}""")).StatusCode);

        ApiResponse invalidCond = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), """{"type":"item","contentIds":[],"minCount":0}"""));
        Assert.Equal(400, invalidCond.StatusCode);
        ApiErrorBody invalidErr = JsonSerializer.Deserialize<ApiErrorBody>(invalidCond.BodyJson, SlJsonOptions.Compact)!;
        Assert.NotNull(invalidErr.Details);
        Assert.True(invalidErr.Details!.Count >= 2);

        // Evaluate preview (virtual drops + stored condition, captureId, override condition, invalid override)
        string previewMatch = """
        {
          "source": "EncounterQuest",
          "questType": 5,
          "drops": [{ "contentType": 70, "contentId": 14000500, "amount": 1, "name": "炎之弓" }]
        }
        """;
        ApiResponse evalMatch = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), previewMatch));
        Assert.Equal(200, evalMatch.StatusCode);
        Assert.Equal(SlDecisionKind.Keep, JsonSerializer.Deserialize<GeneralSlEvaluationResult>(evalMatch.BodyJson, SlJsonOptions.Compact)!.Decision);

        string previewMiss = """
        {
          "source": "DisasterQuest",
          "questType": 4,
          "drops": [{ "contentType": 30, "contentId": 999, "amount": 1 }]
        }
        """;
        Assert.Equal(SlDecisionKind.Reroll, JsonSerializer.Deserialize<GeneralSlEvaluationResult>(
            _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), previewMiss)).BodyJson,
            SlJsonOptions.Compact)!.Decision);

        _backend.AddRecentCapture(new LootCaptureRecord
        {
            CaptureId = 88,
            Source = "EncounterQuest",
            QuestType = 5,
            QuestId = 55,
            StageType = 1,
            Drops = new List<LootDropEntry> { new() { ContentType = 70, ContentId = 14000500, Amount = 1 } }
        });
        ApiResponse evalCap = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), """{"captureId":88}"""));
        Assert.Equal(200, evalCap.StatusCode);
        Assert.Equal(SlDecisionKind.Keep, JsonSerializer.Deserialize<GeneralSlEvaluationResult>(evalCap.BodyJson, SlJsonOptions.Compact)!.Decision);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), """{"captureId":999}""")).StatusCode);

        string badOverride = """{"drops":[],"condition":{"type":"item","contentIds":[],"minCount":0}}""";
        ApiResponse badOverrideResp = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), badOverride));
        Assert.Equal(400, badOverrideResp.StatusCode);
        Assert.NotNull(JsonSerializer.Deserialize<ApiErrorBody>(badOverrideResp.BodyJson, SlJsonOptions.Compact)!.Details);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), "")).StatusCode);

        // PUT {"condition":null} clears condition, DELETE also clears condition
        ApiResponse putNull = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), """{"condition":null}"""));
        Assert.Equal(200, putNull.StatusCode);
        Assert.Null(JsonSerializer.Deserialize<GeneralSlConditionDocument>(putNull.BodyJson, SlJsonOptions.Compact)!.Condition);

        _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/condition", EmptyQuery(), bareNode));
        ApiResponse delResp = _router.Handle(new ApiRequest("DELETE", "/api/v1/general-sl/condition", EmptyQuery(), ""));
        Assert.Equal(200, delResp.StatusCode);
        Assert.Null(JsonSerializer.Deserialize<GeneralSlConditionDocument>(delResp.BodyJson, SlJsonOptions.Compact)!.Condition);
    }

    [Fact]
    public void GeneralSlRulesEndpoints_CoverCrudToggleCopyPreviewAndValidation()
    {
        ApiResponse getEmpty = _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/rules", EmptyQuery(), ""));
        Assert.Equal(200, getEmpty.StatusCode);
        GeneralSlRulesDocument doc0 = JsonSerializer.Deserialize<GeneralSlRulesDocument>(getEmpty.BodyJson, SlJsonOptions.Compact)!;
        Assert.Empty(doc0.Rules);
        Assert.Equal(405, _router.Handle(new ApiRequest("DELETE", "/api/v1/general-sl/rules", EmptyQuery(), "")).StatusCode);

        string createBody = """
        {
          "name": "炎之弓",
          "enabled": true,
          "condition": { "type": "item", "contentIds": [14000500], "contentType": 0, "minCount": 1 }
        }
        """;
        ApiResponse createdResp = _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/rules", EmptyQuery(), createBody));
        Assert.Equal(201, createdResp.StatusCode);
        GeneralSlRule created = JsonSerializer.Deserialize<GeneralSlRule>(createdResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(string.IsNullOrWhiteSpace(created.Id));
        Assert.Null(created.Condition!.ContentType);

        ApiResponse copyResp = _router.Handle(new ApiRequest("POST", $"/api/v1/general-sl/rules/{created.Id}/copy", EmptyQuery(), """{"newName":"魔石"}"""));
        Assert.Equal(201, copyResp.StatusCode);
        GeneralSlRule copied = JsonSerializer.Deserialize<GeneralSlRule>(copyResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("魔石", copied.Name);
        Assert.NotEqual(created.Id, copied.Id);

        string updateCopied = $$"""
        {
          "id": "{{copied.Id}}",
          "name": "魔石",
          "enabled": true,
          "condition": { "type": "item", "contentIds": [30001], "minCount": 1 }
        }
        """;
        ApiResponse updResp = _router.Handle(new ApiRequest("PUT", $"/api/v1/general-sl/rules/{copied.Id}", EmptyQuery(), updateCopied));
        Assert.Equal(200, updResp.StatusCode);

        GeneralSlStatusDto statusBoth = JsonSerializer.Deserialize<GeneralSlStatusDto>(
            _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/status", EmptyQuery(), "")).BodyJson,
            SlJsonOptions.Compact)!;
        Assert.Equal(2, statusBoth.RuleCount);
        Assert.Equal(2, statusBoth.EnabledRuleCount);
        Assert.True(statusBoth.HasCondition);

        // Evaluate preview against stored multi-rule set
        string previewReq = """
        {
          "source": "EncounterQuest",
          "questType": 5,
          "drops": [{ "contentType": 30, "contentId": 30001, "amount": 1 }]
        }
        """;
        GeneralSlEvaluationResult evalHit = JsonSerializer.Deserialize<GeneralSlEvaluationResult>(
            _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), previewReq)).BodyJson,
            SlJsonOptions.Compact)!;
        Assert.Equal(SlDecisionKind.Keep, evalHit.Decision);
        Assert.Equal(new[] { "魔石" }, evalHit.MatchedRuleNames);

        // Evaluate preview with override rules array
        string overridePreview = """
        {
          "source": "EncounterQuest",
          "questType": 5,
          "drops": [{ "contentType": 30, "contentId": 999, "amount": 1 }],
          "rules": [
            { "name": "临时规则", "enabled": true, "condition": { "type": "item", "contentIds": [999], "minCount": 1 } }
          ]
        }
        """;
        GeneralSlEvaluationResult evalOverride = JsonSerializer.Deserialize<GeneralSlEvaluationResult>(
            _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/evaluate-preview", EmptyQuery(), overridePreview)).BodyJson,
            SlJsonOptions.Compact)!;
        Assert.Equal(SlDecisionKind.Keep, evalOverride.Decision);
        Assert.Equal(new[] { "临时规则" }, evalOverride.MatchedRuleNames);

        // Toggle off & validation checks
        ApiResponse patchResp = _router.Handle(new ApiRequest("PATCH", $"/api/v1/general-sl/rules/{copied.Id}/enabled", EmptyQuery(), """{"enabled":false}"""));
        Assert.Equal(200, patchResp.StatusCode);
        Assert.False(JsonSerializer.Deserialize<GeneralSlRule>(patchResp.BodyJson, SlJsonOptions.Compact)!.Enabled);
        Assert.Equal(400, _router.Handle(new ApiRequest("PATCH", $"/api/v1/general-sl/rules/{copied.Id}/enabled", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("PATCH", "/api/v1/general-sl/rules/missing/enabled", EmptyQuery(), """{"enabled":true}""")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/rules/missing", EmptyQuery(), updateCopied)).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("DELETE", "/api/v1/general-sl/rules/missing", EmptyQuery(), "")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/rules/missing/copy", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/general-sl/rules", EmptyQuery(), """{"name":"坏","condition":{"type":"item","contentIds":[],"minCount":0}}""")).StatusCode);

        // PUT replace (both array and wrapped)
        string replaceBody = """
        { "rules": [{ "id": "x1", "name": "替换规则", "enabled": true, "condition": { "type": "item", "contentIds": [777], "minCount": 1 } }] }
        """;
        ApiResponse replaceResp = _router.Handle(new ApiRequest("PUT", "/api/v1/general-sl/rules", EmptyQuery(), replaceBody));
        Assert.Equal(200, replaceResp.StatusCode);
        Assert.Single(JsonSerializer.Deserialize<GeneralSlRulesDocument>(replaceResp.BodyJson, SlJsonOptions.Compact)!.Rules);

        ApiResponse delResp = _router.Handle(new ApiRequest("DELETE", "/api/v1/general-sl/rules/x1", EmptyQuery(), ""));
        Assert.Equal(200, delResp.StatusCode);
        Assert.Empty(JsonSerializer.Deserialize<GeneralSlRulesDocument>(
            _router.Handle(new ApiRequest("GET", "/api/v1/general-sl/rules", EmptyQuery(), "")).BodyJson,
            SlJsonOptions.Compact)!.Rules);
    }

    [Fact]
    public void AutomationEndpoints_CoverStatusSettingsStartStopAndValidation()
    {
        ApiResponse statusResp = _router.Handle(new ApiRequest("GET", "/api/v1/automation/status", EmptyQuery(), ""));
        Assert.Equal(200, statusResp.StatusCode);
        AutomationStatusDto initial = JsonSerializer.Deserialize<AutomationStatusDto>(statusResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("Idle", initial.Status);
        Assert.True(initial.Tasks.HomeGifts);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/automation/status", EmptyQuery(), "")).StatusCode);

        // Partial update preserves unspecified fields.
        ApiResponse patchResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/automation/settings",
            EmptyQuery(),
            """{"homeGifts":false,"disaster":false,"autoDismissPopups":true}"""));
        Assert.Equal(200, patchResp.StatusCode);
        AutomationStatusDto patched = JsonSerializer.Deserialize<AutomationStatusDto>(patchResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(patched.Tasks.HomeGifts);
        Assert.False(patched.Tasks.Disaster);
        Assert.True(patched.Tasks.IdleRewards);
        Assert.True(patched.AutoDismissPopupsEnabled);

        // Empty body is treated as no-op patch.
        Assert.Equal(200, _router.Handle(new ApiRequest("PUT", "/api/v1/automation/settings", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/automation/settings", EmptyQuery(), """{"homeGifts":"yes"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/automation/settings", EmptyQuery(), "[]")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/automation/settings", EmptyQuery(), "null")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/automation/settings", EmptyQuery(), "{bad")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/automation/settings", EmptyQuery(), "")).StatusCode);

        // Start dailyRoutine (case-insensitive)
        ApiResponse startDaily = _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"DAILYROUTINE"}"""));
        Assert.Equal(200, startDaily.StatusCode);
        AutomationStatusDto started = JsonSerializer.Deserialize<AutomationStatusDto>(startDaily.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("Running", started.Status);
        Assert.Equal("DailyRoutine", started.CurrentFlow);
        Assert.Equal(1, started.RunSeq);

        // Already running -> 409
        ApiResponse conflict = _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"rewardClaim"}"""));
        Assert.Equal(409, conflict.StatusCode);

        // Stop with default reason and verify idempotency
        ApiResponse stopDefault = _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), ""));
        Assert.Equal(200, stopDefault.StatusCode);
        AutomationStatusDto stopped = JsonSerializer.Deserialize<AutomationStatusDto>(stopDefault.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("Stopped", stopped.Status);
        Assert.Equal("通过 API 手动停止", stopped.StatusMessage);

        ApiResponse stopCustom = _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), """{"reason":"临时接管"}"""));
        Assert.Equal(200, stopCustom.StatusCode);
        Assert.Equal("临时接管", _backend.LastAutomationStopReason);

        // Start rewardClaim after stop
        ApiResponse startReward = _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"rewardClaim"}"""));
        Assert.Equal(200, startReward.StatusCode);
        Assert.Equal("RewardClaim", JsonSerializer.Deserialize<AutomationStatusDto>(startReward.BodyJson, SlJsonOptions.Compact)!.CurrentFlow);

        // NotReady -> 503
        _backend.SimulateAutomationNotReady = true;
        ApiResponse notReady = _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"dailyRoutine"}"""));
        Assert.Equal(503, notReady.StatusCode);
        _backend.SimulateAutomationNotReady = false;

        // Invalid start/stop payloads & methods
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"0"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"unknown"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), "{bad")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/automation/start", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/automation/stop", EmptyQuery(), "")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("GET", "/api/v1/automation/missing", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AutomationCheckpointEndpoints_CoverResumeDiscardStatusAndValidation()
    {
        // Initially no checkpoint
        ApiResponse status0 = _router.Handle(new ApiRequest("GET", "/api/v1/automation/status", EmptyQuery(), ""));
        Assert.Equal(200, status0.StatusCode);
        AutomationStatusDto dto0 = JsonSerializer.Deserialize<AutomationStatusDto>(status0.BodyJson, SlJsonOptions.Compact)!;
        Assert.False(dto0.HasDailyCheckpoint);
        Assert.Null(dto0.DailyCheckpoint);

        // Resume with no checkpoint -> 404
        Assert.Equal(404, _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "")).StatusCode);
        // Discard with no checkpoint -> 200 idempotent
        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), "")).StatusCode);

        // Method & payload validation
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/automation/resume", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/automation/discard", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "[]")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "{bad")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), "{bad")).StatusCode);

        // Start & stop dailyRoutine -> creates checkpoint visible on /status & /automation/status
        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"dailyRoutine"}""")).StatusCode);
        Assert.Equal(409, _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "")).StatusCode);
        Assert.Equal(409, _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), "")).StatusCode);

        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), """{"reason":"临时暂停"}""")).StatusCode);
        ApiResponse fullStatusResp = _router.Handle(new ApiRequest("GET", "/api/v1/status", EmptyQuery(), ""));
        Assert.Equal(200, fullStatusResp.StatusCode);
        PluginStatusResponse fullStatus = JsonSerializer.Deserialize<PluginStatusResponse>(fullStatusResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.True(fullStatus.Automation.HasDailyCheckpoint);
        Assert.Equal("临时暂停", fullStatus.Automation.DailyCheckpoint!.Reason);

        // Resume -> 200 and clears checkpoint in FakeBackend
        ApiResponse resumeResp = _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "{}"));
        Assert.Equal(200, resumeResp.StatusCode);
        AutomationStatusDto resumed = JsonSerializer.Deserialize<AutomationStatusDto>(resumeResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal("Running", resumed.Status);
        Assert.False(resumed.HasDailyCheckpoint);
        Assert.Equal(2, resumed.RunSeq);

        // Stop again and discard with default & custom reasons
        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), "")).StatusCode);
        ApiResponse discardDefault = _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), ""));
        Assert.Equal(200, discardDefault.StatusCode);
        Assert.Equal("通过 API 放弃日常断点", _backend.LastAutomationDiscardReason);
        Assert.False(JsonSerializer.Deserialize<AutomationStatusDto>(discardDefault.BodyJson, SlJsonOptions.Compact)!.HasDailyCheckpoint);

        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/start", EmptyQuery(), """{"flow":"dailyRoutine"}""")).StatusCode);
        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/stop", EmptyQuery(), "")).StatusCode);
        Assert.Equal(200, _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), """{"reason":"手动清空"}""")).StatusCode);
        Assert.Equal("手动清空", _backend.LastAutomationDiscardReason);

        // NotReady -> 503
        _backend.SimulateAutomationNotReady = true;
        Assert.Equal(503, _router.Handle(new ApiRequest("POST", "/api/v1/automation/resume", EmptyQuery(), "")).StatusCode);
        Assert.Equal(503, _router.Handle(new ApiRequest("POST", "/api/v1/automation/discard", EmptyQuery(), "")).StatusCode);
        _backend.SimulateAutomationNotReady = false;
    }

    [Fact]
    public void LogsEndpoints_FilterSearchCursorClearAndValidate()
    {
        _backend.LogBuffer.Append(PluginLogLevel.Info, "Plugin loaded");
        _backend.LogBuffer.Append(PluginLogLevel.Warn, "Action retry");
        _backend.LogBuffer.Append(PluginLogLevel.Error, "Hook failed");
        _backend.LogBuffer.Append(PluginLogLevel.Info, "Automation retry started");

        ApiResponse defaultResp = _router.Handle(new ApiRequest("GET", "/api/v1/logs", EmptyQuery(), ""));
        Assert.Equal(200, defaultResp.StatusCode);
        PluginLogQueryResult all = JsonSerializer.Deserialize<PluginLogQueryResult>(defaultResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(4, all.Count);
        Assert.Equal(4, all.TotalBuffered);
        Assert.Equal(4, all.LatestId);

        var filteredQuery = EmptyQuery();
        filteredQuery["level"] = "warn,error";
        filteredQuery["search"] = "retry";
        ApiResponse filteredResp = _router.Handle(new ApiRequest("GET", "/api/v1/logs", filteredQuery, ""));
        Assert.Equal(200, filteredResp.StatusCode);
        PluginLogQueryResult filtered = JsonSerializer.Deserialize<PluginLogQueryResult>(filteredResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(1, filtered.Count);
        Assert.Equal("Action retry", filtered.Items[0].Message);

        var cursorQuery = EmptyQuery();
        cursorQuery["afterId"] = "2";
        cursorQuery["limit"] = "1";
        ApiResponse cursorResp = _router.Handle(new ApiRequest("GET", "/api/v1/logs", cursorQuery, ""));
        Assert.Equal(200, cursorResp.StatusCode);
        PluginLogQueryResult cursorResult = JsonSerializer.Deserialize<PluginLogQueryResult>(cursorResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Single(cursorResult.Items);
        Assert.Equal(3, cursorResult.Items[0].Id);

        // Validation errors & method checks
        var badLevel = EmptyQuery();
        badLevel["level"] = "debug";
        Assert.Equal(400, _router.Handle(new ApiRequest("GET", "/api/v1/logs", badLevel, "")).StatusCode);
        var badLimit = EmptyQuery();
        badLimit["limit"] = "0";
        Assert.Equal(400, _router.Handle(new ApiRequest("GET", "/api/v1/logs", badLimit, "")).StatusCode);
        var badAfter = EmptyQuery();
        badAfter["afterId"] = "-1";
        Assert.Equal(400, _router.Handle(new ApiRequest("GET", "/api/v1/logs", badAfter, "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/logs", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/logs/clear", EmptyQuery(), "")).StatusCode);
        Assert.Equal(404, _router.Handle(new ApiRequest("GET", "/api/v1/logs/unknown", EmptyQuery(), "")).StatusCode);

        // Clear preserves monotonic latestId
        ApiResponse clearResp = _router.Handle(new ApiRequest("POST", "/api/v1/logs/clear", EmptyQuery(), ""));
        Assert.Equal(200, clearResp.StatusCode);
        PluginLogQueryResult cleared = JsonSerializer.Deserialize<PluginLogQueryResult>(clearResp.BodyJson, SlJsonOptions.Compact)!;
        Assert.Equal(0, cleared.Count);
        Assert.Equal(0, cleared.TotalBuffered);
        Assert.Equal(4, cleared.LatestId);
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
    public void AbyssCodeCatalog_IgnoresExportFlagAndRejectsNonGet()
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
        Assert.False(_backend.LastCatalogExportToDisk);

        var qOne = EmptyQuery();
        qOne["export"] = "1";
        ApiResponse exportOneResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", qOne, ""));
        Assert.Equal(200, exportOneResp.StatusCode);
        Assert.False(_backend.LastCatalogExportToDisk);

        var qFalse = EmptyQuery();
        qFalse["export"] = "false";
        ApiResponse exportFalseResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/catalog", qFalse, ""));
        Assert.Equal(200, exportFalseResp.StatusCode);
        Assert.False(_backend.LastCatalogExportToDisk);

        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/catalog", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssNavSettings_CodePickerObserveOnly_TogglePreserveAndValidate()
    {
        ApiResponse enableResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"codePickerObserveOnly":true}"""));
        Assert.Equal(200, enableResp.StatusCode);
        AbyssNavStatusSnapshot enabledSnap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(enableResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.True(enabledSnap.CodePickerObserveOnly);

        // Omitting codePickerObserveOnly must preserve existing value.
        ApiResponse omitResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"enabled":true}"""));
        Assert.Equal(200, omitResp.StatusCode);
        AbyssNavStatusSnapshot omitSnap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(omitResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.True(omitSnap.Enabled);
        Assert.True(omitSnap.CodePickerObserveOnly);

        // Setting false turns it back off.
        ApiResponse disableResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/settings",
            EmptyQuery(),
            """{"codePickerObserveOnly":false}"""));
        Assert.Equal(200, disableResp.StatusCode);
        AbyssNavStatusSnapshot disabledSnap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(disableResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.False(disabledSnap.CodePickerObserveOnly);

        // Non-boolean value must fail with 400.
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"codePickerObserveOnly":"true"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/settings", EmptyQuery(), """{"codePickerObserveOnly":1}""")).StatusCode);

        // Status endpoints expose the flag.
        ApiResponse statusResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/status", EmptyQuery(), ""));
        Assert.Equal(200, statusResp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(statusResp.BodyJson);
        Assert.True(doc.RootElement.TryGetProperty("codePickerObserveOnly", out JsonElement observeProp));
        Assert.Equal(JsonValueKind.False, observeProp.ValueKind);
    }

    [Fact]
    public void AbyssCodePolicy_GetPutValidationWarningsAndMethods()
    {
        ApiResponse getResp = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), ""));
        Assert.Equal(200, getResp.StatusCode);
        AbyssCodePolicyDocument initial = JsonSerializer.Deserialize<AbyssCodePolicyDocument>(getResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.True(initial.Profiles.ContainsKey("nether1"));
        Assert.True(initial.Profiles.ContainsKey("nether2"));

        // Valid write with warning (rerollThreshold < declineThreshold).
        AbyssCodePolicyDocument warningDoc = initial.Clone();
        warningDoc.ActivePresetIds.Remove("nether1"); // Exercise the legacy direct profile write.
        warningDoc.Profiles["nether1"].Effects.Attack = 45.0;
        warningDoc.Profiles["nether1"].Advanced.RerollThreshold = 1.0;
        warningDoc.Profiles["nether1"].Advanced.DeclineThreshold = 5.0;
        string warningJson = JsonSerializer.Serialize(warningDoc, AbyssCodeJsonOptions.Compact);

        ApiResponse putResp = _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), warningJson));
        Assert.Equal(200, putResp.StatusCode);
        CodePolicyWriteResponse written = JsonSerializer.Deserialize<CodePolicyWriteResponse>(putResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal(45.0, written.Document.Profiles["nether1"].Effects.Attack);
        Assert.NotEmpty(written.Warnings);

        // Decreasing levelMultipliers -> 400 with details.
        AbyssCodePolicyDocument decDoc = initial.Clone();
        decDoc.Profiles["nether2"].Advanced.LevelMultipliers = new[] { 1.0, 2.5, 2.0, 3.0 };
        ApiResponse decResp = _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), JsonSerializer.Serialize(decDoc, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(400, decResp.StatusCode);
        ApiErrorBody decErr = JsonSerializer.Deserialize<ApiErrorBody>(decResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.NotNull(decErr.Details);
        Assert.Contains(decErr.Details!, d => d.Contains("non-decreasing", StringComparison.OrdinalIgnoreCase));

        // Pin/Ban intersection -> 400 with details.
        AbyssCodePolicyDocument overlapDoc = initial.Clone();
        overlapDoc.Profiles["nether1"].PinIds = new List<long> { 10001 };
        overlapDoc.Profiles["nether1"].BanIds = new List<long> { 10001 };
        ApiResponse overlapResp = _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), JsonSerializer.Serialize(overlapDoc, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(400, overlapResp.StatusCode);
        ApiErrorBody overlapErr = JsonSerializer.Deserialize<ApiErrorBody>(overlapResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.NotNull(overlapErr.Details);
        Assert.Contains(overlapErr.Details!, d => d.Contains("intersect", StringComparison.OrdinalIgnoreCase));

        // Literal NaN in JSON -> 400.
        string nanJson = warningJson.Replace("\"attack\":45", "\"attack\":NaN", StringComparison.Ordinal);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), nanJson)).StatusCode);

        // Empty body and disallowed methods.
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("DELETE", "/api/v1/abyss-nav/codes/policy", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssCodePolicyProfile_GetPutModesAndErrors()
    {
        ApiResponse getN1 = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/policy/nether1", EmptyQuery(), ""));
        Assert.Equal(200, getN1.StatusCode);
        AbyssCodePolicyProfile n1 = JsonSerializer.Deserialize<AbyssCodePolicyProfile>(getN1.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.True(n1.Enabled);

        ApiResponse getN2 = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/policy/nether2", EmptyQuery(), ""));
        Assert.Equal(200, getN2.StatusCode);
        AbyssCodePolicyProfile n2 = JsonSerializer.Deserialize<AbyssCodePolicyProfile>(getN2.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.False(n2.Enabled);

        n2.Effects.SkillDamageUp = 55.0;
        n2.PinIds = new List<long> { 110001 };
        n2.AllowedCategories = new List<int>(); // triggers empty category warning
        ApiResponse putN2 = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/codes/policy/nether2",
            EmptyQuery(),
            JsonSerializer.Serialize(n2, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, putN2.StatusCode);
        CodePolicyProfileWriteResponse savedN2 = JsonSerializer.Deserialize<CodePolicyProfileWriteResponse>(putN2.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("nether2", savedN2.Mode);
        Assert.Equal(55.0, savedN2.Profile.Effects.SkillDamageUp);
        Assert.Equal(new[] { 110001L }, savedN2.Profile.PinIds);
        Assert.NotEmpty(savedN2.Warnings);

        // Wrong-mode code ID rejected by catalog validation.
        n2.PinIds = new List<long> { 10001 }; // nether1 ID
        ApiResponse wrongModeIdResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/codes/policy/nether2",
            EmptyQuery(),
            JsonSerializer.Serialize(n2, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(400, wrongModeIdResp.StatusCode);

        Assert.Equal(400, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/policy/nether9", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy/nether9", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("PUT", "/api/v1/abyss-nav/codes/policy/nether1", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy/nether1", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("DELETE", "/api/v1/abyss-nav/codes/policy/nether1", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssCodePolicyCopy_IsolatesListsPreservesEnabledAndRejectsSameMode()
    {
        // Seed distinct enabled/pin/ban/weights on nether1 and nether2.
        AbyssCodePolicyProfile n1 = _backend.GetAbyssCodePolicyProfile(AbyssMode.Nether1);
        n1.Enabled = true;
        n1.PinIds = new List<long> { 10001 };
        n1.BanIds = new List<long> { 40024 };
        n1.Effects.Attack = 77.0;
        Assert.True(_backend.UpdateAbyssCodePolicyProfile(AbyssMode.Nether1, n1, out _, out _, out _));

        AbyssCodePolicyProfile n2 = _backend.GetAbyssCodePolicyProfile(AbyssMode.Nether2);
        n2.Enabled = false;
        n2.PinIds = new List<long> { 110001 };
        n2.BanIds = new List<long> { 150001 };
        n2.Effects.Attack = 10.0;
        Assert.True(_backend.UpdateAbyssCodePolicyProfile(AbyssMode.Nether2, n2, out _, out _, out _));

        // Same mode / missing / invalid targetMode -> 400.
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy/nether1/copy", EmptyQuery(), """{"targetMode":"nether1"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy/nether1/copy", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy/nether1/copy", EmptyQuery(), """{"targetMode":"nether9"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/policy/nether9/copy", EmptyQuery(), """{"targetMode":"nether2"}""")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/policy/nether1/copy", EmptyQuery(), "")).StatusCode);

        // Cross-mode copy without clearLists preserves target enabled and target pin/ban lists.
        ApiResponse copyKeepResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/policy/nether1/copy",
            EmptyQuery(),
            """{"targetMode":"nether2","clearLists":false}"""));
        Assert.Equal(200, copyKeepResp.StatusCode);
        CodePolicyCopyResponse copyKeep = JsonSerializer.Deserialize<CodePolicyCopyResponse>(copyKeepResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("nether1", copyKeep.SourceMode);
        Assert.Equal("nether2", copyKeep.TargetMode);
        Assert.False(copyKeep.Profile.Enabled);
        Assert.Equal(77.0, copyKeep.Profile.Effects.Attack);
        Assert.Equal(new[] { 110001L }, copyKeep.Profile.PinIds);
        Assert.Equal(new[] { 150001L }, copyKeep.Profile.BanIds);

        // Cross-mode copy with clearLists: true clears target pin/ban lists while still preserving enabled.
        ApiResponse copyClearResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/policy/nether1/copy",
            EmptyQuery(),
            """{"targetMode":"nether2","clearLists":true}"""));
        Assert.Equal(200, copyClearResp.StatusCode);
        CodePolicyCopyResponse copyClear = JsonSerializer.Deserialize<CodePolicyCopyResponse>(copyClearResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.False(copyClear.Profile.Enabled);
        Assert.Empty(copyClear.Profile.PinIds);
        Assert.Empty(copyClear.Profile.BanIds);
        Assert.Equal(77.0, copyClear.Profile.Effects.Attack);
    }

    [Fact]
    public void AbyssCodePresets_CrudAndCrossModeApply_FlowEndToEnd()
    {
        ApiResponse listInit = _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/presets", EmptyQuery(), ""));
        Assert.Equal(200, listInit.StatusCode);
        CodePresetsListResponse initialList = JsonSerializer.Deserialize<CodePresetsListResponse>(listInit.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal(initialList.Items.Count, initialList.Count);
        Assert.NotEmpty(initialList.Items);

        // Create preset tied to nether1.
        AbyssCodePolicyProfile presetProfile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        presetProfile.PinIds = new List<long> { 10001 };
        presetProfile.BanIds = new List<long> { 40024 };
        presetProfile.Effects.DamageUp = 88.0;
        presetProfile.Advanced.RerollThreshold = 2.0;
        presetProfile.Advanced.DeclineThreshold = 4.0; // triggers warning

        var newPreset = new AbyssCodePolicyPreset
        {
            Id = "preset-n1-burst",
            Name = "一深渊爆发",
            Description = "测试预设",
            SourceMode = "nether1",
            Profile = presetProfile
        };

        ApiResponse createResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/presets",
            EmptyQuery(),
            JsonSerializer.Serialize(newPreset, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(201, createResp.StatusCode);
        CodePresetWriteResponse created = JsonSerializer.Deserialize<CodePresetWriteResponse>(createResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("preset-n1-burst", created.Preset.Id);
        Assert.NotEmpty(created.Warnings);

        // Duplicate ID -> 400.
        ApiResponse dupResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/presets",
            EmptyQuery(),
            JsonSerializer.Serialize(newPreset, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(400, dupResp.StatusCode);
        ApiErrorBody dupErr = JsonSerializer.Deserialize<ApiErrorBody>(dupResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.NotNull(dupErr.Details);

        // Update preset -> 200; missing -> 404; invalid -> 400.
        newPreset.Name = "一深渊爆发 v2";
        ApiResponse updateResp = _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/codes/presets/preset-n1-burst",
            EmptyQuery(),
            JsonSerializer.Serialize(newPreset, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, updateResp.StatusCode);
        CodePresetWriteResponse updated = JsonSerializer.Deserialize<CodePresetWriteResponse>(updateResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("一深渊爆发 v2", updated.Preset.Name);

        Assert.Equal(404, _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/codes/presets/does-not-exist",
            EmptyQuery(),
            JsonSerializer.Serialize(newPreset, AbyssCodeJsonOptions.Compact))).StatusCode);

        AbyssCodePolicyPreset badPreset = newPreset.Clone();
        badPreset.Name = "";
        Assert.Equal(400, _router.Handle(new ApiRequest(
            "PUT",
            "/api/v1/abyss-nav/codes/presets/preset-n1-burst",
            EmptyQuery(),
            JsonSerializer.Serialize(badPreset, AbyssCodeJsonOptions.Compact))).StatusCode);

        // Prepare nether2 with its own enabled=false and pin/ban lists.
        AbyssCodePolicyProfile n2 = _backend.GetAbyssCodePolicyProfile(AbyssMode.Nether2);
        n2.Enabled = false;
        n2.PinIds = new List<long> { 110001 };
        n2.BanIds = new List<long> { 150001 };
        Assert.True(_backend.UpdateAbyssCodePolicyProfile(AbyssMode.Nether2, n2, out _, out _, out _));

        // Cross-mode apply preserves nether2 enabled=false and its lists while warning about skipped nether1 IDs.
        ApiResponse applyResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/presets/preset-n1-burst/apply",
            EmptyQuery(),
            """{"targetMode":"nether2","clearLists":false}"""));
        Assert.Equal(200, applyResp.StatusCode);
        CodePresetApplyResponse applied = JsonSerializer.Deserialize<CodePresetApplyResponse>(applyResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("preset-n1-burst", applied.PresetId);
        Assert.Equal("nether2", applied.TargetMode);
        Assert.False(applied.Profile.Enabled);
        Assert.Equal(88.0, applied.Profile.Effects.DamageUp);
        Assert.Equal(new[] { 110001L }, applied.Profile.PinIds);
        Assert.Equal(new[] { 150001L }, applied.Profile.BanIds);
        Assert.NotEmpty(applied.Warnings);

        Assert.Equal(404, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/presets/missing/apply", EmptyQuery(), """{"targetMode":"nether2"}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/presets/preset-n1-burst/apply", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/presets/preset-n1-burst/apply", EmptyQuery(), """{"targetMode":"nether9"}""")).StatusCode);

        // Delete preset -> 200; delete missing -> 404.
        ApiResponse delResp = _router.Handle(new ApiRequest("DELETE", "/api/v1/abyss-nav/codes/presets/preset-n1-burst", EmptyQuery(), ""));
        Assert.Equal(200, delResp.StatusCode);
        Assert.Contains("\"deletedId\":\"preset-n1-burst\"", delResp.BodyJson);
        Assert.Equal(404, _router.Handle(new ApiRequest("DELETE", "/api/v1/abyss-nav/codes/presets/preset-n1-burst", EmptyQuery(), "")).StatusCode);

        // Method checks across all preset routes.
        Assert.Equal(405, _router.Handle(new ApiRequest("DELETE", "/api/v1/abyss-nav/codes/presets", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/presets/preset-default-combat", EmptyQuery(), "")).StatusCode);
        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/presets/preset-default-combat/apply", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssCodeResume_ReturnsSnapshotAndRejectsNonPost()
    {
        ApiResponse resp = _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/resume", EmptyQuery(), ""));
        Assert.Equal(200, resp.StatusCode);
        Assert.Equal(1, _backend.ResumeCodePickerCallCount);
        AbyssNavStatusSnapshot snap = JsonSerializer.Deserialize<AbyssNavStatusSnapshot>(resp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal("已恢复自动抓码", snap.StatusMessage);

        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/resume", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void AbyssCodeEvaluatePreview_SupportsCodeIdsCandidatesOverridesAndFlags()
    {
        // 1. Default mode (nether1) with codeIds.
        ApiResponse byIdsResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            """{"codeIds":[10001,10002,40024]}"""));
        Assert.Equal(200, byIdsResp.StatusCode);
        AbyssCodeEvaluationResult byIds = JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(byIdsResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal(AbyssCodeDecisionKind.Select, byIds.Decision.DecisionKind);
        Assert.Equal(10001L, byIds.Decision.SelectedCodeId);

        // 2. Override the default pin without mutating the stored policy.
        AbyssCodePolicyProfile pinOverride = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        pinOverride.PinIds = new List<long> { 10002 };
        var overrideReq = new CodeEvaluatePreviewRequest
        {
            Mode = "nether1",
            Profile = pinOverride,
            CodeIds = new List<long> { 10001, 10002 }
        };
        ApiResponse overrideResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(overrideReq, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, overrideResp.StatusCode);
        AbyssCodeEvaluationResult overrideEval = JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(overrideResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.Equal(10002L, overrideEval.Decision.SelectedCodeId);
        Assert.Equal(new[] { 30024L }, _backend.GetAbyssCodePolicyProfile(AbyssMode.Nether1).PinIds);

        // 3. Nether2 candidates with owned upgrade + partyMembers + allowHappeningAsReplaceSource.
        var n2Req = new CodeEvaluatePreviewRequest
        {
            Mode = "nether2",
            Candidates = new List<AbyssCodeCandidateSnapshot>
            {
                new() { SlotIndex = 0, CodeId = 110001, OwnedLevel = 1, GrantPreviewLevel = 2, CanLevelUp = true, IsInteractable = true },
                new() { SlotIndex = 1, CodeId = 110002, OwnedLevel = 0, GrantPreviewLevel = 1, CanLevelUp = false, IsInteractable = true }
            },
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 110001, Level = 1, MaxLevel = 4, Category = 1, TabIndex = 0, ModelIndex = 0 },
                new() { CodeId = 150001, Level = 1, MaxLevel = 1, Category = 4, IsHappening = true, CanRemoveOnReplace = true, TabIndex = 3, ModelIndex = 0 }
            },
            MaxCodeCount = 2,
            PartyMembers = new List<AbyssPartyMemberSnapshot>
            {
                new() { PartyIndex = 0, CharacterId = 1, PartyPosition = 1, IsAlive = true, ElementType = 1, ManaType = 1 }
            },
            AllowHappeningAsReplaceSource = true
        };
        ApiResponse n2Resp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(n2Req, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, n2Resp.StatusCode);
        AbyssCodeEvaluationResult n2Eval = JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(n2Resp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.True(n2Eval.PartyCoverage.IsSnapshotValid);
        Assert.Equal(2, n2Eval.Candidates.Count);
        Assert.Contains(n2Eval.Candidates, c => c.CodeId == 110001 && !c.RequiresReplace);

        // 4. Permission flags: reroll threshold triggers Reroll when canReroll=true; Decline when canReroll=false & canDecline=true & !isForcedGrant.
        AbyssCodePolicyProfile highThresh = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        highThresh.Advanced.RerollThreshold = 500.0;
        highThresh.Advanced.DeclineThreshold = 500.0;
        var rerollReq = new CodeEvaluatePreviewRequest
        {
            Mode = "nether1",
            Profile = highThresh,
            CodeIds = new List<long> { 10002 },
            CanReroll = true,
            RemainingReroll = 2,
            CanDecline = true,
            IsForcedGrant = false
        };
        ApiResponse rerollResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(rerollReq, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, rerollResp.StatusCode);
        Assert.Equal(AbyssCodeDecisionKind.Reroll, JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(rerollResp.BodyJson, AbyssCodeJsonOptions.Compact)!.Decision.DecisionKind);

        rerollReq.CanReroll = false;
        rerollReq.RemainingReroll = 0;
        ApiResponse declineResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(rerollReq, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, declineResp.StatusCode);
        Assert.Equal(AbyssCodeDecisionKind.Decline, JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(declineResp.BodyJson, AbyssCodeJsonOptions.Compact)!.Decision.DecisionKind);

        rerollReq.IsForcedGrant = true;
        ApiResponse forcedResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(rerollReq, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(200, forcedResp.StatusCode);
        Assert.NotEqual(AbyssCodeDecisionKind.Decline, JsonSerializer.Deserialize<AbyssCodeEvaluationResult>(forcedResp.BodyJson, AbyssCodeJsonOptions.Compact)!.Decision.DecisionKind);

        // 5. Validation failures and method checks.
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/evaluate-preview", EmptyQuery(), "")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/evaluate-preview", EmptyQuery(), "{}")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/evaluate-preview", EmptyQuery(), """{"codeIds":[],"candidates":[]}""")).StatusCode);
        Assert.Equal(400, _router.Handle(new ApiRequest("POST", "/api/v1/abyss-nav/codes/evaluate-preview", EmptyQuery(), """{"mode":"nether9","codeIds":[10001]}""")).StatusCode);

        AbyssCodePolicyProfile invalidProfile = AbyssCodePolicyDocument.CreateDefaultProfile(AbyssMode.Nether1);
        invalidProfile.Advanced.LevelMultipliers = new[] { 3.0, 2.0, 1.0, 4.0 };
        ApiResponse badProfileResp = _router.Handle(new ApiRequest(
            "POST",
            "/api/v1/abyss-nav/codes/evaluate-preview",
            EmptyQuery(),
            JsonSerializer.Serialize(new CodeEvaluatePreviewRequest { Mode = "nether1", Profile = invalidProfile, CodeIds = new List<long> { 10001 } }, AbyssCodeJsonOptions.Compact)));
        Assert.Equal(400, badProfileResp.StatusCode);
        ApiErrorBody badProfileErr = JsonSerializer.Deserialize<ApiErrorBody>(badProfileResp.BodyJson, AbyssCodeJsonOptions.Compact)!;
        Assert.NotNull(badProfileErr.Details);

        Assert.Equal(405, _router.Handle(new ApiRequest("GET", "/api/v1/abyss-nav/codes/evaluate-preview", EmptyQuery(), "")).StatusCode);
    }

    [Fact]
    public void DebugEventPreload_GetDefaultAndAllAndRejectsPost()
    {
        ApiResponse defaultResp = _router.Handle(new ApiRequest("GET", "/api/v1/debug/event-preload", EmptyQuery(), ""));
        Assert.Equal(200, defaultResp.StatusCode);
        Assert.False(_backend.LastEventPreloadIncludeAll);
        Assert.Contains("\"stores\"", defaultResp.BodyJson);
        Assert.Contains("\"events\"", defaultResp.BodyJson);
        Assert.Contains("\"recentRecordApplies\"", defaultResp.BodyJson);
        Assert.Contains("\"includeAllEvents\":false", defaultResp.BodyJson);

        ApiResponse allResp = _router.Handle(new ApiRequest(
            "GET",
            "/api/v1/debug/event-preload",
            new Dictionary<string, string> { ["all"] = "true" },
            ""));
        Assert.Equal(200, allResp.StatusCode);
        Assert.True(_backend.LastEventPreloadIncludeAll);
        Assert.Contains("\"includeAllEvents\":true", allResp.BodyJson);

        ApiResponse postResp = _router.Handle(new ApiRequest("POST", "/api/v1/debug/event-preload", EmptyQuery(), ""));
        Assert.Equal(405, postResp.StatusCode);
    }

    private sealed class FakeBackend : IApiBackend
    {
        public bool? LastEventPreloadIncludeAll { get; private set; }
        public EventPreloadProbeResponse GetEventPreloadProbe(bool includeAllEvents)
        {
            LastEventPreloadIncludeAll = includeAllEvents;
            return new EventPreloadProbeResponse
            {
                ActiveScene = "Home",
                IncludeAllEvents = includeAllEvents
            };
        }
        public WashStatus GetWashStatus() => new(false, "", 10, 1, Array.Empty<WashItem>(), null, Array.Empty<WashEntry>(), 0, null, null);
        public WashStatus StartWash(WashPlan plan, out string? error)
        {
            error = plan.Key == "ok" ? null : "目标已切换";
            return GetWashStatus() with { Active = error == null };
        }
        public WashStatus StopWash() => GetWashStatus();
        private readonly AbyssSlRulesStore _store;
        private readonly GeneralSlRulesStore _generalRulesStore;
        private readonly AbyssCodePolicyStore _policyStore;
        private readonly AbyssCodeCatalogSnapshot _catalogSnapshot;
        private readonly AbyssCodeCatalogIndex _catalogIndex;
        private readonly LootStatsAggregator _stats = new();
        private readonly List<LootCaptureRecord> _recentCaptures = new();
        private bool _enabled;
        private bool _generalSlEnabled;
        private bool _defeatProtection = true;
        private bool _navEnabled;
        private int _tripleTicketStartFloor = 90;
        private bool _enableSmartTripleTicket = true;
        private int? _targetFloorLimit;
        private bool _codePickerObserveOnly;
        private string _navStatusMessage = string.Empty;
        private readonly AutomationStatusDto _automation = new();
        public PluginLogBuffer LogBuffer { get; } = new(50);
        public bool SimulateAutomationNotReady { get; set; }
        public string? LastAutomationStopReason { get; private set; }
        public string? LastAutomationDiscardReason { get; private set; }
        public string? LastGeneralSlAbortReason { get; private set; }
        public string? LastClearedBucket { get; private set; }
        public bool LastClearTargetFloorLimit { get; private set; }
        public string? LastPauseReason { get; private set; }
        public AbyssMode? LastMapRequestedMode { get; private set; }
        public bool LastCatalogExportToDisk { get; private set; }
        public int ResumeCodePickerCallCount { get; private set; }

        public FakeBackend(string rulesPath, string policyPath, string generalConditionPath)
        {
            _store = new AbyssSlRulesStore(rulesPath);
            string generalRulesPath = Path.Combine(Path.GetDirectoryName(generalConditionPath)!, "general-sl-rules.json");
            _generalRulesStore = new GeneralSlRulesStore(generalRulesPath, generalConditionPath);
            _policyStore = new AbyssCodePolicyStore(policyPath);
            _catalogSnapshot = BuildSyntheticCodeCatalog();
            _catalogIndex = AbyssCodeCatalogIndex.FromSnapshot(_catalogSnapshot);
        }

        public void AddRecentCapture(LootCaptureRecord record) => _recentCaptures.Add(record);

        public HealthResponse GetHealth() => new() { PluginName = "Test", Version = "0.1.0" };
        public PluginStatusResponse GetStatus() => new() { ActiveScene = "Home", AbyssSl = BuildSlStatus(), GeneralSl = BuildGeneralSlStatus(), AbyssNav = BuildNavStatus(), Automation = GetAutomationStatus() };
        public ResolvedItemDto ResolveItem(long contentId, int? contentType) => new() { ContentId = contentId, ContentType = contentType ?? 31, Name = "鉴定透镜" };

        public AbyssSlStatusDto UpdateAbyssSlSettings(bool? enabled, bool? defeatProtectionEnabled)
        {
            if (enabled.HasValue) _enabled = enabled.Value;
            if (defeatProtectionEnabled.HasValue) _defeatProtection = defeatProtectionEnabled.Value;
            return BuildSlStatus();
        }

        public AbyssSlStatusDto AbortAbyssSl() => BuildSlStatus();

        public GeneralSlStatusDto GetGeneralSlStatus() => BuildGeneralSlStatus();

        public GeneralSlStatusDto UpdateGeneralSlSettings(bool? enabled)
        {
            if (enabled.HasValue) _generalSlEnabled = enabled.Value;
            return BuildGeneralSlStatus();
        }

        public GeneralSlStatusDto AbortGeneralSl(string? reason)
        {
            LastGeneralSlAbortReason = reason;
            return BuildGeneralSlStatus();
        }

        public GeneralSlRulesDocument GetGeneralSlRulesDocument() => _generalRulesStore.GetSnapshot();

        public bool ReplaceGeneralSlRules(IReadOnlyList<GeneralSlRule> rules, out List<string> errors) =>
            _generalRulesStore.ReplaceRules(rules, out errors);

        public bool AddGeneralSlRule(GeneralSlRule rule, out GeneralSlRule? created, out List<string> errors) =>
            _generalRulesStore.AddRule(rule, out created, out errors);

        public bool UpdateGeneralSlRule(
            string ruleId,
            GeneralSlRule rule,
            out GeneralSlRule? saved,
            out List<string> errors,
            out bool notFound) =>
            _generalRulesStore.UpdateRule(ruleId, rule, out saved, out errors, out notFound);

        public bool SetGeneralSlRuleEnabled(string ruleId, bool enabled, out GeneralSlRule? saved) =>
            _generalRulesStore.SetRuleEnabled(ruleId, enabled, out saved);

        public bool DeleteGeneralSlRule(string ruleId) => _generalRulesStore.DeleteRule(ruleId);

        public bool CopyGeneralSlRule(string ruleId, string? newName, out GeneralSlRule? copied) =>
            _generalRulesStore.CopyRule(ruleId, newName, out copied);

        public GeneralSlConditionDocument GetGeneralSlCondition() => _generalRulesStore.GetLegacyConditionSnapshot();

        public bool SaveGeneralSlCondition(
            SlConditionNode? condition,
            out GeneralSlConditionDocument? saved,
            out List<string> errors) =>
            _generalRulesStore.SaveLegacyCondition(condition, out saved, out errors);

        public GeneralSlConditionDocument ClearGeneralSlCondition() => _generalRulesStore.ClearLegacyCondition();

        public GeneralSlEvaluationResult? EvaluateGeneralSlPreview(
            string? source,
            int? questType,
            long? questId,
            IReadOnlyList<LootDropEntry>? drops,
            SlConditionNode? overrideCondition,
            long? captureId,
            out string? error,
            out List<string>? validationErrors,
            IReadOnlyList<GeneralSlRule>? overrideRules = null)
        {
            error = null;
            validationErrors = null;

            LootCaptureRecord record;
            if (captureId.HasValue && captureId.Value > 0)
            {
                LootCaptureRecord? found = _recentCaptures.Find(c => c.CaptureId == captureId.Value);
                if (found == null)
                {
                    error = $"Capture #{captureId.Value} not found in recent history.";
                    return null;
                }

                record = found;
            }
            else
            {
                int resolvedQuestType = questType ?? 5;
                int inferredStageType = resolvedQuestType is 4 or 102 ? 2 : 1;
                record = new LootCaptureRecord
                {
                    CaptureId = 0,
                    Source = !string.IsNullOrWhiteSpace(source)
                        ? source.Trim()
                        : LootSourceClassifier.FromQuestType(resolvedQuestType, inferredStageType).ToString(),
                    QuestType = resolvedQuestType,
                    QuestId = questId ?? 0,
                    StageType = inferredStageType,
                    Drops = drops != null ? new List<LootDropEntry>(drops) : new List<LootDropEntry>()
                };
            }

            if (overrideRules != null)
            {
                var normalized = new List<GeneralSlRule>(overrideRules.Count);
                var errs = new List<string>();
                for (int i = 0; i < overrideRules.Count; i++)
                {
                    GeneralSlRule rule = SlRuleValidator.NormalizeGeneralRule(overrideRules[i], assignNewIdIfEmpty: true);
                    errs.AddRange(SlRuleValidator.ValidateGeneralRule(rule));
                    normalized.Add(rule);
                }

                if (errs.Count > 0)
                {
                    validationErrors = errs;
                    return null;
                }

                return GeneralSlRuleEvaluator.Evaluate(record, normalized);
            }

            if (overrideCondition != null)
            {
                SlConditionNode conditionToUse = SlRuleValidator.NormalizeNode(overrideCondition);
                var errs = new List<string>();
                SlRuleValidator.ValidateCondition(conditionToUse, errs, depth: 0);
                if (errs.Count > 0)
                {
                    validationErrors = errs;
                    return null;
                }

                return GeneralSlRuleEvaluator.Evaluate(record, conditionToUse);
            }

            return GeneralSlRuleEvaluator.Evaluate(record, _generalRulesStore.GetSnapshot());
        }

        public AbyssNavStatusSnapshot GetAbyssNavStatus() => BuildNavStatus();

        public AbyssNavStatusSnapshot UpdateAbyssNavSettings(
            bool? enabled,
            int? tripleTicketStartFloor,
            bool? enableSmartTripleTicket,
            int? targetFloorLimit,
            bool clearTargetFloorLimit) =>
            UpdateAbyssNavSettings(
                enabled,
                tripleTicketStartFloor,
                enableSmartTripleTicket,
                targetFloorLimit,
                clearTargetFloorLimit,
                codePickerObserveOnly: null);

        public AbyssNavStatusSnapshot UpdateAbyssNavSettings(
            bool? enabled,
            int? tripleTicketStartFloor,
            bool? enableSmartTripleTicket,
            int? targetFloorLimit,
            bool clearTargetFloorLimit,
            bool? codePickerObserveOnly)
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

            if (codePickerObserveOnly.HasValue) _codePickerObserveOnly = codePickerObserveOnly.Value;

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

        public AbyssCodePolicyDocument GetAbyssCodePolicy() => _policyStore.GetSnapshot();

        public bool SaveAbyssCodePolicy(
            AbyssCodePolicyDocument document,
            out AbyssCodePolicyDocument? saved,
            out List<string> errors,
            out List<string> warnings)
        {
            if (_policyStore.SaveDocument(document, _catalogSnapshot, out errors, out warnings))
            {
                saved = _policyStore.GetSnapshot();
                return true;
            }

            saved = null;
            return false;
        }

        public AbyssCodePolicyProfile GetAbyssCodePolicyProfile(AbyssMode mode) =>
            _policyStore.GetSnapshot().GetProfile(mode);

        public bool UpdateAbyssCodePolicyProfile(
            AbyssMode mode,
            AbyssCodePolicyProfile profile,
            out AbyssCodePolicyProfile? saved,
            out List<string> errors,
            out List<string> warnings)
        {
            if (_policyStore.UpdateProfile(mode, profile, _catalogSnapshot, out errors, out warnings))
            {
                saved = _policyStore.GetSnapshot().GetProfile(mode);
                return true;
            }

            saved = null;
            return false;
        }

        public bool CopyAbyssCodePolicy(
            AbyssMode sourceMode,
            AbyssMode targetMode,
            bool clearLists,
            out AbyssCodePolicyDocument? savedDoc,
            out List<string> errors,
            out List<string> warnings)
        {
            if (_policyStore.CopyProfileWeights(sourceMode, targetMode, clearLists, out errors, out warnings))
            {
                savedDoc = _policyStore.GetSnapshot();
                return true;
            }

            savedDoc = null;
            return false;
        }

        public List<AbyssCodePolicyPreset> ListAbyssCodePresets() => _policyStore.ListPresets();

        public bool CreateAbyssCodePreset(
            AbyssCodePolicyPreset preset,
            out AbyssCodePolicyPreset? created,
            out List<string> errors,
            out List<string> warnings) =>
            _policyStore.CreatePreset(preset, _catalogSnapshot, out created, out errors, out warnings);

        public bool UpdateAbyssCodePreset(
            string presetId,
            AbyssCodePolicyPreset preset,
            out AbyssCodePolicyPreset? saved,
            out List<string> errors,
            out List<string> warnings,
            out bool notFound) =>
            _policyStore.UpdatePreset(presetId, preset, _catalogSnapshot, out saved, out errors, out warnings, out notFound);

        public bool DeleteAbyssCodePreset(string presetId) => _policyStore.DeletePreset(presetId);

        public bool ApplyAbyssCodePreset(
            string presetId,
            AbyssMode targetMode,
            bool clearLists,
            out AbyssCodePolicyProfile? applied,
            out List<string> errors,
            out List<string> warnings,
            out bool notFound) =>
            _policyStore.ApplyPresetToMode(presetId, targetMode, _catalogSnapshot, clearLists, out applied, out errors, out warnings, out notFound);

        public AbyssNavStatusSnapshot ResumeAbyssCodePicker()
        {
            ResumeCodePickerCallCount++;
            _navStatusMessage = "已恢复自动抓码";
            return BuildNavStatus();
        }

        public AbyssCodeEvaluationResult? EvaluateAbyssCodePreview(
            CodeEvaluatePreviewRequest request,
            out List<string> errors)
        {
            errors = new List<string>();
            AbyssMode mode = AbyssMode.Nether1;
            if (!string.IsNullOrWhiteSpace(request.Mode) && !AbyssModeExtensions.TryParseMode(request.Mode.Trim(), out mode))
            {
                errors.Add($"Invalid mode '{request.Mode}'.");
                return null;
            }

            AbyssCodePolicyProfile profile;
            if (request.Profile != null)
            {
                AbyssCodePolicyProfile normalized = AbyssCodePolicyValidator.NormalizeProfile(request.Profile);
                AbyssCodePolicyValidationResult validation = AbyssCodePolicyValidator.ValidateProfile(
                    mode.ToKey(),
                    normalized,
                    _catalogSnapshot);
                if (!validation.IsValid)
                {
                    errors.AddRange(validation.Errors);
                    return null;
                }

                profile = normalized;
            }
            else
            {
                profile = _policyStore.GetSnapshot().GetProfile(mode);
            }

            var candidates = new List<AbyssCodeCandidateSnapshot>();
            if (request.Candidates != null && request.Candidates.Count > 0)
            {
                for (int i = 0; i < request.Candidates.Count; i++)
                {
                    if (request.Candidates[i] != null)
                    {
                        candidates.Add(request.Candidates[i]);
                    }
                }
            }
            else if (request.CodeIds != null)
            {
                for (int i = 0; i < request.CodeIds.Count; i++)
                {
                    long codeId = request.CodeIds[i];
                    bool isHappening = _catalogIndex.TryGetCode(mode, codeId, out AbyssCodeEntryDto entry) && entry.CodeType == 2;
                    candidates.Add(new AbyssCodeCandidateSnapshot
                    {
                        SlotIndex = i,
                        CodeId = codeId,
                        IsInteractable = true,
                        IsHappening = isHappening,
                        GrantPreviewLevel = 1
                    });
                }
            }

            var snapshot = new AbyssCodeSelectPopupSnapshot
            {
                Mode = mode,
                IsReady = true,
                IsTouchGuardActive = false,
                CanReceive = true,
                CanReroll = request.CanReroll,
                RemainingReroll = request.RemainingReroll,
                CanDecline = request.CanDecline,
                IsForcedGrant = request.IsForcedGrant,
                AllowHappeningAsReplaceSource = request.AllowHappeningAsReplaceSource,
                MaxCodeCount = request.MaxCodeCount ?? _catalogIndex.GetMaxCodeCount(mode),
                Candidates = candidates,
                OwnedCodes = request.OwnedCodes ?? new List<AbyssOwnedCodeSnapshot>(),
                PartyMembers = request.PartyMembers
            };

            return AbyssCodeScoringEngine.Evaluate(snapshot, profile, _catalogIndex);
        }

        private static AbyssCodeCatalogSnapshot BuildSyntheticCodeCatalog() => new()
        {
            Available = true,
            TotalCodes = 9,
            AbilityResolvedCount = 9,
            Nethers = new List<AbyssNetherDefinitionDto>
            {
                new() { Id = 1, Type = 1, ModeKey = "nether1", Title = "Nether1", MaxCodeCount = 20 },
                new() { Id = 2, Type = 2, ModeKey = "nether2", Title = "Nether2", MaxCodeCount = 15 }
            },
            Codes = new List<AbyssCodeEntryDto>
            {
                new()
                {
                    Id = 10001, NetherId = 1, ModeKey = "nether1", Name = "N1 DamageUp", CodeType = 1, Category = 1, Power = 100, MaxLevel = 1,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopePlayerSide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 41, RatePerMille = 150 } }
                    }
                },
                new()
                {
                    Id = 10002, NetherId = 1, ModeKey = "nether1", Name = "N1 Attack", CodeType = 1, Category = 2, Power = 80, MaxLevel = 1,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopePlayerSide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 10, RatePerMille = 120 } }
                    }
                },
                new()
                {
                    Id = 30024, NetherId = 1, ModeKey = "nether1", Name = "N1 ErosionReduce", CodeType = 1, Category = 3, EffectType = 7, Param1 = -5, Power = 50, MaxLevel = 1
                },
                new()
                {
                    Id = 40024, NetherId = 1, ModeKey = "nether1", Name = "N1 ErosionEnhance", CodeType = 1, Category = 4, EffectType = 6, Param1 = 5, Power = 50, MaxLevel = 1
                },
                new()
                {
                    Id = 50001, NetherId = 1, ModeKey = "nether1", Name = "N1 Happening", CodeType = 2, Category = 4, Power = 0, MaxLevel = 1,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopeEnemySide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 10, RatePerMille = 100 } }
                    }
                },
                new()
                {
                    Id = 110001, NetherId = 2, ModeKey = "nether2", Name = "N2 Attack", CodeType = 1, Category = 1, Power = 120, MaxLevel = 4, RuntimeMaxLevel = 4,
                    LevelEffects = new List<AbyssCodeLevelEffectDto>
                    {
                        new() { Level = 1, Power = 120 },
                        new() { Level = 2, Power = 180 },
                        new() { Level = 3, Power = 240 },
                        new() { Level = 4, Power = 300 }
                    },
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopePlayerSide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 10, RatePerMille = 100 } }
                    }
                },
                new()
                {
                    Id = 110002, NetherId = 2, ModeKey = "nether2", Name = "N2 MaxHp", CodeType = 1, Category = 3, Power = 90, MaxLevel = 2, RuntimeMaxLevel = 2,
                    LevelEffects = new List<AbyssCodeLevelEffectDto>
                    {
                        new() { Level = 1, Power = 90 },
                        new() { Level = 2, Power = 135 }
                    },
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopePlayerSide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 80, RatePerMille = 150 } }
                    }
                },
                new()
                {
                    Id = 130024, NetherId = 2, ModeKey = "nether2", Name = "N2 ErosionReduce", CodeType = 1, Category = 3, EffectType = 7, Param1 = -5, Power = 60, MaxLevel = 1
                },
                new()
                {
                    Id = 150001, NetherId = 2, ModeKey = "nether2", Name = "N2 Happening", CodeType = 2, Category = 4, Power = 0, MaxLevel = 1,
                    Ability = new AbyssCodeAbilityDetailDto
                    {
                        EffectClass = "AbilityEffectBuff", ScopeType = "AbilityScopePlayerSide",
                        Buffs = new List<AbyssCodeBuffParamDto> { new() { BuffTypeValue = 21, RatePerMille = 100 } }
                    }
                }
            }
        };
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

        public AutomationStatusDto GetAutomationStatus() => new()
        {
            Status = _automation.Status,
            CurrentFlow = _automation.CurrentFlow,
            LastFlow = _automation.LastFlow,
            CurrentTask = _automation.CurrentTask,
            StatusMessage = _automation.StatusMessage,
            RunSeq = _automation.RunSeq,
            HasDailyCheckpoint = _automation.HasDailyCheckpoint,
            DailyCheckpoint = _automation.DailyCheckpoint,
            AutoDismissPopupsEnabled = _automation.AutoDismissPopupsEnabled,
            AutoDismissStatusMessage = _automation.AutoDismissStatusMessage,
            AutoDismissCount = _automation.AutoDismissCount,
            Tasks = new AutomationTasksConfigDto
            {
                HomeGifts = _automation.Tasks.HomeGifts,
                IdleRewards = _automation.Tasks.IdleRewards,
                FreeGems = _automation.Tasks.FreeGems,
                UnionRequest = _automation.Tasks.UnionRequest,
                EncounterQuest = _automation.Tasks.EncounterQuest,
                Disaster = _automation.Tasks.Disaster,
                Mission = _automation.Tasks.Mission,
                PresentBox = _automation.Tasks.PresentBox
            },
            CompletedTasks = new List<string>(_automation.CompletedTasks),
            SummaryNotes = new List<string>(_automation.SummaryNotes),
            RecentActivities = new List<AutomationActivityEntry>(_automation.RecentActivities)
        };

        public AutomationStatusDto UpdateAutomationSettings(UpdateAutomationSettingsRequest request)
        {
            if (request.HomeGifts.HasValue) _automation.Tasks.HomeGifts = request.HomeGifts.Value;
            if (request.IdleRewards.HasValue) _automation.Tasks.IdleRewards = request.IdleRewards.Value;
            if (request.FreeGems.HasValue) _automation.Tasks.FreeGems = request.FreeGems.Value;
            if (request.UnionRequest.HasValue) _automation.Tasks.UnionRequest = request.UnionRequest.Value;
            if (request.EncounterQuest.HasValue) _automation.Tasks.EncounterQuest = request.EncounterQuest.Value;
            if (request.Disaster.HasValue) _automation.Tasks.Disaster = request.Disaster.Value;
            if (request.Mission.HasValue) _automation.Tasks.Mission = request.Mission.Value;
            if (request.PresentBox.HasValue) _automation.Tasks.PresentBox = request.PresentBox.Value;
            if (request.AutoDismissPopups.HasValue) _automation.AutoDismissPopupsEnabled = request.AutoDismissPopups.Value;
            return GetAutomationStatus();
        }

        public AutomationStartOutcome StartAutomationFlow(TaskFlowKind flow)
        {
            if (SimulateAutomationNotReady)
            {
                return new AutomationStartOutcome(AutomationStartResultKind.NotReady, GetAutomationStatus());
            }

            if (string.Equals(_automation.Status, "Running", StringComparison.Ordinal))
            {
                return new AutomationStartOutcome(AutomationStartResultKind.AlreadyRunning, GetAutomationStatus());
            }

            _automation.Status = "Running";
            _automation.CurrentFlow = flow.ToString();
            _automation.LastFlow = flow.ToString();
            _automation.RunSeq++;
            _automation.StatusMessage = $"开始执行({flow})";
            return new AutomationStartOutcome(AutomationStartResultKind.Started, GetAutomationStatus());
        }

        public AutomationStatusDto StopAutomationFlow(string? reason)
        {
            LastAutomationStopReason = reason;
            if (string.Equals(_automation.Status, "Running", StringComparison.Ordinal) &&
                string.Equals(_automation.CurrentFlow, "DailyRoutine", StringComparison.Ordinal))
            {
                _automation.HasDailyCheckpoint = true;
                _automation.DailyCheckpoint = new AutomationCheckpointDto
                {
                    Flow = "DailyRoutine",
                    CurrentTask = "UnionRequest",
                    RemainingTasks = new List<string> { "UnionRequest" },
                    InterruptedStatus = "Stopped",
                    Reason = reason ?? "已手动停止",
                    InterruptedAtUtc = DateTimeOffset.UtcNow
                };
            }

            _automation.Status = "Stopped";
            _automation.CurrentFlow = null;
            _automation.StatusMessage = reason ?? "已手动停止";
            return GetAutomationStatus();
        }

        public AutomationResumeOutcome ResumeAutomationFlow()
        {
            if (SimulateAutomationNotReady)
            {
                return new AutomationResumeOutcome(AutomationResumeResultKind.NotReady, GetAutomationStatus());
            }

            if (string.Equals(_automation.Status, "Running", StringComparison.Ordinal))
            {
                return new AutomationResumeOutcome(AutomationResumeResultKind.AlreadyRunning, GetAutomationStatus());
            }

            if (!_automation.HasDailyCheckpoint)
            {
                return new AutomationResumeOutcome(AutomationResumeResultKind.NoCheckpoint, GetAutomationStatus());
            }

            _automation.HasDailyCheckpoint = false;
            _automation.DailyCheckpoint = null;
            _automation.Status = "Running";
            _automation.CurrentFlow = "DailyRoutine";
            _automation.LastFlow = "DailyRoutine";
            _automation.RunSeq++;
            _automation.StatusMessage = "从断点继续执行(DailyRoutine)";
            return new AutomationResumeOutcome(AutomationResumeResultKind.Resumed, GetAutomationStatus());
        }

        public AutomationDiscardOutcome DiscardAutomationCheckpoint(string? reason)
        {
            if (SimulateAutomationNotReady)
            {
                return new AutomationDiscardOutcome(AutomationDiscardResultKind.NotReady, GetAutomationStatus());
            }

            if (string.Equals(_automation.Status, "Running", StringComparison.Ordinal))
            {
                return new AutomationDiscardOutcome(AutomationDiscardResultKind.AlreadyRunning, GetAutomationStatus());
            }

            if (!_automation.HasDailyCheckpoint)
            {
                return new AutomationDiscardOutcome(AutomationDiscardResultKind.NoCheckpoint, GetAutomationStatus());
            }

            LastAutomationDiscardReason = reason;
            _automation.HasDailyCheckpoint = false;
            _automation.DailyCheckpoint = null;
            _automation.Status = "Idle";
            _automation.StatusMessage = reason ?? "已放弃日常断点";
            return new AutomationDiscardOutcome(AutomationDiscardResultKind.Discarded, GetAutomationStatus());
        }

        public PluginLogQueryResult GetPluginLogs(
            IReadOnlyCollection<PluginLogLevel>? levels,
            long? afterId,
            string? search,
            int limit) => LogBuffer.Query(levels, afterId, search, limit);

        public PluginLogQueryResult ClearPluginLogs() => LogBuffer.Clear();

        public EventClearingStartResultKind SimulateEventClearingOutcome { get; set; } = EventClearingStartResultKind.Started;
        private readonly EventClearingStatusDto _eventClearing = new();

        public EventClearingStatusDto GetEventClearingStatus() => new()
        {
            Status = _eventClearing.Status,
            RunSeq = _eventClearing.RunSeq,
            StatusMessage = _eventClearing.StatusMessage,
            SkipStory = _eventClearing.SkipStory,
            TargetEventId = _eventClearing.TargetEventId,
            TargetEventName = _eventClearing.TargetEventName,
            TargetEventType = _eventClearing.TargetEventType,
            CurrentStageName = _eventClearing.CurrentStageName,
            ClearedBattlesThisRun = _eventClearing.ClearedBattlesThisRun,
            ClearedStoriesThisRun = _eventClearing.ClearedStoriesThisRun,
            BlockedByGeneralSl = _eventClearing.BlockedByGeneralSl,
            StopReason = _eventClearing.StopReason,
            RecentActivities = new List<AutomationActivityEntry>(_eventClearing.RecentActivities)
        };

        public EventClearingCatalogResponse GetEventClearingEvents() => new()
        {
            Ready = true,
            ServerTimeText = "2026/12/29 20:00:00",
            Events = new List<EventCatalogItemDto>
            {
                new()
                {
                    EventId = 300008,
                    Type = 3,
                    TypeName = "Story",
                    Name = "新年活动",
                    Phase = "opening",
                    Supported = true,
                    IsFeatureUnlocked = true,
                    IsJoined = true,
                    CanStart = true
                }
            }
        };

        public EventClearingStatusDto UpdateEventClearingSettings(bool? skipStory)
        {
            if (skipStory.HasValue) _eventClearing.SkipStory = skipStory.Value;
            return GetEventClearingStatus();
        }

        public EventClearingStartOutcome StartEventClearing(long eventId, bool? skipStory)
        {
            return SimulateEventClearingOutcome switch
            {
                EventClearingStartResultKind.BlockedByGeneralSl => new EventClearingStartOutcome(
                    EventClearingStartResultKind.BlockedByGeneralSl,
                    "通用 SL 已启用，请先手动关闭通用 SL 后再启动活动开荒。",
                    GetEventClearingStatus()),
                EventClearingStartResultKind.AlreadyRunning => new EventClearingStartOutcome(
                    EventClearingStartResultKind.AlreadyRunning,
                    "已有其他自动化流程正在运行",
                    GetEventClearingStatus()),
                EventClearingStartResultKind.InvalidEvent => new EventClearingStartOutcome(
                    EventClearingStartResultKind.InvalidEvent,
                    "未找到活动",
                    GetEventClearingStatus()),
                EventClearingStartResultKind.NotReady => new EventClearingStartOutcome(
                    EventClearingStartResultKind.NotReady,
                    "未就绪",
                    GetEventClearingStatus()),
                _ => StartEventClearingOk(eventId, skipStory)
            };
        }

        private EventClearingStartOutcome StartEventClearingOk(long eventId, bool? skipStory)
        {
            if (skipStory.HasValue) _eventClearing.SkipStory = skipStory.Value;
            _eventClearing.Status = "Running";
            _eventClearing.TargetEventId = eventId;
            _eventClearing.RunSeq++;
            return new EventClearingStartOutcome(EventClearingStartResultKind.Started, null, GetEventClearingStatus());
        }

        public EventClearingStatusDto StopEventClearing(string? reason)
        {
            _eventClearing.Status = "Stopped";
            _eventClearing.StopReason = reason;
            return GetEventClearingStatus();
        }

        private AbyssSlStatusDto BuildSlStatus() => new() { Enabled = _enabled, DefeatProtectionEnabled = _defeatProtection };

        private GeneralSlStatusDto BuildGeneralSlStatus()
        {
            GeneralSlRulesDocument doc = _generalRulesStore.GetSnapshot();
            int enabledCount = doc.Rules.FindAll(r => r.Enabled).Count;
            return new GeneralSlStatusDto
            {
                Enabled = _generalSlEnabled,
                HasCondition = enabledCount > 0,
                RuleCount = doc.Rules.Count,
                EnabledRuleCount = enabledCount
            };
        }

        private AbyssNavStatusSnapshot BuildNavStatus() => new()
        {
            Enabled = _navEnabled,
            State = AbyssNavState.Idle,
            StatusMessage = _navStatusMessage,
            TripleTicketStartFloor = _tripleTicketStartFloor,
            EnableSmartTripleTicket = _enableSmartTripleTicket,
            TargetFloorLimit = _targetFloorLimit,
            CodePickerObserveOnly = _codePickerObserveOnly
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

        string conflictText = Encoding.UTF8.GetString(HttpWireCodec.FormatResponse(new ApiResponse(409, "{}")));
        Assert.StartsWith("HTTP/1.1 409 Conflict\r\n", conflictText);

        string unavailableText = Encoding.UTF8.GetString(HttpWireCodec.FormatResponse(new ApiResponse(503, "{}")));
        Assert.StartsWith("HTTP/1.1 503 Service Unavailable\r\n", unavailableText);
    }
}
