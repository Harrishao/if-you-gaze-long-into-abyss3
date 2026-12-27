import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Check, ScanSearch } from "lucide-react";
import { message, type Plugin } from "./plugin";

interface WashItem {
  key: string;
  side: string;
  name: string;
  rank: number;
  stat: string;
  value: number;
  slot: number;
  current: string[];
  choices: { no: number; name: string; description: string; qualities: number[] }[];
}
export interface WashPlan {
  key: string;
  targets: number[];
  minQuality: number;
  maxAttempts: number;
  reserve: number;
}
export interface WashStatus {
  active: boolean;
  message: string;
  tickets: number;
  cost: number;
  items: WashItem[];
  plan?: WashPlan | null;
  history: { attempt: number; result: { no: number; quality: number; description: string }; spent: number; hit: boolean }[];
  spent: number;
  blocked?: string | null;
  lastItem?: string | null;
}

function useBudgetInput(key: string, fallback: string, min: number, max: number) {
  const valid = (raw: string) => raw !== "" && Number.isInteger(Number(raw)) && Number(raw) >= min && Number(raw) <= max;
  const [value, setValue] = useState(() => {
    const saved = localStorage.getItem(key);
    return saved && valid(saved) ? String(Number(saved)) : fallback;
  });
  return [value, (raw: string) => {
    setValue(raw);
    if (valid(raw)) localStorage.setItem(key, String(Number(raw)));
  }, valid(value)] as const;
}

function PlanEditor({ item, status, start, locked }: {
  item: WashItem; status: WashStatus; start: (plan: WashPlan) => void; locked: boolean;
}) {
  const [targets, setTargets] = useState<number[]>([]);
  const [qualityRaw, setQualityRaw] = useBudgetInput("wash.minQuality", "3", 1, 3);
  const quality = Number(qualityRaw);
  const [limit, setLimit, limitValid] = useBudgetInput("wash.maxAttempts", "10", 1, 999);
  const [reserve, setReserve, reserveValid] = useBudgetInput("wash.reserve", "0", 0, 2147483647);
  const max = Number(limit), keep = Number(reserve);
  const valid = limitValid && reserveValid;
  const attempts = valid && status.cost > 0
    ? Math.max(0, Math.min(max, Math.floor((status.tickets - keep) / status.cost))) : 0;
  const choices = item.choices.filter(c => c.qualities.some(q => q >= quality));
  const selected = choices.filter(c => targets.includes(c.no));
  if (!item.slot || !item.choices.length)
    return <small>这件装备没有可重新鉴定的词条。请检查是否已完成首次鉴定。</small>;
  return (
    <>
      <fieldset disabled={locked} className="wash-editor">
        <div className="ac-line ac-wrap">
          <strong>目标词条</strong>
          <small>命中任一项 · 已选 {selected.length} · 展示最高品质效果</small>
          <span className="ac-space" />
          <label>最低品质
            <select value={quality} onChange={e => setQualityRaw(e.target.value)}>
              <option value={1}>1 级及以上</option>
              <option value={2}>2 级及以上</option>
              <option value={3}>仅 3 级</option>
            </select>
          </label>
        </div>
        <div className="wash-choices">
          {choices.map(c => {
            const checked = targets.includes(c.no);
            return (
              <button className="wash-choice" key={c.no} aria-pressed={checked}
                onClick={() => setTargets(checked ? targets.filter(n => n !== c.no) : [...targets, c.no])}>
                <span><strong>{c.name}</strong><small>#{c.no}</small>{checked && <Check size={15} />}</span>
                <small>{c.description}</small>
              </button>
            );
          })}
        </div>
        <div className="ac-line ac-wrap wash-budget">
          <label>最多次数<input type="number" min="1" max="999" value={limit} onChange={e => setLimit(e.target.value)} /></label>
          <label>保留镜片<input type="number" min="0" value={reserve} onChange={e => setReserve(e.target.value)} /></label>
        </div>
      </fieldset>
      <div className="ac-line ac-wrap">
        <small>{!valid ? "次数需为 1–999 的整数，保留数需为非负整数" : !attempts ? "可用镜片不足" :
          `最多 ${attempts} 次，消耗至多 ${attempts * status.cost} 枚镜片`}</small>
        <span className="ac-space" />
        <button className="ac-cta" disabled={locked || !selected.length || !attempts}
          onClick={() => start({ key: item.key, targets: selected.map(c => c.no), minQuality: quality,
            maxAttempts: attempts, reserve: keep })}>
          开始洗练
        </button>
      </div>
    </>
  );
}

export function Reappraisal({ plugin }: { plugin: Plugin }) {
  const { client, port, online } = plugin;
  const cache = useQueryClient();
  const queryKey = [port, "reappraisal"];
  const [side, setSide] = useState("");
  const query = useQuery({
    queryKey, enabled: online, queryFn: ({ signal }) => client.washStatus(signal),
    refetchInterval: q => q.state.data?.active ? 600 : 1600,
  });
  const action = useMutation({
    mutationFn: (plan: WashPlan | "stop") => plan === "stop" ? client.washStop() : client.washStart(plan),
    onSuccess: async state => {
      await cache.cancelQueries({ queryKey });
      cache.setQueryData(queryKey, state);
    },
    onError: () => void query.refetch(),
  });
  const status = query.data;
  const running = status?.active;
  const key = running ? status.plan?.key : side;
  const item = status?.items.find(it => it.key === key) ?? (status?.items.length === 1 ? status.items[0] : undefined);
  const hint = !online ? "等待连接游戏" : query.isError ? "无法读取洗练状态，请检查插件版本和连接" :
    !status ? "正在读取装备…" : status.blocked;
  return (
    <section className="ac-sheet iy-wash" aria-label="装备洗练">
      <div className="ac-line ac-ruletop">
        <h3>装备洗练</h3>
        <span className="ac-space" />
        {status && !hint && <span className="wash-stock">鉴定镜片 <b>{status.tickets}</b> 枚</span>}
        {running && <button className="ac-danger" disabled={!online || action.isPending}
          onClick={() => action.mutate("stop")}>停止洗练</button>}
      </div>
      <div className="wash-body">
        {hint && <div className="ac-line wash-hint"><ScanSearch size={18} />{hint}</div>}
        {action.error && <div role="alert" className="ac-alert">{message(action.error)}
          <button onClick={() => action.reset()}>关闭</button></div>}
        {status?.message && <div role="status" data-running={running}>
          {status.lastItem} · {status.message}
        </div>}
        {status && !hint && <>
          {status.items.length > 1 && <div className="ac-line ac-wrap">
            <strong>选择装备</strong>
            {status.items.map(it => <button className={it.key === key ? "ac-cta" : "ac-outline"} key={it.key} disabled={running || action.isPending}
              aria-pressed={it.key === key} onClick={() => setSide(it.key)}>{it.side} · {it.name}</button>)}
          </div>}
          {item && <div className="wash-item">
            <div className="ac-line ac-wrap"><strong>{item.name}</strong>
              <small>Rank {item.rank} · {item.stat === "Attack" ? "攻击力" : item.stat} {item.value}</small>
            </div>
            {item.current.map((text, i) => <div className="wash-slot" key={i} data-target={i+1 === item.slot}>
              <b>{i+1}</b><span>{text}</span>{i+1 === item.slot && <small>洗练槽</small>}
            </div>)}
          </div>}
          {item && !running && <PlanEditor key={item.key} item={item} status={status}
            locked={action.isPending} start={p => action.mutate(p)} />}
          {running && status.plan && <small>目标 {status.plan.targets.map(n => "#" + n).join(" / ")} ·
            最低 {status.plan.minQuality} 级 · {status.history.length} / {status.plan.maxAttempts} 次 ·
            命中后手动确定</small>}
        </>}
        {status && status.history.length > 0 && <details className="wash-history" open={running}>
          <summary>洗练记录 · {status.history.length} 次，已用 {status.spent} 枚镜片</summary>
          <div>{status.history.slice().reverse().map(row =>
            <div key={row.attempt} className="ac-line" data-running={row.hit}>
              <small>第 {row.attempt} 次</small><span>{row.result.description} · {row.result.quality} 级{row.hit && " · 命中"}</span>
              <small>累计 {row.spent} 枚</small>
            </div>)}</div>
        </details>}
      </div>
    </section>
  );
}
