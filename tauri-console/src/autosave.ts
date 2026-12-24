import type { Mode, Rule } from "./model";

export type SaveStatus = "saved" | "pending" | "saving" | "invalid" | "offline" | "error";

export interface RuleSaveMeta {
  status: SaveStatus;
  error?: string;
}

export interface RuleSaverOptions {
  delayMs?: number;
  isOnline: () => boolean;
  validate: (rule: Rule) => string | undefined;
  persist: (mode: Mode, rule: Rule) => Promise<Rule>;
  formatError?: (error: unknown) => string;
  onSaved: (mode: Mode, saved: Rule, sent: Rule, stillLatest: boolean) => void;
  onStatus: (key: string, meta: RuleSaveMeta) => void;
}

export interface RuleSaver {
  schedule: (mode: Mode, rule: Rule, immediate: boolean) => void;
  flush: (key: string) => Promise<void>;
  flushAll: () => Promise<void>;
  flushOffline: () => Promise<void>;
  retry: (key: string) => Promise<void>;
  syncEnabled: (key: string, enabled: boolean) => void;
  hasPendingOrInFlight: (key: string) => boolean;
  cancel: (key: string) => Promise<void>;
  dispose: () => void;
}

interface Entry {
  mode: Mode;
  rule: Rule;
  version: number;
  savedVersion: number;
  timer?: ReturnType<typeof setTimeout>;
  inFlight?: Promise<void>;
  deleted: boolean;
  status: SaveStatus;
}

export const ruleKey = (mode: Mode, id: string) => mode + "/" + id;

export function createRuleSaver(options: RuleSaverOptions): RuleSaver {
  const delayMs = options.delayMs ?? 350;
  const formatError =
    options.formatError ?? ((error: unknown) => (error instanceof Error ? error.message : String(error)));
  const entries = new Map<string, Entry>();

  function clearTimer(entry: Entry) {
    if (entry.timer !== undefined) {
      clearTimeout(entry.timer);
      entry.timer = undefined;
    }
  }

  function flush(key: string): Promise<void> {
    const entry = entries.get(key);
    if (!entry || entry.deleted) return Promise.resolve();
    clearTimer(entry);
    if (entry.inFlight) return entry.inFlight;
    if (entry.version === entry.savedVersion && entry.status === "saved") return Promise.resolve();

    const run = (async () => {
      while (true) {
        if (entry.deleted) return;
        if (entry.version === entry.savedVersion && entry.status === "saved") return;

        if (options.validate(entry.rule)) {
          entry.status = "invalid";
          options.onStatus(key, { status: "invalid" });
          return;
        }

        if (!options.isOnline()) {
          entry.status = "offline";
          options.onStatus(key, { status: "offline" });
          return;
        }

        const snapshot = entry.rule;
        const sentVersion = entry.version;
        entry.status = "saving";
        options.onStatus(key, { status: "saving" });

        try {
          const saved = await options.persist(entry.mode, snapshot);
          if (entry.deleted) return;
          entry.savedVersion = sentVersion;
          const stillLatest = entry.version === sentVersion;
          options.onSaved(entry.mode, saved, snapshot, stillLatest);
          if (stillLatest) {
            entry.status = "saved";
            options.onStatus(key, { status: "saved" });
            if (entries.get(key) === entry) entries.delete(key);
            return;
          }
          if (entry.timer !== undefined) return;
        } catch (err) {
          if (!entry.deleted) {
            entry.status = "error";
            options.onStatus(key, { status: "error", error: formatError(err) });
          }
          return;
        }
      }
    })();

    entry.inFlight = run;
    void run.finally(() => {
      if (entry.inFlight === run) entry.inFlight = undefined;
    });
    return run;
  }

  function schedule(mode: Mode, rule: Rule, immediate: boolean) {
    if (!rule.id) return;
    const key = ruleKey(mode, rule.id);
    let entry = entries.get(key);
    if (!entry) {
      entry = {
        mode,
        rule,
        version: 0,
        savedVersion: 0,
        deleted: false,
        status: "saved",
      };
      entries.set(key, entry);
    }

    entry.deleted = false;
    entry.mode = mode;
    entry.rule = rule;
    entry.version += 1;
    clearTimer(entry);

    if (options.validate(rule)) {
      entry.status = "invalid";
      options.onStatus(key, { status: "invalid" });
      return;
    }

    if (!options.isOnline()) {
      entry.status = "offline";
      options.onStatus(key, { status: "offline" });
      return;
    }

    if (immediate) {
      void flush(key);
      return;
    }

    entry.status = "pending";
    options.onStatus(key, { status: "pending" });
    const target = entry;
    target.timer = setTimeout(() => {
      target.timer = undefined;
      void flush(key);
    }, delayMs);
  }

  function flushAll(): Promise<void> {
    const keys = Array.from(entries.keys());
    return Promise.all(keys.map((key) => flush(key))).then(() => undefined);
  }

  function flushOffline(): Promise<void> {
    const keys: string[] = [];
    for (const [key, entry] of entries) {
      if (!entry.deleted && entry.status === "offline") keys.push(key);
    }
    return Promise.all(keys.map((key) => flush(key))).then(() => undefined);
  }

  function retry(key: string): Promise<void> {
    return flush(key);
  }

  function syncEnabled(key: string, enabled: boolean) {
    const entry = entries.get(key);
    if (!entry || entry.deleted) return;
    entry.rule = { ...entry.rule, enabled };
  }

  function hasPendingOrInFlight(key: string): boolean {
    const entry = entries.get(key);
    if (!entry || entry.deleted) return false;
    return entry.status !== "saved" || entry.timer !== undefined || entry.inFlight !== undefined;
  }

  async function cancel(key: string): Promise<void> {
    const entry = entries.get(key);
    if (!entry) return;
    clearTimer(entry);
    entry.deleted = true;
    const pending = entry.inFlight;
    if (pending) await pending;
    if (entries.get(key) === entry) entries.delete(key);
  }

  function dispose() {
    for (const entry of entries.values()) {
      clearTimer(entry);
      entry.deleted = true;
    }
    entries.clear();
  }

  return {
    schedule,
    flush,
    flushAll,
    flushOffline,
    retry,
    syncEnabled,
    hasPendingOrInFlight,
    cancel,
    dispose,
  };
}
