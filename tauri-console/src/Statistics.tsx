import { useState } from "react";
import { ArrowLeft, ChartColumn, ChevronRight, List, Search } from "lucide-react";
import {
  filterLedgerItems,
  modes,
  qualityKeys,
  qualityNames,
  sortedItems,
  type Bucket,
  type Order,
  type Stats,
} from "./model";
import type { Plugin } from "./plugin";

export const colors = [
  "var(--soft)",
  "var(--soft)",
  "var(--violet)",
  "var(--gold)",
  "var(--le)",
  "var(--mint)",
];
const orders = {
  rarity: "按品质",
  totalAmount: "按数量",
  displayName: "按名称",
  contentId: "按物品 ID",
  updateSeq: "最近更新",
};
function Distribution({ data }: { data?: Stats }) {
  const percent = (n: number) =>
    data?.totalBattles ? ((100 * n) / data.totalBattles).toFixed(1) + "%" : "—";
  return (
    <div className="ac-dist">
      <div className="ac-statrow ac-colnames">
        <span>每局最高品质</span>
        <span>局数</span>
        <span>占比</span>
      </div>
      {qualityKeys
        .map((k, i) => {
          const n = data?.highestBagRarityBattles[k];
          return (
            <div key={k} className="ac-statrow" style={{ "--q": colors[i] }}>
              <div className="ac-mark">
                <b>{qualityNames[i]}</b>
                <span className="ac-meter">
                  <i style={{ width: n ? percent(n) : 0 }} />
                </span>
              </div>
              <span>{n ?? "—"}</span>
              <span>{percent(n ?? 0)}</span>
            </div>
          );
        })
        .reverse()}
      <div className="ac-statrow ac-lens" title="含鉴定透镜的对局，独立于装备袋计数">
        <div className="ac-line">
          <Search size={14} />
          鉴定透镜
        </div>
        <span>{data?.appraisalLensBattles ?? "—"}</span>
        <span>{percent(data?.appraisalLensBattles ?? 0)}</span>
      </div>
    </div>
  );
}

export function Statistics({ plugin }: { plugin: Plugin }) {
  const [scope, setScope] = useState<Bucket>("nether1");
  const [items, setItems] = useState(false);
  const [sort, setSort] = useState<Order>("rarity");
  const [equipmentOnly, setEquipmentOnly] = useState(false);
  const data = plugin.stats.data?.[scope];
  const listed = sortedItems(filterLedgerItems(data?.items ?? [], equipmentOnly), sort);
  return (
    <section className="ac-sheet ac-stats">
      <div className="ac-line ac-stats-head">
        <ChartColumn size={18} />
        <h3>掉落统计</h3>
        <span className="ac-space" />
        <select aria-label="统计范围" value={scope} onChange={(e) => setScope(e.target.value as Bucket)}>
          {Object.entries({ ...modes, combined: "合计" }).map(([k, v]) => (
            <option key={k} value={k}>
              {v}
            </option>
          ))}
        </select>
      </div>
      {plugin.stats.isError ? (
        <button onClick={() => void plugin.stats.refetch()}>统计读取失败，重试</button>
      ) : (
        data &&
        (!plugin.online || !plugin.status?.loot.statsEnabled) && (
          <small>{plugin.online ? "统计已停用" : "已断开，显示上次数据"}</small>
        )
      )}
      <div className="ac-stats-total">
        <div>
          <small>捕获局数</small>
          <strong>{data?.totalBattles ?? "—"}</strong>
        </div>
        <div>
          <small>掉落件数</small>
          <strong>{data?.totalDropAmount ?? "—"}</strong>
        </div>
      </div>
      {items ? (
        <div className="ac-ledger">
          <div className="ac-line ac-colnames">
            <select aria-label="物品排序" value={sort} onChange={(e) => setSort(e.target.value as Order)}>
              {Object.entries(orders).map(([k, v]) => (
                <option key={k} value={k}>
                  {v}
                </option>
              ))}
            </select>
            <label className="ac-check" title="仅显示装备袋掉落">
              <input
                type="checkbox"
                checked={equipmentOnly}
                onChange={(e) => setEquipmentOnly(e.target.checked)}
              />
              <span>仅装备</span>
            </label>
            <span className="ac-space" />
            总件数
          </div>
          <div className="ac-items">
            {listed.map((item) => (
              <div
                className="ac-line ac-itemrow"
                key={item.key}
                title={
                  item.displayName +
                  " · 出现 " +
                  item.battleAppearCount +
                  " 局" +
                  (item.contentId ? " · ID " + item.contentId : "")
                }
              >
                <b style={{ color: colors[item.rarity] }}>
                  {item.rarity ? qualityNames[item.rarity] : "—"}
                </b>
                <span className="ac-item-name">
                  {item.displayName.replace(/^(?:UQ|LE|SSR|SR|R) +/, "")}
                </span>
                <span>{item.totalAmount}</span>
              </div>
            ))}
            {!listed.length && <small>{data?.items.length ? "暂无符合条件的掉落" : "暂无掉落"}</small>}
          </div>
        </div>
      ) : (
        <Distribution data={data} />
      )}
      <button className="ac-statlink" onClick={() => setItems(!items)}>
        {items ? <ArrowLeft size={15} /> : <List size={15} />}
        {items ? "返回按局统计" : "掉落物列表"}
        <span className="ac-space" />
        <ChevronRight size={14} />
      </button>
    </section>
  );
}
