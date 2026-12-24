import { useEffect, useState } from "react";
import { isTauri } from "@tauri-apps/api/core";
import { currentMonitor, getCurrentWindow, PhysicalPosition, PhysicalSize } from "@tauri-apps/api/window";
import { Columns2, Minus, Square, X } from "lucide-react";
import { ThemePanel, type Appearance } from "./Appearance";
import type { Plugin } from "./plugin";

const win = isTauri() ? getCurrentWindow() : null;

async function sizeWindow(width: number) {
  if (!win) return;
  const monitor = await currentMonitor();
  if (!monitor) return;
  if (await win.isMaximized()) await win.unmaximize();
  const { position, size } = monitor.workArea;
  const old = await win.outerPosition();
  const before = await win.outerSize();
  const target = Math.min(size.width, Math.round(width * monitor.scaleFactor));
  const end = position.x + size.width;
  const x = old.x - position.x > end - old.x - before.width ? old.x + before.width - target : old.x;
  await win.setSize(new PhysicalSize(target, Math.min(size.height, before.height)));
  await win.setPosition(
    new PhysicalPosition(
      Math.max(position.x, Math.min(x, end - target)),
      Math.max(position.y, Math.min(old.y, position.y + size.height - before.height)),
    ),
  );
}
export function WindowBar({ plugin, appearance }: { plugin: Plugin; appearance: Appearance }) {
  const [width, setWidth] = useState(window.innerWidth);
  useEffect(() => {
    const resized = () => setWidth(window.innerWidth);
    window.addEventListener("resize", resized);
    return () => window.removeEventListener("resize", resized);
  }, []);
  const target = width >= 820 ? 630 : 960;
  return (
    <header className="ac-line ac-title" data-tauri-drag-region>
      <img src="/logo.svg" width={23} alt="" draggable={false} />
      <strong className="ac-brand" data-tauri-drag-region>
        IYGLIA <b>3</b>
      </strong>
      <button
        className="ac-connection"
        onClick={() => void plugin.connection.refetch()}
        title={plugin.online ? "已连接 127.0.0.1:" + plugin.port : "启动游戏后自动连接，点击重试"}
      >
        <i data-online={plugin.online} />
        {plugin.online ? "已连接" : plugin.connection.isPending ? "连接中" : "未连接"}
      </button>
      <div className="ac-space" data-tauri-drag-region />
      {win && (
        <button className="ac-width" onClick={() => void sizeWindow(target)}>
          <Columns2 size={15} />
          切至 {target} px
        </button>
      )}
      <ThemePanel {...appearance} />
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
