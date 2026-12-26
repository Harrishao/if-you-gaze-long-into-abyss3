import { useEffect, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowDownToLine, RefreshCw, Trash2 } from "lucide-react";
import { message, useDebounced, type Plugin } from "./plugin";
import { modes, type Capture, type LogLevel, type LogPage } from "./model";
import { colors } from "./Statistics";

const sources: Record<string, string> = {
  ...modes,
  encounterquest: "探索",
  disasterquest: "灾厄",
  chapterquest: "主线",
  unionrequest: "势力塔",
  eventquest: "活动",
  other: "其他",
  unknown: "未知",
};
const categories: Record<string, string> = {
  normal: "普通战斗",
  miniboss: "强敌",
  boss: "首领",
  event: "事件",
};
export function clockText(timestamp?: string) {
  if (!timestamp) return "—";
  const date = new Date(timestamp);
  return Number.isNaN(date.valueOf()) ? "—" : date.toTimeString().slice(0, 8);
}
export function useCaptures(plugin: Plugin, visible: boolean, limit: number) {
  return useQuery({
    queryKey: [plugin.port, "recent", "all", limit],
    queryFn: ({ signal }) => plugin.client.captures(limit, signal),
    enabled: visible && plugin.online,
    // recentCount stops changing at 500, including outside the abyss.
    refetchInterval: limit === 500 ? 10000 : 3500,
  });
}
function sourceName(c: Capture) {
  return sources[c.source.toLowerCase()] ?? c.source;
}
export function CaptureRow({ capture: c, compact = false }: { capture: Capture; compact?: boolean }) {
  const time = clockText(c.capturedAtUtc);
  return (
    <article className="iy-capture">
      <div className="ac-line">
        <time title={c.capturedAtUtc}>
          {compact || !c.capturedAtUtc ? time : new Date(c.capturedAtUtc).toLocaleDateString() + " " + time}
        </time>
        <strong>
          {sourceName(c)} {c.floorLevel != null && c.floorLevel + " 层"}
        </strong>
        <small>{categories[c.battleCategory?.toLowerCase()]}</small>
        <span className="ac-space" />
        <small>#{String(c.captureId)}</small>
      </div>
      <div className="iy-drops">
        {c.drops.map((item, i) => (
          <span key={i} style={{ color: colors[item.rarity] }} title={"物品 ID " + item.contentId}>
            {item.name || String(item.contentId)} × {item.amount}
            {!compact && item.name && <small>{String(item.contentId)}</small>}
          </span>
        ))}
        {!c.drops.length && <small>无掉落</small>}
      </div>
    </article>
  );
}

// Keep the reader at the newest entry until they scroll back to inspect an older one.
export function useFollow(active: boolean, last?: number | bigint) {
  const ref = useRef<HTMLDivElement>(null);
  const [follow, setFollow] = useState(true);
  useEffect(() => {
    if (active && follow && ref.current) ref.current.scrollTop = ref.current.scrollHeight;
  }, [active, last, follow]);
  function onScroll() {
    const box = ref.current;
    if (box) setFollow(box.scrollHeight - box.scrollTop - box.clientHeight < 12);
  }
  return { ref, onScroll, follow, resume: () => setFollow(true) };
}

export function Logs({ plugin, visible }: { plugin: Plugin; visible: boolean }) {
  const { port, client, online } = plugin;
  const cache = useQueryClient();
  const [loot, setLoot] = useState(false);
  const [level, setLevel] = useState<LogLevel | "all">("all");
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState("");
  const [confirm, setConfirm] = useState(false);
  const needle = useDebounced(search.trim(), 250);
  const capture = useCaptures(plugin, visible && loot, 500);
  const logs = useQuery({
    queryKey: [port, "logs", level, needle],
    enabled: visible && online && !loot,
    gcTime: 30000,
    refetchInterval: 2000,
    queryFn: async ({ queryKey, signal }): Promise<LogPage> => {
      const previous = cache.getQueryData<LogPage>(queryKey);
      const next = await client.logs(level, needle, previous?.latestId, signal);
      if (!previous || !next.totalBuffered) return next;
      // A restarted plugin may reuse the same port with a new log counter.
      if (next.latestId < previous.latestId) return client.logs(level, needle, undefined, signal);
      const oldest = BigInt(next.latestId) - BigInt(next.totalBuffered);
      const retained = previous.items.filter((item) => BigInt(item.id) > oldest);
      return { ...next, items: retained.concat(next.items.filter((item) => item.id > previous.latestId)) };
    },
  });
  const clear = useMutation({
    mutationFn: client.clearLogs,
    onSuccess: async (page) => {
      const filters = { queryKey: [port, "logs"] };
      await cache.cancelQueries(filters);
      cache.setQueriesData(filters, page);
      setConfirm(false);
    },
  });
  useEffect(() => setConfirm(false), [visible, loot, port, online]);
  const entries = logs.data?.items ?? [];
  const tail = useFollow(visible && !loot, entries.at(-1)?.id);
  if (!visible) return null;
  const match = filter.trim().toLowerCase();
  const records = loot
    ? (capture.data?.items ?? []).filter(
        (c) =>
          !match ||
          sourceName(c).toLowerCase().includes(match) ||
          String(c.captureId).includes(match) ||
          c.drops.some((d) => d.name?.toLowerCase().includes(match) || String(d.contentId).includes(match)),
      )
    : [];
  const query = loot ? capture : logs;
  return (
    <main className="ac-content iy-logpage">
      <div className="ac-line">
        <h2>日志</h2>
        <span className="ac-space" />
        <div className="ac-segment">
          <button aria-pressed={!loot} onClick={() => setLoot(false)}>
            运行日志
          </button>
          <button aria-pressed={loot} onClick={() => setLoot(true)}>
            捕获记录
          </button>
        </div>
      </div>
      <div className="ac-line ac-wrap">
        {!loot && (
          <div className="ac-segment">
            {(["all", "info", "warn", "error"] as const).map((l) => (
              <button
                key={l}
                aria-pressed={level === l}
                onClick={() => {
                  setLevel(l);
                  tail.resume();
                }}
              >
                {l === "all" ? "全部" : l.toUpperCase()}
              </button>
            ))}
          </div>
        )}
        <input
          type="search"
          aria-label={loot ? "搜索捕获记录" : "搜索日志"}
          placeholder={loot ? "来源、物品名称或 ID" : "搜索日志"}
          value={loot ? filter : search}
          onChange={(e) => {
            if (loot) setFilter(e.target.value);
            else {
              setSearch(e.target.value);
              tail.resume();
            }
          }}
        />
        <button
          className="ac-square"
          aria-label="刷新"
          disabled={!online || query.isFetching}
          onClick={() => void query.refetch()}
        >
          <RefreshCw size={16} />
        </button>
        {!loot && (
          <button
            className="ac-square"
            aria-label="清空运行日志"
            disabled={!online || !logs.data?.totalBuffered || clear.isPending}
            onClick={() => setConfirm(true)}
          >
            <Trash2 size={16} />
          </button>
        )}
      </div>
      {confirm && (
        <div className="ac-alert" role="alert">
          清空插件内的全部运行日志？捕获记录会保留。
          <button disabled={clear.isPending} onClick={() => setConfirm(false)}>
            取消
          </button>
          <button disabled={clear.isPending} className="ac-danger" onClick={() => clear.mutate()}>
            确认清空
          </button>
        </div>
      )}
      {clear.error && (
        <div className="ac-alert" role="alert">
          {message(clear.error)}
          <button onClick={() => clear.reset()}>关闭</button>
        </div>
      )}
      {!online ? (
        <small>未连接游戏，当前显示上次读取的内容。</small>
      ) : (
        query.error && (
          <div className="ac-alert" role="alert">
            {message(query.error)}
          </div>
        )
      )}
      <div
        className="ac-sheet iy-stream"
        key={loot ? "loot" : "log"}
        ref={loot ? undefined : tail.ref}
        onScroll={loot ? undefined : tail.onScroll}
      >
        {loot
          ? records.map((c) => <CaptureRow key={String(c.captureId)} capture={c} />)
          : entries.map((e) => (
              <div className="iy-logrow" key={String(e.id)} data-level={e.level}>
                <time title={e.timestampUtc}>{clockText(e.timestampUtc)}</time>
                <b>{e.level.toUpperCase()}</b>
                <span>{e.message}</span>
              </div>
            ))}
        {!(loot ? records : entries).length && (
          <div className="ac-empty">
            {!online
              ? "等待游戏连接"
              : query.isFetching
                ? "读取中…"
                : loot
                  ? "没有匹配的捕获记录"
                  : "没有匹配的运行日志"}
          </div>
        )}
      </div>
      <div className="ac-line iy-count">
        <small>{loot ? records.length + " 条捕获记录 · 最近 500 次" : entries.length + " 条日志"}</small>
        <span className="ac-space" />
        {!loot && !tail.follow && (
          <button className="ac-textbtn" onClick={tail.resume}>
            <ArrowDownToLine size={14} />
            回到最新
          </button>
        )}
      </div>
    </main>
  );
}
