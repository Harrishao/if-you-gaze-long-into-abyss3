import { createRoot } from "react-dom/client";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { useEffect, useRef, useState } from "react";
import { ArrowLeft, ChevronRight, CodeXml, ListTree } from "lucide-react";
import { useAppearance } from "./Appearance";
import { WindowBar } from "./WindowBar";
import { MapPane } from "./MapPane";
import { Statistics } from "./Statistics";
import { RulePanel } from "./Rules";
import { CodePolicyPanel } from "./CodePolicyPanel";
import { Context, NavConfigBar, RunNotice, Switches } from "./ui";
import { usePlugin } from "./plugin";
import { Navigation, useSection } from "./Navigation";
import { Home, Alicia } from "./Automation";
import { Logs } from "./Logs";
import { GeneralSl } from "./GeneralSl";
import { Reappraisal } from "./Reappraisal";
import "./console.css";
import "./desktop.css";
import "./game-controls.css";
import "./code-policy.css";
import "./navigation.css";
import "./pages.css";

const cache = new QueryClient({
  defaultOptions: {
    queries: { retry: false, networkMode: "always", refetchOnWindowFocus: false },
    mutations: { retry: false, networkMode: "always" },
  },
});
const pages = { sl: "SL 规则", code: "代码抓取规则" };
type Page = keyof typeof pages;
function App() {
  const [section, select] = useSection();
  const abyss = section === "abyss";
  const [page, setPage] = useState<Page>();
  const plugin = usePlugin(abyss, abyss && page === "code", section === "general");
  const appearance = useAppearance();
  const [zoom, setZoom] = useState(false);
  const workspace = useRef<HTMLDivElement>(null);
  const [wide, setWide] = useState(false);
  useEffect(() => {
    const observer = new ResizeObserver(([entry]) => setWide(entry.contentRect.width >= 820));
    observer.observe(workspace.current!);
    return () => observer.disconnect();
  }, []);
  useEffect(() => {
    if (!abyss) return;
    const back = (event: KeyboardEvent) => {
      // 自定义原生下拉框展开时，Esc 先交给浏览器关闭选项列表。
      if (event.target instanceof HTMLOptionElement || document.querySelector("dialog[open]")) return;
      if (event.key === "Escape" && !event.defaultPrevented && !event.isComposing) {
        if (page) setPage(undefined);
        else setZoom(false);
      }
    };
    window.addEventListener("keydown", back);
    return () => window.removeEventListener("keydown", back);
  }, [abyss, page]);
  const rules = plugin.rules.data;
  const enabled = rules && [...rules.nether1, ...rules.nether2].filter((r) => r.enabled).length;
  return (
    <div
      className="ac-window"
      data-theme={appearance.theme}
      data-resolved-theme={appearance.mode}
      style={appearance.style}
    >
      <WindowBar appearance={appearance} plugin={plugin} />
      <RunNotice plugin={plugin} />
      <div className="iy-body">
        <Navigation section={section} select={select} />
        <div className="iy-workspace" ref={workspace}>
          <Home plugin={plugin} visible={section === "home"} />
          <main className="ac-content ac-main" hidden={!abyss || !!page}>
            <div className="ac-line ac-heading">
              <h2>Abyss Copilot</h2>
              <Context plugin={plugin} />
            </div>
            <div className={"ac-desk" + (zoom ? " ac-zoom" : "")}>
              <div className="ac-left" hidden={zoom}>
                <div className="ac-stack">
                  <Switches plugin={plugin} />
                  <NavConfigBar plugin={plugin} />
                </div>
                <Statistics plugin={plugin} />
                {(["sl", "code"] as const).map((key) => (
                  <button className="ac-option ac-sheet" key={key} onClick={() => setPage(key)}>
                    <span className="ac-inline-icon">
                      {key === "sl" ? <ListTree size={19} /> : <CodeXml size={19} />}
                    </span>
                    <strong>{pages[key]}</strong>
                    <span className="ac-space" />
                    {key === "sl" && enabled !== undefined && <small>共 {enabled} 条启用</small>}
                    <ChevronRight size={16} />
                  </button>
                ))}
              </div>
              <MapPane apiMap={plugin.navMap.data} expanded={zoom} expand={setZoom} />
            </div>
          </main>
          <main className="ac-content ac-expanded" hidden={!abyss || !page}>
            <Switches plugin={plugin} />
            <div className="ac-line ac-configtitle" hidden={page !== "sl"}>
              <button className="ac-outline ac-back" aria-label="返回" onClick={() => setPage(undefined)}>
                {appearance.theme === "game" ? (
                  <svg viewBox="0 0 30 32" width="20" height="21" fill="currentColor" aria-hidden="true">
                    <path d="M0 16 21 0v8l-7 8 7 8v8zM16 16l7-7 7 7-7 7z" />
                  </svg>
                ) : (
                  <>
                    <ArrowLeft size={16} />
                    返回
                  </>
                )}
              </button>
              <h3>{pages.sl}</h3>
              <span className="ac-space" />
              <Context plugin={plugin} />
            </div>
            <div className="ac-configbody" hidden={page !== "sl"}>
              <RulePanel plugin={plugin} visible={page === "sl"} wide={wide} />
            </div>
            <CodePolicyPanel
              plugin={plugin}
              visible={page === "code"}
              active={abyss}
              theme={appearance.theme}
              onBack={() => setPage(undefined)}
            />
          </main>
          <main className="ac-content iy-page iy-misc" hidden={section !== "general"}>
            <h2>杂项</h2>
            {section === "general" && <Reappraisal plugin={plugin} key={plugin.port} />}
            <GeneralSl plugin={plugin} visible={section === "general"} wide={wide} />
          </main>
          {section === "alicia" && <Alicia plugin={plugin} />}
          <Logs plugin={plugin} visible={section === "logs"} />
        </div>
      </div>
    </div>
  );
}
createRoot(document.getElementById("abyss-scope")!).render(
  <QueryClientProvider client={cache}>
    <App />
  </QueryClientProvider>,
);
