import { isTauri } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { Minus, Square, X } from "lucide-react";
import { SettingsPanel, type Appearance } from "./Appearance";
import type { Plugin } from "./plugin";

const emblemIcon = Object.values(
  import.meta.glob<string>(
    "../../../if-you-gaze-long-into-abyss2/tools/all_sprites_dump/CommonUI_hd/Icon_Emblem_Luxnova_L.png",
    { eager: true, import: "default" },
  ),
)[0];

const win = isTauri() ? getCurrentWindow() : null;

export function WindowBar({ plugin, appearance }: { plugin: Plugin; appearance: Appearance }) {
  return (
    <header className="ac-line ac-title" data-tauri-drag-region>
      <img
        className="ac-brand-logo"
        src={emblemIcon ?? "/logo.svg"}
        width={24}
        height={24}
        alt=""
        draggable={false}
      />
      <strong className="ac-brand" data-tauri-drag-region>
        当你凝视深渊时…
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
