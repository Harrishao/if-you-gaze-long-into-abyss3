import { useEffect, useRef, useState } from "react";
import { Navigation2, RefreshCw, ShieldCheck } from "lucide-react";
import { message, type Plugin } from "./plugin";
import { decisions, isNavPausedState, modes, navStateLabel, normalizeNavState } from "./model";

interface ToggleProps {
  active: boolean;
  label: string;
  title?: string;
  disabled?: boolean;
  onToggle?: () => void;
}

const dragThreshold = 4;

export function Toggle({ active, label, onToggle, ...props }: ToggleProps) {
  const drag = useRef<{ id: number; start: number; travel: number; initial: boolean }>();
  const handled = useRef<number>();
  const [offset, setOffset] = useState<number>();

  return (
    <button
      {...props}
      type="button"
      role="switch"
      className="ac-toggle"
      aria-checked={active}
      aria-label={label}
      data-dragging={offset === undefined ? undefined : true}
      style={offset === undefined ? undefined : { "--thumb-offset": offset + "px" }}
      onPointerDown={(e) => {
        if (props.disabled || !e.isPrimary || e.button !== 0) return;
        handled.current = undefined;
        // 只有游戏主题提供滑动行程，常规开关沿用浏览器的点击行为。
        const travel = parseFloat(getComputedStyle(e.currentTarget).getPropertyValue("--switch-travel"));
        if (!travel) return;
        drag.current = { id: e.pointerId, start: e.clientX, travel, initial: active };
        e.currentTarget.setPointerCapture(e.pointerId);
      }}
      onPointerMove={(e) => {
        const d = drag.current;
        if (!d || d.id !== e.pointerId) return;
        const dx = Math.round(e.clientX - d.start);
        if (offset === undefined && Math.abs(dx) < dragThreshold) return;
        setOffset(Math.max(0, Math.min(d.travel, (d.initial ? d.travel : 0) + dx)));
      }}
      onPointerUp={(e) => {
        const d = drag.current;
        if (!d || d.id !== e.pointerId) return;
        const dx = e.clientX - d.start;
        const moved = offset !== undefined || Math.abs(dx) >= dragThreshold;
        if (!moved && e.pointerType !== "touch") return;
        // 只在松手时提交。触屏滑动后可能不派发 click，也可能紧接着派发一次。
        handled.current = e.pointerId;
        const end = (d.initial ? d.travel : 0) + dx;
        const next = moved ? end >= d.travel / 2 : !d.initial;
        if (!props.disabled && next !== active) onToggle?.();
      }}
      onLostPointerCapture={() => {
        drag.current = undefined;
        setOffset(undefined);
      }}
      onClick={(e) => {
        const pointer = e.nativeEvent;
        if (pointer instanceof PointerEvent && pointer.pointerId === handled.current) return;
        onToggle?.();
      }}
    >
      <i />
    </button>
  );
}

export function Switches({ plugin }: { plugin: Plugin }) {
  const { status, controls, navControls, online } = plugin;
  const sl = status?.abyssSl;
  const nav = status?.abyssNav;
  const navState = normalizeNavState(nav?.state);
  const navInfo = !online
    ? "未连接"
    : !nav
      ? "待接入"
      : nav.enabled || isNavPausedState(navState) || (navState && navState !== "idle")
        ? navStateLabel(nav.state)
        : "已关闭";
  const rows = [
    {
      name: "自动 SL",
      Icon: RefreshCw,
      on: sl?.enabled,
      info: sl?.enabled ? "已开启" : "已关闭",
      pending: controls.isPending,
      change: () => controls.mutate({ enabled: !sl?.enabled }),
    },
    {
      name: "自动寻路",
      Icon: Navigation2,
      on: !!nav?.enabled,
      info: navInfo,
      pending: navControls.isPending,
      change: nav ? () => navControls.mutate({ enabled: !nav.enabled }) : undefined,
    },
    {
      name: "战败保护",
      Icon: ShieldCheck,
      on: sl?.defeatProtectionEnabled,
      info: "含超时",
      pending: controls.isPending,
      change: () => controls.mutate({ defeatProtectionEnabled: !sl?.defeatProtectionEnabled }),
    },
  ];
  return (
    <div className="ac-sheet ac-switches">
      {rows.map(({ name, Icon, on, info, pending, change }) => (
        <div key={name} className={"ac-line" + (on ? " ac-live" : "")}>
          <span className="ac-ficon">
            <Icon size={20} />
          </span>
          <div>
            <strong>{name}</strong>
            <small>{!online && change ? "未连接" : info}</small>
          </div>
          <span className="ac-space" />
          <Toggle
            active={!!on}
            label={name}
            disabled={!online || !change || pending}
            onToggle={change}
          />
        </div>
      ))}
    </div>
  );
}

export function NavConfigBar({ plugin }: { plugin: Plugin }) {
  const { online, status, navControls } = plugin;
  const nav = status?.abyssNav;
  const [floorDraft, setFloorDraft] = useState(nav ? String(nav.tripleTicketStartFloor) : "90");

  useEffect(() => {
    if (nav) setFloorDraft(String(nav.tripleTicketStartFloor));
  }, [nav?.tripleTicketStartFloor]);

  if (!online || !nav) return null;

  const commitFloor = (raw: string) => {
    const parsed = Number.parseInt(raw, 10);
    if (!Number.isInteger(parsed) || parsed < 1 || parsed > 500) {
      setFloorDraft(String(nav.tripleTicketStartFloor));
      return;
    }
    if (parsed !== nav.tripleTicketStartFloor) {
      navControls.mutate({ tripleTicketStartFloor: parsed });
    }
  };

  return (
    <div className="ac-sheet ac-navconfig" aria-label="寻路参数">
      <div className="ac-line ac-navconfig-row">
        <label className="ac-navconfig-label" htmlFor="ac-triple-floor">
          三倍票起始层
        </label>
        <div className="ac-quick-group" role="group" aria-label="快捷起始层">
          {[90, 100].map((floor) => (
            <button
              key={floor}
              type="button"
              className="ac-outline ac-quick-btn"
              aria-pressed={nav.tripleTicketStartFloor === floor}
              disabled={navControls.isPending}
              onClick={() => navControls.mutate({ tripleTicketStartFloor: floor })}
            >
              {floor}
            </button>
          ))}
        </div>
        <input
          id="ac-triple-floor"
          type="number"
          className="ac-num ac-triple-input"
          min={1}
          max={500}
          value={floorDraft}
          disabled={navControls.isPending}
          onChange={(e) => setFloorDraft(e.target.value)}
          onBlur={() => commitFloor(floorDraft)}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              commitFloor(floorDraft);
              e.currentTarget.blur();
            }
          }}
        />
      </div>
      <div className="ac-line ac-navconfig-row">
        <button
          type="button"
          className="ac-outline ac-smart-btn"
          aria-pressed={nav.enableSmartTripleTicket}
          disabled={navControls.isPending}
          onClick={() => navControls.mutate({ enableSmartTripleTicket: !nav.enableSmartTripleTicket })}
        >
          智能三倍票：{nav.enableSmartTripleTicket ? "开" : "关"}
        </button>
        <span className="ac-space" />
        <small>
          {nav.floorLevel != null ? `${nav.floorLevel} 层 · ` : ""}
          {nav.effectiveMultiplier}x
        </small>
      </div>
    </div>
  );
}

export function Context({ plugin }: { plugin: Plugin }) {
  const { online, status } = plugin;
  const sl = status?.abyssSl;
  const nav = status?.abyssNav;
  const navState = normalizeNavState(nav?.state);
  const last = sl?.lastEvaluation;
  if (!online) return <small>等待游戏连接</small>;
  if (sl?.isNetherBattleActive && sl.activeMode)
    return (
      <div className="ac-line ac-preview">
        <i />
        <b>{modes[sl.activeMode]} · 战斗中</b>
      </div>
    );
  if (nav && navState === "running")
    return (
      <div className="ac-line ac-preview">
        <i />
        <b>
          {nav.activeMode ? modes[nav.activeMode] + " · " : ""}
          {nav.floorLevel != null ? nav.floorLevel + " 层 · " : ""}
          寻路中
        </b>
      </div>
    );
  if (nav && navState === "yieldingtosl")
    return (
      <div className="ac-line ac-preview">
        <i />
        <b>等待自动 SL</b>
      </div>
    );
  if (last?.mode)
    return (
      <div className="ac-line ac-preview" title={last.reason}>
        上次判定 · {modes[last.mode]} {last.floorLevel != null ? last.floorLevel + " 层" : ""} ·{" "}
        {decisions[last.decision]}
      </div>
    );
  if (nav?.floorLevel != null)
    return (
      <small>
        {nav.activeMode ? modes[nav.activeMode] + " · " : ""}
        {nav.floorLevel} 层 · {navStateLabel(nav.state)}
      </small>
    );
  return <small>等待深渊战斗</small>;
}

export function RunNotice({ plugin }: { plugin: Plugin }) {
  const { online, status, controls, navControls } = plugin;
  const sl = status?.abyssSl;
  const nav = status?.abyssNav;
  if (controls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(controls.error)}
        <button onClick={() => controls.reset()}>关闭</button>
      </div>
    );
  if (navControls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(navControls.error)}
        <button onClick={() => navControls.reset()}>关闭</button>
      </div>
    );
  if (!online || !sl) return null;
  if (sl.state !== "Idle" && sl.state !== "idle")
    return (
      <div role="status" className="ac-alert">
        {sl.statusMessage}
        <button disabled={controls.isPending} onClick={() => controls.mutate("abort")}>
          中止本次返图
        </button>
      </div>
    );
  if (nav) {
    const navState = normalizeNavState(nav.state);
    if (isNavPausedState(navState))
      return (
        <div role="alert" className="ac-alert ac-alert-warn">
          自动寻路已暂停（{navStateLabel(nav.state)}）
          {nav.statusMessage ? "：" + nav.statusMessage : ""}
          {" · 可开关「自动寻路」重新启动"}
          {nav.enabled ? (
            <button disabled={navControls.isPending} onClick={() => navControls.mutate("pause")}>
              暂停开关
            </button>
          ) : (
            <button
              disabled={navControls.isPending}
              onClick={() => navControls.mutate({ enabled: true })}
            >
              重新开启
            </button>
          )}
        </div>
      );
    if (navState === "yieldingtosl")
      return (
        <div role="status" className="ac-alert">
          {nav.statusMessage || "自动寻路已让位给自动 SL"}
          <button disabled={navControls.isPending} onClick={() => navControls.mutate("pause")}>
            暂停寻路
          </button>
        </div>
      );
    if (navState === "running")
      return (
        <div role="status" className="ac-alert ac-alert-info">
          {nav.floorLevel != null ? nav.floorLevel + " 层 · " : ""}
          {nav.statusMessage || "自动寻路运行中"}
          <button disabled={navControls.isPending} onClick={() => navControls.mutate("pause")}>
            暂停寻路
          </button>
        </div>
      );
  }
  if (sl.enabled && !status.loot.captureEnabled)
    return (
      <div role="alert" className="ac-alert">
        掉落捕获已关闭，自动 SL 无法获取掉落。
      </div>
    );
  return null;
}
