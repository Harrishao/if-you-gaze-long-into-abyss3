import { useMemo, useState } from "react";
import {
  ArrowUpDown,
  Package,
  Crown,
  Expand,
  HelpCircle,
  Map as MapIcon,
  Minimize,
  Plus,
  Store,
  Sword,
  Swords,
  Target,
} from "lucide-react";
import { exampleMap, layout, type Kind, type MapSnapshot } from "./mapModel";

const symbols = {
  sword: ["普通", Sword, "--fight"],
  elite: ["强敌", Swords, "--le"],
  shell: ["首领", Crown, "--le"],
  event: ["事件", HelpCircle, "--violet"],
  heal: ["回复", Plus, "--mint"],
  box: ["宝箱", Package, "--gold"],
  shop: ["商店", Store, "--sky"],
} as const;
const legend: Kind[] = ["sword", "elite", "event", "heal", "box", "shop"];
const sample = exampleMap();

export function MapPane({
  snapshot,
  expanded,
  expand,
}: {
  snapshot?: MapSnapshot;
  expanded: boolean;
  expand: (b: boolean) => void;
}) {
  const [demo, setDemo] = useState(false);
  const [reverse, setReverse] = useState(false);
  const [selected, setSelected] = useState<string>();
  const data = snapshot ?? (demo ? sample : undefined);
  const graph = useMemo(() => data && layout(data, reverse), [data, reverse]);
  const current = data && graph?.byId.get(data.currentId);
  const focus = graph?.byId.get(selected ?? "") ?? current;
  const range = graph?.levels;
  return (
    <section className="ac-sheet ac-chart" aria-label="地图透视">
      <div className="ac-line ac-graphhead">
        <MapIcon size={17} />
        <h3>地图透视</h3>
        {!snapshot && demo && (
          <button
            className="ac-textbtn"
            onClick={() => {
              setDemo(false);
              expand(false);
            }}
          >
            退出示例
          </button>
        )}
        <span className="ac-space" />
        {range?.length ? (
          <>
            <small>
              {range[0].level}–{range[range.length - 1].level} 层
            </small>
            <button aria-label="反转楼层方向" className="ac-square" onClick={() => setReverse(!reverse)}>
              <ArrowUpDown size={15} />
            </button>
            <button
              aria-label={expanded ? "还原双栏" : "展开地图"}
              className="ac-square"
              onClick={() => expand(!expanded)}
            >
              {expanded ? <Minimize size={15} /> : <Expand size={15} />}
            </button>
          </>
        ) : (
          <small>待接入</small>
        )}
      </div>
      {graph && data && range?.length ? (
        <>
          <div className="ac-net" style={{ "--many": graph.maxColumns, "--total": range.length }}>
            {current && <div className="ac-band" style={{ top: current.y + "%" }} />}
            {range.map((row) => (
              <span
                key={row.level}
                className={"ac-floor" + (current?.level === row.level ? " ac-nowfloor" : "")}
                style={{ top: row.y + "%" }}
              >
                {row.level}
                {current?.level === row.level && <i />}
              </span>
            ))}
            <div className="ac-viewport">
              <div className="ac-plane">
                <svg className="ac-wires" width="100%" height="100%" aria-hidden="true">
                  {graph.edges.map(({ a, b, traversed }) => {
                    const related = focus === a || (focus === b && b !== current);
                    return (
                      <line
                        key={a.id + "/" + b.id}
                        x1={a.x + "%"}
                        y1={a.y + "%"}
                        x2={b.x + "%"}
                        y2={b.y + "%"}
                        className={
                          traversed
                            ? "ac-walked"
                            : related
                              ? "ac-related"
                              : current && a.level < current.level
                                ? "ac-behind"
                                : "ac-forward"
                        }
                      />
                    );
                  })}
                </svg>
                {range.map((row) =>
                  row.nodes.map((node, i) => {
                    const [label, Icon, color] = symbols[node.kind];
                    const state =
                      node === current
                        ? "ac-current"
                        : data.visited.includes(node.id)
                          ? "ac-went"
                          : current && node.level < current.level
                            ? "ac-bypassed"
                            : "";
                    const name = node.level + " 层 · " + label + " · 第 " + (i + 1) + " 个节点";
                    return (
                      <button
                        key={node.id}
                        title={name}
                        aria-label={name}
                        aria-pressed={focus === node}
                        className={"ac-node kind-" + node.kind + " " + state}
                        onClick={() => setSelected(node.id)}
                        style={{
                          "--rowlen": row.columns,
                          "--kind": "var(" + color + ")",
                          left: node.x + "%",
                          top: node.y + "%",
                        }}
                      >
                        <span className="ac-token">
                          <Icon size={18} />
                        </span>
                      </button>
                    );
                  }),
                )}
              </div>
            </div>
          </div>
          <div className="ac-key">
            {legend.map((kind) => {
              const [name, Icon, color] = symbols[kind];
              return (
                <span key={kind} style={{ "--kind": "var(" + color + ")" }}>
                  <Icon size={15} />
                  {name}
                </span>
              );
            })}
          </div>
          <div className="ac-focus" aria-live="polite">
            {focus ? (
              <>
                <div className="ac-line ac-focus-head">
                  <strong>
                    {focus.level} 层 · {symbols[focus.kind][0]}
                  </strong>
                  <span className="ac-space" />
                  {focus === current ? (
                    <small className="ac-livepin">当前位置</small>
                  ) : (
                    current && (
                      <button className="ac-textbtn" onClick={() => setSelected(undefined)}>
                        <Target size={14} />
                        回到当前
                      </button>
                    )
                  )}
                </div>
                <small>
                  {!snapshot && "示例 · "}
                  {focus.detail}
                </small>
              </>
            ) : (
              <small>请选择节点</small>
            )}
          </div>
        </>
      ) : (
        <div className="ac-empty-map">
          <MapIcon size={40} strokeWidth={1.25} />
          <strong>暂未接入地图数据</strong>
          <button className="ac-outline" onClick={() => setDemo(true)}>
            查看示例地图
          </button>
        </div>
      )}
    </section>
  );
}
