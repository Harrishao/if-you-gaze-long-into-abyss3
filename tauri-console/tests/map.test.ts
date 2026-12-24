import { expect, it } from "vitest";
import { exampleMap, layout, type MapSnapshot } from "../src/mapModel";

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
  const graph = layout(exampleMap(), false);
  expect(graph.edges.filter((e) => e.traversed)).toHaveLength(4);
  expect(graph.levels).toHaveLength(10);
});
