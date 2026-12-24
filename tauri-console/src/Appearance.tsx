import { useEffect, useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { ChevronDown, Gamepad2, Monitor, Moon, RotateCcw, Sun } from "lucide-react";

const choices = { game: "游戏 UI", light: "亮色", dark: "暗色", system: "跟随系统" };
const icons = { game: Gamepad2, dark: Moon, light: Sun, system: Monitor };
type Theme = keyof typeof choices;
const defaults = {
  game: { blur: 0, opacity: 80, mapBlur: 80, mapOpacity: 36 },
  light: { blur: 90, opacity: 76, mapBlur: 70, mapOpacity: 42 },
  dark: { blur: 90, opacity: 82, mapBlur: 70, mapOpacity: 42 },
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
    return saved && Object.hasOwn(choices, saved) ? (saved as Theme) : "game";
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
    observer.observe(document.querySelector(".ac-heading")!);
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
export function ThemePanel({ theme, setTheme, glass, update, reset }: Appearance) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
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
  const Icon = icons[theme];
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
        aria-label="窗口主题"
        aria-haspopup="dialog"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
      >
        <Icon size={16} />
        {choices[theme]}
        <ChevronDown size={13} />
      </button>
      {open && (
        <div role="dialog" aria-label="外观" className="ac-theme-panel">
          <div className="ac-line">
            <h3>外观</h3>
            <span className="ac-space" />
            <button onClick={reset}>
              <RotateCcw size={13} />
              恢复默认
            </button>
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
      )}
    </div>
  );
}
