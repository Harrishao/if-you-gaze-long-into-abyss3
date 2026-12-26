import { createRoot } from "react-dom/client";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { ArrowLeft, ChevronRight, CodeXml, ListTree } from "lucide-react";
import { useAppearance } from "./Appearance";
import { WindowBar } from "./WindowBar";
import { MapPane } from "./MapPane";
import { Statistics } from "./Statistics";
import { RulePanel } from "./Rules";
import { CodePolicyPanel } from "./CodePolicyPanel";
import { normalizeNavState } from "./model";
import { Context, NavConfigBar, RunNotice, Switches } from "./ui";
import { usePlugin } from "./plugin";
import "./console.css";
import "./desktop.css";
import "./game-controls.css";
import "./code-policy.css";

const cache = new QueryClient({
  defaultOptions: {
    queries: { retry: false, networkMode: "always", refetchOnWindowFocus: false },
    mutations: { retry: false, networkMode: "always" },
  },
});
const pages = { sl: "SL 规则", code: "代码抓取规则" };
type Page = keyof typeof pages;
function App() {
  const plugin = usePlugin();
  const appearance = useAppearance();
  const [page, setPage] = useState<Page>();
  const [zoom, setZoom] = useState(false);
  const [wide, setWide] = useState(window.innerWidth >= 826);
  useEffect(() => {
    const mq = window.matchMedia("(min-width: 826px)");
    const resize = () => setWide(mq.matches);
    const back = (event: KeyboardEvent) => {
      // 自定义原生下拉框展开时，Esc 先交给浏览器关闭选项列表。
      if (event.target instanceof HTMLOptionElement) return;
      if (event.key === "Escape" && !event.defaultPrevented && !event.isComposing) {
        if (page) setPage(undefined);
        else setZoom(false);
      }
    };
    mq.addEventListener("change", resize);
    window.addEventListener("keydown", back);
    return () => {
      mq.removeEventListener("change", resize);
      window.removeEventListener("keydown", back);
    };
  }, [page]);
  const rules = plugin.rules.data;
  const enabled = rules && [...rules.nether1, ...rules.nether2].filter((r) => r.enabled).length;
  const nav = plugin.status?.abyssNav;
  const codeProfiles = plugin.codePolicy.data?.profiles;
  const codeBadge = (() => {
    if (normalizeNavState(nav?.state) === "pausedneedcodepicker") {
      return { text: "待恢复", tone: "alert" as const };
    }
    if (nav?.codePickerObserveOnly) {
      return { text: "观察模式", tone: "warn" as const };
    }
    if (codeProfiles) {
      const n1 = !!codeProfiles.nether1?.enabled;
      const n2 = !!codeProfiles.nether2?.enabled;
      if (n1 && n2) return { text: "双深渊开", tone: "on" as const };
      if (n1) return { text: "一深渊开", tone: "on" as const };
      if (n2) return { text: "二深渊开", tone: "on" as const };
      return { text: "已关闭", tone: undefined };
    }
    if (nav?.codePickerEnabled != null) {
      return nav.codePickerEnabled
        ? { text: "已开启", tone: "on" as const }
        : { text: "已关闭", tone: undefined };
    }
    return undefined;
  })();
  return (
    <div className="ac-window" data-theme={appearance.theme} style={appearance.style}>
      <WindowBar appearance={appearance} plugin={plugin} />
      <RunNotice plugin={plugin} />
      <main className="ac-content ac-main" hidden={!!page}>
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
                {key === "code" && codeBadge && (
                  <span className="ac-code-entry-badge" data-tone={codeBadge.tone}>
                    {codeBadge.text}
                  </span>
                )}
                <ChevronRight size={16} />
              </button>
            ))}
          </div>
          <MapPane apiMap={plugin.navMap.data} expanded={zoom} expand={setZoom} />
        </div>
      </main>
      <main className="ac-content ac-expanded" hidden={!page}>
        <Switches plugin={plugin} />
        <div className="ac-line ac-configtitle">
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
          <h3>{page && pages[page]}</h3>
          <span className="ac-space" />
          <Context plugin={plugin} />
        </div>
        <div className="ac-configbody">
          <RulePanel plugin={plugin} visible={page === "sl"} wide={wide} />
          <CodePolicyPanel plugin={plugin} visible={page === "code"} />
        </div>
      </main>
    </div>
  );
}
createRoot(document.getElementById("abyss-scope")!).render(
  <QueryClientProvider client={cache}>
    <App />
  </QueryClientProvider>,
);
