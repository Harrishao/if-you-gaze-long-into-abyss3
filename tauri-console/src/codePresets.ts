import { stringify } from "lossless-json";
import {
  cloneCodePolicyProfile,
  type CodePolicyDocument,
  type CodePolicyPreset,
  type CodePolicyProfile,
  type WeightMode,
} from "./codeModel";
import type { ApiMapSnapshot, Id, Mode } from "./model";

export type PresetLibrary = CodePolicyDocument & { activePresetIds: Record<Mode, string | null> };
export type CodeList = "pinIds" | "banIds";

export function defaultCodeProfile(mode: Mode): CodePolicyProfile {
  const second = mode === "nether2";
  const weight = () => ({ mode: (second ? "adaptive" : "manual") as WeightMode, value: 1 });
  return {
    enabled: !second,
    allowedCategories: [1, 2, 3, 4],
    pinOverridesColorGate: true,
    pinIds: [],
    banIds: second ? [] : [40024],
    system: { passion: weight(), impact: weight() },
    position: { front: weight(), back: weight() },
    erosion: { linear: 1, threshold: 1 },
    effects: {
      maxHp: 10,
      takenDamageDown: 15,
      defence: 12,
      chargeMana: 30,
      skillChargeRate: 20,
      skillCharge: 20,
      damageUp: 35,
      skillDamageUp: 30,
      criticalDamage: 28,
      attack: 22,
      criticalRate: 18,
      comboRate: 18,
      grantCrest: 25,
    },
    meta: { researchPoint: 0 },
    advanced: {
      levelMultipliers: [1, 1.8, 2.6, 3.2],
      allowReplaceOnFull: true,
      replaceMinGainThreshold: 0,
      rerollThreshold: 0,
      declineThreshold: 0,
    },
  };
}

function freshName(items: CodePolicyPreset[], mode: Mode, base: string) {
  let name = base.slice(0, 32);
  for (let n = 2; items.some((p) => p.sourceMode === mode && p.name === name); n++) {
    const suffix = " " + n;
    name = base.slice(0, 32 - suffix.length) + suffix;
  }
  return name;
}

export function newCodePreset(
  items: CodePolicyPreset[],
  mode: Mode,
  source?: CodePolicyPreset,
): CodePolicyPreset {
  const profile = source ? cloneCodePolicyProfile(source.profile) : defaultCodeProfile(mode);
  if (source && source.sourceMode !== mode) {
    profile.pinIds = [];
    profile.banIds = [];
  }
  return {
    id: crypto.randomUUID(),
    sourceMode: mode,
    profile,
    description: source?.description ?? "",
    name: freshName(items, mode, source ? source.name.slice(0, 27) + " · 副本" : "新预设"),
  };
}

// Materialize v1 profiles in memory only. The first user change saves both modes atomically.
// A missing key represents a legacy profile. An explicit null represents an intentionally empty list.
export function prepareLibrary(doc: CodePolicyDocument): PresetLibrary {
  const presets = [...doc.presets];
  const activePresetIds = { nether1: null, nether2: null, ...doc.activePresetIds };
  for (const mode of ["nether1", "nether2"] as const) {
    if (doc.activePresetIds?.[mode] !== undefined) continue;
    const profile = doc.profiles[mode];
    const signature = stringify({ ...profile, enabled: false });
    const match = presets.find(
      (p) => p.sourceMode === mode && stringify({ ...p.profile, enabled: false }) === signature,
    );
    const current = match ?? {
      ...newCodePreset(presets, mode),
      name: freshName(presets, mode, "原有策略"),
      profile: cloneCodePolicyProfile(profile),
    };
    if (!match) presets.unshift(current);
    activePresetIds[mode] = current.id;
    // Keep old generic templates intact for legacy clients. Import their weights once.
    if (!Object.keys(doc.activePresetIds ?? {}).length) {
      for (const template of doc.presets.filter((p) => p.sourceMode == null)) {
        presets.push({
          ...newCodePreset(presets, mode, template),
          name: freshName(presets, mode, template.name),
        });
      }
    }
  }
  return { ...doc, presets, activePresetIds };
}

export type PresetAction =
  | { type: "select" | "delete"; mode: Mode; id: string }
  | { type: "save"; mode: Mode; preset: CodePolicyPreset };

export function changeLibrary(doc: PresetLibrary, action: PresetAction): PresetLibrary {
  const { mode } = action;
  let active = doc.activePresetIds[mode];
  const presets = [...doc.presets];
  if (action.type === "save") {
    const item = { ...action.preset, sourceMode: mode, name: action.preset.name.trim() };
    const index = presets.findIndex((p) => p.id === item.id);
    if (index < 0) presets.push(item);
    else presets[index] = item;
    active ??= item.id;
  } else {
    const items = presets.filter((p) => p.sourceMode === mode);
    const i = items.findIndex((p) => p.id === action.id);
    if (i < 0) return doc;
    if (action.type === "select") active = action.id;
    else {
      presets.splice(presets.indexOf(items[i]), 1);
      if (active === action.id) active = items[i + 1]?.id ?? items[i - 1]?.id ?? null;
    }
  }
  const selected = presets.find((p) => p.id === active);
  const profile = selected ? cloneCodePolicyProfile(selected.profile) : defaultCodeProfile(mode);
  profile.enabled = doc.profiles[mode].enabled;
  return {
    ...doc,
    presets,
    activePresetIds: { ...doc.activePresetIds, [mode]: active },
    profiles: { ...doc.profiles, [mode]: profile },
  };
}

export function setCodeList(profile: CodePolicyProfile, key: CodeList, ids: Id[]) {
  const other = key === "pinIds" ? "banIds" : "pinIds";
  const selected = new Set(ids);
  return { ...profile, [key]: [...selected], [other]: profile[other].filter((id) => !selected.has(id)) };
}

type Slot = { index: number; position: "front" | "back"; style: "passion" | "impact" | "unknown" };

export function readCodeParty(map: ApiMapSnapshot | undefined, mode: Mode) {
  const slots: Slot[] = [];
  const counts = { front: 0, back: 0, passion: 0, impact: 0 };
  if (map?.available && map.mode === mode) {
    for (const member of map.telemetry?.partyMembers ?? []) {
      if (!(member.characterId > 0) || ![1, 2].includes(member.partyPosition)) continue;
      const position = member.partyPosition === 1 ? "front" : "back";
      const { elementType: element = 0, manaType: mana } = member;
      let style: Slot["style"] = "unknown";
      if ([2, 3, 4].includes(element)) style = "passion";
      else if ([1, 5, 6].includes(element)) style = "impact";
      else if (element == null || element === 0 || element === 99) {
        if (mana === 2) style = "passion";
        if (mana === 3) style = "impact";
      }
      counts[position]++;
      if (style !== "unknown") counts[style]++;
      slots.push({ index: member.partyIndex ?? slots.length, position, style });
    }
  }
  return { slots: slots.sort((a, b) => a.index - b.index), counts };
}
