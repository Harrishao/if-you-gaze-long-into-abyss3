import { useEffect, useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { currentMonitor } from "@tauri-apps/api/window";
import {
  ArrowDownLeft,
  ArrowDownRight,
  ArrowUpLeft,
  ArrowUpRight,
  Gamepad2,
  Monitor,
  Moon,
  RotateCcw,
  Settings,
  Sun,
} from "lucide-react";
import {
  detectActiveWidthPreset,
  formatWidthPercent,
  sizeWindowByRatio,
  snapWindowToCorner,
  WIDTH_PRESETS,
  type ScreenCorner,
} from "./windowLayout";

const optionIcon = Object.values(
  import.meta.glob<string>(
    "../../../if-you-gaze-long-into-abyss2/tools/all_sprites_dump/CommonUI_hd/Common_Icon_Option.png",
    { eager: true, import: "default" },
  ),
)[0];

const cornerItems: ReadonlyArray<{ corner: ScreenCorner; label: string; ariaLabel: string; Icon: typeof ArrowUpLeft }> = [
  { corner: "top-left", label: "左上", ariaLabel: "对齐屏幕左上角", Icon: ArrowUpLeft },
  { corner: "top-right", label: "右上", ariaLabel: "对齐屏幕右上角", Icon: ArrowUpRight },
  { corner: "bottom-left", label: "左下", ariaLabel: "对齐屏幕左下角", Icon: ArrowDownLeft },
  { corner: "bottom-right", label: "右下", ariaLabel: "对齐屏幕右下角", Icon: ArrowDownRight },
];

const choices = { game: "游戏 UI", light: "亮色", dark: "暗色", system: "跟随系统" };
const icons = { game: Gamepad2, dark: Moon, light: Sun, system: Monitor };
type Theme = keyof typeof choices;
const defaults = {
  game: { blur: 0, opacity: 80, mapBlur: 60, mapOpacity: 10 },
  light: { blur: 80, opacity: 60, mapBlur: 50, mapOpacity: 0 },
  dark: { blur: 80, opacity: 60, mapBlur: 50, mapOpacity: 0 },
};
type Glass = typeof defaults.game;

function read(mode: keyof typeof defaults): Glass {
  const result = { ...defaults[mode] };
  try {
    const stored = JSON.parse(localStorage.getItem("glass." + mode) ?? "{}");
    for (const key of Object.keys(result) as (keyof Glass)[]) {
      if (mode === "game" && (key === "blur" || key === "opacity")) continue;
      const value = stored?.[key];
      if (Number.isInteger(value) && value >= 0 && value <= 100) result[key] = value;
    }
  } catch {
    /* Ignore malformed saved preferences. */
  }
  return result;
}

export function useAppearance() {
  const [theme, setTheme] = useState<Theme>(() => {
    const saved = localStorage.getItem("theme");
    return saved && Object.hasOwn(choices, saved) ? (saved as Theme) : "system";
  });
  const [dark, setDark] = useState(() => matchMedia("(prefers-color-scheme: dark)").matches);
  useEffect(() => {
    const mq = matchMedia("(prefers-color-scheme: dark)");
    const sync = () => setDark(mq.matches);
    mq.addEventListener("change", sync);
    return () => mq.removeEventListener("change", sync);
  }, []);
  const mode = theme === "system" ? (dark ? "dark" : "light") : theme;
  const [all, setAll] = useState(() => ({ game: read("game"), light: read("light"), dark: read("dark") }));
  const glass = all[mode];
  useEffect(() => {
    localStorage.setItem("theme", theme);
    localStorage.setItem("glass." + mode, JSON.stringify(glass));
  }, [theme, mode, glass]);
  useDesktopBlur(glass.blur, glass.mapBlur);
  return {
    theme,
    mode,
    setTheme,
    glass,
    update: (patch: Partial<Glass>) => setAll((prev) => ({ ...prev, [mode]: { ...prev[mode], ...patch } })),
    reset: () => setAll((prev) => ({ ...prev, [mode]: defaults[mode] })),
    style: {
      "--opacity": glass.opacity + "%",
      "--blur": glass.blur * 0.24 + "px",
      "--map-opacity": glass.mapOpacity + "%",
      "--map-blur": glass.mapBlur * 0.24 + "px",
    },
  };
}

function useDesktopBlur(blur: number, mapBlur: number) {
  useEffect(() => {
    if (!isTauri()) return;
    const map = document.querySelector(".ac-chart")!;
    const main = document.querySelector(".ac-main")!;
    let frame = 0;
    const sync = () => {
      frame = 0;
      const a = map.getBoundingClientRect(),
        b = main.getBoundingClientRect();
      const bounds = [
        Math.max(a.left, b.left),
        Math.max(a.top, b.top),
        Math.min(a.right, b.right),
        Math.min(a.bottom, b.bottom),
      ].map((x) => Math.round(x * window.devicePixelRatio));
      void invoke("set_glass", { blur, mapBlur, bounds }).catch(console.error);
    };
    const queue = () => {
      if (!frame) frame = requestAnimationFrame(sync);
    };
    const observer = new ResizeObserver(queue);
    observer.observe(map);
    observer.observe(main);
    observer.observe(main.querySelector(".ac-heading")!);
    main.addEventListener("scroll", queue);
    window.addEventListener("resize", queue);
    queue();
    return () => {
      observer.disconnect();
      cancelAnimationFrame(frame);
      main.removeEventListener("scroll", queue);
      window.removeEventListener("resize", queue);
    };
  }, [blur, mapBlur]);
}

export type Appearance = ReturnType<typeof useAppearance>;

function useScreenWidthRatio(active: boolean) {
  const [screenWidth, setScreenWidth] = useState(() => (window.screen?.width > 0 ? window.screen.width : 1920));
  const [winWidth, setWinWidth] = useState(() => window.innerWidth);
  useEffect(() => {
    const sync = () => {
      setWinWidth(window.innerWidth);
      if (isTauri()) {
        void currentMonitor()
          .then((monitor) => {
            if (monitor && monitor.scaleFactor > 0) {
              setScreenWidth(monitor.size.width / monitor.scaleFactor);
            }
          })
          .catch(() => undefined);
      } else if (window.screen?.width > 0) {
        setScreenWidth(window.screen.width);
      }
    };
    sync();
    window.addEventListener("resize", sync);
    return () => window.removeEventListener("resize", sync);
  }, [active]);
  const ratio = screenWidth > 0 ? winWidth / screenWidth : 0;
  return {
    ratio,
    percent: formatWidthPercent(winWidth, screenWidth),
    activePreset: detectActiveWidthPreset(ratio),
  };
}

export function SettingsPanel({ theme, setTheme, glass, update, reset }: Appearance) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const desktop = isTauri();
  const { percent, activePreset } = useScreenWidthRatio(open);
  useEffect(() => {
    if (!open) return;
    const outside = (e: Event) => {
      if (!root.current?.contains(e.target as Node)) setOpen(false);
    };
    const escape = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        setOpen(false);
        trigger.current?.focus();
      }
    };
    document.addEventListener("pointerdown", outside);
    document.addEventListener("focusin", outside);
    document.addEventListener("keydown", escape);
    return () => {
      document.removeEventListener("pointerdown", outside);
      document.removeEventListener("focusin", outside);
      document.removeEventListener("keydown", escape);
    };
  }, [open]);
  const slider = (key: keyof Glass, name: string) => (
    <label>
      {name}
      <input
        type="range"
        aria-label={name}
        min={0}
        max={100}
        value={glass[key]}
        onChange={(e) => update({ [key]: e.target.valueAsNumber })}
      />
      <output>{glass[key]}%</output>
    </label>
  );
  return (
    <div ref={root} className="ac-appearance">
      <button
        ref={trigger}
        className="ac-settings-btn"
        aria-label="设置"
        title="设置"
        aria-haspopup="dialog"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
      >
        {optionIcon ? (
          <img className="ac-settings-icon" src={optionIcon} width={18} height={18} alt="" draggable={false} />
        ) : (
          <Settings size={17} />
        )}
      </button>
      {open && (
        <div role="dialog" aria-label="设置" className="ac-theme-panel ac-settings-panel">
          <div className="ac-line">
            <h3>设置</h3>
            <span className="ac-space" />
            <button onClick={reset}>
              <RotateCcw size={13} />
              恢复默认
            </button>
          </div>
          <div className="ac-settings-section">
            <div className="ac-line">
              <h4>外观</h4>
              <span className="ac-space" />
              <small>{choices[theme]}</small>
            </div>
            <div className="ac-themes">
              {(Object.keys(choices) as Theme[]).map((key) => {
                const Symbol = icons[key];
                return (
                  <button key={key} aria-pressed={theme === key} onClick={() => setTheme(key)}>
                    <Symbol size={18} />
                    {choices[key]}
                  </button>
                );
              })}
            </div>
            {theme !== "game" && (
              <div className="ac-sliders">
                {slider("blur", "窗口模糊")}
                {slider("opacity", "窗口不透明度")}
              </div>
            )}
            <div className="ac-sliders">
              {slider("mapBlur", "地图模糊")}
              {slider("mapOpacity", "地图不透明度")}
            </div>
          </div>
          <div className="ac-settings-section">
            <div className="ac-line">
              <h4>窗口宽度</h4>
              <span className="ac-space" />
              <small>当前 {percent}%</small>
            </div>
            <div className="ac-width-presets" role="group" aria-label="窗口宽度比例">
              {WIDTH_PRESETS.map((preset) => (
                <button
                  key={preset.key}
                  aria-pressed={activePreset === preset.key}
                  disabled={!desktop}
                  title={desktop ? preset.desc : "仅桌面窗口模式可用"}
                  onClick={() => void sizeWindowByRatio(preset.ratio)}
                >
                  {preset.label}
                </button>
              ))}
            </div>
          </div>
          <div className="ac-settings-section">
            <div className="ac-line">
              <h4>窗口定位</h4>
              <span className="ac-space" />
              <small>对齐屏幕四角</small>
            </div>
            <div className="ac-corner-grid" role="group" aria-label="屏幕四角定位">
              {cornerItems.map(({ corner, label, ariaLabel, Icon }) => (
                <button
                  key={corner}
                  aria-label={ariaLabel}
                  disabled={!desktop}
                  title={desktop ? ariaLabel : "仅桌面窗口模式可用"}
                  onClick={() => void snapWindowToCorner(corner)}
                >
                  <Icon size={15} />
                  {label}
                </button>
              ))}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
