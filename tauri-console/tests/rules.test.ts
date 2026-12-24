import { describe, expect, it } from "vitest";
import { buildPreview, makeRule, parseId, ruleError, sortedItems } from "../src/model";
import type { LedgerItem, Rule } from "../src/model";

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
});
