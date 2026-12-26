import type { ApiPartyMember, Id, Mode } from "./model";

export type WeightMode = "manual" | "adaptive";

export interface AdaptiveWeightSetting {
  mode: WeightMode;
  value: number;
}

export type CodeEffectKey =
  | "maxHp"
  | "takenDamageDown"
  | "defence"
  | "chargeMana"
  | "skillChargeRate"
  | "skillCharge"
  | "damageUp"
  | "skillDamageUp"
  | "criticalDamage"
  | "attack"
  | "criticalRate"
  | "comboRate"
  | "grantCrest";

export interface CodeSystemWeights {
  passion: AdaptiveWeightSetting;
  impact: AdaptiveWeightSetting;
}

export interface CodePositionWeights {
  front: AdaptiveWeightSetting;
  back: AdaptiveWeightSetting;
}

export interface CodeErosionWeights {
  linear: number;
  threshold: number;
}

export interface CodeEffectWeights {
  maxHp: number;
  takenDamageDown: number;
  defence: number;
  chargeMana: number;
  skillChargeRate: number;
  skillCharge: number;
  damageUp: number;
  skillDamageUp: number;
  criticalDamage: number;
  attack: number;
  criticalRate: number;
  comboRate: number;
  grantCrest: number;
}

export interface CodeMetaWeights {
  researchPoint: number;
}

export interface CodeAdvancedSettings {
  levelMultipliers: number[];
  allowReplaceOnFull: boolean;
  replaceMinGainThreshold: number;
  rerollThreshold: number;
  declineThreshold: number;
}

export interface CodePolicyProfile {
  enabled: boolean;
  allowedCategories: number[];
  pinOverridesColorGate: boolean;
  pinIds: Id[];
  banIds: Id[];
  system: CodeSystemWeights;
  position: CodePositionWeights;
  erosion: CodeErosionWeights;
  effects: CodeEffectWeights;
  meta: CodeMetaWeights;
  advanced: CodeAdvancedSettings;
}

export interface CodePolicyPreset {
  id: string;
  name: string;
  description: string;
  sourceMode: Mode | null;
  profile: CodePolicyProfile;
}

export interface CodePolicyDocument {
  schemaVersion: number;
  updatedAtUtc: string;
  profiles: Record<Mode, CodePolicyProfile>;
  activePresetIds?: Partial<Record<Mode, string | null>>;
  presets: CodePolicyPreset[];
}

export interface CodeCatalogLevelEffect {
  level: number;
  name: string;
  description: string;
  effectType: number;
  param1: Id;
  param2: Id;
  param3: Id;
  power: number;
}

export interface CodeCatalogBuffParam {
  buffTypeValue: number;
  buffTypeName: string;
  ratePerMille?: number | null;
  fixedPermille?: number | null;
  fixedValue?: number | null;
  abnormalPermille?: number | null;
  grantStackCount?: number | null;
  targetFilterSummary?: string | null;
  rangeSummary?: string | null;
}

export interface CodeCatalogSituation {
  typeName: string;
  percent?: number | null;
  threshold?: number | null;
  durationMs?: number | null;
  count?: number | null;
  probabilityPerMille?: number | null;
  summary: string;
  specifyBuffType?: boolean | null;
  buffTypeValue?: number | null;
  buffTypeName?: string | null;
  stackCount?: number | null;
}

export interface CodeCatalogScopeFilter {
  ignoreDeadUnit: boolean;
  partyPositions: string[];
  elements: string[];
  manaTypes: string[];
  unions: string[];
  jobGroups: string[];
  jobSpecies: string[];
  weapons: string[];
  rawSummary: string;
}

export interface CodeCatalogAbilityDetail {
  abilityEffectId: Id;
  abilityLevel: number;
  source: string;
  scopeType: string;
  playerScope?: CodeCatalogScopeFilter | null;
  enemyScope?: CodeCatalogScopeFilter | null;
  targetType: string;
  situations: CodeCatalogSituation[];
  effectClass: string;
  buffs: CodeCatalogBuffParam[];
  effectTags: string[];
  extraDetail?: string | null;
  linkedBuffTypeValue?: number | null;
  linkedBuffTypeName?: string | null;
  manaEnergy?: number | null;
  skillChargePermille?: number | null;
  crestGrantCount?: number | null;
}

export interface CodeCatalogEntry {
  id: Id;
  netherId: Id;
  modeKey: string;
  name: string;
  description: string;
  codeType: number;
  codeTypeName: string;
  rarity: number;
  rarityLabel: string;
  category: number;
  categoryLabel: string;
  effectType: number;
  effectTypeName: string;
  param1: Id;
  param2: Id;
  param3: Id;
  power: number;
  assetId: string;
  maxLevel: number;
  runtimeMaxLevel?: number | null;
  levelEffects: CodeCatalogLevelEffect[];
  ability?: CodeCatalogAbilityDetail | null;
}

export interface CodeCatalogCategorySkill {
  id: Id;
  netherId: Id;
  modeKey: string;
  category: number;
  categoryLabel: string;
  counter: number;
  name: string;
  description: string;
  effectType: number;
  effectTypeName: string;
  param1: Id;
  param2: Id;
  param3: Id;
  ability?: CodeCatalogAbilityDetail | null;
}

export interface CodeCatalogNetherDef {
  id: Id;
  type: number;
  modeKey: string;
  title: string;
  maxCodeCount: number;
}

export interface CodeCatalogSnapshot {
  available: boolean;
  error?: string | null;
  capturedAtUtc: string;
  abilityStoreReady: boolean;
  totalCodes: number;
  abilityResolvedCount: number;
  exportedJsonPath?: string | null;
  exportedMarkdownPath?: string | null;
  nethers: CodeCatalogNetherDef[];
  codes: CodeCatalogEntry[];
  categorySkills: CodeCatalogCategorySkill[];
}

export interface CodePolicyWriteResponse {
  document: CodePolicyDocument;
  warnings: string[];
}

export interface CodePolicyProfileWriteResponse {
  mode: Mode;
  profile: CodePolicyProfile;
  warnings: string[];
}

export interface CodePolicyCopyResponse {
  sourceMode: Mode;
  targetMode: Mode;
  profile: CodePolicyProfile;
  document: CodePolicyDocument;
  warnings: string[];
}

export interface CodePresetsListResponse {
  count: number;
  items: CodePolicyPreset[];
}

export interface CodePresetWriteResponse {
  preset: CodePolicyPreset;
  warnings: string[];
}

export interface CodePresetApplyResponse {
  presetId: string;
  targetMode: Mode;
  profile: CodePolicyProfile;
  warnings: string[];
}

export interface CodeCandidateSnapshot {
  slotIndex: number;
  codeId: Id;
  isInteractable?: boolean;
  isSelected?: boolean;
  isHappening?: boolean;
  ownedLevel?: number;
  grantPreviewLevel?: number;
  canLevelUp?: boolean;
  needsReplaceBeforeGrant?: boolean | null;
  runtimePowerDelta?: number | null;
  replaceRemoveExcludeCodeId?: Id | null;
  summary?: string;
}

export interface CodeOwnedCodeSnapshot {
  codeId: Id;
  level: number;
  maxLevel: number;
  category: number;
  isHappening: boolean;
  canRemoveOnReplace: boolean;
  isInteractable?: boolean;
  isSelected?: boolean;
  tabIndex: number;
  modelIndex: number;
  power?: number | null;
}

export interface CodeEvaluatePreviewRequest {
  mode?: Mode;
  profile?: CodePolicyProfile | null;
  codeIds?: Id[] | null;
  candidates?: CodeCandidateSnapshot[] | null;
  ownedCodes?: CodeOwnedCodeSnapshot[] | null;
  maxCodeCount?: number | null;
  partyMembers?: ApiPartyMember[] | null;
  canReroll?: boolean;
  remainingReroll?: number;
  canDecline?: boolean;
  isForcedGrant?: boolean;
  allowHappeningAsReplaceSource?: boolean;
}

export interface CodePartyCoverage {
  effectivePassion: number;
  effectiveImpact: number;
  effectiveFront: number;
  effectiveBack: number;
  mainMemberCount: number;
  passionCount: number;
  impactCount: number;
  frontCount: number;
  backCount: number;
  isSnapshotValid: boolean;
  diagnostics: string[];
}

export interface CodeCandidateBreakdown {
  slotIndex: number;
  codeId: Id;
  domainKind: string;
  effectKey: string;
  systemKind: string;
  positionKind: string;
  erosionKind: string;
  isNegatedHappening: boolean;
  isUnknownEffect: boolean;
  isFeatureIncomplete: boolean;
  isKnownZeroScore: boolean;
  isInteractable: boolean;
  isMaxLevelBlocked: boolean;
  isBlockedByColorGate: boolean;
  isBanned: boolean;
  isPinned: boolean;
  pinOrderIndex: number;
  isBlockedByAllowReplaceOnFull: boolean;
  isBlockedByNoReplaceTarget: boolean;
  isJointZeroCoverageTriggered: boolean;
  effectBase: number;
  systemMultiplier: number;
  positionMultiplier: number;
  erosionMultiplier: number;
  baseScore: number;
  ownedScore: number;
  levelMultiplierApplied: number;
  netGain: number;
  powerDelta: number;
  tieBreakerMagnitude: number;
  requiresReplace: boolean;
  plannedRemoveCodeId?: Id | null;
  plannedRemoveTabIndex?: number | null;
  plannedRemoveModelIndex?: number | null;
  plannedRemoveScore?: number | null;
  usedFallbackTier: number;
  statusLabel: string;
  diagnostics: string[];
}

export interface CodePickDecision {
  decisionKind: string;
  shouldPause: boolean;
  selectedIndex?: number | null;
  selectedCodeId?: Id | null;
  replaceRemoveCodeId?: Id | null;
  replaceRemoveTabIndex?: number | null;
  replaceRemoveModelIndex?: number | null;
  requiresReplace: boolean;
  netGain?: number | null;
  powerDelta?: number | null;
  reason: string;
  summary: string;
  diagnostics: string[];
}

export interface CodeEvaluationResult {
  decision: CodePickDecision;
  partyCoverage: CodePartyCoverage;
  candidates: CodeCandidateBreakdown[];
  eligibleRemoveTargets: CodeOwnedCodeSnapshot[];
  fallbackTierUsed: number;
  usedForcedFallback: boolean;
  diagnostics: string[];
}

export interface CodeCategoryMeta {
  value: number;
  label: string;
  shortLabel: string;
  accent: "red" | "yellow" | "blue" | "purple";
}

export const CODE_CATEGORIES: readonly CodeCategoryMeta[] = [
  { value: 1, label: "红", shortLabel: "红", accent: "red" },
  { value: 2, label: "黄", shortLabel: "黄", accent: "yellow" },
  { value: 3, label: "蓝", shortLabel: "蓝", accent: "blue" },
  { value: 4, label: "紫", shortLabel: "紫", accent: "purple" },
];

export interface CodeEffectMeta {
  key: CodeEffectKey;
  label: string;
  note?: string;
  nether1Only?: boolean;
}

export const CODE_EFFECT_META: readonly CodeEffectMeta[] = [
  { key: "maxHp", label: "最大生命" },
  { key: "takenDamageDown", label: "受到伤害降低" },
  { key: "defence", label: "防御力" },
  { key: "chargeMana", label: "法力充能", nether1Only: true },
  { key: "skillChargeRate", label: "技能充能效率" },
  { key: "skillCharge", label: "即时技能充能" },
  { key: "damageUp", label: "造成伤害提升", nether1Only: true },
  { key: "skillDamageUp", label: "技能伤害提升" },
  { key: "criticalDamage", label: "暴击伤害" },
  { key: "attack", label: "攻击力" },
  { key: "criticalRate", label: "暴击率" },
  { key: "comboRate", label: "连击率" },
  { key: "grantCrest", label: "赋予纹章", note: "情热/冲击合并" },
];

export interface SpecialCodeNote {
  kind: "warn" | "info";
  label: string;
  text: string;
}

export const SPECIAL_CODE_NOTES: Record<number, SpecialCodeNote> = {
  120018: {
    kind: "warn",
    label: "文本误译",
    text: "文本误译：实际为情热体系（火/水/土）",
  },
  120019: {
    kind: "warn",
    label: "文本误译",
    text: "文本误译：实际为情热体系（火/水/土）",
  },
  140024: {
    kind: "warn",
    label: "高风险",
    text: "高风险侵蚀增益卡，默认未禁用，请按需评估",
  },
  30024: {
    kind: "info",
    label: "侵蚀修正",
    text: "侵蚀减缓修正卡，默认 0 分；如需主动抓取并防满槽误删请加入必抓白名单",
  },
  130024: {
    kind: "info",
    label: "侵蚀修正",
    text: "侵蚀减缓修正卡，默认 0 分；如需主动抓取并防满槽误删请加入必抓白名单",
  },
  40024: {
    kind: "info",
    label: "侵蚀增幅",
    text: "侵蚀增幅卡，第一深渊默认拉黑",
  },
};

export function cloneCodePolicyProfile(p: CodePolicyProfile): CodePolicyProfile {
  return {
    enabled: p.enabled,
    allowedCategories: [...p.allowedCategories],
    pinOverridesColorGate: p.pinOverridesColorGate,
    pinIds: [...p.pinIds],
    banIds: [...p.banIds],
    system: {
      passion: { ...p.system.passion },
      impact: { ...p.system.impact },
    },
    position: {
      front: { ...p.position.front },
      back: { ...p.position.back },
    },
    erosion: { ...p.erosion },
    effects: { ...p.effects },
    meta: { ...p.meta },
    advanced: {
      ...p.advanced,
      levelMultipliers: [...p.advanced.levelMultipliers],
    },
  };
}

const PASSION_ELEMENTS = new Set(["Fire", "Water", "Earth"]);
const IMPACT_ELEMENTS = new Set(["Artifact", "Light", "Dark"]);
const CREST_PASSION_BUFF_TYPE = 10000001;
const CREST_IMPACT_BUFF_TYPE = 10000002;
const MISTRANSLATED_CODE_IDS = new Set([120018, 120019]);

export interface CatalogCardTags {
  domain: string;
  systemLabel: string;
  positionLabel: string;
  erosionLabel: string;
  isHappening: boolean;
  isMistranslated: boolean;
}

export function extractCatalogCardTags(entry: CodeCatalogEntry): CatalogCardTags {
  const isHappening = entry.codeType === 2;
  const isMistranslated = MISTRANSLATED_CODE_IDS.has(Number(entry.id));

  let domain: string;
  if (isHappening) {
    domain = "负面";
  } else if (entry.effectType === 12) {
    domain = "研究点";
  } else if (entry.effectType === 6 || entry.effectType === 7) {
    domain = "侵蚀修正";
  } else if (entry.ability?.effectClass) {
    domain = "战斗";
  } else {
    domain = "未知";
  }

  let systemLabel = "通用";
  let positionLabel = "全体";
  let erosionLabel = "";

  const ability = entry.ability;
  if (domain === "战斗" && ability) {
    let hasPassion = false;
    let hasImpact = false;

    const elements = ability.playerScope?.elements;
    if (elements && elements.length > 0) {
      if (elements.every((el) => PASSION_ELEMENTS.has(el))) {
        hasPassion = true;
      } else if (elements.every((el) => IMPACT_ELEMENTS.has(el))) {
        hasImpact = true;
      }
    }

    if (ability.buffs) {
      for (const buff of ability.buffs) {
        if (buff.buffTypeValue === CREST_PASSION_BUFF_TYPE) hasPassion = true;
        else if (buff.buffTypeValue === CREST_IMPACT_BUFF_TYPE) hasImpact = true;
      }
    }

    if (ability.linkedBuffTypeValue === CREST_PASSION_BUFF_TYPE) {
      hasPassion = true;
    } else if (ability.linkedBuffTypeValue === CREST_IMPACT_BUFF_TYPE) {
      hasImpact = true;
    }

    if (ability.situations) {
      for (const situation of ability.situations) {
        if (situation.specifyBuffType !== true) continue;
        if (situation.buffTypeValue === CREST_PASSION_BUFF_TYPE) hasPassion = true;
        else if (situation.buffTypeValue === CREST_IMPACT_BUFF_TYPE) hasImpact = true;
      }
    }

    if (hasPassion && !hasImpact) systemLabel = "情热";
    else if (hasImpact && !hasPassion) systemLabel = "冲击";

    const positions = ability.playerScope?.partyPositions;
    if (positions && positions.length > 0) {
      if (positions.every((pos) => pos === "Front")) positionLabel = "前排";
      else if (positions.every((pos) => pos === "Back")) positionLabel = "后排";
    }

    if (ability.effectClass === "AbilityEffectErosionLinkedBuff") {
      erosionLabel = "线性联动";
    } else if (
      ability.situations?.some(
        (s) =>
          s.typeName === "BattleSituationAboveErosion" ||
          s.typeName === "BattleSituationBelowErosion",
      )
    ) {
      erosionLabel = "阈值触发";
    }
  }

  return {
    domain,
    systemLabel,
    positionLabel,
    erosionLabel,
    isHappening,
    isMistranslated,
  };
}

function validateRange(
  value: number,
  min: number,
  max: number,
  label: string,
  errors: string[],
) {
  if (!Number.isFinite(value)) {
    errors.push(`${label} 必须是有限数值`);
    return;
  }
  if (value < min || value > max) {
    errors.push(`${label}（${value}）必须在 ${min}..${max} 范围内`);
  }
}

function validateAdaptiveSetting(
  setting: AdaptiveWeightSetting,
  label: string,
  errors: string[],
) {
  if (setting.mode !== "manual" && setting.mode !== "adaptive") {
    errors.push(`${label}.mode「${String(setting.mode)}」无效，仅允许 manual 或 adaptive`);
  }
  validateRange(setting.value, 0, 10, `${label}.value`, errors);
}

export function validateCodePolicyProfile(
  profile: CodePolicyProfile,
  mode: Mode,
  catalog?: CodeCatalogSnapshot,
): { errors: string[]; warnings: string[] } {
  const errors: string[] = [];
  const warnings: string[] = [];

  if (mode !== "nether1" && mode !== "nether2") {
    errors.push(`模式「${String(mode)}」无效，仅允许 nether1 或 nether2`);
  }

  if (profile.allowedCategories.length === 0) {
    warnings.push("未勾选任何允许颜色，所有非豁免代码将被过滤");
  } else {
    const reportedCats = new Set<number>();
    for (const cat of profile.allowedCategories) {
      if ((!Number.isInteger(cat) || cat < 1 || cat > 4) && !reportedCats.has(cat)) {
        reportedCats.add(cat);
        errors.push(`allowedCategories 包含无效分类 ${cat}（必须为 1..4 的整数）`);
      }
    }
  }

  const banSet = new Set(profile.banIds.map((id) => String(id)));
  const reportedOverlap = new Set<string>();
  for (const id of profile.pinIds) {
    const key = String(id);
    if (banSet.has(key) && !reportedOverlap.has(key)) {
      reportedOverlap.add(key);
      errors.push(`pinIds 与 banIds 存在冲突（代码 ID ${key}）`);
    }
  }

  if (catalog?.available && (mode === "nether1" || mode === "nether2")) {
    // Only inspect catalog.codes for the target mode; NEVER inspect catalog.categorySkills.
    const validModeIds = new Set<string>();
    for (const entry of catalog.codes) {
      if ((entry.modeKey ?? "").trim().toLowerCase() === mode) {
        validModeIds.add(String(entry.id));
      }
    }

    const reportedInvalidPins = new Set<string>();
    for (const id of profile.pinIds) {
      const key = String(id);
      if (!validModeIds.has(key) && !reportedInvalidPins.has(key)) {
        reportedInvalidPins.add(key);
        errors.push(`pinIds 中的代码 ID ${key} 不属于模式 ${mode}`);
      }
    }

    const reportedInvalidBans = new Set<string>();
    for (const id of profile.banIds) {
      const key = String(id);
      if (!validModeIds.has(key) && !reportedInvalidBans.has(key)) {
        reportedInvalidBans.add(key);
        errors.push(`banIds 中的代码 ID ${key} 不属于模式 ${mode}`);
      }
    }
  }

  validateAdaptiveSetting(profile.system.passion, "system.passion", errors);
  validateAdaptiveSetting(profile.system.impact, "system.impact", errors);
  validateAdaptiveSetting(profile.position.front, "position.front", errors);
  validateAdaptiveSetting(profile.position.back, "position.back", errors);
  validateRange(profile.erosion.linear, 0, 10, "erosion.linear", errors);
  validateRange(profile.erosion.threshold, 0, 10, "erosion.threshold", errors);

  for (const meta of CODE_EFFECT_META) {
    validateRange(profile.effects[meta.key], 0, 1000, `effects.${meta.key}`, errors);
  }
  validateRange(profile.meta.researchPoint, 0, 1000, "meta.researchPoint", errors);

  const mults = profile.advanced.levelMultipliers;
  if (mults.length !== 4) {
    errors.push(`advanced.levelMultipliers 长度必须为 4（当前为 ${mults.length}）`);
  } else {
    let allFinite = true;
    for (let i = 0; i < mults.length; i++) {
      const v = mults[i];
      if (!Number.isFinite(v)) {
        errors.push(`advanced.levelMultipliers[${i}] 必须是有限数值`);
        allFinite = false;
      } else if (v <= 0 || v > 20) {
        errors.push(`advanced.levelMultipliers[${i}]（${v}）必须满足 0 < value <= 20`);
      }
    }
    if (allFinite) {
      for (let i = 1; i < mults.length; i++) {
        if (mults[i] < mults[i - 1]) {
          errors.push(
            `advanced.levelMultipliers 必须非递减（L${i}=${mults[i - 1]} > L${i + 1}=${mults[i]}）`,
          );
        }
      }
    }
  }

  validateRange(
    profile.advanced.replaceMinGainThreshold,
    -1000,
    1000,
    "advanced.replaceMinGainThreshold",
    errors,
  );
  validateRange(
    profile.advanced.rerollThreshold,
    -1000,
    1000,
    "advanced.rerollThreshold",
    errors,
  );
  validateRange(
    profile.advanced.declineThreshold,
    -1000,
    1000,
    "advanced.declineThreshold",
    errors,
  );

  if (
    Number.isFinite(profile.advanced.rerollThreshold) &&
    Number.isFinite(profile.advanced.declineThreshold) &&
    profile.advanced.rerollThreshold < profile.advanced.declineThreshold
  ) {
    warnings.push(
      `重随阈值（${profile.advanced.rerollThreshold}）低于放弃阈值（${profile.advanced.declineThreshold}），区间内可能优先放弃而非重随`,
    );
  }

  return { errors, warnings };
}

const DECISION_KIND_LABELS: Record<string, string> = {
  select: "选择",
  upgrade: "升级",
  replace: "替换",
  reroll: "重随",
  decline: "放弃",
  wait: "等待",
  pause: "暂停",
};

export function formatDecisionKind(kind: string): string {
  const key = (kind ?? "").trim().toLowerCase();
  return DECISION_KIND_LABELS[key] ?? (kind || "未知");
}
