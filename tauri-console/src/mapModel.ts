import type {
  ApiEventOption,
  ApiMapNode,
  ApiMapSnapshot,
  ApiNodeChoicePlan,
  ApiRoutePlan,
  ApiShopItem,
  ApiTelemetry,
  Mode,
} from "./model";

export type Kind =
  | "sword"
  | "elite"
  | "shell"
  | "box"
  | "event"
  | "shop"
  | "heal"
  | "roulette"
  | "altar"
  | "other";

export interface MapNode {
  id: string;
  kind: Kind;
  detail: string;
  next: string[];
  eventOptions?: ApiEventOption[];
  shopItems?: ApiShopItem[];
  plannedChoice?: ApiNodeChoicePlan;
  isUnlocked?: boolean;
  isCurrent?: boolean;
  isVisited?: boolean;
  codeDropRatio?: number | null;
}

export interface Floor {
  level: number;
  nodes: MapNode[];
}

export interface MapSnapshot {
  floors: Floor[];
  visited: string[];
  currentId: string;
  plannedNodeKeys?: string[];
  mode?: Mode;
  telemetry?: ApiTelemetry | null;
  plan?: ApiRoutePlan | null;
}

const numericKinds: Kind[] = [
  "other", // 0 unknown
  "sword", // 1 battle
  "shell", // 2 battleBoss
  "elite", // 3 battleMiniBoss
  "event", // 4 event
  "heal", // 5 recovery
  "shop", // 6 shop
  "box", // 7 treasure
  "other", // 8 default
  "roulette", // 9 roulette
  "altar", // 10 greedAltar
];

const stringKinds: Record<string, Kind> = {
  unknown: "other",
  battle: "sword",
  battleboss: "shell",
  battleminiboss: "elite",
  event: "event",
  recovery: "heal",
  shop: "shop",
  treasure: "box",
  default: "other",
  roulette: "roulette",
  greedaltar: "altar",
};

export function mapNodeKind(nodeType: string | number | null | undefined): Kind {
  if (typeof nodeType === "number") return numericKinds[nodeType] ?? "other";
  if (typeof nodeType === "string") {
    const trimmed = nodeType.trim();
    const key = trimmed.toLowerCase();
    if (key in stringKinds) return stringKinds[key];
    if (/^\d+$/.test(trimmed)) return numericKinds[Number(trimmed)] ?? "other";
  }
  return "other";
}

export function fromApiMap(api?: ApiMapSnapshot | null): MapSnapshot | undefined {
  if (!api?.available || !api.nodes?.length) return undefined;
  const choiceByKey = new Map<string, ApiNodeChoicePlan>();
  for (const choice of api.plan?.nodeChoices ?? []) {
    choiceByKey.set(choice.nodeKey, choice);
  }
  const byFloor = new Map<number, ApiMapNode[]>();
  for (const node of api.nodes) {
    const list = byFloor.get(node.floorLevel);
    if (list) list.push(node);
    else byFloor.set(node.floorLevel, [node]);
  }
  const floors: Floor[] = [...byFloor.entries()]
    .sort(([a], [b]) => a - b)
    .map(([level, nodes]) => ({
      level,
      nodes: [...nodes]
        .sort(
          (a, b) =>
            a.floorPosition - b.floorPosition ||
            a.floorIndex - b.floorIndex ||
            a.nodeKey.localeCompare(b.nodeKey),
        )
        .map((n) => ({
          id: n.nodeKey,
          kind: mapNodeKind(n.nodeType),
          detail: n.detailSummary || "",
          next: [...(n.nextKeys ?? [])],
          eventOptions: n.eventOptions?.length ? n.eventOptions : undefined,
          shopItems: n.shopItems?.length ? n.shopItems : undefined,
          plannedChoice: choiceByKey.get(n.nodeKey),
          isUnlocked: n.isUnlocked,
          isCurrent: n.isCurrent,
          isVisited: n.isVisited,
          codeDropRatio: n.codeDropRatio,
        })),
    }));
  const visited: string[] = [];
  const seen = new Set<string>();
  for (const key of api.visitedNodeKeys ?? []) {
    if (!seen.has(key)) {
      seen.add(key);
      visited.push(key);
    }
  }
  for (const node of api.nodes) {
    if (node.isVisited && !seen.has(node.nodeKey)) {
      seen.add(node.nodeKey);
      visited.push(node.nodeKey);
    }
  }
  const currentId = api.currentNodeKey ?? api.nodes.find((n) => n.isCurrent)?.nodeKey ?? "";
  return {
    floors,
    visited,
    currentId,
    plannedNodeKeys: api.plan?.pathNodeKeys?.length ? [...api.plan.pathNodeKeys] : undefined,
    mode: api.mode,
    telemetry: api.telemetry ?? null,
    plan: api.plan ?? null,
  };
}

export function layout({ floors, visited, currentId, plannedNodeKeys }: MapSnapshot, reverse: boolean) {
  const levels = floors.map(({ level, nodes }, f) => {
    const y = ((reverse ? f + 0.5 : floors.length - f - 0.5) * 100) / floors.length;
    const columns = Math.max(3, nodes.length);
    return {
      level,
      y,
      columns,
      nodes: nodes.map((n, i) => ({
        ...n,
        x: 50 + ((i - (nodes.length - 1) / 2) * 100) / columns,
        y,
        level,
      })),
    };
  });
  const all = levels.flatMap((r) => r.nodes);
  const byId = new Map(all.map((n) => [n.id, n]));
  const trail = [...visited, currentId];
  const plannedTrail = plannedNodeKeys ?? [];
  const edges = all.flatMap((a) =>
    a.next.flatMap((id) => {
      const b = byId.get(id);
      return b
        ? [
            {
              a,
              b,
              traversed: trail.some((v, i) => v === a.id && trail[i + 1] === id),
              planned: plannedTrail.some((v, i) => v === a.id && plannedTrail[i + 1] === id),
            },
          ]
        : [];
    }),
  );
  return { levels, byId, edges, maxColumns: Math.max(1, ...levels.map((r) => r.nodes.length)) };
}

export function exampleMap(): MapSnapshot {
  const rows: Kind[][] = [
    ["sword"],
    ["sword", "event", "box"],
    ["shop", "elite", "heal", "sword"],
    ["event", "sword"],
    ["sword", "elite", "shop"],
    ["heal", "sword", "box", "event", "elite"],
    ["event", "elite", "sword", "box", "heal", "shop"],
    ["shop", "event", "elite", "sword"],
    ["elite", "heal"],
    ["shell"],
  ];
  const details: Record<Kind, string> = {
    sword: "普通敌人",
    elite: "强敌战斗",
    shell: "本段最后一层",
    box: "鉴定透镜 × 1",
    event: "可选战斗事件或直接离开",
    shop: "可购买鉴定透镜、回复道具",
    heal: "恢复生命值或降低侵蚀度",
    roulette: "轮盘事件",
    altar: "贪婪祭坛",
    other: "未知节点",
  };
  return {
    currentId: "4.1",
    visited: ["0.0", "1.0", "2.1", "3.0"],
    floors: rows.map((row, f) => ({
      level: 91 + f,
      nodes: row.map((kind, i) => {
        const next = rows[f + 1] ?? [];
        return {
          id: f + "." + i,
          kind,
          detail: details[kind],
          next: next.flatMap((_, j) =>
            (j + 1) * row.length > i * next.length && (i + 1) * next.length > j * row.length
              ? [f + 1 + "." + j]
              : [],
          ),
        };
      }),
    })),
  };
}
