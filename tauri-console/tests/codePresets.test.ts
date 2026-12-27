import { expect, test } from "vitest";
import {
  changeLibrary,
  defaultCodeProfile,
  newCodePreset,
  prepareLibrary,
  readCodeParty,
  setCodeList,
} from "../src/codePresets";
import type { CodePolicyDocument } from "../src/codeModel";
import type { ApiMapSnapshot } from "../src/model";

test("new presets use the research-first template and keep each abyss's lists independent", () => {
  for (const mode of ["nether1", "nether2"] as const) {
    const { profile } = newCodePreset([], mode);
    expect(profile.pinIds).toEqual(mode === "nether1" ? [30024] : []);
    expect(profile.banIds).toEqual(mode === "nether1" ? [40024] : []);
    expect(profile.meta.researchPoint).toBe(100);
    expect(profile.erosion.threshold).toBe(0.1);
    expect(profile.effects).toMatchObject({ attack: 30, damageUp: 50, defence: 5 });
    expect(Object.values({ ...profile.system, ...profile.position }).every((w) => w.mode === "adaptive")).toBe(true);
    profile.meta.researchPoint = 0;
    expect(defaultCodeProfile(mode).meta.researchPoint).toBe(100);
  }
});

function legacy(): CodePolicyDocument {
  const generic = { ...newCodePreset([], "nether1"), sourceMode: null };
  generic.name = "均衡战力";
  generic.profile.pinIds = [10];
  const nether1 = defaultCodeProfile("nether1");
  nether1.pinIds = [9007199254740993n, 17];
  return {
    schemaVersion: 1,
    updatedAtUtc: "2026-12-26T09:00:00Z",
    activePresetIds: {},
    profiles: { nether1, nether2: defaultCodeProfile("nether2") },
    presets: [generic],
  };
}

test("materializing a legacy library preserves current profiles and does not migrate generic code IDs", () => {
  const old = legacy();
  const doc = prepareLibrary(old);
  expect(doc.presets).toHaveLength(5);
  expect(old.presets).toHaveLength(1);
  expect(doc.presets.find((p) => p.id === doc.activePresetIds.nether1)?.profile).toEqual(
    old.profiles.nether1,
  );
  expect(doc.presets.find((p) => p.id === doc.activePresetIds.nether2)?.profile).toEqual(
    old.profiles.nether2,
  );
  expect(
    doc.presets.find((p) => p.sourceMode === "nether2" && p.name === "均衡战力")?.profile.pinIds,
  ).toEqual([]);
  expect(prepareLibrary(doc)).toEqual(doc);
});

test("copy and edit never activate a second preset or share mutable lists", () => {
  const doc = prepareLibrary(legacy());
  const source = doc.presets.find((p) => p.id === doc.activePresetIds.nether1)!;
  const clone = newCodePreset(doc.presets, "nether1", source);
  const foreign = newCodePreset(doc.presets, "nether2", source);
  expect(clone.profile.pinIds).toEqual([9007199254740993n, 17]);
  clone.profile.pinIds.reverse();
  expect(source.profile.pinIds).toEqual([9007199254740993n, 17]);
  expect(foreign.profile.pinIds).toEqual([]);
  expect(foreign.profile.banIds).toEqual([]);
  expect(foreign.profile.effects).toEqual(source.profile.effects);
  const saved = changeLibrary(doc, { type: "save", mode: "nether1", preset: clone });
  expect(saved.activePresetIds).toEqual(doc.activePresetIds);
  expect(saved.profiles).toEqual(doc.profiles);
  const selected = changeLibrary(saved, { type: "select", mode: "nether1", id: clone.id });
  expect(selected.profiles.nether1.pinIds).toEqual([17, 9007199254740993n]);
  expect(selected.activePresetIds.nether2).toBe(doc.activePresetIds.nether2);
  expect(setCodeList(clone.profile, "banIds", [17, 17]).pinIds).toEqual([9007199254740993n]);
  expect(setCodeList(clone.profile, "banIds", [17, 17]).banIds).toEqual([17]);
});

test("deleting the selected row chooses its neighbor, deleting the last uses defaults, then first save selects", () => {
  const doc = prepareLibrary(legacy());
  const [first, second] = doc.presets.filter((p) => p.sourceMode === "nether1");
  const remaining = changeLibrary(doc, { type: "delete", mode: "nether1", id: first.id });
  expect(remaining.activePresetIds.nether1).toBe(second.id);
  const empty = prepareLibrary(changeLibrary(remaining, { type: "delete", mode: "nether1", id: second.id }));
  expect(empty.activePresetIds.nether1).toBeNull();
  expect(empty.profiles.nether1).toEqual(defaultCodeProfile("nether1"));
  expect(empty.presets.some((p) => p.sourceMode === "nether1")).toBe(false);
  expect(changeLibrary(empty, { type: "save", mode: "nether1", preset: first }).activePresetIds.nether1).toBe(
    first.id,
  );
});

test("party follows battle slots, includes fallen members, and rejects mismatched or unavailable snapshots", () => {
  const map = {
    available: true,
    mode: "nether1",
    telemetry: {
      partyMembers: [
        { characterId: 8, partyIndex: 2, partyPosition: 2, elementType: 6, isAlive: false },
        { characterId: 5, partyIndex: 0, partyPosition: 1, elementType: 99, manaType: 2 },
        { characterId: 6, partyIndex: 1, partyPosition: 1, elementType: 7, manaType: 3 },
        { characterId: 4, partyIndex: 3, partyPosition: 3, elementType: 1 },
        { characterId: 0, partyIndex: 4, partyPosition: 2, elementType: 1 },
      ],
    },
  } as ApiMapSnapshot;
  expect(readCodeParty(map, "nether1")).toEqual({
    counts: { front: 2, back: 1, impact: 1, passion: 1 },
    slots: [
      { index: 0, position: "front", style: "passion" },
      { index: 1, position: "front", style: "unknown" },
      { index: 2, position: "back", style: "impact" },
    ],
  });
  expect(readCodeParty(map, "nether2").slots).toHaveLength(0);
  expect(readCodeParty({ ...map, available: false }, "nether1").slots).toHaveLength(0);
});
