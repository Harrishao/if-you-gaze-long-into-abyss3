import { describe, expect, it } from "vitest";
import { formatErosionModifierSummary, formatSignedDelta } from "../src/MapPane";
import { fromApiMap, layout, mapNodeKind, type MapSnapshot } from "../src/mapModel";
import type { ApiMapNode, ApiMapSnapshot } from "../src/model";

it("preserves supplied links and all nodes even beyond six columns", () => {
  const data: MapSnapshot = {
    currentId: "a",
    visited: [],
    floors: [
      { level: 1, nodes: [{ id: "a", detail: "", kind: "box", next: ["9"] }] },
      {
        level: 2,
        nodes: Array.from({ length: 12 }, (_, i) => ({
          id: String(i),
          kind: "sword",
          detail: "",
          next: [],
        })),
      },
    ],
  };
  const result = layout(data, false);
  expect(result.maxColumns).toBe(12);
  expect(result.byId.size).toBe(13);
  expect(result.edges.map((e) => e.b.id)).toEqual(["9"]);
  expect(result.levels[0].y).toBeGreaterThan(result.levels[1].y);
  expect(layout(data, true).levels[0].y).toBe(result.levels[1].y);
});
it("draws only the past trail as visited", () => {
  const sample: MapSnapshot = {
    currentId: "3.0",
    visited: ["0.0", "1.0", "2.1"],
    floors: [
      { level: 91, nodes: [{ id: "0.0", kind: "sword", detail: "", next: ["1.0"] }] },
      { level: 92, nodes: [{ id: "1.0", kind: "event", detail: "", next: ["2.0", "2.1"] }] },
      {
        level: 93,
        nodes: [
          { id: "2.0", kind: "heal", detail: "", next: ["3.0"] },
          { id: "2.1", kind: "elite", detail: "", next: ["3.0"] },
        ],
      },
      { level: 94, nodes: [{ id: "3.0", kind: "shell", detail: "", next: [] }] },
    ],
  };
  const graph = layout(sample, false);
  expect(graph.edges.filter((e) => e.traversed)).toHaveLength(3);
  expect(graph.levels).toHaveLength(4);
});

function makeApiNode(overrides: Partial<ApiMapNode>): ApiMapNode {
  return {
    nodeKey: overrides.nodeKey ?? "0.0",
    mapFloorId: overrides.mapFloorId ?? 1,
    extendId: overrides.extendId ?? 0,
    floorLevel: overrides.floorLevel ?? 1,
    floorIndex: overrides.floorIndex ?? 0,
    floorPosition: overrides.floorPosition ?? 0,
    rawFloorType: overrides.rawFloorType ?? 1,
    nodeType: overrides.nodeType ?? "battle",
    isUnlocked: overrides.isUnlocked ?? true,
    isVisited: overrides.isVisited ?? false,
    isCurrent: overrides.isCurrent ?? false,
    codeDropRatio: overrides.codeDropRatio ?? null,
    nextKeys: overrides.nextKeys ?? [],
    detailSummary: overrides.detailSummary ?? "",
    eventId: overrides.eventId ?? null,
    eventOptions: overrides.eventOptions ?? [],
    shopItems: overrides.shopItems ?? [],
  };
}

describe("fromApiMap", () => {
  it("returns undefined for unavailable or empty snapshots", () => {
    expect(fromApiMap(undefined)).toBeUndefined();
    expect(fromApiMap(null)).toBeUndefined();
    expect(
      fromApiMap({
        available: false,
        mode: "nether1",
        floorLevel: null,
        currentNodeKey: null,
        startFloorLevel: null,
        maxTotalFloorSize: null,
        visitedNodeKeys: [],
        telemetry: null,
        nodes: [makeApiNode({ nodeKey: "91.0", floorLevel: 91 })],
        plan: null,
        error: "not in dungeon",
      }),
    ).toBeUndefined();
    expect(
      fromApiMap({
        available: true,
        mode: "nether1",
        floorLevel: 91,
        currentNodeKey: null,
        startFloorLevel: 91,
        maxTotalFloorSize: 10,
        visitedNodeKeys: [],
        telemetry: null,
        nodes: [],
        plan: null,
        error: null,
      }),
    ).toBeUndefined();
  });

  it("maps a 10-floor nether1 graph, sorts nodes, highlights planned edges, and attaches nodeChoices", () => {
    const nodes: ApiMapNode[] = [];
    for (let f = 9; f >= 0; f--) {
      const level = 91 + f;
      const nextKeys = f < 9 ? [`${level + 1}.0`, `${level + 1}.1`] : [];
      if (f === 0) {
        nodes.push(
          makeApiNode({
            nodeKey: `${level}.0`,
            floorLevel: level,
            floorPosition: 0,
            floorIndex: 0,
            nodeType: "battle",
            isVisited: true,
            nextKeys: [`${level + 1}.0`, `${level + 1}.1`],
          }),
        );
      } else if (f === 9) {
        nodes.push(
          makeApiNode({
            nodeKey: `${level}.0`,
            floorLevel: level,
            floorPosition: 0,
            floorIndex: 0,
            nodeType: "battleBoss",
            detailSummary: "层主",
          }),
        );
      } else {
        // Intentionally insert out of floorPosition order to verify sorting.
        nodes.push(
          makeApiNode({
            nodeKey: `${level}.1`,
            floorLevel: level,
            floorPosition: 2,
            floorIndex: 1,
            nodeType: f % 2 === 0 ? "battleMiniBoss" : "battle",
            isCurrent: f === 1,
            nextKeys: f === 8 ? [`${level + 1}.0`] : nextKeys,
          }),
          makeApiNode({
            nodeKey: `${level}.0`,
            floorLevel: level,
            floorPosition: 1,
            floorIndex: 0,
            nodeType: f === 4 ? "recovery" : f === 6 ? "treasure" : "event",
            nextKeys: f === 8 ? [`${level + 1}.0`] : nextKeys,
          }),
        );
      }
    }
    const pathNodeKeys = [
      "91.0",
      "92.1",
      "93.1",
      "94.1",
      "95.0",
      "96.1",
      "97.0",
      "98.1",
      "99.1",
      "100.0",
    ];
    const apiSnapshot: ApiMapSnapshot = {
      available: true,
      mode: "nether1",
      floorLevel: 92,
      currentNodeKey: "92.1",
      startFloorLevel: 91,
      maxTotalFloorSize: 10,
      visitedNodeKeys: ["91.0"],
      telemetry: {
        floorLevel: 92,
        floorIndex: 1,
        erosionPoint: 35,
        maxErosionPoint: 100,
        isErosionAnomalous: false,
        erosionSource: "runtime",
        partyMembers: [
          { partyIndex: 0, characterId: 1001, partyPosition: 0, isAlive: true, hpPercent: 95, power: 10000 },
          { partyIndex: 1, characterId: 1002, partyPosition: 1, isAlive: true, hpPercent: 42, power: 9000 },
        ],
        aliveCount: 2,
        minAliveHpPercent: 42,
        maxAliveHpPercent: 95,
        avgAliveHpPercent: 68.5,
        netherGold: 120,
        treasureKey: 2,
        ticketCount: 5,
        freeStack: 1,
        availablePlayCount: 6,
        usedTicket: 3,
        effectiveMultiplier: 3,
        canNetherBoost: true,
        hasErosionReduceCode30024: false,
        hasErosionEnhanceCode40024: false,
        diagnostics: [],
      },
      nodes,
      plan: {
        available: true,
        mode: "nether1",
        isFeasible: true,
        failureReason: null,
        strongScore: 180,
        normalScore: 60,
        strongEnemyCount: 4,
        normalBattleCount: 2,
        shopMatchedBuyCount: 0,
        keyedTreasureCount: 1,
        effectiveMultiplier: 3,
        endErosion: 70,
        endAliveCount: 2,
        endMinAliveHp: 42,
        pathRisk: 1.5,
        pathNodeKeys,
        nodeChoices: [
          {
            nodeKey: "95.0",
            nodeType: "recovery",
            chosenKind: "recover",
            optionPartId: 5001n,
            optionSlotIndex: 0,
            shopPurchaseIds: [],
            reason: "降低侵蚀度以稳过后续强敌",
            projectedErosion: 20,
            projectedAliveCount: 2,
            projectedRisk: 0.4,
          },
        ],
        diagnostics: [],
      },
      error: null,
    };

    const mapped = fromApiMap(apiSnapshot);
    expect(mapped).toBeDefined();
    expect(mapped!.mode).toBe("nether1");
    expect(mapped!.currentId).toBe("92.1");
    expect(mapped!.visited).toEqual(["91.0"]);
    expect(mapped!.floors).toHaveLength(10);
    expect(mapped!.floors[0].level).toBe(91);
    expect(mapped!.floors[9].level).toBe(100);
    expect(mapped!.floors[9].nodes[0].kind).toBe("shell");
    // floor 92 nodes sorted by floorPosition ASC
    expect(mapped!.floors[1].nodes.map((n) => n.id)).toEqual(["92.0", "92.1"]);
    // attached nodeChoice
    expect(mapped!.floors[4].nodes[0].plannedChoice?.reason).toBe("降低侵蚀度以稳过后续强敌");
    expect(mapped!.floors[4].nodes[0].plannedChoice?.optionPartId).toBe(5001n);

    const graph = layout(mapped!, false);
    expect(graph.edges.filter((e) => e.traversed)).toHaveLength(1);
    const plannedEdges = graph.edges.filter((e) => e.planned);
    expect(plannedEdges).toHaveLength(9);
    expect(plannedEdges.map((e) => `${e.a.id}->${e.b.id}`)).toEqual(
      pathNodeKeys.slice(0, -1).map((k, i) => `${k}->${pathNodeKeys[i + 1]}`),
    );
  });

  it("maps nether2 roulette and greedAltar nodes as event with officialSummaryText, roulette rate, and SL shop items", () => {
    const apiSnapshot: ApiMapSnapshot = {
      available: true,
      mode: "nether2",
      floorLevel: 12,
      currentNodeKey: "12.0",
      startFloorLevel: 11,
      maxTotalFloorSize: 3,
      visitedNodeKeys: ["11.0"],
      telemetry: null,
      nodes: [
        makeApiNode({
          nodeKey: "11.0",
          floorLevel: 11,
          floorPosition: 0,
          nodeType: "default",
          nextKeys: ["12.0", "12.1", "12.2"],
        }),
        makeApiNode({
          nodeKey: "12.0",
          floorLevel: 12,
          floorPosition: 0,
          nodeType: "Roulette",
          isCurrent: true,
          eventId: 9223372036854775001n,
          eventOptions: [
            {
              partId: 9223372036854775101n,
              slotIndex: 0,
              selectText: "转动轮盘",
              effectText: "fallback effect",
              officialSummaryText: "成功获得随机强化",
              targetType1: 1,
              targetType2: 0,
              targetType3: 0,
              param1: 10,
              param2: 0,
              param3: 0,
              contentType: 0,
              contentId: 0,
              amount: 1,
              isRoulette: true,
              rouletteSuccessRateText: "65%",
              isSelectable: true,
              notEnoughText: null,
            },
          ],
          nextKeys: ["13.0"],
        }),
        makeApiNode({
          nodeKey: "12.1",
          floorLevel: 12,
          floorPosition: 1,
          nodeType: "greedAltar",
          eventOptions: [
            {
              partId: 2002,
              slotIndex: 0,
              selectText: "献祭生命",
              effectText: "失去 30% HP",
              officialSummaryText: "消耗生命换取大量金币",
              targetType1: 2,
              targetType2: 0,
              targetType3: 0,
              param1: 30,
              param2: 0,
              param3: 0,
              contentType: 0,
              contentId: 0,
              amount: 0,
              isRoulette: false,
              rouletteSuccessRateText: null,
              isSelectable: false,
              notEnoughText: "HP不足",
            },
          ],
          nextKeys: ["13.0"],
        }),
        makeApiNode({
          nodeKey: "12.2",
          floorLevel: 12,
          floorPosition: 2,
          nodeType: "shop",
          shopItems: [
            {
              shopContentId: 9007199254740993n,
              slotIndex: 0,
              contentType: 31,
              contentId: 110001,
              name: "鉴定透镜",
              price: 80,
              currencyType: 1,
              rarity: 3,
              amount: 1,
              isEquipmentBag: false,
              equipmentType: null,
              bagRank: null,
              isAppraisalLens: true,
              soldOut: false,
              matchesSlRule: true,
            },
          ],
          nextKeys: ["13.0"],
        }),
        makeApiNode({
          nodeKey: "13.0",
          floorLevel: 13,
          floorPosition: 0,
          nodeType: 10,
        }),
      ],
      plan: null,
      error: null,
    };

    const mapped = fromApiMap(apiSnapshot)!;
    expect(mapped.floors[0].nodes[0].kind).toBe("other");
    const floor12 = mapped.floors[1].nodes;
    expect(floor12.map((n) => n.kind)).toEqual(["event", "event", "shop"]);
    expect(floor12[0].eventOptions?.[0]).toMatchObject({
      officialSummaryText: "成功获得随机强化",
      isRoulette: true,
      rouletteSuccessRateText: "65%",
    });
    expect(floor12[1].eventOptions?.[0]).toMatchObject({
      isSelectable: false,
      notEnoughText: "HP不足",
    });
    expect(floor12[2].shopItems?.[0]).toMatchObject({
      shopContentId: 9007199254740993n,
      name: "鉴定透镜",
      matchesSlRule: true,
    });
    expect(mapped.floors[2].nodes[0].kind).toBe("event");
    expect(mapNodeKind(9)).toBe("event");
    expect(mapNodeKind(10)).toBe("event");
    expect(mapNodeKind(3)).toBe("elite");
    expect(mapNodeKind("Unknown")).toBe("other");
  });
});

describe("erosion modifier telemetry formatting", () => {
  it("formats signed deltas cleanly", () => {
    expect(formatSignedDelta(0)).toBe("+0");
    expect(formatSignedDelta(-0)).toBe("+0");
    expect(formatSignedDelta(-5)).toBe("-5");
    expect(formatSignedDelta(-10)).toBe("-10");
    expect(formatSignedDelta(5)).toBe("+5");
    expect(formatSignedDelta(10)).toBe("+10");
    expect(formatSignedDelta(null)).toBe("?");
    expect(formatSignedDelta(undefined)).toBe("?");
    expect(formatSignedDelta(Number.NaN)).toBe("?");
  });

  it("hides chip when neither resolved flag nor blueNetCount is present", () => {
    expect(formatErosionModifierSummary({})).toBeNull();
    expect(
      formatErosionModifierSummary({
        hasResolvedErosionModifiers: false,
        blueNetCount: null,
        hasBlue5ErosionSkill: false,
        erosionRiseDelta: -10,
        erosionFallDelta: 10,
      }),
    ).toBeNull();
  });

  it("formats erosion change modifier with rise/fall deltas and blue net tooltip", () => {
    expect(
      formatErosionModifierSummary({
        hasResolvedErosionModifiers: true,
        blueNetCount: 5,
        hasBlue5ErosionSkill: true,
        erosionRiseDelta: -10,
        erosionFallDelta: 10,
      }),
    ).toEqual({
      label: "侵蚀变化补正",
      riseText: "-10",
      fallText: "+10",
      hasBlue5: true,
      summary: "侵蚀变化补正 上升量-10 下降量+10",
      tooltip: "侵蚀变化补正 上升量-10 下降量+10（蓝净值 5 · 蓝5）",
    });

    expect(
      formatErosionModifierSummary({
        hasResolvedErosionModifiers: true,
        blueNetCount: -7,
        hasBlue5ErosionSkill: false,
        erosionRiseDelta: 0,
        erosionFallDelta: 0,
      }),
    ).toEqual({
      label: "侵蚀变化补正",
      riseText: "+0",
      fallText: "+0",
      hasBlue5: false,
      summary: "侵蚀变化补正 上升量+0 下降量+0",
      tooltip: "侵蚀变化补正 上升量+0 下降量+0（蓝净值 -7）",
    });

    expect(
      formatErosionModifierSummary({
        hasResolvedErosionModifiers: false,
        blueNetCount: 3,
      }),
    ).toEqual({
      label: "侵蚀变化补正",
      riseText: "?",
      fallText: "?",
      hasBlue5: false,
      summary: "侵蚀变化补正 上升量? 下降量?",
      tooltip: "侵蚀变化补正 上升量? 下降量?（蓝净值 3）",
    });

    expect(
      formatErosionModifierSummary({
        hasResolvedErosionModifiers: true,
        blueNetCount: null,
        erosionRiseDelta: -5,
        erosionFallDelta: null,
      }),
    ).toEqual({
      label: "侵蚀变化补正",
      riseText: "-5",
      fallText: "?",
      hasBlue5: false,
      summary: "侵蚀变化补正 上升量-5 下降量?",
      tooltip: "侵蚀变化补正 上升量-5 下降量?",
    });
  });
});
