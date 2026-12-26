import type { Mode, Rule } from "./model";

export type SaveStatus = "saved" | "pending" | "saving" | "invalid" | "offline" | "error";

export interface RuleSaveMeta {
  status: SaveStatus;
  error?: string;
}

export interface KeyedRuleSaverOptions<TRule extends { id: string; enabled: boolean }> {
  delayMs?: number;
  isOnline: () => boolean;
  validate: (rule: TRule) => string | undefined;
  persist: (key: string, rule: TRule) => Promise<TRule>;
  formatError?: (error: unknown) => string;
  onSaved: (key: string, saved: TRule, sent: TRule, stillLatest: boolean) => void;
  onStatus: (key: string, meta: RuleSaveMeta) => void;
}

export interface KeyedRuleSaver<TRule extends { id: string; enabled: boolean }> {
  schedule: (key: string, rule: TRule, immediate: boolean) => void;
  flush: (key: string) => Promise<void>;
  flushAll: () => Promise<void>;
  flushOffline: () => Promise<void>;
  retry: (key: string) => Promise<void>;
  syncEnabled: (key: string, enabled: boolean) => void;
  hasPendingOrInFlight: (key: string) => boolean;
  cancel: (key: string) => Promise<string | undefined>;
  dispose: () => void;
}

interface KeyedEntry<TRule extends { id: string; enabled: boolean }> {
  rule: TRule;
  persistedId?: string;
  version: number;
  savedVersion: number;
  timer?: ReturnType<typeof setTimeout>;
  inFlight?: Promise<void>;
  deleted: boolean;
  status: SaveStatus;
}

export function createKeyedRuleSaver<TRule extends { id: string; enabled: boolean }>(
  options: KeyedRuleSaverOptions<TRule>,
): KeyedRuleSaver<TRule> {
  const delayMs = options.delayMs ?? 350;
  const formatError =
    options.formatError ?? ((error: unknown) => (error instanceof Error ? error.message : String(error)));
  const entries = new Map<string, KeyedEntry<TRule>>();

  function clearTimer(entry: KeyedEntry<TRule>) {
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

        const snapshot =
          !entry.rule.id && entry.persistedId
            ? { ...entry.rule, id: entry.persistedId }
            : entry.rule;
        entry.rule = snapshot;
        const sentVersion = entry.version;
        entry.status = "saving";
        options.onStatus(key, { status: "saving" });

        try {
          const saved = await options.persist(key, snapshot);
          if (saved.id) {
            entry.persistedId = saved.id;
            if (!entry.rule.id) {
              entry.rule = { ...entry.rule, id: saved.id };
            }
          }
          if (entry.deleted) return;
          entry.savedVersion = sentVersion;
          const stillLatest = entry.version === sentVersion;
          options.onSaved(key, saved, snapshot, stillLatest);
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

  function schedule(key: string, rule: TRule, immediate: boolean) {
    let entry = entries.get(key);
    if (!entry) {
      entry = {
        rule,
        persistedId: rule.id || undefined,
        version: 0,
        savedVersion: 0,
        deleted: false,
        status: "saved",
      };
      entries.set(key, entry);
    }

    const nextRule = !rule.id && entry.persistedId ? { ...rule, id: entry.persistedId } : rule;
    if (nextRule.id) entry.persistedId = nextRule.id;

    entry.deleted = false;
    entry.rule = nextRule;
    entry.version += 1;
    clearTimer(entry);

    if (options.validate(nextRule)) {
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

  async function cancel(key: string): Promise<string | undefined> {
    const entry = entries.get(key);
    if (!entry) return undefined;
    clearTimer(entry);
    entry.deleted = true;
    const pending = entry.inFlight;
    if (pending) await pending;
    const persistedId = entry.persistedId ?? (entry.rule.id || undefined);
    if (entries.get(key) === entry) entries.delete(key);
    return persistedId;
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

export const ruleKey = (mode: Mode, id: string) => mode + "/" + id;

function parseRuleMode(key: string): Mode {
  return key.startsWith("nether2/") ? "nether2" : "nether1";
}

export function createRuleSaver(options: RuleSaverOptions): RuleSaver {
  const modeByKey = new Map<string, Mode>();
  const inner = createKeyedRuleSaver<Rule>({
    delayMs: options.delayMs,
    isOnline: options.isOnline,
    validate: options.validate,
    formatError: options.formatError,
    persist: (key, rule) => options.persist(modeByKey.get(key) ?? parseRuleMode(key), rule),
    onSaved: (key, saved, sent, stillLatest) => {
      const mode = modeByKey.get(key) ?? parseRuleMode(key);
      if (stillLatest) modeByKey.delete(key);
      options.onSaved(mode, saved, sent, stillLatest);
    },
    onStatus: options.onStatus,
  });

  return {
    schedule: (mode, rule, immediate) => {
      if (!rule.id) return;
      const key = ruleKey(mode, rule.id);
      modeByKey.set(key, mode);
      inner.schedule(key, rule, immediate);
    },
    flush: (key) => inner.flush(key),
    flushAll: () => inner.flushAll(),
    flushOffline: () => inner.flushOffline(),
    retry: (key) => inner.retry(key),
    syncEnabled: (key, enabled) => inner.syncEnabled(key, enabled),
    hasPendingOrInFlight: (key) => inner.hasPendingOrInFlight(key),
    cancel: async (key) => {
      modeByKey.delete(key);
      await inner.cancel(key);
    },
    dispose: () => {
      modeByKey.clear();
      inner.dispose();
    },
  };
}
