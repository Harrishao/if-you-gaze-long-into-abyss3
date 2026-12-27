import { useMemo, useState } from "react";
import {
  AlertTriangle,
  ArrowUpDown,
  CircleDot,
  Crown,
  Expand,
  HelpCircle,
  Map as MapIcon,
  Minimize,
  Package,
  Plus,
  Route,
  Store,
  Sword,
  Swords,
  Target,
} from "lucide-react";
import { fromApiMap, layout, type Kind, type MapSnapshot } from "./mapModel";
import type { ApiMapSnapshot, ApiTelemetry } from "./model";

const symbols: Record<Kind, readonly [string, typeof Sword, string]> = {
  sword: ["普通", Sword, "--fight"],
  elite: ["强敌", Swords, "--le"],
  shell: ["首领", Crown, "--le"],
  event: ["事件", HelpCircle, "--violet"],
  heal: ["回复", Plus, "--mint"],
  box: ["宝箱", Package, "--gold"],
  shop: ["商店", Store, "--sky"],
  other: ["其他", CircleDot, "--soft"],
};
const legend: Kind[] = ["sword", "elite", "event", "heal", "box", "shop", "other"];

function formatPercent(value: number | null | undefined) {
  return value == null ? "?" : Math.round(value) + "%";
}

function formatRisk(value: number | null | undefined) {
  if (value == null) return "?";
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

export function formatSignedDelta(value: number | null | undefined): string {
  if (value == null || !Number.isFinite(value)) return "?";
  const rounded = Math.round(value);
  return rounded >= 0 ? `+${rounded}` : String(rounded);
}

export interface ErosionModifierDisplay {
  label: string;
  riseText: string;
  fallText: string;
  hasBlue5: boolean;
  summary: string;
  tooltip: string;
}

export function formatErosionModifierSummary(
  telemetry: Pick<
    ApiTelemetry,
    | "hasResolvedErosionModifiers"
    | "blueNetCount"
    | "hasBlue5ErosionSkill"
    | "erosionRiseDelta"
    | "erosionFallDelta"
  >,
): ErosionModifierDisplay | null {
  if (!telemetry.hasResolvedErosionModifiers && telemetry.blueNetCount == null) {
    return null;
  }
  const riseText = formatSignedDelta(telemetry.erosionRiseDelta);
  const fallText = formatSignedDelta(telemetry.erosionFallDelta);
  const hasBlue5 = telemetry.hasBlue5ErosionSkill === true;
  const label = "侵蚀变化补正";
  const summary = `${label} 上升量${riseText} 下降量${fallText}`;
  const blueInfo =
    telemetry.blueNetCount != null
      ? `（蓝净值 ${telemetry.blueNetCount}${hasBlue5 ? " · 蓝5" : ""}）`
      : hasBlue5
        ? "（蓝5）"
        : "";
  return { label, riseText, fallText, hasBlue5, summary, tooltip: summary + blueInfo };
}

function TelemetryStrip({ telemetry }: { telemetry: ApiTelemetry }) {
  const totalMembers = telemetry.partyMembers?.length || telemetry.aliveCount;
  const hpRange =
    telemetry.minAliveHpPercent == null
      ? null
      : telemetry.maxAliveHpPercent != null &&
          Math.round(telemetry.maxAliveHpPercent) !== Math.round(telemetry.minAliveHpPercent)
        ? `${formatPercent(telemetry.minAliveHpPercent)}–${formatPercent(telemetry.maxAliveHpPercent)}`
        : formatPercent(telemetry.minAliveHpPercent);
  const boostText =
    telemetry.canNetherBoost === true ? "可用" : telemetry.canNetherBoost === false ? "已用" : "未知";
  const erosionMod = formatErosionModifierSummary(telemetry);
  return (
    <div className="ac-telemetry" aria-label="深渊遥测">
      <div className="ac-tel-row">
        <span className="ac-tel-cell">
          <span className="ac-tel-k">存活</span>{" "}
          <b className="ac-tel-v">{telemetry.aliveCount}/{totalMembers}</b>
        </span>
        <span className="ac-tel-cell ac-tel-span3">
          <span className="ac-tel-k">血量区间</span>{" "}
          <b className="ac-tel-v">{hpRange ?? "—"}</b>
        </span>
      </div>
      <div className="ac-tel-row">
        <span className={"ac-tel-cell" + (telemetry.isErosionAnomalous ? " ac-tel-warn" : "")}>
          <span className="ac-tel-k">
            {telemetry.isErosionAnomalous && <AlertTriangle size={12} />}
            侵蚀
          </span>{" "}
          <b className="ac-tel-v">
            {telemetry.erosionPoint ?? "?"}
            {telemetry.maxErosionPoint != null ? `/${telemetry.maxErosionPoint}` : ""}
            {telemetry.isErosionAnomalous ? " 异常" : ""}
          </b>
        </span>
        {erosionMod ? (
          <span className="ac-tel-cell ac-tel-span3 ac-tel-mod" title={erosionMod.tooltip}>
            <span className="ac-tel-k ac-tel-mod-label">{erosionMod.label}</span>
            <span className="ac-tel-delta">
              <span>上升量</span>
              <b className="ac-tel-v ac-tel-sign">{erosionMod.riseText}</b>
            </span>
            <span className="ac-tel-delta">
              <span>下降量</span>
              <b className="ac-tel-v ac-tel-sign">{erosionMod.fallText}</b>
            </span>
          </span>
        ) : (
          <span className="ac-tel-cell ac-tel-span3" aria-hidden="true" />
        )}
      </div>
      <div className="ac-tel-row">
        <span className="ac-tel-cell">
          <span className="ac-tel-k">倍率</span>{" "}
          <b className="ac-tel-v">{telemetry.effectiveMultiplier}x</b>
        </span>
        <span className="ac-tel-cell">
          <span className="ac-tel-k">多倍</span>{" "}
          <b className="ac-tel-v">{boostText}</b>
        </span>
        <span className="ac-tel-cell">
          <span className="ac-tel-k">金币</span>{" "}
          <b className="ac-tel-v">{telemetry.netherGold ?? "?"}</b>
        </span>
        <span className="ac-tel-cell">
          <span className="ac-tel-k">钥匙</span>{" "}
          <b className="ac-tel-v">{telemetry.treasureKey ?? "?"}</b>
        </span>
      </div>
    </div>
  );
}

export function MapPane({
  snapshot,
  apiMap,
  expanded,
  expand,
}: {
  snapshot?: MapSnapshot;
  apiMap?: ApiMapSnapshot;
  expanded: boolean;
  expand: (b: boolean) => void;
}) {
  const [reverse, setReverse] = useState(false);
  const [selected, setSelected] = useState<string>();
  const data = useMemo(() => snapshot ?? fromApiMap(apiMap), [snapshot, apiMap]);
  const graph = useMemo(() => data && layout(data, reverse), [data, reverse]);
  const plannedIds = useMemo(() => new Set(data?.plannedNodeKeys ?? []), [data?.plannedNodeKeys]);
  const current = data && graph?.byId.get(data.currentId);
  const focus = graph?.byId.get(selected ?? "") ?? current;
  const range = graph?.levels;
  const telemetry = data?.telemetry ?? apiMap?.telemetry ?? null;
  const plan = data?.plan ?? (apiMap?.available ? apiMap.plan : null);
  const orderedEdges = useMemo(() => {
    if (!graph) return [];
    const rank = (e: (typeof graph.edges)[number]) => (e.traversed ? 3 : e.planned ? 2 : 0);
    return [...graph.edges].sort((x, y) => rank(x) - rank(y));
  }, [graph]);
  return (
    <section className="ac-sheet ac-chart" aria-label="地图透视">
      <div className="ac-line ac-graphhead">
        <MapIcon size={17} />
        <h3>地图透视</h3>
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
      {telemetry && <TelemetryStrip telemetry={telemetry} />}
      {plan?.available && (
        <div
          className={"ac-plan-bar" + (plan.isFeasible ? "" : " ac-plan-warn")}
          role="status"
        >
          {plan.isFeasible ? (
            <>
              <Route size={13} />
              <span>
                推荐路线 · 强敌分 <b>{plan.strongScore}</b> · 普通分 <b>{plan.normalScore}</b> · 风险{" "}
                <b>{formatRisk(plan.pathRisk)}</b>
              </span>
              {(plan.shopMatchedBuyCount > 0 || plan.keyedTreasureCount > 0) && (
                <small>
                  {plan.shopMatchedBuyCount > 0 ? `SL商店 ${plan.shopMatchedBuyCount}` : ""}
                  {plan.shopMatchedBuyCount > 0 && plan.keyedTreasureCount > 0 ? " · " : ""}
                  {plan.keyedTreasureCount > 0 ? `宝箱 ${plan.keyedTreasureCount}` : ""}
                </small>
              )}
            </>
          ) : (
            <>
              <AlertTriangle size={13} />
              <span>无可行路线{plan.failureReason ? " · " + plan.failureReason : ""}</span>
            </>
          )}
        </div>
      )}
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
                  {orderedEdges.map(({ a, b, traversed, planned }) => {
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
                            : planned
                              ? "ac-planned"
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
                    const isPlanned = plannedIds.has(node.id);
                    const state =
                      node === current
                        ? "ac-current"
                        : data.visited.includes(node.id)
                          ? "ac-went"
                          : current && node.level < current.level
                            ? "ac-bypassed"
                            : "";
                    const plannedClass = isPlanned && node !== current ? " ac-planned-node" : "";
                    const name =
                      node.level +
                      " 层 · " +
                      label +
                      " · 第 " +
                      (i + 1) +
                      " 个节点" +
                      (isPlanned ? "（推荐路线）" : "");
                    return (
                      <button
                        key={node.id}
                        title={name}
                        aria-label={name}
                        aria-pressed={focus === node}
                        data-planned={isPlanned || undefined}
                        className={"ac-node kind-" + node.kind + " " + state + plannedClass}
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
                  {plannedIds.has(focus.id) && <span className="ac-badge ac-badge-plan">推荐</span>}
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
                <small>{focus.detail || "无详细说明"}</small>
                {focus.plannedChoice && (
                  <div className="ac-choice-note">
                    <b>策略：</b>
                    <span>{focus.plannedChoice.reason}</span>
                    {(focus.plannedChoice.projectedErosion != null ||
                      focus.plannedChoice.projectedRisk != null) && (
                      <small>
                        {focus.plannedChoice.projectedErosion != null
                          ? `预计侵蚀 ${focus.plannedChoice.projectedErosion}`
                          : ""}
                        {focus.plannedChoice.projectedErosion != null &&
                        focus.plannedChoice.projectedRisk != null
                          ? " · "
                          : ""}
                        {focus.plannedChoice.projectedRisk != null
                          ? `风险 ${formatRisk(focus.plannedChoice.projectedRisk)}`
                          : ""}
                      </small>
                    )}
                  </div>
                )}
                {focus.eventOptions && focus.eventOptions.length > 0 && (
                  <ul className="ac-detail-list" aria-label="事件选项">
                    {focus.eventOptions.map((opt) => {
                      const recommended =
                        focus.plannedChoice?.optionPartId != null &&
                        String(focus.plannedChoice.optionPartId) === String(opt.partId);
                      const summary = opt.officialSummaryText || opt.effectText;
                      const showExtraEffect =
                        !!opt.officialSummaryText &&
                        !!opt.effectText &&
                        opt.effectText !== opt.officialSummaryText;
                      return (
                        <li
                          key={String(opt.partId) + ":" + opt.slotIndex}
                          className={
                            "ac-detail-item" +
                            (!opt.isSelectable ? " ac-detail-disabled" : "") +
                            (recommended ? " ac-detail-recommended" : "")
                          }
                        >
                          <div className="ac-detail-head">
                            <strong>{opt.selectText || `选项 ${opt.slotIndex + 1}`}</strong>
                            {opt.isRoulette && (
                              <span className="ac-badge ac-badge-roulette">
                                轮盘{opt.rouletteSuccessRateText ? " · " + opt.rouletteSuccessRateText : ""}
                              </span>
                            )}
                            {recommended && <span className="ac-badge ac-badge-plan">推荐选择</span>}
                            {!opt.isSelectable && (
                              <span className="ac-badge ac-badge-disabled">
                                {opt.notEnoughText || "不可选"}
                              </span>
                            )}
                          </div>
                          {summary && <small>{summary}</small>}
                          {showExtraEffect && <small className="ac-detail-sub">{opt.effectText}</small>}
                        </li>
                      );
                    })}
                  </ul>
                )}
                {focus.shopItems && focus.shopItems.length > 0 && (
                  <ul className="ac-detail-list" aria-label="商店商品">
                    {focus.shopItems.map((item) => {
                      const recommended = !!focus.plannedChoice?.shopPurchaseIds?.some(
                        (id) => String(id) === String(item.shopContentId),
                      );
                      return (
                        <li
                          key={String(item.shopContentId) + ":" + item.slotIndex}
                          className={
                            "ac-detail-item ac-shop-item" +
                            (item.soldOut ? " ac-detail-disabled" : "") +
                            (recommended ? " ac-detail-recommended" : "")
                          }
                        >
                          <div className="ac-detail-head">
                            <strong className={item.soldOut ? "ac-soldout" : undefined}>
                              {item.name}
                              {item.amount > 1 ? ` ×${item.amount}` : ""}
                            </strong>
                            {item.matchesSlRule && <span className="ac-badge ac-badge-sl">SL命中</span>}
                            {recommended && <span className="ac-badge ac-badge-plan">推荐购买</span>}
                            {item.soldOut && <span className="ac-badge ac-badge-disabled">已售罄</span>}
                            <span className="ac-space" />
                            <span className="ac-price">{item.price}</span>
                          </div>
                        </li>
                      );
                    })}
                  </ul>
                )}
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
          {apiMap?.error ? <small>{apiMap.error}</small> : <small>进入深渊后自动显示实时地图</small>}
        </div>
      )}
    </section>
  );
}
