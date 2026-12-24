import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { stringify } from "lossless-json";
import { RefreshCw } from "lucide-react";
import { buildPreview, decisions, ruleError, type Mode, type Rule } from "./model";
import { useDebounced, type Plugin } from "./plugin";

const battles: Record<string, string> = {
  Normal: "普通",
  Boss: "Boss",
  MiniBoss: "强敌",
  Event: "事件",
  Unknown: "未知",
};

export function RulePreview({ mode, rule, plugin }: { mode: Mode; rule: Rule; plugin: Plugin }) {
  const [chosen, setChosen] = useState("");
  const recent = useQuery({
    queryKey: [plugin.port, "recent", mode],
    enabled: plugin.online,
    queryFn: ({ signal }) => plugin.client.recent(mode, signal),
  });
  const items = recent.data?.items ?? [];
  const capture = items.find((c) => String(c.captureId) === chosen) ?? items[0];
  const overrides = buildPreview(plugin.rules.data?.[mode] ?? [], rule);
  const input = stringify(overrides);
  const settled = useDebounced(input, 320);
  const trial = useQuery({
    queryKey: [plugin.port, "preview", mode, String(capture?.captureId), input],
    enabled: plugin.online && !!capture && !!plugin.rules.data && !ruleError(rule) && input === settled,
    queryFn: ({ signal }) => plugin.client.preview(capture.captureId, overrides, signal),
    gcTime: 10000,
  });
  if (!plugin.online) return <small>连接插件后可用最近掉落试算</small>;
  const result = trial.data;
  return (
    <section className="ac-try" aria-label="规则集试算">
      <div className="ac-line ac-wrap">
        {capture ? (
          <select
            aria-label="试算对局"
            value={String(capture.captureId)}
            onChange={(e) => setChosen(e.target.value)}
          >
            {items.map((c) => (
              <option key={String(c.captureId)} value={String(c.captureId)}>
                #{String(c.captureId)} · {c.floorLevel ?? "未知"} 层 ·{" "}
                {battles[c.battleCategory] ?? c.battleCategory}
              </option>
            ))}
          </select>
        ) : (
          <small>
            {recent.isPending
              ? "正在读取捕获记录"
              : recent.isError
                ? "读取捕获记录失败"
                : "此深渊暂无捕获记录"}
          </small>
        )}
        <button className="ac-square" aria-label="刷新捕获记录" onClick={() => void recent.refetch()}>
          <RefreshCw size={14} />
        </button>
        <small>
          {rule.enabled ? "仅替换当前条目，按启用状态试算" : "当前规则已停用，试算只考虑其他已启用规则"}
        </small>
      </div>
      {capture && (
        <div className="ac-line ac-wrap ac-drops">
          {capture.drops.map((d, i) => (
            <small key={i} data-hit={result?.matchedDropIndices.includes(i)}>
              {d.name || "#" + d.contentId} ×{d.amount}
            </small>
          ))}
          {!capture.drops.length && <small>无掉落</small>}
        </div>
      )}
      {capture && !ruleError(rule) && (
        <div className="ac-line ac-wrap" aria-live="polite">
          {result ? (
            <>
              <small>{result.reason}</small>
              <span
                className={
                  "ac-verdict " +
                  { keep: "ac-keep", passThrough: "ac-pass", reroll: "ac-again" }[result.decision]
                }
              >
                {decisions[result.decision]}
              </span>
            </>
          ) : (
            <small>{trial.error?.message ?? "正在试算"}</small>
          )}
          {result?.warnings.map((w, i) => (
            <small key={i}>{w}</small>
          ))}
        </div>
      )}
    </section>
  );
}
