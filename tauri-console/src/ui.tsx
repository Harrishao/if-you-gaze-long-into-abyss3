import { type ButtonHTMLAttributes } from "react";
import { Navigation2, RefreshCw, ShieldCheck } from "lucide-react";
import { message, type Plugin } from "./plugin";
import { decisions, modes } from "./model";

export function Toggle({
  active,
  label,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { active: boolean; label: string }) {
  return (
    <button
      {...props}
      type="button"
      role="switch"
      className="ac-toggle"
      aria-checked={active}
      aria-label={label}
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
            onClick={change}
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
