import { invoke, isTauri } from "@tauri-apps/api/core";
import { parse, stringify } from "lossless-json";
import type { WashPlan, WashStatus } from "./Reappraisal";
import type {
  CodeCatalogSnapshot,
  CodeEvaluatePreviewRequest,
  CodeEvaluationResult,
  CodePolicyCopyResponse,
  CodePolicyDocument,
  CodePolicyPreset,
  CodePolicyProfile,
  CodePolicyProfileWriteResponse,
  CodePolicyWriteResponse,
  CodePresetApplyResponse,
  CodePresetWriteResponse,
  CodePresetsListResponse,
} from "./codeModel";
import type {
  AbyssNavSettings,
  AbyssNavStatus,
  AbyssStatus,
  ApiMapSnapshot,
  Automation,
  AutomationCommand,
  Bucket,
  Capture,
  Catalog,
  Condition,
  Evaluation,
  EventCatalog,
  EventClearingCommand,
  EventClearingStatus,
  GeneralSlConditionDocument,
  GeneralSlEvaluation,
  GeneralSlRule,
  GeneralSlRulesDocument,
  GeneralSlSettings,
  GeneralSlStatus,
  Id,
  LogLevel,
  LogPage,
  Mode,
  Rule,
  Rules,
  Settings,
  Stats,
  Status,
} from "./model";

export function decode<T>(body: string): T {
  return parse(body, null, (text) => {
    const n = Number(text);
    return !Number.isSafeInteger(n) && /^-?\d+$/.test(text) ? BigInt(text) : n;
  }) as T;
}

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
  ) {
    super(message);
  }
}

async function request<T>(
  port: number,
  path: string,
  method = "GET",
  body?: unknown,
  signal?: AbortSignal,
): Promise<T> {
  const timeout = AbortSignal.timeout(path === "health" ? 1800 : 6500);
  const response = await fetch("http://127.0.0.1:" + port + "/api/v1/" + path, {
    method,
    signal: signal ? AbortSignal.any([timeout, signal]) : timeout,
    redirect: "error",
    credentials: "omit",
    cache: "no-store",
    headers: body === undefined ? {} : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : stringify(body),
  });
  const text = await response.text();
  if (!response.ok) {
    let message = "HTTP " + response.status;
    try {
      const err = decode<{ error: string; details?: string[] }>(text);
      message = err.details?.join(" · ") || err.error || message;
    } catch {
      
    }
    throw new ApiError(message, response.status);
  }
  return decode<T>(text);
}

export async function ports() {
  const fromFiles = isTauri()
    ? await invoke<number[]>("api_ports")
    : [Number(import.meta.env.VITE_API_PORT)];
  return [...fromFiles, 4396];
}
export async function discover(candidates: number[], signal?: AbortSignal) {
  for (const port of new Set(candidates)) {
    if (!Number.isInteger(port) || port < 1 || port > 65535) continue;
    try {
      const health = await request<{ pluginName: string; ok: boolean; apiVersion: number }>(
        port,
        "health",
        "GET",
        undefined,
        signal,
      );
      if (health.ok && health.apiVersion === 1 && health.pluginName === "IfYouGazeLongIntoAbyss3")
        return port;
    } catch (error) {
      if (signal?.aborted) throw error;
    }
  }
  throw new Error("未找到「当你凝视深渊时…」，请启动游戏并启用本地 API");
}

export function api(port: number) {
  const route = (m: Mode, id = "") => "abyss-sl/rules/" + m + (id ? "/" + encodeURIComponent(id) : "");
  const get = <T>(path: string, signal?: AbortSignal) => request<T>(port, path, "GET", undefined, signal);
  return {
    status: (signal?: AbortSignal) => get<Status>("status", signal),
    events: (signal?: AbortSignal) => get<EventCatalog>("event-clearing/events", signal),
    eventClearing: (action: EventClearingCommand) => {
      if (action === "stop") return request<EventClearingStatus>(port, "event-clearing/stop", "POST");
      return action.eventId == null
        ? request<EventClearingStatus>(port, "event-clearing/settings", "PUT", action)
        : request<EventClearingStatus>(port, "event-clearing/start", "POST", action);
    },
    washStatus: (signal?: AbortSignal) => get<WashStatus>("reappraisal/status", signal),
    washStart: (plan: WashPlan) => request<WashStatus>(port, "reappraisal/start", "POST", plan),
    washStop: () => request<WashStatus>(port, "reappraisal/stop", "POST"),
    automation: (action: AutomationCommand) => {
      if (action === "stop") return request<Automation>(port, "automation/stop", "POST");
      if (action === "resume") return request<Automation>(port, "automation/resume", "POST");
      if (action === "discard") return request<Automation>(port, "automation/discard", "POST");
      return "settings" in action
        ? request<Automation>(port, "automation/settings", "PUT", action.settings)
        : request<Automation>(port, "automation/start", "POST", action);
    },
    logs: (level: LogLevel | "all", search: string, afterId?: Id, signal?: AbortSignal) => {
      const query = new URLSearchParams({ limit: "1000", level });
      if (search) query.set("search", search);
      if (afterId != null) query.set("afterId", String(afterId));
      return get<LogPage>("logs?" + query, signal);
    },
    clearLogs: () => request<LogPage>(port, "logs/clear", "POST"),
    captures: (limit: number, signal?: AbortSignal) =>
      get<{ items: Capture[] }>("loot/recent?limit=" + limit, signal),
    rules: (signal?: AbortSignal) => get<Rules>("abyss-sl/rules", signal),
    catalog: (signal?: AbortSignal) => get<Catalog>("catalog", signal),
    stats: (signal?: AbortSignal) => get<Record<Bucket, Stats>>("loot/stats", signal),
    recent: (mode: Mode, signal?: AbortSignal) =>
      get<{ items: Capture[] }>("loot/recent?source=" + mode + "&limit=500", signal),
    resolve: (id: Id, type?: number | null, signal?: AbortSignal) =>
      get<{ name: string; contentType?: number }>(
        "catalog/resolve-item?contentId=" + id + (type != null && type > 0 ? "&contentType=" + type : ""),
        signal,
      ),
    preview: (captureId: Id, rules: Rule[], signal?: AbortSignal) =>
      request<Evaluation>(port, "abyss-sl/evaluate-preview", "POST", { captureId, rules }, signal),
    settings: (patch: Settings) => request<AbyssStatus>(port, "abyss-sl/settings", "PUT", patch),
    abort: () => request<AbyssStatus>(port, "abyss-sl/abort", "POST"),
    generalSlStatus: (signal?: AbortSignal) => get<GeneralSlStatus>("general-sl/status", signal),
    generalSlSettings: (patch: GeneralSlSettings) =>
      request<GeneralSlStatus>(port, "general-sl/settings", "PUT", patch),
    generalSlAbort: (reason?: string) =>
      request<GeneralSlStatus>(port, "general-sl/abort", "POST", reason ? { reason } : undefined),
    generalSlRules: (signal?: AbortSignal) => get<GeneralSlRulesDocument>("general-sl/rules", signal),
    saveGeneralSlRule: (rule: GeneralSlRule) =>
      request<GeneralSlRule>(
        port,
        "general-sl/rules" + (rule.id ? "/" + encodeURIComponent(rule.id) : ""),
        rule.id ? "PUT" : "POST",
        rule,
      ),
    toggleGeneralSlRule: (id: string, enabled: boolean) =>
      request<GeneralSlRule>(port, "general-sl/rules/" + encodeURIComponent(id) + "/enabled", "PATCH", {
        enabled,
      }),
    copyGeneralSlRule: (id: string, newName?: string) =>
      request<GeneralSlRule>(
        port,
        "general-sl/rules/" + encodeURIComponent(id) + "/copy",
        "POST",
        newName ? { newName } : undefined,
      ),
    removeGeneralSlRule: (id: string) =>
      request<{ ok: boolean; deletedId: string }>(
        port,
        "general-sl/rules/" + encodeURIComponent(id),
        "DELETE",
      ),
    generalSlCondition: (signal?: AbortSignal) =>
      get<GeneralSlConditionDocument>("general-sl/condition", signal),
    saveGeneralSlCondition: (condition: Condition | null) =>
      request<GeneralSlConditionDocument>(port, "general-sl/condition", "PUT", { condition }),
    clearGeneralSlCondition: () =>
      request<GeneralSlConditionDocument>(port, "general-sl/condition", "DELETE"),
    generalSlEvaluatePreview: (
      req: {
        captureId?: Id;
        source?: string;
        questType?: number;
        questId?: Id;
        drops?: unknown[];
        condition?: Condition | null;
        rules?: GeneralSlRule[];
      },
      signal?: AbortSignal,
    ) => request<GeneralSlEvaluation>(port, "general-sl/evaluate-preview", "POST", req, signal),
    navStatus: (signal?: AbortSignal) => get<AbyssNavStatus>("abyss-nav/status", signal),
    navSettings: (patch: AbyssNavSettings) =>
      request<AbyssNavStatus>(port, "abyss-nav/settings", "PUT", patch),
    navPause: () => request<AbyssNavStatus>(port, "abyss-nav/pause", "POST"),
    navMap: (mode?: Mode, signal?: AbortSignal) =>
      get<ApiMapSnapshot>("abyss-nav/map" + (mode ? "?mode=" + encodeURIComponent(mode) : ""), signal),
    codeCatalog: (signal?: AbortSignal) =>
      get<CodeCatalogSnapshot>("abyss-nav/codes/catalog", signal),
    codePolicy: (signal?: AbortSignal) => get<CodePolicyDocument>("abyss-nav/codes/policy", signal),
    saveCodePolicy: (doc: CodePolicyDocument) =>
      request<CodePolicyWriteResponse>(port, "abyss-nav/codes/policy", "PUT", doc),
    codePolicyProfile: (mode: Mode, signal?: AbortSignal) =>
      get<CodePolicyProfile>("abyss-nav/codes/policy/" + encodeURIComponent(mode), signal),
    saveCodePolicyProfile: (mode: Mode, profile: CodePolicyProfile) =>
      request<CodePolicyProfileWriteResponse>(
        port,
        "abyss-nav/codes/policy/" + encodeURIComponent(mode),
        "PUT",
        profile,
      ),
    copyCodePolicy: (sourceMode: Mode, targetMode: Mode, clearLists = false) =>
      request<CodePolicyCopyResponse>(
        port,
        "abyss-nav/codes/policy/" + encodeURIComponent(sourceMode) + "/copy",
        "POST",
        { targetMode, clearLists },
      ),
    codePresets: (signal?: AbortSignal) =>
      get<CodePresetsListResponse>("abyss-nav/codes/presets", signal),
    createCodePreset: (preset: CodePolicyPreset) =>
      request<CodePresetWriteResponse>(port, "abyss-nav/codes/presets", "POST", preset),
    updateCodePreset: (presetId: string, preset: CodePolicyPreset) =>
      request<CodePresetWriteResponse>(
        port,
        "abyss-nav/codes/presets/" + encodeURIComponent(presetId),
        "PUT",
        preset,
      ),
    deleteCodePreset: (presetId: string) =>
      request<{ ok: boolean; deletedId: string }>(
        port,
        "abyss-nav/codes/presets/" + encodeURIComponent(presetId),
        "DELETE",
      ),
    applyCodePreset: (presetId: string, targetMode: Mode, clearLists = false) =>
      request<CodePresetApplyResponse>(
        port,
        "abyss-nav/codes/presets/" + encodeURIComponent(presetId) + "/apply",
        "POST",
        { targetMode, clearLists },
      ),
    resumeCodePicker: () => request<AbyssNavStatus>(port, "abyss-nav/codes/resume", "POST"),
    codeEvaluatePreview: (req: CodeEvaluatePreviewRequest, signal?: AbortSignal) =>
      request<CodeEvaluationResult>(port, "abyss-nav/codes/evaluate-preview", "POST", req, signal),
    toggleRule: (m: Mode, id: string, enabled: boolean) =>
      request<Rule>(port, route(m, id) + "/enabled", "PATCH", { enabled }),
    copy: (m: Mode, id: string, targetMode: Mode) =>
      request<Rule>(port, route(m, id) + "/copy", "POST", { targetMode }),
    remove: (m: Mode, id: string) => request<{ deletedId: string }>(port, route(m, id), "DELETE"),
    save: (m: Mode, rule: Rule) => request<Rule>(port, route(m, rule.id), rule.id ? "PUT" : "POST", rule),
  };
}
export type Client = ReturnType<typeof api>;
