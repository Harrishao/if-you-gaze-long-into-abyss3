import { useRef, useState } from "react";
import { Navigation2, RefreshCw, Repeat2, ShieldCheck } from "lucide-react";
import { message, type Plugin } from "./plugin";
import {
  decisions,
  generalSlStateLabel,
  isNavPausedState,
  modes,
  navStateLabel,
  normalizeNavState,
} from "./model";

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

export function Switches({ plugin, home = false }: { plugin: Plugin; home?: boolean }) {
  const { status, controls, generalSlControls, navControls, online } = plugin;
  const sl = status?.abyssSl;
  const gsl = status?.generalSl;
  const gslState = normalizeNavState(gsl?.state);
  const gslInfo = !online
    ? "未连接"
    : !gsl
      ? "待接入"
      : gslState && gslState !== "idle"
        ? generalSlStateLabel(gsl.state)
        : gsl.enabled
          ? gsl.hasCondition
            ? "已开启"
            : "未设条件"
          : "已关闭";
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
      name: home ? "深渊 SL" : "自动 SL",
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
      pending: navControls.isPending || (plugin.clearing.busy && !nav?.enabled),
      change: nav ? () => navControls.mutate({ enabled: !nav.enabled }) : undefined,
    },
    home ? {
      name: "通用 SL",
      Icon: Repeat2,
      on: !!gsl?.enabled,
      info: gslInfo,
      pending: generalSlControls.isPending,
      change: gsl ? () => generalSlControls.mutate({ enabled: !gsl.enabled }) : undefined,
    } : {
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

  if (!online || !nav) return null;

  return (
    <div className="ac-sheet ac-navconfig" aria-label="寻路参数">
      <div className="ac-line ac-navconfig-row">
        <strong className="ac-navconfig-title">智能三倍票</strong>
        <span className="ac-space" />
        <Toggle
          active={nav.enableSmartTripleTicket}
          label="智能三倍票"
          disabled={navControls.isPending}
          onToggle={() =>
            navControls.mutate({ enableSmartTripleTicket: !nav.enableSmartTripleTicket })
          }
        />
      </div>
      <div className="ac-line ac-navconfig-row">
        <span className="ac-navconfig-label">第一深渊起点</span>
        <span className="ac-space" />
        <div className="ac-quick-group" role="group" aria-label="第一深渊起点">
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
      </div>
    </div>
  );
}

export function Context({ plugin }: { plugin: Plugin }) {
  const { online, status } = plugin;
  const sl = status?.abyssSl;
  const nav = status?.abyssNav;
  const navState = normalizeNavState(nav?.state);
  const codeTxState = normalizeNavState(nav?.codeTransactionState);
  const codeTxActive = !!codeTxState && codeTxState !== "idle" && codeTxState !== "paused";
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
      <div className="ac-line ac-preview" title={codeTxActive ? nav.codeTransactionState : undefined}>
        <i />
        <b>
          {nav.activeMode ? modes[nav.activeMode] + " · " : ""}
          {nav.floorLevel != null ? nav.floorLevel + " 层 · " : ""}
          {codeTxActive ? "抓码中" : "寻路中"}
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
  if (nav && codeTxActive)
    return (
      <div className="ac-line ac-preview" title={nav.codeTransactionState}>
        <i />
        <b>
          {nav.activeMode ? modes[nav.activeMode] + " · " : ""}
          {nav.floorLevel != null ? nav.floorLevel + " 层 · " : ""}
          抓码中
        </b>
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
  const { online, status, controls, generalSlControls, navControls, resumeCodePicker } = plugin;
  const sl = status?.abyssSl;
  const gsl = status?.generalSl;
  const nav = status?.abyssNav;
  if (controls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(controls.error)}
        <button onClick={() => controls.reset()}>关闭</button>
      </div>
    );
  if (generalSlControls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(generalSlControls.error)}
        <button onClick={() => generalSlControls.reset()}>关闭</button>
      </div>
    );
  if (navControls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(navControls.error)}
        <button onClick={() => navControls.reset()}>关闭</button>
      </div>
    );
  if (resumeCodePicker.error)
    return (
      <div role="alert" className="ac-alert">
        {message(resumeCodePicker.error)}
        <button onClick={() => resumeCodePicker.reset()}>关闭</button>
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
  if (gsl && gsl.state && gsl.state.toLowerCase() !== "idle")
    return (
      <div role="status" className="ac-alert">
        {gsl.statusMessage}
        <button disabled={generalSlControls.isPending} onClick={() => generalSlControls.mutate("abort")}>
          中止本次重试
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
          <span
            style={{
              marginLeft: "auto",
              display: "inline-flex",
              alignItems: "center",
              gap: 6,
              flexShrink: 0,
            }}
          >
            {navState === "pausedneedcodepicker" && (
              <button
                style={{ marginLeft: 0 }}
                disabled={resumeCodePicker.isPending}
                onClick={() => resumeCodePicker.mutate()}
              >
                恢复抓码
              </button>
            )}
            {nav.enabled ? (
              <button
                style={{ marginLeft: 0 }}
                disabled={navControls.isPending}
                onClick={() => navControls.mutate("pause")}
              >
                暂停开关
              </button>
            ) : (
              <button
                style={{ marginLeft: 0 }}
                disabled={navControls.isPending}
                onClick={() => navControls.mutate({ enabled: true })}
              >
                重新开启
              </button>
            )}
          </span>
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
    if ((sl.enabled || !!gsl?.enabled) && !status.loot.captureEnabled)
      return (
        <div role="alert" className="ac-alert">
          掉落捕获已关闭，自动 SL 无法获取掉落。
        </div>
      );
    return null;
  }
  if ((sl.enabled || !!gsl?.enabled) && !status.loot.captureEnabled)
    return (
      <div role="alert" className="ac-alert">
        掉落捕获已关闭，自动 SL 无法获取掉落。
      </div>
    );
  return null;
}
