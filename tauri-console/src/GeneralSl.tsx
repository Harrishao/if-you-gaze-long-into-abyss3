import { Fragment, useEffect, useRef, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { ChevronDown, ChevronUp, Copy, Plus, Trash2, X } from "lucide-react";
import { createKeyedRuleSaver, type RuleSaveMeta } from "./autosave";
import { ConditionEditor } from "./ConditionEditor";
import {
  generalDecisions,
  generalRuleError,
  generalRuleSummary,
  generalSlStateLabel,
  makeGeneralSlRule,
  type GeneralSlRule,
  type GeneralSlRulesDocument,
} from "./model";
import {
  message,
  syncGeneralSlConnectionStatus,
  useGeneralRuleMutation,
  type Plugin,
} from "./plugin";
import { Toggle } from "./ui";

interface DraftEntry {
  key: string;
  rule: GeneralSlRule;
  persistedId?: string;
}

interface DisplayEntry {
  key: string;
  renderKey: string;
  rule: GeneralSlRule;
  isDraft: boolean;
  persistedId?: string;
}

function putGeneral(rules: GeneralSlRule[], r: GeneralSlRule): GeneralSlRule[] {
  return rules.some((v) => v.id === r.id) ? rules.map((v) => (v.id === r.id ? r : v)) : [...rules, r];
}

interface EditProps {
  plugin: Plugin;
  rule: GeneralSlRule;
  isDraft: boolean;
  meta?: RuleSaveMeta;
  deleting: boolean;
  change: (value: GeneralSlRule, immediate?: boolean) => void;
  flush: (trimName?: boolean) => void;
  retry: () => void;
  remove: () => void;
}

function Edit({ rule, plugin, isDraft, meta, deleting, change, flush, retry, remove }: EditProps) {
  const [confirm, setConfirm] = useState(false);
  const warn = generalRuleError(rule);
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
        <button
          className="ac-square"
          aria-label="删除规则"
          onClick={() => (isDraft && !rule.id ? remove() : setConfirm(!confirm))}
          disabled={(!isDraft && !plugin.online) || deleting}
        >
          <Trash2 size={15} />
        </button>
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
        itemsOnly
        value={rule.condition}
        plugin={plugin}
        change={(condition, immediate) => change({ ...rule, condition }, immediate)}
        flush={() => flush()}
      />
      <div className="ac-line ac-bottom">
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
        ) : isDraft && !rule.id ? (
          <small>填写物品 ID 后自动保存</small>
        ) : (
          <small>已自动保存</small>
        )}
      </div>
      {warn && (
        <small role="alert" className="ac-danger">
          {warn}
        </small>
      )}
    </fieldset>
  );
}

type Notice = { text: string; id?: string };

export function GeneralSl({ plugin, visible, wide }: { plugin: Plugin; visible: boolean; wide: boolean }) {
  const { online, status, generalSlControls, generalSlRules, client } = plugin;
  const gsl = status?.generalSl;
  const supported = !!gsl;

  const [activeKey, setActiveKey] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<DraftEntry[]>([]);
  const [local, setLocal] = useState<Record<string, GeneralSlRule>>({});
  const [saveMeta, setSaveMeta] = useState<Record<string, RuleSaveMeta>>({});
  const [deletingKey, setDeletingKey] = useState<string | null>(null);
  const [notice, setNotice] = useState<Notice>();

  const draftSeqRef = useRef(0);
  const stableRenderKeyRef = useRef<Map<string, string>>(new Map());
  const draftsRef = useRef(drafts);
  draftsRef.current = drafts;

  const mutation = useGeneralRuleMutation(plugin);
  const cache = useQueryClient();

  const clientRef = useRef(client);
  clientRef.current = client;
  const portRef = useRef(plugin.port);
  portRef.current = plugin.port;
  const onlineRef = useRef(online);
  onlineRef.current = online;

  const saverRef = useRef<ReturnType<typeof createKeyedRuleSaver<GeneralSlRule>>>();
  if (!saverRef.current) {
    saverRef.current = createKeyedRuleSaver<GeneralSlRule>({
      delayMs: 350,
      isOnline: () => onlineRef.current,
      validate: generalRuleError,
      persist: (_key, rule) => clientRef.current.saveGeneralSlRule(rule),
      formatError: (error) => (error instanceof Error ? message(error) : String(error)),
      onSaved: (key, savedRule, sentRule, stillLatest) => {
        const currentPort = portRef.current;
        const queryKey = [currentPort, "generalSlRules"];
        let updatedRules: GeneralSlRule[] = [];
        cache.setQueryData<GeneralSlRulesDocument>(queryKey, (old) => {
          const base: GeneralSlRulesDocument = old ?? {
            schemaVersion: 2,
            updatedAtUtc: new Date().toISOString(),
            rules: [],
          };
          updatedRules = putGeneral(base.rules, savedRule);
          return { ...base, rules: updatedRules };
        });
        syncGeneralSlConnectionStatus(cache, currentPort, updatedRules);

        const isDraftKey = draftsRef.current.some((d) => d.key === key);
        if (isDraftKey) {
          if (stillLatest) {
            stableRenderKeyRef.current.set(savedRule.id, key);
            setDrafts((prev) => prev.filter((d) => d.key !== key));
            setActiveKey((prev) => (prev === key ? savedRule.id : prev));
            if (sentRule.name !== savedRule.name) {
              setLocal((prev) => ({
                ...prev,
                [savedRule.id]: { ...savedRule, name: sentRule.name },
              }));
            }
          } else {
            setDrafts((prev) =>
              prev.map((d) =>
                d.key === key
                  ? { ...d, persistedId: savedRule.id, rule: { ...d.rule, id: savedRule.id } }
                  : d,
              ),
            );
          }
          return;
        }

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

  useEffect(() => {
    saver.dispose();
    stableRenderKeyRef.current.clear();
    setDrafts([]);
    setLocal({});
    setSaveMeta({});
    setDeletingKey(null);
    setActiveKey(null);
    setNotice(undefined);
  }, [plugin.port, saver]);

  useEffect(() => {
    if (!visible) {
      void saver.flushAll();
    }
  }, [visible, saver]);

  useEffect(() => {
    if (online && generalSlRules.isSuccess) {
      void saver.flushOffline();
    }
  }, [online, generalSlRules.isSuccess, saver]);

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

  const savedRules = generalSlRules.data?.rules ?? [];
  const claimedIds = new Set(drafts.map((d) => d.persistedId).filter((id): id is string => !!id));
  const entries: DisplayEntry[] = [
    ...savedRules
      .filter((r) => !claimedIds.has(r.id))
      .map((r) => ({
        key: r.id,
        renderKey: stableRenderKeyRef.current.get(r.id) ?? r.id,
        rule: local[r.id] ?? r,
        isDraft: false,
        persistedId: r.id,
      })),
    ...drafts.map((d) => ({
      key: d.key,
      renderKey: d.key,
      rule: d.rule,
      isDraft: true,
      persistedId: d.persistedId,
    })),
  ];

  const selected = entries.find((e) => e.key === activeKey) ?? (wide ? entries[0] : undefined);
  const ready = online && supported && generalSlRules.isSuccess;
  const locked = mutation.isPending;
  const enabledCount = entries.filter((e) => e.rule.enabled).length;
  const isBusy = !!gsl?.state && gsl.state.toLowerCase() !== "idle";
  const last = gsl?.lastEvaluation;

  const toggleInfo = !online
    ? "未连接"
    : !supported
      ? "接口未接入"
      : isBusy
        ? generalSlStateLabel(gsl.state)
        : gsl.enabled
          ? (gsl.enabledRuleCount ?? (gsl.hasCondition ? 1 : 0)) > 0
            ? "已开启"
            : "未启用规则"
          : "已关闭";

  const switchTo = (key: string | null) => {
    void saver.flushAll();
    setNotice(undefined);
    setActiveKey(key);
  };

  function handleEdit(entry: DisplayEntry, updated: GeneralSlRule, immediate = true) {
    setNotice(undefined);
    if (entry.isDraft) {
      const merged: GeneralSlRule =
        !updated.id && entry.persistedId ? { ...updated, id: entry.persistedId } : updated;
      setDrafts((prev) =>
        prev.map((d) => (d.key === entry.key ? { ...d, rule: merged } : d)),
      );
      saver.schedule(entry.key, merged, immediate);
      return;
    }

    setLocal((prev) => ({ ...prev, [entry.key]: updated }));
    saver.schedule(entry.key, updated, immediate);
  }

  function flushEntry(entry: DisplayEntry, trimName = false) {
    if (!entry.isDraft && trimName && !saver.hasPendingOrInFlight(entry.key)) {
      setLocal((prev) => {
        const current = prev[entry.key];
        const serverRule = savedRules.find((item) => item.id === entry.key);
        if (!current || !serverRule || current.name === serverRule.name) return prev;
        if (current.name.trim() === serverRule.name) {
          const next = { ...prev };
          delete next[entry.key];
          return next;
        }
        return prev;
      });
    }
    void saver.flush(entry.key);
  }

  function create() {
    void saver.flushAll();
    draftSeqRef.current += 1;
    const key = "draft:" + draftSeqRef.current;
    const rule = makeGeneralSlRule();
    setDrafts((prev) => [...prev, { key, rule }]);
    setActiveKey(key);
    setNotice({ text: "已新建规则草稿，填写物品 ID 后自动保存" });
  }

  function toggle(entry: DisplayEntry) {
    const toggled = { ...entry.rule, enabled: !entry.rule.enabled };
    if (entry.isDraft) {
      handleEdit(entry, toggled, true);
      return;
    }

    if ((entry.key in local || saver.hasPendingOrInFlight(entry.key)) && !generalRuleError(toggled)) {
      handleEdit(entry, toggled, true);
      return;
    }

    mutation.mutate(async () => {
      const updated = await client.toggleGeneralSlRule(entry.key, toggled.enabled);
      saver.syncEnabled(entry.key, updated.enabled);
      setLocal((prev) =>
        entry.key in prev ? { ...prev, [entry.key]: { ...prev[entry.key], enabled: updated.enabled } } : prev,
      );
      return (old) => putGeneral(old, updated);
    });
  }

  function copy(entry: DisplayEntry) {
    if (entry.isDraft) return;
    mutation.mutate(async () => {
      await saver.flush(entry.key);
      const clone = await client.copyGeneralSlRule(entry.key);
      setNotice({ text: "已复制规则「" + clone.name + "」", id: clone.id });
      return (old) => putGeneral(old, clone);
    });
  }

  function remove(entry: DisplayEntry) {
    setDeletingKey(entry.key);
    mutation.mutate(
      async () => {
        const persistedId = await saver.cancel(entry.key);
        const targetId = entry.rule.id || entry.persistedId || persistedId;
        setDrafts((prev) => prev.filter((d) => d.key !== entry.key));
        setLocal((prev) => {
          if (!(entry.key in prev)) return prev;
          const next = { ...prev };
          delete next[entry.key];
          return next;
        });
        setSaveMeta((prev) => {
          if (!(entry.key in prev)) return prev;
          const next = { ...prev };
          delete next[entry.key];
          return next;
        });
        if (targetId) {
          await client.removeGeneralSlRule(targetId);
          stableRenderKeyRef.current.delete(targetId);
        }
        setActiveKey((prev) => (prev === entry.key || (targetId && prev === targetId) ? null : prev));
        return (old) => (targetId ? old.filter((r) => r.id !== targetId) : old);
      },
      {
        onSettled: () => setDeletingKey((prev) => (prev === entry.key ? null : prev)),
      },
    );
  }

  function edit(entry: DisplayEntry) {
    return (
      <Edit
        key={entry.renderKey}
        plugin={plugin}
        isDraft={entry.isDraft}
        meta={saveMeta[entry.key]}
        deleting={deletingKey === entry.key}
        rule={entry.rule}
        change={(updated, immediate = true) => handleEdit(entry, updated, immediate)}
        flush={(trimName) => flushEntry(entry, trimName)}
        retry={() => void saver.retry(entry.key)}
        remove={() => remove(entry)}
      />
    );
  }

  function row(entry: DisplayEntry) {
    const open = selected?.key === entry.key;
    const meta = saveMeta[entry.key];
    const shown = entry.rule;
    const statusBadge =
      meta?.status === "invalid"
        ? " · 待修正"
        : meta?.status === "error"
          ? " · 保存失败"
          : meta?.status === "offline"
            ? " · 待同步"
            : entry.isDraft && !shown.id
              ? " · 未保存"
              : "";
    const pick = () => switchTo(!wide && open ? null : entry.key);
    return (
      <Fragment key={entry.renderKey}>
        <div className="ac-line ac-rowline" data-active={open || undefined}>
          <Toggle
            label={"启用" + shown.name}
            title="立即切换规则的启用状态"
            active={shown.enabled}
            disabled={locked || !ready}
            onToggle={() => toggle(entry)}
          />
          <button className="ac-pick" aria-expanded={open} onClick={pick}>
            <span className="ac-nametext">
              <strong>
                {shown.name || "未命名规则"}
                {statusBadge && <small>{statusBadge}</small>}
              </strong>
              <small>{generalRuleSummary(shown.condition)}</small>
            </span>
          </button>
          {!entry.isDraft && (
            <button
              aria-label={"复制" + shown.name}
              className="ac-copy"
              disabled={locked || !ready}
              onClick={() => copy(entry)}
            >
              <Copy size={15} />
              <span>复制</span>
            </button>
          )}
          {!wide && (
            <button className="ac-square" aria-label={open ? "收起" : "展开"} onClick={pick}>
              {open ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
            </button>
          )}
        </div>
        {!wide && open && edit(entry)}
      </Fragment>
    );
  }

  return (
    <section className="ac-sheet iy-misc-sl" aria-label="通用 SL">
      <div className="ac-line ac-ruletop">
        <h3>通用 SL</h3>
        <span className="ac-space" />
        <small>{toggleInfo}</small>
        <Toggle
          label="通用 SL"
          active={!!gsl?.enabled}
          disabled={!online || !supported || generalSlControls.isPending}
          onToggle={() => generalSlControls.mutate({ enabled: !gsl?.enabled })}
        />
      </div>
      {generalSlControls.error && (
        <div className="ac-alert" role="alert">
          {message(generalSlControls.error)}
          <button onClick={() => generalSlControls.reset()}>关闭</button>
        </div>
      )}
      {isBusy ? (
        <div className="ac-alert" role="status">
          {gsl!.statusMessage}
          <button
            disabled={generalSlControls.isPending}
            onClick={() => generalSlControls.mutate("abort")}
          >
            中止重试
          </button>
        </div>
      ) : (
        <div className="iy-summary" role="status">
          {!online
            ? "等待连接游戏。连接后可开关通用 SL 并管理放行规则。"
            : !supported
              ? "当前插件版本尚未提供通用 SL 接口。"
              : last
                ? "最近判定 #" +
                  String(last.captureId) +
                  " · " +
                  generalDecisions[last.decision] +
                  " · " +
                  (last.matchedRuleNames?.join("、") || last.reason)
                : (gsl.enabledRuleCount ?? (gsl.hasCondition ? 1 : 0)) > 0
                  ? `适用于除深渊与教学/试玩关卡外的战斗（未命中时自动战败并再挑战）。已判定 ${gsl.totalEvaluatedCount} · 保留 ${gsl.totalKeepCount} · 重试 ${gsl.totalRetryClickedCount}`
                  : "适用于除深渊与教学/试玩关卡外的战斗。当前未启用任何规则，所有战斗默认放行。"}
        </div>
      )}
      <section className="ac-rulepanel" aria-label="通用 SL 规则">
        <div className="ac-line ac-ruletop">
          <h3>放行规则</h3>
          {generalSlRules.data && (
            <span className="ac-mode-count">
              {enabledCount} / {entries.length} 已启用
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
            {notice.id && (
              <button onClick={() => switchTo(notice.id!)}>查看副本</button>
            )}
            <button className="ac-square" aria-label="关闭提示" onClick={() => setNotice(undefined)}>
              <X size={14} />
            </button>
          </div>
        )}
        {!ready && (
          <div className="ac-flash">
            {!online
              ? "连接游戏后可以修改和新建规则"
              : !supported
                ? "当前插件未提供通用 SL 接口"
                : generalSlRules.isError
                  ? "无法加载规则，正在重试"
                  : "正在读取规则"}
          </div>
        )}
        {entries.length ? (
          <div className={wide ? "ac-split" : ""}>
            <div className="ac-list">{entries.map(row)}</div>
            {wide && selected && edit(selected)}
          </div>
        ) : (
          <div className="ac-empty">{ready ? "还没有通用 SL 规则，点击「新建规则」添加" : "等待插件规则集"}</div>
        )}
        <div className="ac-botinfo">命中任一启用规则即保留，无启用规则时放行</div>
      </section>
    </section>
  );
}
