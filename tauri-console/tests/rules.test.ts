import { afterEach, describe, expect, it, vi } from "vitest";
import { createKeyedRuleSaver, createRuleSaver, ruleKey, type RuleSaveMeta } from "../src/autosave";
import {
  buildPreview,
  filterLedgerItems,
  generalRuleError,
  generalRuleSummary,
  makeGeneralSlRule,
  makeRule,
  parseId,
  ruleError,
  sortedItems,
} from "../src/model";
import type { GeneralSlRule, LedgerItem, Mode, Rule } from "../src/model";

describe("SL rules", () => {
  it("does not mutate saved rules when previewing a draft or insert it twice", () => {
    const first = { ...makeRule(), id: "a", enabled: true };
    const other = { ...makeRule(), id: "b" };
    const draft = { ...first, name: "新条件" };
    expect(buildPreview([first, other], draft)).toEqual([draft, other]);
    expect(first.name).not.toBe("新条件");
    const fresh = makeRule();
    expect(buildPreview([first], fresh)).toEqual([first, fresh]);
    expect(fresh.enabled).toBe(false);
  });
  it("validates scope, quantity, groups and nested negative conditions", () => {
    const rule = makeRule();
    expect(ruleError(rule)).toBeUndefined();
    expect(ruleError({ ...rule, scope: { floorMin: 101, floorMax: 90, battleScope: "any" } })).toBeTruthy();
    const test = (condition: Rule["condition"]) => ruleError({ ...rule, condition });
    expect(test({ type: "and", children: [] })).toBeTruthy();
    expect(test({ type: "not", child: { type: "item", contentIds: [0], minCount: 1 } })).toBeTruthy();
    expect(test({ type: "equipment_bag", rarity: 3, minCount: 0 })).toBeTruthy();
    expect(
      test({ type: "equipment_bag", rarity: 3, minCount: 2, equipmentTypes: [1040, 1050] }),
    ).toBeUndefined();
  });
  it("preserves positive Int64 IDs exactly", () => {
    expect(parseId("9223372036854775807")).toBe(9223372036854775807n);
    expect(parseId("9223372036854775808")).toBe(0);
    expect(parseId("1e6")).toBe(0);
  });
  it("does not reorder the statistics cache", () => {
    const items = [
      { rarity: 1, totalAmount: 12 },
      { rarity: 2, totalAmount: 4 },
    ] as LedgerItem[];
    expect(sortedItems(items, "rarity")[0].rarity).toBe(2);
    expect(sortedItems(items, "totalAmount")[0].rarity).toBe(1);
    expect(items[0].rarity).toBe(1);
  });
  it("filters ledger items to equipment bags only without mutating input", () => {
    const items = [
      { key: "bag:1", kind: "bag", rarity: 4, totalAmount: 2 },
      { key: "item:1", kind: "item", rarity: 3, totalAmount: 5 },
      { key: "bag:2", kind: "bag", rarity: 3, totalAmount: 1 },
    ] as LedgerItem[];
    expect(filterLedgerItems(items, false)).toHaveLength(3);
    expect(filterLedgerItems(items, true).map((i) => i.key)).toEqual(["bag:1", "bag:2"]);
    expect(items).toHaveLength(3);
  });
  it("validates and summarizes general SL rules", () => {
    const fresh = makeGeneralSlRule();
    expect(fresh.id).toBe("");
    expect(fresh.enabled).toBe(false);
    expect(generalRuleError(fresh)).toBeTruthy();
    expect(generalRuleSummary(fresh.condition)).toBe("待填写物品 ID");

    const single: GeneralSlRule = {
      id: "g1",
      name: "炎之弓",
      enabled: true,
      condition: { type: "item", contentIds: [14000500], contentType: null, label: "炎之弓", minCount: 2 },
    };
    expect(generalRuleError(single)).toBeUndefined();
    expect(generalRuleSummary(single.condition)).toBe("炎之弓 × 2");

    const group: GeneralSlRule = {
      id: "g2",
      name: "组合",
      enabled: true,
      condition: {
        type: "and",
        children: [
          { type: "item", contentIds: [1], minCount: 1 },
          { type: "item", contentIds: [2], minCount: 1 },
        ],
      },
    };
    expect(generalRuleSummary(group.condition)).toBe("全部满足 · 2 项条件");
  });
});

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

async function flushMicrotasks(turns = 5) {
  for (let i = 0; i < turns; i++) {
    await Promise.resolve();
  }
}

function ruleWith(id: string, overrides: Partial<Rule> = {}): Rule {
  return { ...makeRule(), id, name: "规则 " + id, ...overrides };
}

describe("createRuleSaver", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("persists discrete changes immediately at 0ms", async () => {
    vi.useFakeTimers();
    const persisted: Rule[] = [];
    const statuses: RuleSaveMeta[] = [];
    const savedCalls: Array<{ mode: Mode; saved: Rule; sent: Rule; stillLatest: boolean }> = [];
    const saver = createRuleSaver({
      isOnline: () => true,
      validate: ruleError,
      persist: async (_mode, rule) => {
        persisted.push(rule);
        return rule;
      },
      onSaved: (mode, saved, sent, stillLatest) => savedCalls.push({ mode, saved, sent, stillLatest }),
      onStatus: (_key, meta) => statuses.push(meta),
    });

    const r = ruleWith("r1", { scope: { floorMin: null, floorMax: null, battleScope: "strong" } });
    saver.schedule("nether1", r, true);
    expect(persisted).toEqual([r]);

    await flushMicrotasks();
    expect(savedCalls).toHaveLength(1);
    expect(savedCalls[0]).toMatchObject({ mode: "nether1", stillLatest: true });
    expect(statuses.map((s) => s.status)).toEqual(["saving", "saved"]);
  });

  it("debounces text and numeric changes over 350ms into a single persist", async () => {
    vi.useFakeTimers();
    const persisted: Rule[] = [];
    const statuses: RuleSaveMeta[] = [];
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => true,
      validate: ruleError,
      persist: async (_mode, rule) => {
        persisted.push(rule);
        return rule;
      },
      onSaved: () => {},
      onStatus: (_key, meta) => statuses.push(meta),
    });

    saver.schedule("nether1", ruleWith("r1", { name: "A" }), false);
    vi.advanceTimersByTime(200);
    saver.schedule("nether1", ruleWith("r1", { name: "AB" }), false);
    vi.advanceTimersByTime(349);
    expect(persisted).toHaveLength(0);

    vi.advanceTimersByTime(1);
    expect(persisted.map((r) => r.name)).toEqual(["AB"]);
    await flushMicrotasks();
    expect(statuses.at(-1)?.status).toBe("saved");
  });

  it("flushes pending saves immediately and skips already-saved versions", async () => {
    vi.useFakeTimers();
    const persisted: Rule[] = [];
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => true,
      validate: ruleError,
      persist: async (_mode, rule) => {
        persisted.push(rule);
        return rule;
      },
      onSaved: () => {},
      onStatus: () => {},
    });

    const r1 = ruleWith("r1", { name: "一" });
    const r2 = ruleWith("r2", { name: "二" });
    saver.schedule("nether1", r1, false);
    await saver.flush(ruleKey("nether1", "r1"));
    expect(persisted.map((r) => r.name)).toEqual(["一"]);

    await saver.flush(ruleKey("nether1", "r1"));
    expect(persisted).toHaveLength(1);

    saver.schedule("nether2", r2, false);
    await saver.flushAll();
    expect(persisted.map((r) => r.id)).toEqual(["r1", "r2"]);
    await saver.flushAll();
    expect(persisted).toHaveLength(2);
  });

  it("cancels pending save on invalid edit and saves once corrected", async () => {
    vi.useFakeTimers();
    const persisted: Rule[] = [];
    const statuses: RuleSaveMeta[] = [];
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => true,
      validate: ruleError,
      persist: async (_mode, rule) => {
        persisted.push(rule);
        return rule;
      },
      onSaved: () => {},
      onStatus: (_key, meta) => statuses.push(meta),
    });

    saver.schedule("nether1", ruleWith("r1", { name: "有效" }), false);
    saver.schedule("nether1", ruleWith("r1", { name: "   " }), false);
    expect(statuses.at(-1)?.status).toBe("invalid");

    vi.advanceTimersByTime(1000);
    expect(persisted).toHaveLength(0);

    saver.schedule("nether1", ruleWith("r1", { name: "已修正" }), false);
    vi.advanceTimersByTime(350);
    await flushMicrotasks();
    expect(persisted.map((r) => r.name)).toEqual(["已修正"]);
    expect(statuses.at(-1)?.status).toBe("saved");
  });

  it("serializes in-flight edits with latest-wins ordering", async () => {
    vi.useFakeTimers();
    const persisted: string[] = [];
    const gates: Array<ReturnType<typeof deferred<Rule>>> = [];
    const stillLatestFlags: Array<{ name: string; stillLatest: boolean }> = [];
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => true,
      validate: ruleError,
      persist: (_mode, rule) => {
        persisted.push(rule.name);
        const gate = deferred<Rule>();
        gates.push(gate);
        return gate.promise;
      },
      onSaved: (_mode, _saved, sent, stillLatest) => {
        stillLatestFlags.push({ name: sent.name, stillLatest });
      },
      onStatus: () => {},
    });

    const v1 = ruleWith("r1", { name: "v1" });
    const v2 = ruleWith("r1", { name: "v2" });
    const v3 = ruleWith("r1", { name: "v3" });
    saver.schedule("nether1", v1, true);
    saver.schedule("nether1", v2, true);
    saver.schedule("nether1", v3, true);
    expect(persisted).toEqual(["v1"]);

    gates[0].resolve(v1);
    await flushMicrotasks();
    expect(persisted).toEqual(["v1", "v3"]);
    expect(stillLatestFlags).toEqual([{ name: "v1", stillLatest: false }]);

    gates[1].resolve(v3);
    await flushMicrotasks();
    expect(stillLatestFlags).toEqual([
      { name: "v1", stillLatest: false },
      { name: "v3", stillLatest: true },
    ]);
  });

  it("cancel awaits in-flight request, ignores its result, and drops queued saves", async () => {
    vi.useFakeTimers();
    const persisted: string[] = [];
    const onSaved = vi.fn();
    const onStatus = vi.fn();
    const gate = deferred<Rule>();
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => true,
      validate: ruleError,
      persist: (_mode, rule) => {
        persisted.push(rule.name);
        return gate.promise;
      },
      onSaved,
      onStatus,
    });

    const r1 = ruleWith("r1", { name: "v1" });
    saver.schedule("nether1", r1, true);
    saver.schedule("nether1", ruleWith("r1", { name: "v2" }), true);
    onStatus.mockClear();

    let settled = false;
    const cancelling = saver.cancel(ruleKey("nether1", "r1")).then(() => {
      settled = true;
    });
    await flushMicrotasks();
    expect(settled).toBe(false);

    gate.resolve(r1);
    await cancelling;
    expect(settled).toBe(true);
    expect(persisted).toEqual(["v1"]);
    expect(onSaved).not.toHaveBeenCalled();
    expect(onStatus).not.toHaveBeenCalled();
    expect(saver.hasPendingOrInFlight(ruleKey("nether1", "r1"))).toBe(false);
  });

  it("queues offline edits for flushOffline and recovers from errors on retry", async () => {
    vi.useFakeTimers();
    let online = false;
    let shouldFail = true;
    const persisted: string[] = [];
    const statuses: RuleSaveMeta[] = [];
    const saver = createRuleSaver({
      delayMs: 350,
      isOnline: () => online,
      validate: ruleError,
      persist: async (_mode, rule) => {
        persisted.push(rule.name);
        if (shouldFail) throw new Error("boom");
        return rule;
      },
      onSaved: () => {},
      onStatus: (_key, meta) => statuses.push(meta),
    });

    const key = ruleKey("nether1", "r1");
    saver.schedule("nether1", ruleWith("r1", { name: "离线规则" }), true);
    expect(statuses.at(-1)?.status).toBe("offline");
    expect(persisted).toHaveLength(0);

    online = true;
    await saver.flushOffline();
    expect(persisted).toEqual(["离线规则"]);
    expect(statuses.at(-1)).toEqual({ status: "error", error: "boom" });

    shouldFail = false;
    await saver.retry(key);
    expect(persisted).toEqual(["离线规则", "离线规则"]);
    expect(statuses.at(-1)?.status).toBe("saved");
  });
});

describe("createKeyedRuleSaver", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("promotes a draft from POST to PUT without duplicate POST and returns persistedId on cancel", async () => {
    vi.useFakeTimers();
    const calls: Array<{ id: string; name: string }> = [];
    const gates: Array<ReturnType<typeof deferred<GeneralSlRule>>> = [];
    const savedCalls: Array<{ key: string; savedId: string; stillLatest: boolean }> = [];

    const saver = createKeyedRuleSaver<GeneralSlRule>({
      delayMs: 350,
      isOnline: () => true,
      validate: generalRuleError,
      persist: (_key, rule) => {
        calls.push({ id: rule.id, name: rule.name });
        const gate = deferred<GeneralSlRule>();
        gates.push(gate);
        return gate.promise;
      },
      onSaved: (key, saved, _sent, stillLatest) => {
        savedCalls.push({ key, savedId: saved.id, stillLatest });
      },
      onStatus: () => {},
    });

    const draft: GeneralSlRule = {
      id: "",
      name: "初稿",
      enabled: false,
      condition: { type: "or", children: [{ type: "item", contentIds: [14000500], contentType: null, minCount: 1 }] },
    };

    saver.schedule("draft:1", draft, false);
    vi.advanceTimersByTime(349);
    expect(calls).toHaveLength(0);

    vi.advanceTimersByTime(1);
    expect(calls).toEqual([{ id: "", name: "初稿" }]);

    // User keeps editing while POST is in flight.
    saver.schedule("draft:1", { ...draft, name: "修改后" }, true);
    gates[0].resolve({ ...draft, id: "srv-1" });
    await flushMicrotasks();

    // Second request must PUT using server-assigned id instead of issuing a second POST.
    expect(calls).toEqual([
      { id: "", name: "初稿" },
      { id: "srv-1", name: "修改后" },
    ]);
    expect(savedCalls).toEqual([{ key: "draft:1", savedId: "srv-1", stillLatest: false }]);

    // Cancel while second request is in flight must return the persisted server id.
    const cancelling = saver.cancel("draft:1");
    gates[1].resolve({ ...draft, id: "srv-1", name: "修改后" });
    expect(await cancelling).toBe("srv-1");
  });
});
