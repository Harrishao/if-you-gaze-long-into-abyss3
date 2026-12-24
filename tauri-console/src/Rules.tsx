import { Fragment, useEffect, useRef, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { ChevronDown, ChevronUp, Copy, FlaskConical, Plus, Trash2, X } from "lucide-react";
import { createRuleSaver, ruleKey, type RuleSaveMeta } from "./autosave";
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
  meta?: RuleSaveMeta;
  deleting: boolean;
  trial: boolean;
  toggleTrial: () => void;
  change: (value: Rule, immediate?: boolean) => void;
  flush: (trimName?: boolean) => void;
  retry: () => void;
  remove: () => void;
}

function Edit({
  rule,
  mode,
  plugin,
  meta,
  deleting,
  trial,
  toggleTrial,
  change,
  flush,
  retry,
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
        change(
          {
            ...rule,
            scope: { ...scope, [key]: e.target.value === "" ? null : Number(e.target.value) },
          },
          false,
        )
      }
      onBlur={() => flush()}
    />
  );
  const scopes = plugin.catalog.data?.battleScopes ?? [];
  return (
    <fieldset className="ac-edit" disabled={deleting}>
      <div className="ac-line ac-scope">
        <label className="ac-rulename">
          名称
          <input
            className="ac-titlefield"
            aria-label="规则名称"
            value={rule.name}
            onChange={(e) => change({ ...rule, name: e.target.value }, false)}
            onBlur={() => flush(true)}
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
            onChange={(e) =>
              change({ ...rule, scope: { ...scope, battleScope: e.target.value as Scope } }, true)
            }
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
            disabled={!plugin.online || deleting}
          >
            <Trash2 size={15} />
          </button>
        )}
      </div>
      {confirm && (
        <div className="ac-line ac-copyline">
          确认删除这条规则？
          <button onClick={() => setConfirm(false)}>取消</button>
          <button className="ac-danger" onClick={remove} disabled={!plugin.online || deleting}>
            确认删除
          </button>
        </div>
      )}
      <ConditionEditor
        value={rule.condition}
        plugin={plugin}
        change={(condition, immediate) => change({ ...rule, condition }, immediate)}
        flush={() => flush()}
      />
      <div className="ac-line ac-bottom">
        <button className="ac-textbtn" aria-expanded={trial} onClick={toggleTrial}>
          <FlaskConical size={16} />
          规则集试算{trial ? <ChevronUp size={14} /> : <ChevronDown size={14} />}
        </button>
        <span className="ac-space" />
        {meta?.status === "saving" || meta?.status === "pending" ? (
          <small role="status">正在自动保存…</small>
        ) : meta?.status === "invalid" ? (
          <small className="ac-danger">修正错误后自动保存</small>
        ) : meta?.status === "offline" ? (
          <small>离线暂存，重连后自动保存</small>
        ) : meta?.status === "error" ? (
          <>
            <small role="alert" className="ac-danger">
              保存失败：{meta.error}
            </small>
            <button className="ac-textbtn" onClick={retry}>
              重试
            </button>
          </>
        ) : (
          <small>已自动保存</small>
        )}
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
  const [local, setLocal] = useState<Record<string, Rule>>({});
  const [saveMeta, setSaveMeta] = useState<Record<string, RuleSaveMeta>>({});
  const [deletingKey, setDeletingKey] = useState<string | null>(null);
  const [trial, setTrial] = useState(false);
  const [copyId, setCopyId] = useState<string>();
  const [notice, setNotice] = useState<Notice>();
  const mutation = useRuleMutation(plugin);
  const cache = useQueryClient();
  const { client, rules, catalog } = plugin;

  const clientRef = useRef(client);
  clientRef.current = client;
  const portRef = useRef(plugin.port);
  portRef.current = plugin.port;
  const onlineRef = useRef(plugin.online);
  onlineRef.current = plugin.online;

  const saverRef = useRef<ReturnType<typeof createRuleSaver>>();
  if (!saverRef.current) {
    saverRef.current = createRuleSaver({
      delayMs: 350,
      isOnline: () => onlineRef.current,
      validate: ruleError,
      persist: (targetMode, rule) => clientRef.current.save(targetMode, rule),
      formatError: (error) => (error instanceof Error ? message(error) : String(error)),
      onSaved: (savedMode, savedRule, sentRule, stillLatest) => {
        const key = ruleKey(savedMode, savedRule.id);
        cache.setQueryData<Rules>([portRef.current, "rules"], (old) =>
          old ? put(old, savedMode, savedRule) : old,
        );
        if (stillLatest) {
          setLocal((prev) => {
            if (!(key in prev)) return prev;
            if (sentRule.name === savedRule.name) {
              const next = { ...prev };
              delete next[key];
              return next;
            }
            return { ...prev, [key]: { ...savedRule, name: sentRule.name } };
          });
        }
      },
      onStatus: (key, meta) => {
        setSaveMeta((prev) => {
          if (meta.status === "saved") {
            if (!(key in prev)) return prev;
            const next = { ...prev };
            delete next[key];
            return next;
          }
          const cur = prev[key];
          if (cur && cur.status === meta.status && cur.error === meta.error) return prev;
          return { ...prev, [key]: meta };
        });
      },
    });
  }
  const saver = saverRef.current;

  const saved = rules.data?.[mode] ?? [];
  const selected = saved.find((r) => r.id === active[mode]) ?? (wide ? saved[0] : undefined);
  const ready = plugin.online && rules.isSuccess && catalog.isSuccess;
  const locked = mutation.isPending;

  const switchTo = (m: Mode, id: string | null) => {
    void saver.flushAll();
    setCopyId(undefined);
    setNotice(undefined);
    setMode(m);
    setActive((prev) => ({ ...prev, [m]: id }));
  };

  useEffect(() => {
    if (!visible) {
      void saver.flushAll();
      setCopyId(undefined);
    }
  }, [visible, saver]);

  useEffect(() => {
    if (plugin.online && plugin.rules.isSuccess) {
      void saver.flushOffline();
    }
  }, [plugin.online, plugin.rules.isSuccess, saver]);

  useEffect(() => {
    const flushAll = () => {
      void saver.flushAll();
    };
    const onVisibility = () => {
      if (document.hidden) flushAll();
    };
    window.addEventListener("beforeunload", flushAll);
    document.addEventListener("visibilitychange", onVisibility);
    return () => {
      window.removeEventListener("beforeunload", flushAll);
      document.removeEventListener("visibilitychange", onVisibility);
      saver.dispose();
    };
  }, [saver]);

  if (!visible) return null;

  function handleEdit(targetMode: Mode, updated: Rule, immediate = true) {
    const key = ruleKey(targetMode, updated.id);
    setLocal((prev) => ({ ...prev, [key]: updated }));
    setNotice(undefined);
    saver.schedule(targetMode, updated, immediate);
  }
  function flushRule(targetMode: Mode, id: string, trimName = false) {
    const key = ruleKey(targetMode, id);
    if (trimName && !saver.hasPendingOrInFlight(key)) {
      setLocal((prev) => {
        const current = prev[key];
        const serverRule = rules.data?.[targetMode].find((item) => item.id === id);
        if (!current || !serverRule || current.name === serverRule.name) return prev;
        if (current.name.trim() === serverRule.name) {
          const next = { ...prev };
          delete next[key];
          return next;
        }
        return prev;
      });
    }
    void saver.flush(key);
  }
  function create() {
    mutation.mutate(async () => {
      const created = await client.save(mode, makeRule(catalog.data));
      switchTo(mode, created.id);
      setNotice({ text: "已新建规则" });
      return (old) => put(old, mode, created);
    });
  }
  function toggle(r: Rule) {
    const key = ruleKey(mode, r.id);
    const current = local[key] ?? r;
    const toggled = { ...current, enabled: !current.enabled };
    if ((key in local || saver.hasPendingOrInFlight(key)) && !ruleError(toggled)) {
      handleEdit(mode, toggled, true);
      return;
    }
    mutation.mutate(async () => {
      const updated = await client.toggleRule(mode, r.id, !r.enabled);
      saver.syncEnabled(key, updated.enabled);
      setLocal((prev) =>
        key in prev ? { ...prev, [key]: { ...prev[key], enabled: updated.enabled } } : prev,
      );
      return (old) => put(old, mode, updated);
    });
  }
  function copy(source: Rule, target: Mode) {
    const key = ruleKey(mode, source.id);
    mutation.mutate(async () => {
      await saver.flush(key);
      const clone = await client.copy(mode, source.id, target);
      setCopyId(undefined);
      setNotice({ text: "已复制到" + modes[target], target, id: clone.id });
      return (old) => put(old, target, clone);
    });
  }
  function remove(id: string) {
    const key = ruleKey(mode, id);
    setDeletingKey(key);
    mutation.mutate(
      async () => {
        await saver.cancel(key);
        setLocal((prev) => {
          if (!(key in prev)) return prev;
          const next = { ...prev };
          delete next[key];
          return next;
        });
        setSaveMeta((prev) => {
          if (!(key in prev)) return prev;
          const next = { ...prev };
          delete next[key];
          return next;
        });
        await client.remove(mode, id);
        switchTo(mode, null);
        return (old) => ({ ...old, [mode]: old[mode].filter((r) => r.id !== id) });
      },
      {
        onSettled: () => setDeletingKey((prev) => (prev === key ? null : prev)),
      },
    );
  }
  function edit(r: Rule) {
    const key = ruleKey(mode, r.id);
    const current = local[key] ?? r;
    return (
      <Edit
        key={key}
        mode={mode}
        plugin={plugin}
        meta={saveMeta[key]}
        deleting={deletingKey === key}
        rule={current}
        trial={trial}
        toggleTrial={() => setTrial(!trial)}
        change={(updated, immediate = true) => handleEdit(mode, updated, immediate)}
        flush={(trimName) => flushRule(mode, r.id, trimName)}
        retry={() => void saver.retry(key)}
        remove={() => remove(r.id)}
      />
    );
  }
  function row(r: Rule) {
    const open = selected?.id === r.id;
    const key = ruleKey(mode, r.id);
    const meta = saveMeta[key];
    const shown = local[key] ?? r;
    const statusBadge =
      meta?.status === "invalid"
        ? " · 待修正"
        : meta?.status === "error"
          ? " · 保存失败"
          : meta?.status === "offline"
            ? " · 待同步"
            : "";
    const pick = () => switchTo(mode, !wide && open ? null : r.id);
    return (
      <Fragment key={key}>
        <div className="ac-line ac-rowline" data-active={open || undefined}>
          <Toggle
            label={"启用" + shown.name}
            title="立即切换规则的启用状态"
            active={shown.enabled}
            disabled={locked || !ready}
            onClick={() => toggle(r)}
          />
          <button className="ac-pick" aria-expanded={open} onClick={pick}>
            <span className="ac-nametext">
              <strong>
                {shown.name || "未命名规则"}
                {statusBadge && <small>{statusBadge}</small>}
              </strong>
              <small>{scopeText(shown.scope)}</small>
            </span>
          </button>
          <button
            aria-label={"复制" + shown.name}
            className="ac-copy"
            disabled={locked || !ready}
            aria-expanded={copyId === r.id}
            onClick={() => setCopyId(copyId === r.id ? undefined : r.id)}
          >
            <Copy size={15} />
            <span>复制</span>
            <ChevronDown size={13} />
          </button>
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
            {(meta?.status === "invalid" || meta?.status === "error") && (
              <small>当前规则有未保存修改，将复制上次已保存内容</small>
            )}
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
          新建规则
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
            ? "连接游戏后可以修改和新建规则"
            : rules.isError || catalog.isError
              ? "无法加载规则或字典，正在重试"
              : "正在读取规则"}
        </div>
      )}
      {saved.length ? (
        <div className={wide ? "ac-split" : ""}>
          <div className="ac-list">{saved.map(row)}</div>
          {wide && selected && edit(selected)}
        </div>
      ) : (
        <div className="ac-empty">{ready ? "此深渊还没有保留条件" : "等待插件规则集"}</div>
      )}
      <div className="ac-botinfo">命中任一适用规则即保留，无适用规则时放行</div>
    </section>
  );
}
