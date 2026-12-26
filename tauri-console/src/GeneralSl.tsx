import { useState } from "react";
import { stringify } from "lossless-json";
import { decode } from "./api";
import { ConditionEditor } from "./ConditionEditor";
import { makeRule, ruleError, type Condition } from "./model";
import type { Plugin } from "./plugin";
import { Toggle } from "./ui";

const storageKey = "general-sl.draft";
const check = (condition: Condition) => ruleError({ ...makeRule(), condition });
function readDraft(): Condition {
  const initial: Condition = { type: "or", children: [] };
  try {
    const saved = localStorage.getItem(storageKey);
    if (saved) {
      const condition = decode<Condition>(saved);
      if (!check(condition)) return condition;
    }
  } catch {
    /* Ignore invalid drafts from older versions. */
  }
  return initial;
}

export function GeneralSl({ plugin, visible }: { plugin: Plugin; visible: boolean }) {
  const [draft, setDraft] = useState(readDraft);
  const [saved, setSaved] = useState(draft);
  const [error, setError] = useState(false);
  const warning = check(draft);
  if (!visible) return null;
  function save() {
    try {
      localStorage.setItem(storageKey, stringify(draft)!);
      setSaved(draft);
      setError(false);
    } catch {
      setError(true);
    }
  }
  return (
    <main className="ac-content iy-page">
      <div className="ac-line">
        <h2>通用 SL</h2>
        <span className="ac-space" />
        <small>接口未接入</small>
        <Toggle label="通用 SL" active={false} disabled />
      </div>
      <div className="iy-summary">
        当前插件尚未提供深渊以外的 SL 接口。放行条件仅保存到本机，不会影响深渊规则或触发重试。
      </div>
      <section className="ac-sheet ac-rulepanel">
        <div className="ac-line ac-ruletop">
          <h3>放行条件</h3>
          <span className="ac-space" />
          {draft !== saved && (
            <button
              className="ac-textbtn"
              onClick={() => {
                setDraft(saved);
                setError(false);
              }}
            >
              还原
            </button>
          )}
          <button className="ac-cta" disabled={!!warning || draft === saved} onClick={save}>
            保存本地草稿
          </button>
        </div>
        <div className="ac-edit">
          <ConditionEditor itemsOnly plugin={plugin} value={draft} change={setDraft} />
        </div>
        <div className="ac-botinfo" role="status">
          {error ? "无法写入本地草稿" : warning || (draft === saved ? "草稿已保存在本机" : "尚未保存")}
        </div>
      </section>
    </main>
  );
}
