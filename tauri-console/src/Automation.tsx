import { useEffect, useState } from "react";
import { ArrowDownToLine, Check, Gift, Play, RotateCcw, Square, X } from "lucide-react";
import { ApiError } from "./api";
import { EventClearing } from "./EventClearing";
import { CaptureRow, clockText, useCaptures, useFollow } from "./Logs";
import {
  decisions,
  generalDecisions,
  type Automation,
  type AutomationCheckpoint,
  type Flow,
} from "./model";
import { message, type Plugin } from "./plugin";
import { Switches, Toggle } from "./ui";

const frames = import.meta.glob<string>(
  "./assets/sprites/*/{Frame_,LoadIconChara_Gacha_}*.png",
  { eager: true, import: "default" },
);
const cast = new Map<string, string[]>();
for (const [path, url] of Object.entries(frames).sort(([a], [b]) =>
  a.localeCompare(b, "en", { numeric: true }),
)) {
  const group = path.split("/").at(-2)!;
  if (!cast.has(group)) cast.set(group, []);
  cast.get(group)!.push(url);
}
const characters = [...cast];

function Sprite({ visible }: { visible: boolean }) {
  const [index, setIndex] = useState(() => Math.floor(Math.random() * characters.length));
  const [step, setStep] = useState(0);
  const character = characters[index];
  useEffect(() => {
    if (!visible || !character) return;
    const reduced = matchMedia("(prefers-reduced-motion: reduce)");
    const [name, urls] = character;
    urls.forEach((url) => {
      new Image().src = url;
    });
    const period = name === "GachaTransitionDotUI" ? 24 : urls.length;
    let timer: number;
    const play = () => {
      window.clearInterval(timer);
      if (!document.hidden && !reduced.matches)
        timer = window.setInterval(() => setStep((n) => (n + 1) % period), 1000 / 24);
    };
    play();
    reduced.addEventListener("change", play);
    document.addEventListener("visibilitychange", play);
    return () => {
      window.clearInterval(timer);
      reduced.removeEventListener("change", play);
      document.removeEventListener("visibilitychange", play);
    };
  }, [visible, character]);
  if (!character) return null;
  return (
    <button
      className="iy-sprite"
      aria-label="切换像素小人"
      title="点击更换小人"
      onClick={() => {
        setStep(0);
        setIndex((index + 1 + Math.floor(Math.random() * (characters.length - 1))) % characters.length);
      }}
    >
      <img alt="" draggable={false} src={character[1][step] ?? character[1][0]} />
    </button>
  );
}

const flowLabels = { dailyRoutine: "日常", rewardClaim: "领奖励" };
const statuses: Record<string, string> = {
  idle: "待机",
  running: "执行中",
  completed: "已完成",
  halted: "已中断",
  stopped: "已停止",
};
const same = (a?: string | null, b?: string) => !!b && a?.toLowerCase() === b.toLowerCase();
const running = (auto?: Automation) => same(auto?.status, "running");
function dailyCheckpoint(auto?: Automation): AutomationCheckpoint | null {
  return auto?.hasDailyCheckpoint && auto.dailyCheckpoint ? auto.dailyCheckpoint : null;
}
function options(plugin: Plugin, flow: Flow) {
  const catalog = plugin.catalog.data;
  return (flow === "dailyRoutine" ? catalog?.dailyTasks : catalog?.rewardTasks) ?? [];
}
function checkpointTargetLabel(plugin: Plugin, cp: AutomationCheckpoint) {
  if (cp.currentTask) {
    return options(plugin, "dailyRoutine").find((t) => same(t.key, cp.currentTask!))?.label ?? cp.currentTask;
  }
  return cp.returningHomeAtEnd ? "返回主页" : "待继续";
}
function flowStatus(plugin: Plugin) {
  const auto = plugin.status?.automation;
  if (!plugin.online) return "等待游戏连接";
  if (plugin.clearing.running) return "活动开荒 · 执行中";
  if (!auto?.tasks) return "当前插件未提供日常控制";
  const flow = (Object.keys(flowLabels) as Flow[]).find((key) =>
    same(auto.currentFlow ?? auto.lastFlow, key),
  );
  const task = flow && options(plugin, flow).find((t) => same(auto.currentTask, t.key));
  const cp = !running(auto) ? dailyCheckpoint(auto) : null;
  const cpLabel =
    cp && (same(auto.lastFlow, "dailyRoutine") || !auto.lastFlow)
      ? "断点: " + checkpointTargetLabel(plugin, cp)
      : null;
  return [flow && flowLabels[flow], statuses[auto.status.toLowerCase()] ?? auto.status, cpLabel ?? task?.label]
    .filter(Boolean)
    .join(" · ");
}
function FlowAction({ plugin, flow }: { plugin: Plugin; flow: Flow }) {
  const auto = plugin.status?.automation;
  const busy = running(auto) || plugin.clearing.busy;
  const stop = running(auto) && same(auto?.currentFlow, flow);
  const cp = flow === "dailyRoutine" && !stop ? dailyCheckpoint(auto) : null;
  if (cp) {
    const disabled = !plugin.online || !auto?.tasks || plugin.automation.isPending || busy;
    return (
      <div className="iy-checkpoint-actions">
        <button
          className="ac-outline"
          disabled={disabled}
          onClick={() => plugin.automation.mutate("resume")}
        >
          <RotateCcw size={16} />
          继续日常
        </button>
        <button
          className="ac-outline ac-danger"
          disabled={disabled}
          onClick={() => plugin.automation.mutate("discard")}
        >
          <X size={16} />
          放弃断点
        </button>
      </div>
    );
  }
  const Icon = stop ? Square : flow === "dailyRoutine" ? Play : Gift;
  const tasks = options(plugin, flow);
  const empty = tasks.length && !tasks.some((t) => auto?.tasks?.[t.key]);
  return (
    <button
      className={stop ? "ac-outline ac-danger" : flow === "rewardClaim" ? "ac-cta" : "ac-outline"}
      disabled={!plugin.online || !auto?.tasks || plugin.automation.isPending || (!stop && (busy || !!empty))}
      title={!stop && empty ? "请在 Alicia 勾选任务" : undefined}
      onClick={() => plugin.automation.mutate(stop ? "stop" : { flow })}
    >
      <Icon size={16} />
      {stop ? "停止" : flow === "dailyRoutine" ? "一键做" : "一键"}
      {flowLabels[flow]}
    </button>
  );
}

function FlowError({ plugin }: { plugin: Plugin }) {
  const { error, reset } = plugin.automation;
  if (!error) return null;
  const code = error instanceof ApiError ? error.status : 0;
  return (
    <div className="ac-alert" role="alert">
      {code === 404
        ? "当前没有可继续的日常断点。"
        : code === 409
          ? "已有任务在执行，请等待完成或先停止当前任务。"
          : code === 503
            ? "日常功能尚未就绪，请稍后重试。"
            : message(error)}
      <button onClick={() => reset()}>关闭</button>
    </div>
  );
}

function Monitor({ plugin, visible }: { plugin: Plugin; visible: boolean }) {
  const { online, status } = plugin;
  const auto = status?.automation;
  const event = plugin.clearing.running ? status?.eventClearing : undefined;
  const activities = (event ?? auto)?.recentActivities ?? [];
  const sl = status?.abyssSl;
  const gsl = status?.generalSl;
  const autoLoot = (!!sl?.enabled || !!gsl?.enabled) && !running(auto) && !event;
  const [loot, setLoot] = useState(autoLoot);
  useEffect(() => setLoot(autoLoot), [autoLoot, auto?.runSeq, event?.runSeq]);
  const capture = useCaptures(plugin, visible && loot, 12);
  const lastAbyss = sl?.lastEvaluation;
  const lastGeneral = gsl?.lastEvaluation;
  const showGeneral =
    !!lastGeneral &&
    (!lastAbyss || BigInt(lastGeneral.captureId) >= BigInt(lastAbyss.captureId));
  const tail = useFollow(visible && !loot, activities.at(-1)?.id);
  return (
    <section className="ac-sheet iy-monitor" aria-label="运行监控">
      <div className="ac-line iy-monitor-head">
        <h3>运行监控</h3>
        <span className="ac-space" />
        {!loot && !tail.follow && (
          <button className="ac-textbtn" aria-label="回到最新" title="回到最新" onClick={tail.resume}>
            <ArrowDownToLine size={14} />
            <span>回到最新</span>
          </button>
        )}
        <div className="ac-segment">
          <button aria-pressed={!loot} onClick={() => setLoot(false)}>
            任务动态
          </button>
          <button aria-pressed={loot} onClick={() => setLoot(true)}>
            掉落记录
          </button>
        </div>
      </div>
      <div className="iy-summary" role="status">
        {!online
          ? "等待游戏连接"
          : loot
            ? showGeneral && lastGeneral
              ? "最近通用判定 #" +
                String(lastGeneral.captureId) +
                " · " +
                generalDecisions[lastGeneral.decision] +
                "  " +
                (lastGeneral.matchedRuleNames?.join("、") || lastGeneral.reason)
              : lastAbyss
                ? "最近深渊判定 #" +
                  String(lastAbyss.captureId) +
                  " · " +
                  decisions[lastAbyss.decision] +
                  "  " +
                  (lastAbyss.matchedRuleNames?.join("、") || lastAbyss.reason)
                : status?.loot.captureEnabled
                  ? "最近 12 次捕获"
                  : "掉落捕获已关闭"
            : event?.statusMessage || auto?.statusMessage || flowStatus(plugin)}
      </div>
      {loot ? (
        <div className="iy-stream">
          {capture.error && (
            <div className="ac-alert" role="alert">
              {message(capture.error)}
            </div>
          )}
          {capture.data?.items?.map((c) => (
            <CaptureRow key={String(c.captureId)} capture={c} compact />
          ))}
          {!capture.data?.items?.length && <div className="ac-empty">暂无掉落记录</div>}
        </div>
      ) : (
        <div className="iy-stream" ref={tail.ref} onScroll={tail.onScroll}>
          {activities.map((a) => (
            <div className="iy-logrow" key={String(a.id)} data-kind={a.kind}>
              <time>{clockText(a.timestampUtc)}</time>
              <span>{a.message}</span>
            </div>
          ))}
          {!activities.length && <div className="ac-empty">暂无任务动态</div>}
        </div>
      )}
    </section>
  );
}
export function Home({ plugin, visible }: { plugin: Plugin; visible: boolean }) {
  return (
    <main hidden={!visible} className="ac-content iy-page iy-home">
      <div className="ac-line">
        <h2>…深渊也在凝视着你</h2>
        <span className="ac-space" />
        <span className="iy-status" data-running={plugin.online && (running(plugin.status?.automation) || plugin.clearing.running)}>
          {flowStatus(plugin)}
        </span>
      </div>
      <FlowError plugin={plugin} />
      <div className="iy-home-columns">
        <Sprite visible={visible} />
        <div className="iy-actions">
          <FlowAction plugin={plugin} flow="dailyRoutine" />
          <FlowAction plugin={plugin} flow="rewardClaim" />
        </div>
        <Monitor plugin={plugin} visible={visible} />
        <Switches plugin={plugin} home />
      </div>
    </main>
  );
}

function TaskList({ plugin, flow }: { plugin: Plugin; flow: Flow }) {
  const auto = plugin.status?.automation;
  const tasks = options(plugin, flow);
  const action = plugin.automation.variables;
  const pending =
    plugin.automation.isPending && action && typeof action === "object" && "settings" in action
      ? action.settings
      : {};
  const checked = (key: string) => pending[key] ?? !!auto?.tasks?.[key];
  const selected = tasks.filter((t) => checked(t.key)).length;
  const cp = flow === "dailyRoutine" && !running(auto) ? dailyCheckpoint(auto) : null;
  const daily = flow === "dailyRoutine";
  const title = daily ? "日常任务" : "领取奖励";
  return (
    <section className="ac-sheet iy-tasklist" aria-label={title}>
      <div className="ac-line iy-taskhead">
        <h3>{title}</h3>
        {!!tasks.length && (
          <small>
            已选 {selected} / {tasks.length}
          </small>
        )}
        <span className="ac-space" />
        <FlowAction flow={flow} plugin={plugin} />
      </div>
      {cp && (
        <div className="iy-checkpoint" role="status">
          <div className="ac-line ac-wrap">
            <strong>日常断点 · 停在「{checkpointTargetLabel(plugin, cp)}」</strong>
            <span className="ac-space" />
            <small>
              已完成 {cp.completedTasks.length} 项 · 剩余{" "}
              {cp.returningHomeAtEnd ? "返回主页" : `${cp.remainingTasks.length} 项`}
            </small>
          </div>
          {cp.reason && <small className="iy-checkpoint-reason">中断原因：{cp.reason}</small>}
        </div>
      )}
      <div
        className={daily ? "iy-daily-tasks" : undefined}
        style={daily && tasks.length ? { gridTemplateRows: `repeat(${Math.ceil(tasks.length / 2)}, auto)` } : undefined}
      >
        {tasks.map(({ key, label }, i) => {
          const active = running(auto) && same(auto?.currentTask, key);
          const completed = cp
            ? cp.completedTasks.some((t) => same(t, key))
            : auto?.completedTasks?.some((t) => same(t, key)) && same(auto.lastFlow, flow);
          const isBreakpoint = !!cp && same(cp.currentTask, key);
          const isRemaining = !!cp && !isBreakpoint && cp.remainingTasks.some((t) => same(t, key));
          return (
            <label className="ac-line iy-task" key={key} data-running={active}>
              <small>{String(i + 1).padStart(2, "0")}</small>
              <input
                type="checkbox"
                checked={checked(key)}
                disabled={
                  !plugin.online ||
                  typeof auto?.tasks?.[key] !== "boolean" ||
                  plugin.automation.isPending ||
                  running(auto)
                }
                onChange={(e) => plugin.automation.mutate({ settings: { [key]: e.target.checked } })}
              />
              <strong>{label}</strong>
              <span className="ac-space" />
              {active ? (
                <b>执行中</b>
              ) : isBreakpoint ? (
                <b className="iy-badge-checkpoint">断点</b>
              ) : completed ? (
                <span className="ac-line">
                  <Check size={15} />
                  已完成
                </span>
              ) : (
                isRemaining && <small className="iy-badge-pending">待继续</small>
              )}
            </label>
          );
        })}
      </div>
      {!tasks.length && (
        <div className="ac-empty">
          {!plugin.online
            ? "等待游戏连接"
            : plugin.catalog.isPending
              ? "读取任务列表…"
              : "当前插件未提供任务列表"}
        </div>
      )}
    </section>
  );
}
export function Alicia({ plugin }: { plugin: Plugin }) {
  const auto = plugin.status?.automation;
  return (
    <main className="ac-content iy-page">
      <div className="ac-line">
        <h2>Alicia</h2>
        <span className="ac-space" />
        <span className="iy-status" data-running={plugin.online && (running(auto) || plugin.clearing.running)}>
          {flowStatus(plugin)}
        </span>
      </div>
      <FlowError plugin={plugin} />
      {!plugin.clearing.running && auto?.statusMessage && auto.statusMessage !== flowStatus(plugin) && plugin.online && (
        <div className="iy-summary" role="status">
          {auto.statusMessage}
        </div>
      )}
      <TaskList flow="dailyRoutine" plugin={plugin} />
      <TaskList flow="rewardClaim" plugin={plugin} />
      <EventClearing plugin={plugin} />
      <section className="ac-line ac-sheet iy-dismiss">
        <div>
          <h3>自动关闭弹窗</h3>
          <small>
            {auto?.autoDismissStatusMessage}{" "}
            {auto?.autoDismissCount != null && " · 已关闭 " + auto.autoDismissCount + " 次"}
          </small>
        </div>
        <span className="ac-space" />
        <Toggle
          label="自动关闭弹窗"
          active={!!auto?.autoDismissPopupsEnabled}
          disabled={
            !plugin.online ||
            typeof auto?.autoDismissPopupsEnabled !== "boolean" ||
            plugin.automation.isPending
          }
          onToggle={() =>
            plugin.automation.mutate({ settings: { autoDismissPopups: !auto?.autoDismissPopupsEnabled } })
          }
        />
      </section>
      {!!auto?.summaryNotes?.length && (
        <section className="ac-sheet iy-notes">
          <h3>上次任务摘要</h3>
          {auto.summaryNotes.map((note, i) => (
            <div key={i}>{note}</div>
          ))}
        </section>
      )}
    </main>
  );
}
