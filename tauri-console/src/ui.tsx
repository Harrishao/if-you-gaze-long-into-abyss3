import { useRef, useState } from "react";
import { Navigation2, RefreshCw, ShieldCheck } from "lucide-react";
import { message, type Plugin } from "./plugin";
import { decisions, modes } from "./model";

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
  const { status, controls, online } = plugin;
  const sl = status?.abyssSl;
  const rows = [
    {
      name: "自动 SL",
      Icon: RefreshCw,
      on: sl?.enabled,
      info: sl?.enabled ? "已开启" : "已关闭",
      change: () => controls.mutate({ enabled: !sl?.enabled }),
    },
    { name: "自动寻路", Icon: Navigation2, on: false, info: "待接入" },
    {
      name: "战败保护",
      Icon: ShieldCheck,
      on: sl?.defeatProtectionEnabled,
      info: "含超时",
      change: () => controls.mutate({ defeatProtectionEnabled: !sl?.defeatProtectionEnabled }),
    },
  ];
  return (
    <div className="ac-sheet ac-switches">
      {rows.map(({ name, Icon, on, info, change }) => (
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
            disabled={!online || !change || controls.isPending}
            onToggle={change}
          />
        </div>
      ))}
    </div>
  );
}

export function Context({ plugin }: { plugin: Plugin }) {
  const { online, status } = plugin;
  const sl = status?.abyssSl;
  const last = sl?.lastEvaluation;
  if (!online) return <small>等待游戏连接</small>;
  if (sl?.isNetherBattleActive && sl.activeMode)
    return (
      <div className="ac-line ac-preview">
        <i />
        <b>{modes[sl.activeMode]} · 战斗中</b>
      </div>
    );
  return last?.mode ? (
    <div className="ac-line ac-preview" title={last.reason}>
      上次判定 · {modes[last.mode]} {last.floorLevel != null ? last.floorLevel + " 层" : ""} ·{" "}
      {decisions[last.decision]}
    </div>
  ) : (
    <small>等待深渊战斗</small>
  );
}

export function RunNotice({ plugin }: { plugin: Plugin }) {
  const { online, status, controls } = plugin;
  const sl = status?.abyssSl;
  if (controls.error)
    return (
      <div role="alert" className="ac-alert">
        {message(controls.error)}
        <button onClick={() => controls.reset()}>关闭</button>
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
  if (sl.enabled && !status.loot.captureEnabled)
    return (
      <div role="alert" className="ac-alert">
        掉落捕获已关闭，自动 SL 无法获取掉落。
      </div>
    );
  return null;
}
