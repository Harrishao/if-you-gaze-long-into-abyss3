import { useEffect, useRef, useState } from "react";
import { BookOpen, ChevronUp, Compass, House, Swords, UserRound } from "lucide-react";
import alicia from "./assets/icons/Title_Illust_SoundOption.png";
import footerHomeNormal from "./assets/icons/Common_Footer_Home_Normal.png";
import footerHomeSelected from "./assets/icons/Common_Footer_Home_Selected.png";
import footerQuestNormal from "./assets/icons/Common_Footer_Quest_Normal.png";
import footerQuestSelected from "./assets/icons/Common_Footer_Quest_Selected.png";
import footerGachaNormal from "./assets/icons/Common_Footer_Gacha_Normal.png";
import footerGachaSelected from "./assets/icons/Common_Footer_Gacha_Selected.png";
import arrowListOpen from "./assets/icons/Common_Arrow_ListOpen.png";
import novelTitleEffect03 from "./assets/icons/Common_Novel_Title_Effect03.png";
import { watchNavigationInset } from "./windowLayout";

const sprites: Record<string, string> = {
  Footer_Home_Normal: footerHomeNormal,
  Footer_Home_Selected: footerHomeSelected,
  Footer_Quest_Normal: footerQuestNormal,
  Footer_Quest_Selected: footerQuestSelected,
  Footer_Gacha_Normal: footerGachaNormal,
  Footer_Gacha_Selected: footerGachaSelected,
  Arrow_ListOpen: arrowListOpen,
  Novel_Title_Effect03: novelTitleEffect03,
};

const destinations = [
  { key: "home", label: "主页", sprite: "Home", fallback: House },
  { key: "abyss", label: "Abyss Copilot", sprite: "Quest", fallback: Swords },
  { key: "general", label: "杂项", sprite: "Gacha", fallback: Compass },
  { key: "alicia", label: "Alicia", sprite: null, fallback: UserRound },
  { key: "logs", label: "日志", sprite: null, fallback: BookOpen },
] as const;
export type Section = (typeof destinations)[number]["key"];

export function useSection() {
  const [section, setSection] = useState<Section>(() => {
    const saved = localStorage.getItem("console.section");
    return destinations.find((d) => d.key === saved)?.key ?? "home";
  });
  useEffect(() => localStorage.setItem("console.section", section), [section]);
  return [section, setSection] as const;
}

function layout() {
  const w = window.innerWidth;
  if (w < 704) return "bottom";
  return w >= Math.max(762, screen.availWidth / 2) ? "row" : "stack";
}

export function Navigation({ section, select }: { section: Section; select: (key: Section) => void }) {
  const [mode, setMode] = useState(layout);
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const handle = useRef<HTMLButtonElement>(null);
  const timer = useRef<number>();
  const floating = mode === "bottom";
  useEffect(() => {
    if (!floating) return;
    return watchNavigationInset((px) => root.current?.style.setProperty("--nav-inset", px === null ? null : px + "px"));
  }, [floating]);
  const cancel = () => window.clearTimeout(timer.current);
  const close = () => {
    cancel();
    setOpen(false);
  };
  function reveal(keyboard: boolean) {
    cancel();
    if (document.querySelector("dialog[open]")) return;
    setOpen(true);
    if (keyboard)
      requestAnimationFrame(() =>
        root.current?.querySelector<HTMLButtonElement>('[aria-current="page"]')?.focus(),
      );
  }
  useEffect(() => {
    const resize = () => {
      setMode(layout());
      close();
    };
    window.addEventListener("resize", resize);
    window.addEventListener("blur", close);
    return () => {
      cancel();
      window.removeEventListener("resize", resize);
      window.removeEventListener("blur", close);
    };
  }, []);
  useEffect(() => {
    if (!open) return;
    const outside = (event: Event) => {
      if (!root.current?.contains(event.target as Node)) close();
    };
    const escape = (event: KeyboardEvent) => {
      if (event.key !== "Escape" || event.isComposing) return;
      event.preventDefault();
      event.stopPropagation();
      if (root.current?.contains(document.activeElement)) handle.current?.focus();
      close();
    };
    document.addEventListener("pointerdown", outside);
    document.addEventListener("focusin", outside);
    window.addEventListener("keydown", escape, true);
    return () => {
      document.removeEventListener("pointerdown", outside);
      document.removeEventListener("focusin", outside);
      window.removeEventListener("keydown", escape, true);
    };
  }, [open]);
  return (
    <div
      ref={root}
      className="iy-navigation"
      data-mode={mode}
      data-open={open}
      onPointerLeave={(e) => {
        if (!floating || e.pointerType === "touch") return;
        cancel();
        if (!root.current?.querySelector("nav :focus-visible")) timer.current = window.setTimeout(close, 260);
      }}
    >
      {floating && (
        <button
          className="iy-handle"
          ref={handle}
          aria-controls="iy-tabs"
          aria-expanded={open}
          aria-label="展开底部导航"
          onPointerEnter={(e) => {
            cancel();
            if (e.pointerType !== "touch" && !e.buttons)
              timer.current = window.setTimeout(() => reveal(false), 140);
          }}
          onClick={(e) => reveal(e.detail === 0)}
        >
          {sprites.Arrow_ListOpen ? (
            <i style={{ maskImage: "url(" + sprites.Arrow_ListOpen + ")" }} />
          ) : (
            <ChevronUp size={15} style={{ position: "relative" }} />
          )}
        </button>
      )}
      <nav id="iy-tabs" aria-label="主导航" onPointerEnter={cancel}>
        {destinations.map(({ key, label, sprite, fallback: Fallback }) => {
          const active = key === section;
          const image = sprite
            ? sprites["Footer_" + sprite + (active ? "_Selected" : "_Normal")]
            : key === "alicia"
              ? alicia
              : undefined;
          return (
            <button
              key={key}
              type="button"
              aria-current={active ? "page" : undefined}
              title={label}
              onClick={(e) => {
                if (floating && e.detail === 0) handle.current?.focus();
                close();
                select(key);
              }}
            >
              <span className={"iy-glyph iy-" + key + "-icon"} aria-hidden="true">
                {image ? (
                  <img draggable={false} src={image} alt="" />
                ) : key === "logs" && sprites.Novel_Title_Effect03 ? (
                  <i style={{ maskImage: "url(" + sprites.Novel_Title_Effect03 + ")" }} />
                ) : (
                  <Fallback size={21} />
                )}
              </span>
              {key === "abyss" && mode !== "row" ? "Abyss Copilot" : label}
            </button>
          );
        })}
      </nav>
    </div>
  );
}
