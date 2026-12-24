import { Fragment, useEffect, useState } from "react";
import { ChevronDown, ChevronUp, Copy, FlaskConical, Plus, Trash2, X } from "lucide-react";
import { ConditionEditor } from "./ConditionEditor";
import { RulePreview } from "./RulePreview";
import {
  makeRule,
  modes,
  ruleError,
  scopeNames,
  type Mode,
  type Rule,
  type Rules,
  type Scope,
} from "./model";
import { message, useRuleMutation, type Plugin } from "./plugin";
import { Toggle } from "./ui";

const ruleKey = (mode: Mode, id: string) => mode + "/" + id;
function scopeText({ floorMin: a, floorMax: b, battleScope }: Rule["scope"]) {
  const range = a && b ? a + "–" + b + " 层" : a ? a + " 层起" : b ? b + " 层及以下" : "不限楼层";
  return range + " · " + scopeNames[battleScope];
}
function put(rules: Rules, mode: Mode, r: Rule): Rules {
  const current = rules[mode];
  return {
    ...rules,
    [mode]: current.some((v) => v.id === r.id)
      ? current.map((v) => (v.id === r.id ? r : v))
      : [...current, r],
  };
}

interface EditProps {
  plugin: Plugin;
  mode: Mode;
  rule: Rule;
  dirty: boolean;
  busy: boolean;
  trial: boolean;
  toggleTrial: () => void;
  change: (value: Rule) => void;
  save: () => void;
  discard: () => void;
  remove: () => void;
}

function Edit({
  rule,
  mode,
  plugin,
  dirty,
  busy,
  trial,
  toggleTrial,
  change,
  save,
  discard,
  remove,
}: EditProps) {
  const [confirm, setConfirm] = useState(false);
  const warn = ruleError(rule);
  const scope = rule.scope;
  const floor = (key: "floorMin" | "floorMax") => (
    <input
      className="ac-num"
      type="number"
      min={1}
      placeholder="不限"
      aria-label={key === "floorMin" ? "最低楼层" : "最高楼层"}
      value={scope[key] ?? ""}
      onChange={(e) =>
        change({
          ...rule,
          scope: { ...scope, [key]: e.target.value === "" ? null : Number(e.target.value) },
        })
      }
    />
  );
  const scopes = plugin.catalog.data?.battleScopes ?? [];
  return (
    <fieldset className="ac-edit" disabled={busy}>
      <div className="ac-line ac-scope">
        <label className="ac-rulename">
          名称
          <input
            className="ac-titlefield"
            aria-label="规则名称"
            value={rule.name}
            onChange={(e) => change({ ...rule, name: e.target.value })}
          />
        </label>
        <label>
          楼层 {floor("floorMin")} 至 {floor("floorMax")}
        </label>
        <label>
          战斗
          <select
            value={scope.battleScope}
            aria-label="战斗范围"
            title="强敌包含 MiniBoss、Boss 和事件"
            onChange={(e) => change({ ...rule, scope: { ...scope, battleScope: e.target.value as Scope } })}
          >
            {!scopes.some((c) => c.value === scope.battleScope) && (
              <option value={scope.battleScope}>{scopeNames[scope.battleScope]}</option>
            )}
            {scopes.map((c) => (
              <option key={c.value} value={c.value} title={c.label}>
                {scopeNames[c.value]}
              </option>
            ))}
          </select>
        </label>
        {rule.id && (
          <button
            className="ac-square"
            aria-label="删除规则"
            onClick={() => setConfirm(!confirm)}
            disabled={!plugin.online}
          >
            <Trash2 size={15} />
          </button>
        )}
      </div>
      {confirm && (
        <div className="ac-line ac-copyline">
          删除这条规则及其草稿？
          <button onClick={() => setConfirm(false)}>取消</button>
          <button className="ac-danger" onClick={remove} disabled={!plugin.online}>
            确认删除
          </button>
        </div>
      )}
      <ConditionEditor
        value={rule.condition}
        plugin={plugin}
        change={(condition) => change({ ...rule, condition })}
      />
      <div className="ac-line ac-bottom">
        <button className="ac-textbtn" aria-expanded={trial} onClick={toggleTrial}>
          <FlaskConical size={16} />
          规则集试算{trial ? <ChevronUp size={14} /> : <ChevronDown size={14} />}
        </button>
        <span className="ac-space" />
        {dirty && (
          <button className="ac-textbtn" onClick={discard}>
            放弃更改
          </button>
        )}
        <button
          className="ac-cta"
          disabled={!dirty || !!warn || !plugin.online || !plugin.rules.isSuccess}
          onClick={save}
        >
          {dirty ? "保存规则" : "已保存"}
        </button>
      </div>
      {warn && (
        <small role="alert" className="ac-danger">
          {warn}
        </small>
      )}
      {trial && <RulePreview rule={rule} mode={mode} plugin={plugin} />}
    </fieldset>
  );
}

type Notice = { text: string; target?: Mode; id?: string };
export function RulePanel({ plugin, visible, wide }: { plugin: Plugin; visible: boolean; wide: boolean }) {
  const [mode, setMode] = useState<Mode>("nether1");
  const [active, setActive] = useState<Record<Mode, string | null>>({ nether1: null, nether2: null });
  const [drafts, setDrafts] = useState<Record<string, Rule>>({});
  const [trial, setTrial] = useState(false);
  const [copyId, setCopyId] = useState<string>();
  const [notice, setNotice] = useState<Notice>();
  const mutation = useRuleMutation(plugin);
  const { client, rules, catalog } = plugin;
  const saved = rules.data?.[mode] ?? [];
  const fresh = drafts[ruleKey(mode, "")];
  const entries = fresh ? [fresh, ...saved] : saved;
  const selected = entries.find((r) => r.id === active[mode]) ?? (wide ? entries[0] : undefined);
  const ready = plugin.online && rules.isSuccess && catalog.isSuccess;
  const locked = mutation.isPending;
  const switchTo = (m: Mode, id: string | null) => {
    setCopyId(undefined);
    setNotice(undefined);
    setMode(m);
    setActive((prev) => ({ ...prev, [m]: id }));
  };
  useEffect(() => {
    if (!visible) setCopyId(undefined);
  }, [visible]);
  if (!visible) return null;

  function updateDraft(id: string, value?: Rule) {
    setDrafts((prev) => {
      const next = { ...prev };
      if (value) next[ruleKey(mode, id)] = value;
      else delete next[ruleKey(mode, id)];
      return next;
    });
  }
  function create() {
    if (!fresh) updateDraft("", makeRule(catalog.data));
    switchTo(mode, "");
  }
  function toggle(r: Rule) {
    if (!r.id) {
      updateDraft("", { ...r, enabled: !r.enabled });
      return;
    }
    mutation.mutate(async () => {
      const updated = await client.toggleRule(mode, r.id, !r.enabled);
      return (old) => put(old, mode, updated);
    });
  }
  function copy(source: Rule, target: Mode) {
    mutation.mutate(async () => {
      const clone = await client.copy(mode, source.id, target);
      setCopyId(undefined);
      setNotice({ text: "已复制到" + modes[target], target, id: clone.id });
      return (old) => put(old, target, clone);
    });
  }
  function save(r: Rule) {
    mutation.mutate(async () => {
      const updated = await client.save(mode, r);
      updateDraft(r.id);
      switchTo(mode, updated.id);
      setNotice({ text: "已保存到" + modes[mode] });
      return (old) => put(old, mode, updated);
    });
  }
  function remove(id: string) {
    mutation.mutate(async () => {
      await client.remove(mode, id);
      updateDraft(id);
      switchTo(mode, null);
      return (old) => ({ ...old, [mode]: old[mode].filter((r) => r.id !== id) });
    });
  }
  function edit(r: Rule) {
    const draft = drafts[ruleKey(mode, r.id)];
    const current = draft ? { ...draft, enabled: r.enabled } : r;
    return (
      <Edit
        key={ruleKey(mode, r.id)}
        mode={mode}
        plugin={plugin}
        busy={locked}
        rule={current}
        dirty={!!draft}
        trial={trial}
        toggleTrial={() => setTrial(!trial)}
        change={(updated) => {
          updateDraft(r.id, updated);
          setNotice(undefined);
        }}
        discard={() => updateDraft(r.id)}
        save={() => save(current)}
        remove={() => remove(r.id)}
      />
    );
  }
  function row(r: Rule) {
    const open = selected?.id === r.id;
    const key = ruleKey(mode, r.id);
    const draft = drafts[key];
    const dirty = !!draft;
    const shown = draft ?? r;
    const pick = () => switchTo(mode, !wide && open ? null : r.id);
    return (
      <Fragment key={key}>
        <div className="ac-line ac-rowline" data-active={open || undefined}>
          <Toggle
            label={"启用" + shown.name}
            title={r.id ? "立即切换已保存规则的启用状态" : "保存后生效"}
            active={r.enabled}
            disabled={locked || (!ready && !!r.id)}
            onClick={() => toggle(r)}
          />
          <button className="ac-pick" aria-expanded={open} onClick={pick}>
            <span className="ac-nametext">
              <strong>
                {shown.name || "未命名规则"}
                {dirty && <small> · 草稿</small>}
              </strong>
              <small>{scopeText(shown.scope)}</small>
            </span>
          </button>
          {r.id && (
            <button
              aria-label={"复制" + r.name}
              className="ac-copy"
              disabled={locked || !ready}
              aria-expanded={copyId === r.id}
              onClick={() => setCopyId(copyId === r.id ? undefined : r.id)}
            >
              <Copy size={15} />
              <span>复制</span>
              <ChevronDown size={13} />
            </button>
          )}
          {!wide && (
            <button className="ac-square" aria-label={open ? "收起" : "展开"} onClick={pick}>
              {open ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
            </button>
          )}
        </div>
        {copyId === r.id && (
          <div className="ac-line ac-copyline">
            <small>复制到</small>
            {([mode, mode === "nether1" ? "nether2" : "nether1"] as Mode[]).map((m) => (
              <button className="ac-outline" key={m} disabled={!ready || locked} onClick={() => copy(r, m)}>
                {m === mode ? "当前规则集" : modes[m]}
              </button>
            ))}
            <button className="ac-square" aria-label="取消复制" onClick={() => setCopyId(undefined)}>
              <X size={14} />
            </button>
            {dirty && <small>仅复制已保存的内容</small>}
          </div>
        )}
        {!wide && open && edit(r)}
      </Fragment>
    );
  }
  return (
    <section className="ac-sheet ac-rulepanel" aria-label="保留条件">
      <div className="ac-line ac-ruletop">
        <div className="ac-segment">
          {(Object.keys(modes) as Mode[]).map((m) => (
            <button
              key={m}
              disabled={locked}
              aria-pressed={m === mode}
              onClick={() => switchTo(m, active[m])}
            >
              {modes[m]}
            </button>
          ))}
        </div>
        {rules.data && (
          <span className="ac-mode-count">
            {saved.filter((r) => r.enabled).length} / {saved.length} 已启用
          </span>
        )}
        <span className="ac-space" />
        <button className="ac-cta ac-create" disabled={locked || !ready} onClick={create}>
          <Plus size={15} />
          {fresh ? "继续新建" : "新建规则"}
        </button>
      </div>
      {mutation.error && (
        <div className="ac-alert" role="alert">
          {message(mutation.error)}
          <button onClick={() => mutation.reset()}>关闭</button>
        </div>
      )}
      {notice && (
        <div className="ac-flash" role="status">
          {notice.text}
          <span className="ac-space" />
          {notice.target && notice.id && (
            <button onClick={() => switchTo(notice.target!, notice.id!)}>查看副本</button>
          )}
          <button className="ac-square" aria-label="关闭提示" onClick={() => setNotice(undefined)}>
            <X size={14} />
          </button>
        </div>
      )}
      {!ready && (
        <div className="ac-flash">
          {!plugin.online
            ? "连接游戏后可以保存规则"
            : rules.isError || catalog.isError
              ? "无法加载规则或字典，正在重试"
              : "正在读取规则"}
        </div>
      )}
      {entries.length ? (
        <div className={wide ? "ac-split" : ""}>
          <div className="ac-list">{entries.map(row)}</div>
          {wide && selected && edit(selected)}
        </div>
      ) : (
        <div className="ac-empty">{ready ? "此深渊还没有保留条件" : "等待插件规则集"}</div>
      )}
      <div className="ac-botinfo">命中任一适用规则即保留，无适用规则时放行</div>
    </section>
  );
}
