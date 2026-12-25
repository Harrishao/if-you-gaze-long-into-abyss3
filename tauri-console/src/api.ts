import { invoke, isTauri } from "@tauri-apps/api/core";
import { parse, stringify } from "lossless-json";
import type {
  AbyssNavSettings,
  AbyssNavStatus,
  AbyssStatus,
  ApiMapSnapshot,
  Bucket,
  Capture,
  Catalog,
  Evaluation,
  Id,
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
  throw new Error("未找到 IYGLIA 3，请启动游戏并启用本地 API");
}

export function api(port: number) {
  const route = (m: Mode, id = "") => "abyss-sl/rules/" + m + (id ? "/" + encodeURIComponent(id) : "");
  const get = <T>(path: string, signal?: AbortSignal) => request<T>(port, path, "GET", undefined, signal);
  return {
    status: (signal?: AbortSignal) => get<Status>("status", signal),
    rules: (signal?: AbortSignal) => get<Rules>("abyss-sl/rules", signal),
    catalog: (signal?: AbortSignal) => get<Catalog>("catalog", signal),
    stats: (signal?: AbortSignal) => get<Record<Bucket, Stats>>("loot/stats", signal),
    recent: (mode: Mode, signal?: AbortSignal) =>
      get<{ items: Capture[] }>("loot/recent?source=" + mode + "&limit=500", signal),
    resolve: (id: Id, type: number, signal?: AbortSignal) =>
      get<{ name: string }>("catalog/resolve-item?contentId=" + id + "&contentType=" + type, signal),
    preview: (captureId: Id, rules: Rule[], signal?: AbortSignal) =>
      request<Evaluation>(port, "abyss-sl/evaluate-preview", "POST", { captureId, rules }, signal),
    settings: (patch: Settings) => request<AbyssStatus>(port, "abyss-sl/settings", "PUT", patch),
    abort: () => request<AbyssStatus>(port, "abyss-sl/abort", "POST"),
    navStatus: (signal?: AbortSignal) => get<AbyssNavStatus>("abyss-nav/status", signal),
    navSettings: (patch: AbyssNavSettings) =>
      request<AbyssNavStatus>(port, "abyss-nav/settings", "PUT", patch),
    navPause: () => request<AbyssNavStatus>(port, "abyss-nav/pause", "POST"),
    navMap: (mode?: Mode, signal?: AbortSignal) =>
      get<ApiMapSnapshot>("abyss-nav/map" + (mode ? "?mode=" + encodeURIComponent(mode) : ""), signal),
    toggleRule: (m: Mode, id: string, enabled: boolean) =>
      request<Rule>(port, route(m, id) + "/enabled", "PATCH", { enabled }),
    copy: (m: Mode, id: string, targetMode: Mode) =>
      request<Rule>(port, route(m, id) + "/copy", "POST", { targetMode }),
    remove: (m: Mode, id: string) => request<{ deletedId: string }>(port, route(m, id), "DELETE"),
    save: (m: Mode, rule: Rule) => request<Rule>(port, route(m, rule.id), rule.id ? "PUT" : "POST", rule),
  };
}
export type Client = ReturnType<typeof api>;
