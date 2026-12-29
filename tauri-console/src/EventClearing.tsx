import { useEffect } from "react";
import { useQuery } from "@tanstack/react-query";
import { normalizeNavState, type EventCatalogItem } from "./model";
import { message, type Plugin } from "./plugin";

function canSelect(item: EventCatalogItem) {
  return item.phase === "opening" && item.canStart;
}

function eventLabel(item: EventCatalogItem) {
  if (item.phase === "receivingPeriod") return "领奖期";
  if (item.phase === "closed") return "已结束";
  if (canSelect(item)) return "进行中";
  switch (item.unavailableReason) {
    case "所有关卡已首通": return "已全部首通";
    case "当前活动模板暂不支持": return "暂不支持";
    case "功能尚未解锁": return "尚未解锁";
    default: return item.unavailableReason || "暂不可用";
  }
}

export function EventClearing({ plugin }: { plugin: Plugin }) {
  const { client, port, online, status, clearing } = plugin;
  const { running, busy, blocked, selection, setSelection, action, queue } = clearing;
  const state = status?.eventClearing;
  const catalog = useQuery({
    queryKey: [port, "events"],
    enabled: online && !!state,
    queryFn: ({ signal }) => client.events(signal),
    refetchInterval: q => q.state.data?.ready ? 15000 : 4000,
  });
  const { data, refetch } = catalog;
  const runSeq = state?.runSeq;
  useEffect(() => {
    if (online && runSeq && !running) void refetch();
  }, [online, runSeq, running, refetch]);

  if (!state) return (
    <section className="ac-sheet iy-dismiss">
      <h3>活动开荒</h3>
      <small>{online ? "当前插件未提供活动开荒" : "等待游戏连接"}</small>
    </section>
  );

  const items = data?.ready ? data.events : [];
  const selected = items.filter(e => canSelect(e) && selection.includes(e.eventId)).map(e => e.eventId);
  const checked = running ? queue?.ids ?? [state.targetEventId] : selected;
  const skipStory = action.isPending && action.variables !== "stop" ? action.variables.skipStory : state.skipStory;
  const nav = status.abyssNav;
  const navigating = nav?.enabled && ["running", "yieldingtosl"].includes(normalizeNavState(nav.state));
  const conflict = !online || running ? ""
    : status.generalSl?.enabled ? "通用 SL 已开启。请先在「杂项」中关闭。"
    : blocked ? "请等待通用 SL 结束后再启动。"
    : status.automation?.status.toLowerCase() === "running" ? "请先停止日常或领奖任务。"
    : navigating ? "请先停止自动寻路。" : "";
  const empty = !online ? "等待游戏连接" : catalog.isError ? "活动列表读取失败"
    : !data ? "正在读取活动…" : !data.ready ? "等待游戏登录并加载活动数据"
    : !items.length ? "当前没有活动" : "";
  const summary = running ? state.currentStageName || state.targetEventName || "开荒中"
    : busy ? "正在启动…" : state.stopReason || "待机";
  const locked = !online || busy || action.isPending;

  return (
    <section className="ac-sheet iy-tasklist iy-events" aria-label="活动开荒">
      <div className="ac-line iy-taskhead">
        <h3>活动开荒</h3>
        {!!items.length && <small>已选 {checked.length} / {items.length}</small>}
        <span className="ac-space" />
        <span role="status" className="iy-status" data-running={running && online}
          title={running ? state.statusMessage : summary}>{online && summary}</span>
      </div>
      {action.error && (
        <div role="alert" className="ac-alert">
          {message(action.error)}
          <button onClick={() => action.reset()}>关闭</button>
        </div>
      )}
      <div className="iy-event-body">
        <div className="iy-event-list" role="group" aria-label="活动列表" tabIndex={0}>
          {empty ? (
            <div className="ac-empty">
              {empty}
              {online && catalog.isError && (
                <button className="ac-textbtn" disabled={catalog.isFetching} onClick={() => void refetch()}>重试</button>
              )}
            </div>
          ) : items.map(item => {
            const id = item.eventId;
            const active = running && state.targetEventId === id;
            const waiting = running && !active && checked.includes(id);
            return (
              <label className="ac-line iy-task" key={String(id)} data-running={active}>
                <input type="checkbox" checked={checked.includes(id)}
                  disabled={locked || !canSelect(item)}
                  onChange={e => setSelection(e.target.checked ? [...selected, id] : selected.filter(x => x !== id))} />
                <strong>{item.name || String(id)}</strong>
                <span title={item.unavailableReason || undefined}>
                  {active ? "执行中" : waiting ? "待执行" : eventLabel(item)}
                </span>
              </label>
            );
          })}
        </div>
        <div className="iy-event-actions">
          <label className="ac-line iy-task">
            <input type="checkbox" checked={skipStory} disabled={locked}
              onChange={e => action.mutate({ skipStory: e.target.checked })} />
            <strong>跳过剧情</strong>
          </label>
          {running ? (
            <button className="ac-outline ac-danger" disabled={!online || action.isPending}
              onClick={() => action.mutate("stop")}>停止开荒</button>
          ) : (
            <button className="ac-cta" aria-describedby={conflict ? "event-hint" : undefined}
              disabled={locked || !!empty || !!conflict || !selected.length || plugin.automation.isPending ||
                plugin.generalSlControls.isPending || plugin.navControls.isPending}
              onClick={() => action.mutate({ ids: selected, skipStory })}>开始开荒</button>
          )}
          {conflict && (
            <small id="event-hint" data-blocked="true">
              {conflict}
            </small>
          )}
        </div>
      </div>
    </section>
  );
}
