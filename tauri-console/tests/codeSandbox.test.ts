import { describe, expect, it } from "vitest";
import {
  buildPreviewRequestFromDraft,
  formatFormulaLine,
  inferCandidateLevelMeta,
} from "../src/CodeSandbox";
import type {
  CodeCandidateBreakdown,
  CodeCatalogEntry,
  CodeCatalogSnapshot,
  CodeOwnedCodeSnapshot,
  CodePolicyProfile,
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
    id: 110001,
    netherId: 2,
    modeKey: "nether2",
    name: "测试代码",
    description: "",
    codeType: 1,
    codeTypeName: "Normal",
    rarity: 2,
    rarityLabel: "SR",
    category: 1,
    categoryLabel: "技巧",
    effectType: 1,
    effectTypeName: "NetherAbility",
    param1: 0,
    param2: 0,
    param3: 0,
    power: 100,
    assetId: "asset",
    maxLevel: 4,
    runtimeMaxLevel: 3,
    levelEffects: [],
    ability: null,
    ...overrides,
  };
}

function makeOwned(overrides: Partial<CodeOwnedCodeSnapshot> = {}): CodeOwnedCodeSnapshot {
  return {
    codeId: 110001,
    level: 1,
    maxLevel: 3,
    category: 1,
    isHappening: false,
    canRemoveOnReplace: true,
    isInteractable: true,
    isSelected: false,
    tabIndex: 0,
    modelIndex: 0,
    power: 100,
    ...overrides,
  };
}

function makeCatalog(codes: CodeCatalogEntry[]): CodeCatalogSnapshot {
  return {
    available: true,
    capturedAtUtc: "2026-12-26T00:00:00Z",
    abilityStoreReady: true,
    totalCodes: codes.length,
    abilityResolvedCount: codes.length,
    nethers: [
      { id: 1, type: 1, modeKey: "nether1", title: "第一深渊", maxCodeCount: 20 },
      { id: 2, type: 2, modeKey: "nether2", title: "第二深渊", maxCodeCount: 15 },
    ],
    codes,
    categorySkills: [],
  };
}

function makeBreakdown(overrides: Partial<CodeCandidateBreakdown> = {}): CodeCandidateBreakdown {
  return {
    slotIndex: 0,
    codeId: 10001,
    domainKind: "combat",
    effectKey: "attack",
    systemKind: "none",
    positionKind: "all",
    erosionKind: "none",
    isNegatedHappening: false,
    isUnknownEffect: false,
    isFeatureIncomplete: false,
    isKnownZeroScore: false,
    isInteractable: true,
    isMaxLevelBlocked: false,
    isBlockedByColorGate: false,
    isBanned: false,
    isPinned: false,
    pinOrderIndex: -1,
    isBlockedByAllowReplaceOnFull: false,
    isBlockedByNoReplaceTarget: false,
    isJointZeroCoverageTriggered: false,
    effectBase: 20,
    systemMultiplier: 1,
    positionMultiplier: 0.5,
    erosionMultiplier: 1,
    baseScore: 10,
    ownedScore: 0,
    levelMultiplierApplied: 1,
    netGain: 10,
    powerDelta: 100,
    tieBreakerMagnitude: 100,
    requiresReplace: false,
    usedFallbackTier: 0,
    statusLabel: "正常候选",
    diagnostics: [],
    ...overrides,
  };
}

describe("inferCandidateLevelMeta", () => {
  it("returns unowned defaults when code is not owned", () => {
    const catalog = makeCatalog([makeEntry({ id: 110001, modeKey: "nether2", runtimeMaxLevel: 3, maxLevel: 4 })]);
    expect(inferCandidateLevelMeta(110001, "nether2", [], catalog)).toEqual({
      ownedLevel: 0,
      grantPreviewLevel: 1,
      canLevelUp: false,
      isHappening: false,
    });
  });

  it("prefers runtimeMaxLevel over maxLevel for nether2 upgrades and max-level blocking", () => {
    const catalog = makeCatalog([
      makeEntry({ id: 110001, modeKey: "nether2", maxLevel: 4, runtimeMaxLevel: 3 }),
      makeEntry({ id: 120001, modeKey: "nether2", maxLevel: 4, runtimeMaxLevel: null }),
    ]);

    expect(
      inferCandidateLevelMeta(110001, "nether2", [makeOwned({ codeId: 110001, level: 2, maxLevel: 4 })], catalog),
    ).toEqual({
      ownedLevel: 2,
      grantPreviewLevel: 3,
      canLevelUp: true,
      isHappening: false,
    });

    // At runtimeMaxLevel (3) even though catalog maxLevel is 4 -> blocked!
    expect(
      inferCandidateLevelMeta(110001, "nether2", [makeOwned({ codeId: 110001, level: 3, maxLevel: 4 })], catalog),
    ).toEqual({
      ownedLevel: 3,
      grantPreviewLevel: 3,
      canLevelUp: false,
      isHappening: false,
    });

    // When runtimeMaxLevel is null, falls back to maxLevel (4)
    expect(
      inferCandidateLevelMeta(120001, "nether2", [makeOwned({ codeId: 120001, level: 3, maxLevel: 4 })], catalog),
    ).toEqual({
      ownedLevel: 3,
      grantPreviewLevel: 4,
      canLevelUp: true,
      isHappening: false,
    });
  });

  it("marks Happening cards as non-upgradable and disables upgrades in nether1", () => {
    const catalog = makeCatalog([
      makeEntry({ id: 190001, modeKey: "nether2", codeType: 2, maxLevel: 4, runtimeMaxLevel: 4 }),
      makeEntry({ id: 10001, modeKey: "nether1", codeType: 1, maxLevel: 1, runtimeMaxLevel: 1 }),
    ]);

    expect(
      inferCandidateLevelMeta(190001, "nether2", [makeOwned({ codeId: 190001, level: 1, isHappening: true })], catalog),
    ).toEqual({
      ownedLevel: 1,
      grantPreviewLevel: 1,
      canLevelUp: false,
      isHappening: true,
    });

    expect(
      inferCandidateLevelMeta(10001, "nether1", [makeOwned({ codeId: 10001, level: 1, maxLevel: 1 })], catalog),
    ).toEqual({
      ownedLevel: 1,
      grantPreviewLevel: 1,
      canLevelUp: false,
      isHappening: false,
    });
  });
});

describe("buildPreviewRequestFromDraft", () => {
  it("omits partyMembers when useLiveParty is true and sanitizes candidate slots", () => {
    const catalog = makeCatalog([
      makeEntry({ id: 110001, modeKey: "nether2", runtimeMaxLevel: 3 }),
      makeEntry({ id: 110002, modeKey: "nether2", runtimeMaxLevel: 4 }),
    ]);
    const profile = makeProfile({ pinIds: [110001] });

    const req = buildPreviewRequestFromDraft({
      mode: "nether2",
      profile,
      candidateIds: [null, 110001, 0, 110001, 110002, undefined],
      ownedCodes: [makeOwned({ codeId: 110001, level: 1, maxLevel: 3 })],
      useLiveParty: true,
      customPartyMembers: [
        { partyIndex: 0, characterId: 1, partyPosition: 1, isAlive: true, hpPercent: 100, power: 100, elementType: 2, manaType: 2 },
      ],
      catalog,
      canReroll: true,
      remainingReroll: 2.9,
      canDecline: false,
      isForcedGrant: true,
      allowHappeningAsReplaceSource: true,
    });

    expect("partyMembers" in req).toBe(false);
    expect(req.codeIds).toEqual([110001, 110002]);
    expect(req.candidates).toEqual([
      {
        slotIndex: 0,
        codeId: 110001,
        isInteractable: true,
        isSelected: false,
        isHappening: false,
        ownedLevel: 1,
        grantPreviewLevel: 2,
        canLevelUp: true,
      },
      {
        slotIndex: 1,
        codeId: 110002,
        isInteractable: true,
        isSelected: false,
        isHappening: false,
        ownedLevel: 0,
        grantPreviewLevel: 1,
        canLevelUp: false,
      },
    ]);
    expect(req.maxCodeCount).toBe(15);
    expect(req.remainingReroll).toBe(2);
    expect(req.canDecline).toBe(false);
    expect(req.isForcedGrant).toBe(true);
    expect(req.allowHappeningAsReplaceSource).toBe(true);

    // Mutating returned profile does not mutate input profile
    req.profile!.pinIds.push(110002);
    expect(profile.pinIds).toEqual([110001]);
  });

  it("includes cloned custom partyMembers when useLiveParty is false and supports full-slot simulation", () => {
    const customParty = [
      { partyIndex: 0, characterId: 101, partyPosition: 1, isAlive: true, hpPercent: 100, power: 500, elementType: 5, manaType: 3 },
      { partyIndex: 1, characterId: 102, partyPosition: 2, isAlive: true, hpPercent: 100, power: 500, elementType: 2, manaType: 2 },
    ];
    const req = buildPreviewRequestFromDraft({
      mode: "nether1",
      profile: makeProfile(),
      candidateIds: [10001, 10002, 10003, 10004],
      ownedCodes: [
        makeOwned({ codeId: 10010, category: 1 }),
        makeOwned({ codeId: 10011, category: 2 }),
      ],
      useLiveParty: false,
      customPartyMembers: customParty,
      simulateFullSlots: true,
      canReroll: false,
      remainingReroll: 5,
      canDecline: true,
      isForcedGrant: false,
      allowHappeningAsReplaceSource: false,
    });

    expect(req.candidates).toHaveLength(3);
    expect(req.maxCodeCount).toBe(2);
    expect(req.remainingReroll).toBe(0);
    expect(req.partyMembers).toEqual(customParty);
    req.partyMembers![0].power = 999;
    expect(customParty[0].power).toBe(500);
  });
});

describe("formatFormulaLine", () => {
  it("formats combat, upgraded combat, joint zero-coverage, happening, meta, erosion, and unknown", () => {
    expect(formatFormulaLine(makeBreakdown())).toBe("20 × 1.00 × 0.50 × 1.00 = 10.00");

    expect(
      formatFormulaLine(
        makeBreakdown({
          effectBase: 25,
          systemMultiplier: 0,
          positionMultiplier: 1,
          erosionMultiplier: 1,
          baseScore: 0,
          isJointZeroCoverageTriggered: true,
        }),
      ),
    ).toBe("25 × 0.00 × 1.00 × 1.00 = 0.00");

    expect(
      formatFormulaLine(
        makeBreakdown({
          effectBase: 20,
          systemMultiplier: 1,
          positionMultiplier: 1,
          erosionMultiplier: 1,
          baseScore: 20,
          ownedScore: 20,
          levelMultiplierApplied: 1.8,
          netGain: 16,
        }),
      ),
    ).toBe("20 × 1.00 × 1.00 × 1.00 = 20.00 (升级 Δ 16.00)");

    expect(
      formatFormulaLine(
        makeBreakdown({
          domainKind: "happening",
          isNegatedHappening: true,
          baseScore: -22,
          netGain: -22,
        }),
      ),
    ).toBe("负面底分 -22.00");

    expect(
      formatFormulaLine(
        makeBreakdown({
          domainKind: "metaReward",
          baseScore: 0,
          netGain: 0,
        }),
      ),
    ).toBe("研究点 0.00");

    expect(
      formatFormulaLine(
        makeBreakdown({
          domainKind: "erosionModifier",
          baseScore: 0,
          netGain: 0,
        }),
      ),
    ).toBe("侵蚀修正 0.00");

    expect(
      formatFormulaLine(
        makeBreakdown({
          domainKind: "unknown",
          isUnknownEffect: true,
          baseScore: 0,
          netGain: 0,
        }),
      ),
    ).toBe("未知效果（跳过）");
  });
});
