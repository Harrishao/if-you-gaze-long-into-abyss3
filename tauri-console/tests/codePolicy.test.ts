import { describe, expect, it } from "vitest";
import {
  CODE_CATEGORIES,
  CODE_EFFECT_META,
  SPECIAL_CODE_NOTES,
  cloneCodePolicyProfile,
  extractCatalogCardTags,
  formatDecisionKind,
  validateCodePolicyProfile,
  type CodeCatalogEntry,
  type CodeCatalogSnapshot,
  type CodePolicyProfile,
} from "../src/codeModel";

function makeProfile(overrides: Partial<CodePolicyProfile> = {}): CodePolicyProfile {
  return {
    enabled: true,
    allowedCategories: [1, 2, 3, 4],
    pinOverridesColorGate: true,
    pinIds: [],
    banIds: [],
    system: {
      passion: { mode: "manual", value: 1 },
      impact: { mode: "manual", value: 1 },
    },
    position: {
      front: { mode: "manual", value: 1 },
      back: { mode: "manual", value: 1 },
    },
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
    ...overrides,
  };
}

function makeEntry(overrides: Partial<CodeCatalogEntry> = {}): CodeCatalogEntry {
  return {
    id: 10001,
    netherId: 1,
    modeKey: "nether1",
    name: "测试代码",
    description: "测试描述",
    codeType: 1,
    codeTypeName: "Normal",
    rarity: 3,
    rarityLabel: "SSR",
    category: 1,
    categoryLabel: "技巧",
    effectType: 1,
    effectTypeName: "NetherAbility",
    param1: 0,
    param2: 0,
    param3: 0,
    power: 100,
    assetId: "asset",
    maxLevel: 1,
    levelEffects: [],
    ability: {
      abilityEffectId: 1,
      abilityLevel: 1,
      source: "test",
      scopeType: "AbilityScopePlayerSide",
      playerScope: {
        ignoreDeadUnit: true,
        partyPositions: [],
        elements: [],
        manaTypes: [],
        unions: [],
        jobGroups: [],
        jobSpecies: [],
        weapons: [],
        rawSummary: "",
      },
      enemyScope: null,
      targetType: "All",
      situations: [],
      effectClass: "AbilityEffectBuff",
      buffs: [],
      effectTags: [],
      extraDetail: null,
    },
    ...overrides,
  };
}

describe("metadata constants", () => {
  it("defines 4 categories, 13 ordered effect keys, and special code notes", () => {
    expect(CODE_CATEGORIES.map((c) => [c.value, c.accent])).toEqual([
      [1, "red"],
      [2, "yellow"],
      [3, "blue"],
      [4, "purple"],
    ]);
    expect(CODE_EFFECT_META.map((e) => e.key)).toEqual([
      "maxHp",
      "takenDamageDown",
      "defence",
      "chargeMana",
      "skillChargeRate",
      "skillCharge",
      "damageUp",
      "skillDamageUp",
      "criticalDamage",
      "attack",
      "criticalRate",
      "comboRate",
      "grantCrest",
    ]);
    expect(CODE_EFFECT_META.find((e) => e.key === "chargeMana")?.nether1Only).toBe(true);
    expect(CODE_EFFECT_META.find((e) => e.key === "damageUp")?.nether1Only).toBe(true);
    expect(CODE_EFFECT_META.find((e) => e.key === "grantCrest")?.note).toBe("情热/冲击合并");
    expect(SPECIAL_CODE_NOTES[120018].kind).toBe("warn");
    expect(SPECIAL_CODE_NOTES[120019].kind).toBe("warn");
    expect(SPECIAL_CODE_NOTES[140024].kind).toBe("warn");
    expect(SPECIAL_CODE_NOTES[30024].kind).toBe("info");
    expect(SPECIAL_CODE_NOTES[130024].kind).toBe("info");
    expect(SPECIAL_CODE_NOTES[40024].kind).toBe("info");
  });
});

describe("cloneCodePolicyProfile", () => {
  it("deep-clones arrays and nested objects without sharing mutable references", () => {
    const original = makeProfile({ pinIds: [10001], banIds: [40024] });
    const copy = cloneCodePolicyProfile(original);
    expect(copy).toEqual(original);

    copy.allowedCategories.pop();
    copy.pinIds.push(10002);
    copy.banIds.push(40025);
    copy.system.passion.mode = "adaptive";
    copy.system.passion.value = 3;
    copy.position.front.value = 2;
    copy.erosion.linear = 5;
    copy.effects.attack = 99;
    copy.meta.researchPoint = 50;
    copy.advanced.levelMultipliers[0] = 2;
    copy.advanced.allowReplaceOnFull = false;

    expect(original.allowedCategories).toEqual([1, 2, 3, 4]);
    expect(original.pinIds).toEqual([10001]);
    expect(original.banIds).toEqual([40024]);
    expect(original.system.passion).toEqual({ mode: "manual", value: 1 });
    expect(original.position.front.value).toBe(1);
    expect(original.erosion.linear).toBe(1);
    expect(original.effects.attack).toBe(22);
    expect(original.meta.researchPoint).toBe(0);
    expect(original.advanced.levelMultipliers).toEqual([1, 1.8, 2.6, 3.2]);
    expect(original.advanced.allowReplaceOnFull).toBe(true);
  });
});

describe("extractCatalogCardTags", () => {
  it("is immune to mistranslation in 120018/120019 description and extraDetail", () => {
    for (const id of [120018, 120019]) {
      const entry = makeEntry({
        id,
        modeKey: "nether2",
        name: "纹章：冲击",
        description: "纹章：冲击 后排 侵蚀",
        ability: {
          abilityEffectId: 10,
          abilityLevel: 1,
          source: "test",
          scopeType: "AbilityScopePlayerSide",
          playerScope: {
            ignoreDeadUnit: true,
            partyPositions: ["Front"],
            elements: ["Fire", "Water", "Earth"],
            manaTypes: [],
            unions: [],
            jobGroups: [],
            jobSpecies: [],
            weapons: [],
            rawSummary: "",
          },
          enemyScope: null,
          targetType: "All",
          situations: [],
          effectClass: "AbilityEffectBuff",
          buffs: [
            {
              buffTypeValue: 10000001,
              buffTypeName: "CrestPassion",
            },
          ],
          effectTags: [],
          extraDetail: "CrestImpact Back ErosionLinked",
        },
      });
      expect(extractCatalogCardTags(entry)).toEqual({
        domain: "战斗",
        systemLabel: "情热",
        positionLabel: "前排",
        erosionLabel: "",
        isHappening: false,
        isMistranslated: true,
      });
    }
  });

  it("classifies domain for Happening, research point, erosion modifier, and unknown", () => {
    expect(
      extractCatalogCardTags(makeEntry({ codeType: 2, effectType: 1 })),
    ).toMatchObject({ domain: "负面", systemLabel: "通用", positionLabel: "全体", isHappening: true });
    expect(
      extractCatalogCardTags(makeEntry({ effectType: 12, ability: null })),
    ).toMatchObject({ domain: "研究点", systemLabel: "通用", isHappening: false });
    expect(
      extractCatalogCardTags(makeEntry({ effectType: 7, ability: null })),
    ).toMatchObject({ domain: "侵蚀修正", systemLabel: "通用" });
    expect(
      extractCatalogCardTags(makeEntry({ effectType: 6, ability: null })),
    ).toMatchObject({ domain: "侵蚀修正", systemLabel: "通用" });
    expect(
      extractCatalogCardTags(makeEntry({ effectType: 99, ability: null })),
    ).toMatchObject({ domain: "未知", systemLabel: "通用" });
  });

  it("respects specifyBuffType true vs false and linkedBuffTypeValue", () => {
    const unspecified = makeEntry({
      ability: {
        abilityEffectId: 1,
        abilityLevel: 1,
        source: "test",
        scopeType: "AbilityScopePlayerSide",
        targetType: "All",
        situations: [
          {
            typeName: "BattleSituationReceiveBuff",
            summary: "",
            specifyBuffType: false,
            buffTypeValue: 10000002,
          },
        ],
        effectClass: "AbilityEffectBuff",
        buffs: [],
        effectTags: [],
      },
    });
    expect(extractCatalogCardTags(unspecified).systemLabel).toBe("通用");

    const specified = makeEntry({
      ability: {
        ...unspecified.ability!,
        situations: [
          {
            typeName: "BattleSituationReceiveBuff",
            summary: "",
            specifyBuffType: true,
            buffTypeValue: 10000002,
          },
        ],
      },
    });
    expect(extractCatalogCardTags(specified).systemLabel).toBe("冲击");

    const linked = makeEntry({
      ability: {
        ...unspecified.ability!,
        situations: [],
        linkedBuffTypeValue: 10000001,
        extraDetail: "linkedBuff=CrestImpact",
      },
    });
    expect(extractCatalogCardTags(linked).systemLabel).toBe("情热");
  });

  it("detects linear and threshold erosion tags and back position", () => {
    const linear = makeEntry({
      ability: {
        abilityEffectId: 1,
        abilityLevel: 1,
        source: "test",
        scopeType: "AbilityScopePlayerSide",
        playerScope: {
          ignoreDeadUnit: true,
          partyPositions: ["Back"],
          elements: ["Artifact", "Light", "Dark"],
          manaTypes: [],
          unions: [],
          jobGroups: [],
          jobSpecies: [],
          weapons: [],
          rawSummary: "",
        },
        targetType: "All",
        situations: [],
        effectClass: "AbilityEffectErosionLinkedBuff",
        buffs: [],
        effectTags: [],
      },
    });
    expect(extractCatalogCardTags(linear)).toMatchObject({
      systemLabel: "冲击",
      positionLabel: "后排",
      erosionLabel: "线性联动",
    });

    const threshold = makeEntry({
      ability: {
        ...linear.ability!,
        effectClass: "AbilityEffectBuff",
        situations: [{ typeName: "BattleSituationAboveErosion", summary: "" }],
      },
    });
    expect(extractCatalogCardTags(threshold).erosionLabel).toBe("阈值触发");

    const below = makeEntry({
      ability: {
        ...linear.ability!,
        effectClass: "AbilityEffectBuff",
        situations: [{ typeName: "BattleSituationBelowErosion", summary: "" }],
      },
    });
    expect(extractCatalogCardTags(below).erosionLabel).toBe("阈值触发");
  });
});

describe("validateCodePolicyProfile", () => {
  it("accepts a valid default profile with no errors or warnings", () => {
    expect(validateCodePolicyProfile(makeProfile(), "nether1")).toEqual({
      errors: [],
      warnings: [],
    });
  });

  it("rejects NaN, Infinity, invalid weight modes, and out-of-range weights/thresholds", () => {
    const p = makeProfile();
    p.system.passion.mode = "bogus" as "manual";
    p.system.impact.value = Number.NaN;
    p.position.front.value = Number.POSITIVE_INFINITY;
    p.erosion.linear = -0.1;
    p.erosion.threshold = 10.1;
    p.effects.attack = 1001;
    p.meta.researchPoint = -1;
    p.advanced.replaceMinGainThreshold = 1001;
    p.advanced.rerollThreshold = -1001;
    p.advanced.declineThreshold = Number.NaN;

    const { errors } = validateCodePolicyProfile(p, "nether1");
    expect(errors.length).toBeGreaterThanOrEqual(10);
  });

  it("warns on empty allowedCategories and rerollThreshold < declineThreshold", () => {
    const p = makeProfile({ allowedCategories: [] });
    p.advanced.rerollThreshold = -5;
    p.advanced.declineThreshold = 0;

    const res = validateCodePolicyProfile(p, "nether1");
    expect(res.errors).toEqual([]);
    expect(res.warnings.length).toBe(2);
  });

  it("rejects invalid category numbers", () => {
    const p = makeProfile({ allowedCategories: [0, 2, 5, 1.5, 5] });
    const { errors } = validateCodePolicyProfile(p, "nether1");
    expect(errors).toHaveLength(3);
  });

  it("validates levelMultipliers length, positive finite range, <= 20, and non-decreasing order", () => {
    const wrongLen = makeProfile();
    wrongLen.advanced.levelMultipliers = [1, 2, 3];
    expect(validateCodePolicyProfile(wrongLen, "nether2").errors).toHaveLength(1);

    const nonPos = makeProfile();
    nonPos.advanced.levelMultipliers = [0, 1.5, 2.5, 21];
    expect(validateCodePolicyProfile(nonPos, "nether2").errors).toHaveLength(2);

    const decreasing = makeProfile();
    decreasing.advanced.levelMultipliers = [1, 2.5, 2.0, 3.0];
    expect(validateCodePolicyProfile(decreasing, "nether2").errors).toHaveLength(1);

    const nonFinite = makeProfile();
    nonFinite.advanced.levelMultipliers = [1, Number.NaN, 2.5, 3];
    expect(validateCodePolicyProfile(nonFinite, "nether2").errors).toHaveLength(1);
  });

  it("rejects Pin/Ban intersection including mixed number and bigint IDs", () => {
    const p = makeProfile({ pinIds: [30024, 9223372036854775807n], banIds: [30024n, 9223372036854775807n] });
    const { errors } = validateCodePolicyProfile(p, "nether1");
    expect(errors).toHaveLength(2);
  });

  it("checks mode ownership strictly against catalog.codes and ignores catalog.categorySkills", () => {
    const catalog: CodeCatalogSnapshot = {
      available: true,
      capturedAtUtc: "2026-12-26T00:00:00Z",
      abilityStoreReady: true,
      totalCodes: 2,
      abilityResolvedCount: 2,
      nethers: [],
      codes: [
        makeEntry({ id: 10001, modeKey: "nether1" }),
        makeEntry({ id: 110001, modeKey: "nether2" }),
      ],
      categorySkills: [
        {
          id: 99999,
          netherId: 1,
          modeKey: "nether1",
          category: 3,
          categoryLabel: "蓝",
          counter: 5,
          name: "分类技能重号",
          description: "",
          effectType: 7,
          effectTypeName: "ErosionAdditionDown",
          param1: 5,
          param2: 0,
          param3: 0,
        },
      ],
    };

    const okProfile = makeProfile({ pinIds: [10001], banIds: [] });
    expect(validateCodePolicyProfile(okProfile, "nether1", catalog).errors).toEqual([]);

    const badProfile = makeProfile({ pinIds: [110001, 99999], banIds: [110001] });
    const { errors } = validateCodePolicyProfile(badProfile, "nether1", catalog);
    expect(errors).toHaveLength(4);
    expect(errors.some((e) => e.includes("冲突") && e.includes("110001"))).toBe(true);
    expect(errors.some((e) => e.includes("pinIds") && e.includes("110001"))).toBe(true);
    expect(errors.some((e) => e.includes("banIds") && e.includes("110001"))).toBe(true);
    expect(errors.some((e) => e.includes("pinIds") && e.includes("99999"))).toBe(true);

    // Unavailable catalog skips ownership checks (only overlap remains)
    const unavailable = { ...catalog, available: false };
    expect(validateCodePolicyProfile(badProfile, "nether1", unavailable).errors).toHaveLength(1);
  });
});

describe("formatDecisionKind", () => {
  it("formats decision kinds case-insensitively to Chinese labels", () => {
    expect(formatDecisionKind("select")).toBe("选择");
    expect(formatDecisionKind("UPGRADE")).toBe("升级");
    expect(formatDecisionKind("Replace")).toBe("替换");
    expect(formatDecisionKind("reroll")).toBe("重随");
    expect(formatDecisionKind("Decline")).toBe("放弃");
    expect(formatDecisionKind("WAIT")).toBe("等待");
    expect(formatDecisionKind("pause")).toBe("暂停");
    expect(formatDecisionKind("custom")).toBe("custom");
    expect(formatDecisionKind("")).toBe("未知");
  });
});
