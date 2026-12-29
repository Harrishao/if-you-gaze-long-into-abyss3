using System;
using System.Collections.Generic;
using System.Text.Json;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;

namespace IfYouGazeLongIntoAbyss3.WebApi.Core;

public sealed class ApiRouter
{
    private readonly IApiBackend _backend;

    public ApiRouter(IApiBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public ApiResponse Handle(ApiRequest request)
    {
        if (request == null)
        {
            return Error(400, "Request must not be null.");
        }

        string method = (request.Method ?? "GET").Trim().ToUpperInvariant();
        if (method == "OPTIONS")
        {
            return new ApiResponse(204, string.Empty);
        }

        string path = NormalizePath(request.Path);
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        try
        {
            if (segments.Length < 2 ||
                !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(segments[1], "v1", StringComparison.OrdinalIgnoreCase))
            {
                return Error(404, $"Route not found: {method} {path}");
            }

            if (segments.Length == 3 && IsSeg(segments[2], "health"))
            {
                return method == "GET" ? Ok(_backend.GetHealth()) : MethodNotAllowed(method, path);
            }

            if (segments.Length == 3 && IsSeg(segments[2], "status"))
            {
                return method == "GET" ? Ok(_backend.GetStatus()) : MethodNotAllowed(method, path);
            }

            if (segments.Length == 3 && IsSeg(segments[2], "catalog"))
            {
                return method == "GET" ? Ok(BuildCatalog()) : MethodNotAllowed(method, path);
            }

            if (segments.Length == 4 && IsSeg(segments[2], "catalog") && IsSeg(segments[3], "resolve-item"))
            {
                if (method != "GET")
                {
                    return MethodNotAllowed(method, path);
                }

                if (!TryGetQueryLong(request.Query, "contentId", out long contentId) || contentId <= 0)
                {
                    return Error(400, "Query parameter 'contentId' must be a positive integer.");
                }

                int? contentType = null;
                if (request.Query.TryGetValue("contentType", out string? ctRaw) && !string.IsNullOrWhiteSpace(ctRaw))
                {
                    if (!int.TryParse(ctRaw, out int parsedCt) || parsedCt <= 0)
                    {
                        return Error(400, "Query parameter 'contentType' must be a positive integer.");
                    }

                    contentType = parsedCt;
                }

                return Ok(_backend.ResolveItem(contentId, contentType));
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "abyss-sl"))
            {
                return HandleAbyssSl(method, path, segments, request.Body);
            }

            if (segments.Length == 4 && IsSeg(segments[2], "reappraisal"))
            {
                // Spending lenses must not be triggerable by unrelated browser origins.
                if (request.Origin is not (null or "http://tauri.localhost" or "https://tauri.localhost"
                    or "tauri://localhost" or "http://127.0.0.1:1430" or "http://localhost:1430"
                    or "http://127.0.0.1:1431"))
                    return Error(403, "仅允许本地控制台访问洗练接口");
                if (IsSeg(segments[3], "status"))
                    return method == "GET" ? Ok(_backend.GetWashStatus()) : MethodNotAllowed(method, path);
                if (IsSeg(segments[3], "stop"))
                    return method == "POST" ? Ok(_backend.StopWash()) : MethodNotAllowed(method, path);
                if (IsSeg(segments[3], "start"))
                {
                    if (method != "POST") return MethodNotAllowed(method, path);
                    var plan = Deserialize<WashPlan>(request.Body);
                    if (plan == null || string.IsNullOrWhiteSpace(plan.Key) || plan.Targets is not { Length: > 0 })
                        return Error(400, "请选择装备和目标词条");
                    var status = _backend.StartWash(plan, out string? error);
                    return error == null ? Ok(status) : Error(409, error);
                }
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "general-sl"))
            {
                return HandleGeneralSl(method, path, segments, request.Body);
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "abyss-nav"))
            {
                return HandleAbyssNav(method, path, segments, request.Query, request.Body);
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "loot"))
            {
                return HandleLoot(method, path, segments, request.Query, request.Body);
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "automation"))
            {
                return HandleAutomation(method, path, segments, request.Body);
            }

            if (segments.Length >= 4 && IsSeg(segments[2], "event-clearing"))
            {
                return HandleEventClearing(method, path, segments, request.Body);
            }

            if (segments.Length >= 3 && IsSeg(segments[2], "logs"))
            {
                return HandleLogs(method, path, segments, request.Query);
            }

            if (segments.Length == 4 && IsSeg(segments[2], "debug") && IsSeg(segments[3], "event-preload"))
            {
                if (method != "GET")
                {
                    return MethodNotAllowed(method, path);
                }

                bool includeAllEvents = false;
                if (request.Query.TryGetValue("all", out string? rawAll) && !string.IsNullOrWhiteSpace(rawAll))
                {
                    string trimmed = rawAll.Trim();
                    includeAllEvents = string.Equals(trimmed, "1", StringComparison.Ordinal) ||
                        (bool.TryParse(trimmed, out bool parsedAll) && parsedAll);
                }

                return Ok(_backend.GetEventPreloadProbe(includeAllEvents));
            }

            return Error(404, $"Route not found: {method} {path}");
        }
        catch (JsonException ex)
        {
            return Error(400, $"Invalid JSON payload: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Error(500, $"Internal server error: {ex.Message}");
        }
    }

    private ApiResponse HandleAbyssSl(string method, string path, string[] segments, string body)
    {

        if (segments.Length == 4 && IsSeg(segments[3], "settings"))
        {
            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            var req = Deserialize<UpdateAbyssSlSettingsRequest>(body) ?? new UpdateAbyssSlSettingsRequest();
            return Ok(_backend.UpdateAbyssSlSettings(req.Enabled, req.DefeatProtectionEnabled));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "abort"))
        {
            return method == "POST" ? Ok(_backend.AbortAbyssSl()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "evaluate-preview"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            var req = Deserialize<EvaluatePreviewRequest>(body);
            if (req == null)
            {
                return Error(400, "Request body is required.");
            }

            AbyssMode? mode = null;
            if (!string.IsNullOrWhiteSpace(req.Mode))
            {
                if (!AbyssModeExtensions.TryParseMode(req.Mode, out AbyssMode parsedMode))
                {
                    return Error(400, $"Invalid mode '{req.Mode}'. Expected 'nether1' or 'nether2'.");
                }

                mode = parsedMode;
            }

            SlEvaluationResult? eval = _backend.EvaluatePreview(
                mode,
                req.FloorLevel,
                req.BattleCategory,
                req.Drops,
                req.Rules,
                req.CaptureId,
                out string? error);

            if (eval == null)
            {
                return Error(400, error ?? "Unable to evaluate preview.");
            }

            return Ok(eval);
        }

        if (IsSeg(segments[3], "rules"))
        {
            // GET /api/v1/abyss-sl/rules
            if (segments.Length == 4)
            {
                return method == "GET" ? Ok(_backend.GetRulesDocument()) : MethodNotAllowed(method, path);
            }

            if (!AbyssModeExtensions.TryParseMode(segments[4], out AbyssMode mode))
            {
                return Error(400, $"Invalid mode '{segments[4]}'. Expected 'nether1' or 'nether2'.");
            }

            // /api/v1/abyss-sl/rules/{mode}
            if (segments.Length == 5)
            {
                if (method == "PUT")
                {
                    List<SlRule>? rules = ParseRulesList(body);
                    if (rules == null)
                    {
                        return Error(400, "Body must be a JSON object with 'rules' array or a JSON array of rules.");
                    }

                    if (!_backend.ReplaceRules(mode, rules, out List<string> errors))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return Ok(_backend.GetRulesDocument());
                }

                if (method == "POST")
                {
                    SlRule? rule = Deserialize<SlRule>(body);
                    if (rule == null)
                    {
                        return Error(400, "Rule body is required.");
                    }

                    if (!_backend.AddRule(mode, rule, out SlRule? created, out List<string> errors))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return Created(created!);
                }

                return MethodNotAllowed(method, path);
            }

            string ruleId = segments[5];

            // /api/v1/abyss-sl/rules/{mode}/{ruleId}
            if (segments.Length == 6)
            {
                if (method == "PUT")
                {
                    SlRule? rule = Deserialize<SlRule>(body);
                    if (rule == null)
                    {
                        return Error(400, "Rule body is required.");
                    }

                    if (!_backend.UpdateRule(mode, ruleId, rule, out SlRule? saved, out List<string> errors, out bool notFound))
                    {
                        return Error(notFound ? 404 : 400, notFound ? "Rule not found." : "Validation failed.", errors);
                    }

                    return Ok(saved!);
                }

                if (method == "DELETE")
                {
                    if (!_backend.DeleteRule(mode, ruleId))
                    {
                        return Error(404, $"Rule '{ruleId}' not found in {mode.ToKey()}.");
                    }

                    return Ok(new { ok = true, deletedId = ruleId, mode = mode.ToKey() });
                }

                return MethodNotAllowed(method, path);
            }

            // /api/v1/abyss-sl/rules/{mode}/{ruleId}/enabled
            if (segments.Length == 7 && IsSeg(segments[6], "enabled"))
            {
                if (method != "PATCH")
                {
                    return MethodNotAllowed(method, path);
                }

                var req = Deserialize<SetRuleEnabledRequest>(body);
                if (req?.Enabled == null)
                {
                    return Error(400, "Field 'enabled' (boolean) is required.");
                }

                if (!_backend.SetRuleEnabled(mode, ruleId, req.Enabled.Value, out SlRule? saved))
                {
                    return Error(404, $"Rule '{ruleId}' not found in {mode.ToKey()}.");
                }

                return Ok(saved!);
            }

            // /api/v1/abyss-sl/rules/{mode}/{ruleId}/copy
            if (segments.Length == 7 && IsSeg(segments[6], "copy"))
            {
                if (method != "POST")
                {
                    return MethodNotAllowed(method, path);
                }

                CopyRuleRequest? req = string.IsNullOrWhiteSpace(body)
                    ? new CopyRuleRequest()
                    : Deserialize<CopyRuleRequest>(body) ?? new CopyRuleRequest();

                AbyssMode targetMode = mode;
                if (!string.IsNullOrWhiteSpace(req.TargetMode))
                {
                    if (!AbyssModeExtensions.TryParseMode(req.TargetMode, out targetMode))
                    {
                        return Error(400, $"Invalid targetMode '{req.TargetMode}'. Expected 'nether1' or 'nether2'.");
                    }
                }

                if (!_backend.CopyRule(mode, ruleId, targetMode, req.NewName, out SlRule? copied))
                {
                    return Error(404, $"Rule '{ruleId}' not found in {mode.ToKey()}.");
                }

                return Created(copied!);
            }
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleGeneralSl(string method, string path, string[] segments, string body)
    {
        if (segments.Length == 4 && IsSeg(segments[3], "status"))
        {
            return method == "GET" ? Ok(_backend.GetGeneralSlStatus()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "settings"))
        {
            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            bool? enabled = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out enabled, out string? err))
                        {
                            return Error(400, err!);
                        }
                    }
                }
            }

            return Ok(_backend.UpdateGeneralSlSettings(enabled));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "abort"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            AbortGeneralSlRequest? req = string.IsNullOrWhiteSpace(body)
                ? null
                : Deserialize<AbortGeneralSlRequest>(body);
            string reason = string.IsNullOrWhiteSpace(req?.Reason)
                ? "通过 API 手动中止通用 SL"
                : req!.Reason!.Trim();
            return Ok(_backend.AbortGeneralSl(reason));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "condition"))
        {
            if (method == "GET")
            {
                return Ok(_backend.GetGeneralSlCondition());
            }

            if (method == "DELETE")
            {
                return Ok(_backend.ClearGeneralSlCondition());
            }

            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return Error(400, "Request body is required.");
            }

            SlConditionNode? condition;
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                bool hasConditionProp = false;
                bool hasTypeProp = false;
                JsonElement conditionElement = default;

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "condition", StringComparison.OrdinalIgnoreCase))
                    {
                        hasConditionProp = true;
                        conditionElement = prop.Value;
                    }
                    else if (string.Equals(prop.Name, "type", StringComparison.OrdinalIgnoreCase))
                    {
                        hasTypeProp = true;
                    }
                }

                if (hasConditionProp)
                {
                    if (conditionElement.ValueKind == JsonValueKind.Null)
                    {
                        condition = null;
                    }
                    else if (conditionElement.ValueKind == JsonValueKind.Object)
                    {
                        condition = JsonSerializer.Deserialize<SlConditionNode>(conditionElement.GetRawText(), SlJsonOptions.Compact);
                    }
                    else
                    {
                        return Error(400, "Field 'condition' must be a JSON object or null.");
                    }
                }
                else if (hasTypeProp)
                {
                    condition = JsonSerializer.Deserialize<SlConditionNode>(body, SlJsonOptions.Compact);
                }
                else
                {
                    return Error(400, "Body must be a condition node object or contain a 'condition' property.");
                }
            }

            if (!_backend.SaveGeneralSlCondition(condition, out GeneralSlConditionDocument? saved, out List<string> errors))
            {
                return Error(400, "Validation failed.", errors);
            }

            return Ok(saved!);
        }

        if (IsSeg(segments[3], "rules"))
        {
            // /api/v1/general-sl/rules
            if (segments.Length == 4)
            {
                if (method == "GET")
                {
                    return Ok(_backend.GetGeneralSlRulesDocument());
                }

                if (method == "PUT")
                {
                    List<GeneralSlRule>? rules = ParseGeneralRulesList(body);
                    if (rules == null)
                    {
                        return Error(400, "Body must be a JSON object with 'rules' array or a JSON array of rules.");
                    }

                    if (!_backend.ReplaceGeneralSlRules(rules, out List<string> errors))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return Ok(_backend.GetGeneralSlRulesDocument());
                }

                if (method == "POST")
                {
                    GeneralSlRule? rule = Deserialize<GeneralSlRule>(body);
                    if (rule == null)
                    {
                        return Error(400, "Rule body is required.");
                    }

                    if (!_backend.AddGeneralSlRule(rule, out GeneralSlRule? created, out List<string> errors))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return Created(created!);
                }

                return MethodNotAllowed(method, path);
            }

            string ruleId = Uri.UnescapeDataString(segments[4]);

            // /api/v1/general-sl/rules/{ruleId}
            if (segments.Length == 5)
            {
                if (method == "PUT")
                {
                    GeneralSlRule? rule = Deserialize<GeneralSlRule>(body);
                    if (rule == null)
                    {
                        return Error(400, "Rule body is required.");
                    }

                    if (!_backend.UpdateGeneralSlRule(ruleId, rule, out GeneralSlRule? saved, out List<string> errors, out bool notFound))
                    {
                        return Error(notFound ? 404 : 400, notFound ? "Rule not found." : "Validation failed.", errors);
                    }

                    return Ok(saved!);
                }

                if (method == "DELETE")
                {
                    if (!_backend.DeleteGeneralSlRule(ruleId))
                    {
                        return Error(404, $"Rule '{ruleId}' not found.");
                    }

                    return Ok(new { ok = true, deletedId = ruleId });
                }

                return MethodNotAllowed(method, path);
            }

            // /api/v1/general-sl/rules/{ruleId}/enabled
            if (segments.Length == 6 && IsSeg(segments[5], "enabled"))
            {
                if (method != "PATCH")
                {
                    return MethodNotAllowed(method, path);
                }

                var req = Deserialize<SetRuleEnabledRequest>(body);
                if (req?.Enabled == null)
                {
                    return Error(400, "Field 'enabled' (boolean) is required.");
                }

                if (!_backend.SetGeneralSlRuleEnabled(ruleId, req.Enabled.Value, out GeneralSlRule? saved))
                {
                    return Error(404, $"Rule '{ruleId}' not found.");
                }

                return Ok(saved!);
            }

            // /api/v1/general-sl/rules/{ruleId}/copy
            if (segments.Length == 6 && IsSeg(segments[5], "copy"))
            {
                if (method != "POST")
                {
                    return MethodNotAllowed(method, path);
                }

                CopyRuleRequest? req = string.IsNullOrWhiteSpace(body)
                    ? new CopyRuleRequest()
                    : Deserialize<CopyRuleRequest>(body) ?? new CopyRuleRequest();

                if (!_backend.CopyGeneralSlRule(ruleId, req.NewName, out GeneralSlRule? copied))
                {
                    return Error(404, $"Rule '{ruleId}' not found.");
                }

                return Created(copied!);
            }

            return Error(404, $"Route not found: {method} {path}");
        }

        if (segments.Length == 4 && IsSeg(segments[3], "evaluate-preview"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            GeneralSlEvaluatePreviewRequest? req = Deserialize<GeneralSlEvaluatePreviewRequest>(body);
            if (req == null)
            {
                return Error(400, "Request body is required.");
            }

            GeneralSlEvaluationResult? eval = _backend.EvaluateGeneralSlPreview(
                req.Source,
                req.QuestType,
                req.QuestId,
                req.Drops,
                req.Condition,
                req.CaptureId,
                out string? error,
                out List<string>? validationErrors,
                req.Rules);

            if (eval == null)
            {
                return validationErrors != null && validationErrors.Count > 0
                    ? Error(400, "Validation failed.", validationErrors)
                    : Error(400, error ?? "Unable to evaluate general SL preview.");
            }

            return Ok(eval);
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleAbyssNav(
        string method,
        string path,
        string[] segments,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        if (segments.Length == 4 && IsSeg(segments[3], "status"))
        {
            return method == "GET" ? Ok(_backend.GetAbyssNavStatus()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "settings"))
        {
            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            bool? enabled = null;
            int? tripleTicketStartFloor = null;
            bool? enableSmartTripleTicket = null;
            int? targetFloorLimit = null;
            bool clearTargetFloorLimit = false;
            bool? codePickerObserveOnly = null;

            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.True)
                        {
                            enabled = true;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.False)
                        {
                            enabled = false;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            enabled = null;
                        }
                        else
                        {
                            return Error(400, "Field 'enabled' must be a boolean.");
                        }
                    }
                    else if (string.Equals(prop.Name, "enableSmartTripleTicket", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.True)
                        {
                            enableSmartTripleTicket = true;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.False)
                        {
                            enableSmartTripleTicket = false;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            enableSmartTripleTicket = null;
                        }
                        else
                        {
                            return Error(400, "Field 'enableSmartTripleTicket' must be a boolean.");
                        }
                    }
                    else if (string.Equals(prop.Name, "tripleTicketStartFloor", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            tripleTicketStartFloor = null;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Number &&
                                 prop.Value.TryGetInt32(out int parsedStartFloor) &&
                                 parsedStartFloor >= 1 &&
                                 parsedStartFloor <= 500)
                        {
                            tripleTicketStartFloor = parsedStartFloor;
                        }
                        else
                        {
                            return Error(400, "Field 'tripleTicketStartFloor' must be an integer between 1 and 500.");
                        }
                    }
                    else if (string.Equals(prop.Name, "targetFloorLimit", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            targetFloorLimit = null;
                            clearTargetFloorLimit = true;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Number &&
                                 prop.Value.TryGetInt32(out int parsedLimit) &&
                                 parsedLimit >= 1 &&
                                 parsedLimit <= 500)
                        {
                            targetFloorLimit = parsedLimit;
                            clearTargetFloorLimit = false;
                        }
                        else
                        {
                            return Error(400, "Field 'targetFloorLimit' must be an integer between 1 and 500, or null.");
                        }
                    }
                    else if (string.Equals(prop.Name, "codePickerObserveOnly", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.True)
                        {
                            codePickerObserveOnly = true;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.False)
                        {
                            codePickerObserveOnly = false;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            codePickerObserveOnly = null;
                        }
                        else
                        {
                            return Error(400, "Field 'codePickerObserveOnly' must be a boolean.");
                        }
                    }
                }
            }

            return Ok(_backend.UpdateAbyssNavSettings(
                enabled,
                tripleTicketStartFloor,
                enableSmartTripleTicket,
                targetFloorLimit,
                clearTargetFloorLimit,
                codePickerObserveOnly));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "pause"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            PauseAbyssNavRequest? req = string.IsNullOrWhiteSpace(body)
                ? null
                : Deserialize<PauseAbyssNavRequest>(body);
            string reason = string.IsNullOrWhiteSpace(req?.Reason)
                ? "通过 API 暂停自动寻路"
                : req!.Reason!.Trim();
            return Ok(_backend.PauseAbyssNav(reason));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "map"))
        {
            if (method != "GET")
            {
                return MethodNotAllowed(method, path);
            }

            AbyssMode? mode = null;
            if (query.TryGetValue("mode", out string? modeRaw) && !string.IsNullOrWhiteSpace(modeRaw))
            {
                if (!AbyssModeExtensions.TryParseMode(modeRaw.Trim(), out AbyssMode parsedMode))
                {
                    return Error(400, $"Invalid mode '{modeRaw}'. Expected 'nether1' or 'nether2'.");
                }

                mode = parsedMode;
            }

            return Ok(_backend.GetAbyssNavMap(mode));
        }

        if (segments.Length >= 5 && IsSeg(segments[3], "codes"))
        {
            return HandleAbyssNavCodes(method, path, segments, query, body);
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleAbyssNavCodes(
        string method,
        string path,
        string[] segments,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        // GET /api/v1/abyss-nav/codes/catalog
        if (segments.Length == 5 && IsSeg(segments[4], "catalog"))
        {
            if (method != "GET")
            {
                return MethodNotAllowed(method, path);
            }

            return Ok(_backend.GetAbyssCodeCatalog(exportToDisk: false));
        }

        // /api/v1/abyss-nav/codes/policy...
        if (IsSeg(segments[4], "policy"))
        {
            // GET | PUT /api/v1/abyss-nav/codes/policy
            if (segments.Length == 5)
            {
                if (method == "GET")
                {
                    return OkCode(_backend.GetAbyssCodePolicy());
                }

                if (method == "PUT")
                {
                    AbyssCodePolicyDocument? doc = DeserializeCode<AbyssCodePolicyDocument>(body);
                    if (doc == null)
                    {
                        return Error(400, "Policy document body is required.");
                    }

                    if (!_backend.SaveAbyssCodePolicy(doc, out AbyssCodePolicyDocument? saved, out List<string> errors, out List<string> warnings))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return OkCode(new CodePolicyWriteResponse
                    {
                        Document = saved ?? doc,
                        Warnings = warnings
                    });
                }

                return MethodNotAllowed(method, path);
            }

            // GET | PUT /api/v1/abyss-nav/codes/policy/{mode}
            if (segments.Length == 6)
            {
                if (method != "GET" && method != "PUT")
                {
                    return MethodNotAllowed(method, path);
                }

                if (!AbyssModeExtensions.TryParseMode(segments[5], out AbyssMode mode))
                {
                    return Error(400, $"Invalid mode '{segments[5]}'. Expected 'nether1' or 'nether2'.");
                }

                if (method == "GET")
                {
                    return OkCode(_backend.GetAbyssCodePolicyProfile(mode));
                }

                AbyssCodePolicyProfile? profile = DeserializeCode<AbyssCodePolicyProfile>(body);
                if (profile == null)
                {
                    return Error(400, "Policy profile body is required.");
                }

                if (!_backend.UpdateAbyssCodePolicyProfile(mode, profile, out AbyssCodePolicyProfile? saved, out List<string> errors, out List<string> warnings))
                {
                    return Error(400, "Validation failed.", errors);
                }

                return OkCode(new CodePolicyProfileWriteResponse
                {
                    Mode = mode.ToKey(),
                    Profile = saved ?? profile,
                    Warnings = warnings
                });
            }

            // POST /api/v1/abyss-nav/codes/policy/{mode}/copy
            if (segments.Length == 7 && IsSeg(segments[6], "copy"))
            {
                if (method != "POST")
                {
                    return MethodNotAllowed(method, path);
                }

                if (!AbyssModeExtensions.TryParseMode(segments[5], out AbyssMode sourceMode))
                {
                    return Error(400, $"Invalid mode '{segments[5]}'. Expected 'nether1' or 'nether2'.");
                }

                CopyCodePolicyRequest? req = DeserializeCode<CopyCodePolicyRequest>(body);
                if (req == null || string.IsNullOrWhiteSpace(req.TargetMode))
                {
                    return Error(400, "Field 'targetMode' is required ('nether1' or 'nether2').");
                }

                if (!AbyssModeExtensions.TryParseMode(req.TargetMode.Trim(), out AbyssMode targetMode))
                {
                    return Error(400, $"Invalid targetMode '{req.TargetMode}'. Expected 'nether1' or 'nether2'.");
                }

                if (targetMode == sourceMode)
                {
                    return Error(400, $"targetMode '{targetMode.ToKey()}' must differ from source mode '{sourceMode.ToKey()}'.");
                }

                if (!_backend.CopyAbyssCodePolicy(sourceMode, targetMode, req.ClearLists, out AbyssCodePolicyDocument? savedDoc, out List<string> errors, out List<string> warnings))
                {
                    return Error(400, "Validation failed.", errors);
                }

                AbyssCodePolicyDocument resultDoc = savedDoc ?? _backend.GetAbyssCodePolicy();
                return OkCode(new CodePolicyCopyResponse
                {
                    SourceMode = sourceMode.ToKey(),
                    TargetMode = targetMode.ToKey(),
                    Profile = resultDoc.GetProfile(targetMode),
                    Document = resultDoc,
                    Warnings = warnings
                });
            }

            return Error(404, $"Route not found: {method} {path}");
        }

        // /api/v1/abyss-nav/codes/presets...
        if (IsSeg(segments[4], "presets"))
        {
            // GET | POST /api/v1/abyss-nav/codes/presets
            if (segments.Length == 5)
            {
                if (method == "GET")
                {
                    List<AbyssCodePolicyPreset> items = _backend.ListAbyssCodePresets();
                    return OkCode(new CodePresetsListResponse
                    {
                        Count = items.Count,
                        Items = items
                    });
                }

                if (method == "POST")
                {
                    AbyssCodePolicyPreset? preset = DeserializeCode<AbyssCodePolicyPreset>(body);
                    if (preset == null)
                    {
                        return Error(400, "Preset body is required.");
                    }

                    if (!_backend.CreateAbyssCodePreset(preset, out AbyssCodePolicyPreset? created, out List<string> errors, out List<string> warnings))
                    {
                        return Error(400, "Validation failed.", errors);
                    }

                    return CreatedCode(new CodePresetWriteResponse
                    {
                        Preset = created ?? preset,
                        Warnings = warnings
                    });
                }

                return MethodNotAllowed(method, path);
            }

            string presetId = segments[5];

            // PUT | DELETE /api/v1/abyss-nav/codes/presets/{presetId}
            if (segments.Length == 6)
            {
                if (method == "PUT")
                {
                    AbyssCodePolicyPreset? preset = DeserializeCode<AbyssCodePolicyPreset>(body);
                    if (preset == null)
                    {
                        return Error(400, "Preset body is required.");
                    }

                    if (!_backend.UpdateAbyssCodePreset(presetId, preset, out AbyssCodePolicyPreset? saved, out List<string> errors, out List<string> warnings, out bool notFound))
                    {
                        return Error(notFound ? 404 : 400, notFound ? $"Preset '{presetId}' not found." : "Validation failed.", errors);
                    }

                    return OkCode(new CodePresetWriteResponse
                    {
                        Preset = saved ?? preset,
                        Warnings = warnings
                    });
                }

                if (method == "DELETE")
                {
                    if (!_backend.DeleteAbyssCodePreset(presetId))
                    {
                        return Error(404, $"Preset '{presetId}' not found.");
                    }

                    return OkCode(new { ok = true, deletedId = presetId });
                }

                return MethodNotAllowed(method, path);
            }

            // POST /api/v1/abyss-nav/codes/presets/{presetId}/apply
            if (segments.Length == 7 && IsSeg(segments[6], "apply"))
            {
                if (method != "POST")
                {
                    return MethodNotAllowed(method, path);
                }

                ApplyCodePresetRequest? req = DeserializeCode<ApplyCodePresetRequest>(body);
                if (req == null || string.IsNullOrWhiteSpace(req.TargetMode))
                {
                    return Error(400, "Field 'targetMode' is required ('nether1' or 'nether2').");
                }

                if (!AbyssModeExtensions.TryParseMode(req.TargetMode.Trim(), out AbyssMode targetMode))
                {
                    return Error(400, $"Invalid targetMode '{req.TargetMode}'. Expected 'nether1' or 'nether2'.");
                }

                if (!_backend.ApplyAbyssCodePreset(presetId, targetMode, req.ClearLists, out AbyssCodePolicyProfile? applied, out List<string> errors, out List<string> warnings, out bool notFound))
                {
                    return Error(notFound ? 404 : 400, notFound ? $"Preset '{presetId}' not found." : "Validation failed.", errors);
                }

                return OkCode(new CodePresetApplyResponse
                {
                    PresetId = presetId,
                    TargetMode = targetMode.ToKey(),
                    Profile = applied!,
                    Warnings = warnings
                });
            }

            return Error(404, $"Route not found: {method} {path}");
        }

        // POST /api/v1/abyss-nav/codes/resume
        if (segments.Length == 5 && IsSeg(segments[4], "resume"))
        {
            return method == "POST" ? OkCode(_backend.ResumeAbyssCodePicker()) : MethodNotAllowed(method, path);
        }

        // POST /api/v1/abyss-nav/codes/evaluate-preview
        if (segments.Length == 5 && IsSeg(segments[4], "evaluate-preview"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            CodeEvaluatePreviewRequest? req = DeserializeCode<CodeEvaluatePreviewRequest>(body);
            if (req == null)
            {
                return Error(400, "Request body is required.");
            }

            AbyssMode mode = AbyssMode.Nether1;
            if (!string.IsNullOrWhiteSpace(req.Mode) && !AbyssModeExtensions.TryParseMode(req.Mode.Trim(), out mode))
            {
                return Error(400, $"Invalid mode '{req.Mode}'. Expected 'nether1' or 'nether2'.");
            }

            req.Mode = mode.ToKey();

            bool hasCodeIds = req.CodeIds != null && req.CodeIds.Count > 0;
            bool hasCandidates = req.Candidates != null && req.Candidates.Count > 0;
            if (!hasCodeIds && !hasCandidates)
            {
                return Error(400, "At least one of 'codeIds' or 'candidates' must be non-empty.");
            }

            AbyssCodeEvaluationResult? result = _backend.EvaluateAbyssCodePreview(req, out List<string> errors);
            if (result == null)
            {
                return Error(400, errors.Count > 0 ? "Validation failed." : "Unable to evaluate code preview.", errors.Count > 0 ? errors : null);
            }

            return OkCode(result);
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleLoot(
        string method,
        string path,
        string[] segments,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        if (segments.Length == 4 && IsSeg(segments[3], "recent"))
        {
            if (method != "GET")
            {
                return MethodNotAllowed(method, path);
            }

            int limit = 100;
            if (TryGetQueryLong(query, "limit", out long parsedLimit))
            {
                limit = (int)Math.Clamp(parsedLimit, 1, 500);
            }

            query.TryGetValue("source", out string? source);
            IReadOnlyList<LootCaptureRecord> records = _backend.GetRecentLoot(limit, source);
            var list = new List<LootCaptureRecord>(records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                list.Add(records[i]);
            }

            return Ok(new LootRecentResponse { Count = list.Count, Items = list });
        }

        if (segments.Length == 4 && IsSeg(segments[3], "stats"))
        {
            if (method != "GET")
            {
                return MethodNotAllowed(method, path);
            }

            LootStatsDocument doc = _backend.GetLootStatsSnapshot();
            return Ok(new LootStatsResponse
            {
                UpdatedAtUtc = doc.UpdatedAtUtc,
                Nether1 = doc.Buckets.Nether1,
                Nether2 = doc.Buckets.Nether2,
                Combined = _backend.GetCombinedLootStats()
            });
        }

        if (segments.Length == 5 && IsSeg(segments[3], "stats") && IsSeg(segments[4], "clear"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            ClearLootStatsRequest? req = string.IsNullOrWhiteSpace(body)
                ? new ClearLootStatsRequest()
                : Deserialize<ClearLootStatsRequest>(body);
            string? bucket = req?.Bucket;
            if (!string.IsNullOrWhiteSpace(bucket))
            {
                string lowered = bucket.Trim().ToLowerInvariant();
                if (lowered is not ("all" or "nether1" or "nether2"))
                {
                    return Error(400, $"Invalid bucket '{bucket}'. Expected 'all', 'nether1', or 'nether2'.");
                }
            }

            _backend.ClearLootStats(bucket);
            LootStatsDocument doc = _backend.GetLootStatsSnapshot();
            return Ok(new LootStatsResponse
            {
                UpdatedAtUtc = doc.UpdatedAtUtc,
                Nether1 = doc.Buckets.Nether1,
                Nether2 = doc.Buckets.Nether2,
                Combined = _backend.GetCombinedLootStats()
            });
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleAutomation(
        string method,
        string path,
        string[] segments,
        string body)
    {
        if (segments.Length == 4 && IsSeg(segments[3], "status"))
        {
            return method == "GET" ? Ok(_backend.GetAutomationStatus()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "settings"))
        {
            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            var req = new UpdateAutomationSettingsRequest();
            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "homeGifts", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.HomeGifts = val;
                    }
                    else if (string.Equals(prop.Name, "idleRewards", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.IdleRewards = val;
                    }
                    else if (string.Equals(prop.Name, "freeGems", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.FreeGems = val;
                    }
                    else if (string.Equals(prop.Name, "unionRequest", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.UnionRequest = val;
                    }
                    else if (string.Equals(prop.Name, "encounterQuest", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.EncounterQuest = val;
                    }
                    else if (string.Equals(prop.Name, "disaster", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.Disaster = val;
                    }
                    else if (string.Equals(prop.Name, "mission", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.Mission = val;
                    }
                    else if (string.Equals(prop.Name, "presentBox", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.PresentBox = val;
                    }
                    else if (string.Equals(prop.Name, "autoDismissPopups", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out bool? val, out string? err)) return Error(400, err!);
                        req.AutoDismissPopups = val;
                    }
                }
            }

            return Ok(_backend.UpdateAutomationSettings(req));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "start"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            StartAutomationFlowRequest? req = Deserialize<StartAutomationFlowRequest>(body);
            if (req == null || string.IsNullOrWhiteSpace(req.Flow))
            {
                return Error(400, "Field 'flow' is required ('dailyRoutine' or 'rewardClaim').");
            }

            string flowToken = req.Flow.Trim();
            TaskFlowKind flow;
            if (string.Equals(flowToken, "dailyRoutine", StringComparison.OrdinalIgnoreCase))
            {
                flow = TaskFlowKind.DailyRoutine;
            }
            else if (string.Equals(flowToken, "rewardClaim", StringComparison.OrdinalIgnoreCase))
            {
                flow = TaskFlowKind.RewardClaim;
            }
            else
            {
                return Error(400, $"Invalid flow '{req.Flow}'. Expected 'dailyRoutine' or 'rewardClaim'.");
            }

            AutomationStartOutcome outcome = _backend.StartAutomationFlow(flow);
            return outcome.Result switch
            {
                AutomationStartResultKind.Started => Ok(outcome.Status),
                AutomationStartResultKind.AlreadyRunning => Error(409, "Another automation flow is already running."),
                AutomationStartResultKind.NotReady => Error(503, "Automation runtime is not ready."),
                _ => Error(500, "Unexpected automation start outcome.")
            };
        }

        if (segments.Length == 4 && IsSeg(segments[3], "stop"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            StopAutomationFlowRequest? req = string.IsNullOrWhiteSpace(body)
                ? null
                : Deserialize<StopAutomationFlowRequest>(body);
            string reason = string.IsNullOrWhiteSpace(req?.Reason)
                ? "通过 API 手动停止"
                : req!.Reason!.Trim();
            return Ok(_backend.StopAutomationFlow(reason));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "resume"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }
            }

            AutomationResumeOutcome outcome = _backend.ResumeAutomationFlow();
            return outcome.Result switch
            {
                AutomationResumeResultKind.Resumed => Ok(outcome.Status),
                AutomationResumeResultKind.AlreadyRunning => Error(409, "Another automation flow is already running."),
                AutomationResumeResultKind.NoCheckpoint => Error(404, "No daily routine checkpoint available to resume."),
                AutomationResumeResultKind.NotReady => Error(503, "Automation runtime is not ready."),
                _ => Error(500, "Unexpected automation resume outcome.")
            };
        }

        if (segments.Length == 4 && IsSeg(segments[3], "discard"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            DiscardAutomationCheckpointRequest? req = string.IsNullOrWhiteSpace(body)
                ? null
                : Deserialize<DiscardAutomationCheckpointRequest>(body);
            string reason = string.IsNullOrWhiteSpace(req?.Reason)
                ? "通过 API 放弃日常断点"
                : req!.Reason!.Trim();

            AutomationDiscardOutcome outcome = _backend.DiscardAutomationCheckpoint(reason);
            return outcome.Result switch
            {
                AutomationDiscardResultKind.Discarded or AutomationDiscardResultKind.NoCheckpoint => Ok(outcome.Status),
                AutomationDiscardResultKind.AlreadyRunning => Error(409, "Cannot discard checkpoint while an automation flow is running."),
                AutomationDiscardResultKind.NotReady => Error(503, "Automation runtime is not ready."),
                _ => Error(500, "Unexpected automation discard outcome.")
            };
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleEventClearing(
        string method,
        string path,
        string[] segments,
        string body)
    {
        if (segments.Length == 4 && IsSeg(segments[3], "status"))
        {
            return method == "GET" ? Ok(_backend.GetEventClearingStatus()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "events"))
        {
            return method == "GET" ? Ok(_backend.GetEventClearingEvents()) : MethodNotAllowed(method, path);
        }

        if (segments.Length == 4 && IsSeg(segments[3], "settings"))
        {
            if (method != "PUT")
            {
                return MethodNotAllowed(method, path);
            }

            bool? skipStory = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "skipStory", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out skipStory, out string? err))
                        {
                            return Error(400, err!);
                        }
                    }
                }
            }

            return Ok(_backend.UpdateEventClearingSettings(skipStory));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "start"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return Error(400, "Field 'eventId' is required and must be a positive integer.");
            }

            long eventId = 0;
            bool? skipStory = null;
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error(400, "Request body must be a JSON object.");
                }

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "eventId", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetInt64(out eventId))
                        {
                            return Error(400, "Field 'eventId' must be a positive integer.");
                        }
                    }
                    else if (string.Equals(prop.Name, "skipStory", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryReadOptionalBool(prop, out skipStory, out string? err))
                        {
                            return Error(400, err!);
                        }
                    }
                }
            }

            if (eventId <= 0)
            {
                return Error(400, "Field 'eventId' must be a positive integer.");
            }

            EventClearingStartOutcome outcome = _backend.StartEventClearing(eventId, skipStory);
            return outcome.Result switch
            {
                EventClearingStartResultKind.Started => Ok(outcome.Status),
                EventClearingStartResultKind.BlockedByGeneralSl => Error(409, outcome.ErrorMessage ?? "通用 SL 已启用，请先手动关闭通用 SL 后再启动活动开荒。"),
                EventClearingStartResultKind.AlreadyRunning => Error(409, outcome.ErrorMessage ?? "Another automation flow is already running."),
                EventClearingStartResultKind.InvalidEvent => Error(400, outcome.ErrorMessage ?? $"Event {eventId} cannot be started."),
                EventClearingStartResultKind.NotReady => Error(503, outcome.ErrorMessage ?? "Event data is not ready."),
                _ => Error(500, "Unexpected event clearing start outcome.")
            };
        }

        if (segments.Length == 4 && IsSeg(segments[3], "stop"))
        {
            if (method != "POST")
            {
                return MethodNotAllowed(method, path);
            }

            StopEventClearingRequest? req = string.IsNullOrWhiteSpace(body)
                ? null
                : Deserialize<StopEventClearingRequest>(body);
            string reason = string.IsNullOrWhiteSpace(req?.Reason)
                ? "通过 API 手动停止活动开荒"
                : req!.Reason!.Trim();
            return Ok(_backend.StopEventClearing(reason));
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private ApiResponse HandleLogs(
        string method,
        string path,
        string[] segments,
        IReadOnlyDictionary<string, string> query)
    {
        if (segments.Length == 3)
        {
            if (method != "GET")
            {
                return MethodNotAllowed(method, path);
            }

            HashSet<PluginLogLevel>? levels = null;
            if (query.TryGetValue("level", out string? levelRaw) &&
                !PluginLogLevelExtensions.TryParseLevels(levelRaw, out levels))
            {
                return Error(400, $"Invalid level filter '{levelRaw}'. Expected 'all' or comma-separated 'info', 'warn', 'error'.");
            }

            int limit = PluginLogBuffer.DefaultQueryLimit;
            if (query.TryGetValue("limit", out string? limitRaw) && !string.IsNullOrWhiteSpace(limitRaw))
            {
                if (!long.TryParse(limitRaw.Trim(), out long parsedLimit) || parsedLimit < 1)
                {
                    return Error(400, "Query parameter 'limit' must be a positive integer.");
                }

                limit = (int)Math.Min(parsedLimit, PluginLogBuffer.MaxQueryLimit);
            }

            long? afterId = null;
            if (query.TryGetValue("afterId", out string? afterIdRaw) && !string.IsNullOrWhiteSpace(afterIdRaw))
            {
                if (!long.TryParse(afterIdRaw.Trim(), out long parsedAfterId) || parsedAfterId < 0)
                {
                    return Error(400, "Query parameter 'afterId' must be a non-negative integer.");
                }

                afterId = parsedAfterId;
            }

            query.TryGetValue("search", out string? search);
            return Ok(_backend.GetPluginLogs(levels, afterId, search, limit));
        }

        if (segments.Length == 4 && IsSeg(segments[3], "clear"))
        {
            return method == "POST" ? Ok(_backend.ClearPluginLogs()) : MethodNotAllowed(method, path);
        }

        return Error(404, $"Route not found: {method} {path}");
    }

    private static bool TryReadOptionalBool(JsonProperty prop, out bool? value, out string? error)
    {
        error = null;
        if (prop.Value.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (prop.Value.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }

        if (prop.Value.ValueKind == JsonValueKind.Null)
        {
            value = null;
            return true;
        }

        value = null;
        error = $"Field '{prop.Name}' must be a boolean.";
        return false;
    }

    public static CatalogResponse BuildCatalog() => new()
    {
        // Note: RarityOp (Exact) and MinBagRank/MaxBagRank are intentionally omitted from the UI catalog
        // per product requirement; backend evaluator still supports them internally.
        Modes = new List<CatalogModeDto>
        {
            new() { Key = "nether1", Label = "第一深渊" },
            new() { Key = "nether2", Label = "第二深渊" }
        },
        Rarities = new List<CatalogRarityDto>
        {
            new() { Value = (int)LootRarity.R, Label = "R" },
            new() { Value = (int)LootRarity.SR, Label = "SR" },
            new() { Value = (int)LootRarity.SSR, Label = "SSR" },
            new() { Value = (int)LootRarity.LE, Label = "LE" },
            new() { Value = (int)LootRarity.Unique, Label = "UQ" }
        },
        EquipmentTypes = new List<CatalogEquipmentTypeDto>
        {
            new() { Value = (int)LootEquipmentType.OneHandSword, Label = "片手剑", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.GreatSword, Label = "双手剑", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Fists, Label = "拳", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Bow, Label = "弓", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Gun, Label = "铳", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Staff, Label = "杖", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Grimoire, Label = "魔导书", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Pickel, Label = "镐子", Group = "weapon" },
            new() { Value = (int)LootEquipmentType.Mail, Label = "铠", Group = "armor" },
            new() { Value = (int)LootEquipmentType.Cloak, Label = "披风", Group = "armor" },
            new() { Value = (int)LootEquipmentType.WorkWear, Label = "工作服", Group = "armor" },
            new() { Value = (int)LootEquipmentType.Accessory, Label = "饰品", Group = "accessory" }
        },
        BattleScopes = new List<CatalogBattleScopeDto>
        {
            new() { Value = "any", Label = "全部战斗" },
            new() { Value = "normal", Label = "仅普通战斗" },
            new() { Value = "strong", Label = "仅强敌（含Boss/事件）" }
        },
        PresetItems = new List<CatalogPresetItemDto>
        {
            new() { ContentType = LootItemClassifier.NetherItemContentType, ContentId = LootItemClassifier.AppraisalLensContentId, Label = "鉴定透镜" }
        },
        DailyTasks = new List<CatalogAutomationTaskDto>
        {
            new() { Key = "homeGifts", Label = "主页小人礼物", Flow = "dailyRoutine" },
            new() { Key = "idleRewards", Label = "挂机箱", Flow = "dailyRoutine" },
            new() { Key = "freeGems", Label = "每日免费钻", Flow = "dailyRoutine" },
            new() { Key = "unionRequest", Label = "自动势力塔", Flow = "dailyRoutine" },
            new() { Key = "encounterQuest", Label = "自动探索", Flow = "dailyRoutine" },
            new() { Key = "disaster", Label = "自动灾厄", Flow = "dailyRoutine" }
        },
        RewardTasks = new List<CatalogAutomationTaskDto>
        {
            new() { Key = "mission", Label = "领取任务栏", Flow = "rewardClaim" },
            new() { Key = "presentBox", Label = "领取邮件", Flow = "rewardClaim" }
        }
    };

    private static List<SlRule>? ParseRulesList(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string trimmed = body.TrimStart();
        if (trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            return JsonSerializer.Deserialize<List<SlRule>>(body, SlJsonOptions.Compact);
        }

        ReplaceRulesRequest? wrapped = JsonSerializer.Deserialize<ReplaceRulesRequest>(body, SlJsonOptions.Compact);
        return wrapped?.Rules;
    }

    private static List<GeneralSlRule>? ParseGeneralRulesList(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string trimmed = body.TrimStart();
        if (trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            return JsonSerializer.Deserialize<List<GeneralSlRule>>(body, SlJsonOptions.Compact);
        }

        ReplaceGeneralRulesRequest? wrapped = JsonSerializer.Deserialize<ReplaceGeneralRulesRequest>(body, SlJsonOptions.Compact);
        return wrapped?.Rules;
    }

    private static T? Deserialize<T>(string body) where T : class
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(body, SlJsonOptions.Compact);
    }

    private static T? DeserializeCode<T>(string body) where T : class
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(body, AbyssCodeJsonOptions.Compact);
    }

    private static bool TryGetQueryLong(IReadOnlyDictionary<string, string> query, string key, out long value)
    {
        value = 0;
        return query.TryGetValue(key, out string? raw) && long.TryParse(raw, out value);
    }

    private static string NormalizePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return "/";
        }

        string p = rawPath.Trim();
        int qIdx = p.IndexOf('?');
        if (qIdx >= 0)
        {
            p = p.Substring(0, qIdx);
        }

        return p.Length > 1 ? p.TrimEnd('/') : p;
    }

    private static bool IsSeg(string segment, string expected) =>
        string.Equals(segment, expected, StringComparison.OrdinalIgnoreCase);

    private static ApiResponse Ok(object payload) =>
        new(200, JsonSerializer.Serialize(payload, SlJsonOptions.Compact));

    private static ApiResponse Created(object payload) =>
        new(201, JsonSerializer.Serialize(payload, SlJsonOptions.Compact));

    private static ApiResponse OkCode(object payload) =>
        new(200, JsonSerializer.Serialize(payload, AbyssCodeJsonOptions.Compact));

    private static ApiResponse CreatedCode(object payload) =>
        new(201, JsonSerializer.Serialize(payload, AbyssCodeJsonOptions.Compact));

    private static ApiResponse MethodNotAllowed(string method, string path) =>
        Error(405, $"Method {method} is not allowed on {path}.");

    private static ApiResponse Error(int statusCode, string message, List<string>? details = null) =>
        new(statusCode, JsonSerializer.Serialize(new ApiErrorBody { Error = message, Details = details }, SlJsonOptions.Compact));
}
