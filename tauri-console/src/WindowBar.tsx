import { useEffect, useRef } from "react";
import { isTauri } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { Minus, Square, X } from "lucide-react";
import { SettingsPanel, type Appearance } from "./Appearance";
import type { Plugin } from "./plugin";

import audio074Achievement from "./assets/media/074-Achievement.mp3";
import audio074Battle from "./assets/media/074-Battle.mp3";
import audio074DockLightDmg from "./assets/media/074-DockLightDmg.mp3";
import audio074FleetOrg from "./assets/media/074-FleetOrg.mp3";
import audio074Return from "./assets/media/074-Return.mp3";
import audio074Sec1 from "./assets/media/074-Sec1.mp3";
import audio074aResupply from "./assets/media/074a-Resupply.mp3";

const win = isTauri() ? getCurrentWindow() : null;

const voices = [
  audio074Achievement,
  audio074Battle,
  audio074DockLightDmg,
  audio074FleetOrg,
  audio074Return,
  audio074Sec1,
  audio074aResupply,
];
const maxClickGapMs = 700;

function WindowTitle() {
  const title = useRef<HTMLElement>(null);
  const press = useRef<PointerEvent>();
  const clicks = useRef({ count: 0, last: 0 });
  const player = useRef<HTMLAudioElement>();

  useEffect(() => {
    const reset = () => {
      press.current = undefined;
      clicks.current.count = 0;
    };
    const interrupt = (e: PointerEvent) => {
      if (e.target !== title.current || e.button !== 0 || !e.isPrimary) reset();
    };
    document.addEventListener("pointerdown", interrupt, true);
    window.addEventListener("blur", reset);
    return () => {
      document.removeEventListener("pointerdown", interrupt, true);
      window.removeEventListener("blur", reset);
    };
  }, []);

  return (
    <strong
      ref={title}
      className="ac-brand"
      onPointerDown={(e) => {
        if (!e.isPrimary || e.button !== 0) return;
        press.current = e.nativeEvent;
        e.currentTarget.setPointerCapture(e.pointerId);
      }}
      onPointerMove={(e) => {
        const start = press.current;
        if (start?.pointerId !== e.pointerId) return;
        if (Math.hypot(e.clientX - start.clientX, e.clientY - start.clientY) < 4) return;
        press.current = undefined;
        clicks.current.count = 0;
        e.currentTarget.releasePointerCapture(e.pointerId);
        void win?.startDragging();
      }}
      onLostPointerCapture={() => {
        if (press.current) clicks.current.count = 0;
        press.current = undefined;
      }}
      onPointerUp={(e) => {
        if (press.current?.pointerId !== e.pointerId || e.button !== 0) return;
        press.current = undefined;
        const streak = clicks.current;
        if (e.timeStamp - streak.last > maxClickGapMs) streak.count = 0;
        streak.last = e.timeStamp;
        if (++streak.count < 7) return;
        streak.count = 0;
        const audio = (player.current ??= new Audio());
        audio.src = voices[Math.floor(Math.random() * voices.length)];
        void audio.play().catch(() => {});
      }}
    >
      当你凝视深渊时…
    </strong>
  );
}

export function WindowBar({ plugin, appearance }: { plugin: Plugin; appearance: Appearance }) {
  return (
    <header className="ac-line ac-title" data-tauri-drag-region>
      <img
        className="ac-brand-logo"
        src="/logo.png"
        width={24}
        height={24}
        alt=""
        draggable={false}
      />
      <WindowTitle />
      <button
        className="ac-connection"
        onClick={() => void plugin.connection.refetch()}
        title={plugin.online ? "已连接 127.0.0.1:" + plugin.port : "启动游戏后自动连接，点击重试"}
      >
        <i data-online={plugin.online} />
        {plugin.online ? "已连接" : plugin.connection.isPending ? "连接中" : "未连接"}
      </button>
      <div className="ac-space" data-tauri-drag-region />
      <SettingsPanel {...appearance} />
      {win && (
        <div className="ac-controls">
          <button aria-label="最小化" onClick={() => void win.minimize()}>
            <Minus size={16} />
          </button>
          <button aria-label="最大化或还原" onClick={() => void win.toggleMaximize()}>
            <Square size={14} />
          </button>
          <button aria-label="关闭" onClick={() => void win.close()}>
            <X size={19} />
          </button>
        </div>
      )}
    </header>
  );
}
