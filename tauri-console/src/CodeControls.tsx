import { useEffect, useRef, type ReactNode } from "react";
import { RefreshCw } from "lucide-react";
import { modes, type Mode } from "./model";
import type { Plugin } from "./plugin";
import type { readCodeParty } from "./codePresets";
import bottle5 from "./assets/icons/Icon_SS_510904005.png?inline";
import bottle6 from "./assets/icons/Icon_SS_510904006.png?inline";
import bottle7 from "./assets/icons/Icon_SS_510904007.png?inline";
import bottle8 from "./assets/icons/Icon_SS_510904008.png?inline";

export function Dialog({
  title,
  close,
  children,
  list,
}: {
  title: string;
  close: () => void;
  children: ReactNode;
  list?: "pin" | "ban";
}) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    dialog.querySelector<HTMLInputElement>("input[type=search]")?.focus();
    return () => dialog.close();
  }, []);
  return (
    <dialog ref={ref} aria-label={title} data-list={list} onCancel={close}>
      {children}
    </dialog>
  );
}

const bottleIcons = [bottle5, bottle6, bottle7, bottle8];

export function CodeBottle({ category, omitted }: { category: number; omitted?: boolean }) {
  const src = bottleIcons[category - 1];
  const className = omitted ? "bottle omitted" : "bottle";
  return src ? (
    <img className={className} data-color={category} src={src} alt="" draggable={false} />
  ) : (
    <span className={className} data-color={category} aria-hidden="true">{"红黄蓝紫"[category - 1]}</span>
  );
}

const styles = { passion: "情热", impact: "冲击", unknown: "未知" };

export function PartyBar({
  plugin,
  mode,
  slots,
}: {
  plugin: Plugin;
  mode: Mode;
  slots: ReturnType<typeof readCodeParty>["slots"];
}) {
  const map = plugin.navMap.data;
  const wait = !plugin.online
    ? "未连接游戏"
    : plugin.navMap.isError
      ? "读取编队失败"
      : !map?.available
        ? "未进入深渊"
        : map.mode !== mode
          ? "未在" + modes[mode]
          : "等待编队";
  return (
    <section className="party" aria-label="当前编队" data-empty={!slots.length}>
      <div className="row">
        <h2>当前编队</h2>
        <span className="size" role="status">
          {slots.length ? (
            <>
              主战 <b>{slots.length}</b> 人
            </>
          ) : (
            wait
          )}
        </span>
        <button
          id="refresh"
          className="space icon-btn"
          aria-label="刷新编队"
          title="刷新主战编队"
          disabled={!plugin.online}
          onClick={() => void plugin.navMap.refetch()}
        >
          <RefreshCw className="ico" />
        </button>
      </div>
      {!!slots.length && (
        <ol className="members" aria-label="按队伍位置排列的主战成员">
          {slots.map(({ index, position, style }) => (
            <li
              key={index}
              className="member"
              title={
                "第 " +
                (index + 1) +
                " 位 · " +
                (position === "front" ? "前排 F" : "后排 B") +
                " / " +
                styles[style]
              }
            >
              [
              <b className={position === "front" ? "front" : "backline"}>
                {position === "front" ? "前排" : "后排"}
              </b>
              <span className="divider">/</span>
              <b className={style}>{styles[style]}</b>]
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}
