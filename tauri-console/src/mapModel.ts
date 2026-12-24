export type Kind = "sword" | "elite" | "shell" | "box" | "event" | "shop" | "heal";
export interface Floor {
  level: number;
  nodes: { id: string; kind: Kind; detail: string; next: string[] }[];
}
export interface MapSnapshot {
  floors: Floor[];
  visited: string[];
  currentId: string;
}

export function layout({ floors, visited, currentId }: MapSnapshot, reverse: boolean) {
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
  const edges = all.flatMap((a) =>
    a.next.flatMap((id) => {
      const b = byId.get(id);
      return b ? [{ a, b, traversed: trail.some((v, i) => v === a.id && trail[i + 1] === id) }] : [];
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
