import { useEffect, useState } from "react";
import { ConditionEditor } from "./ConditionEditor";
import {
  generalDecisions,
  generalSlStateLabel,
  makeRule,
  ruleError,
  type Condition,
} from "./model";
import { message, type Plugin } from "./plugin";
import { Toggle } from "./ui";

const emptyCondition = (): Condition => ({ type: "or", children: [] });
const check = (condition: Condition) => ruleError({ ...makeRule(), condition });

export function GeneralSl({ plugin, visible }: { plugin: Plugin; visible: boolean }) {
  const { online, status, generalSlControls, generalSlCondition, saveGeneralSlCondition } = plugin;
  const gsl = status?.generalSl;
  const supported = !!gsl;
  const serverDoc = generalSlCondition.data;
  const serverCondition = serverDoc?.condition ?? null;
  const [draft, setDraft] = useState<Condition>(emptyCondition);
  const [dirty, setDirty] = useState(false);

  useEffect(() => {
    setDirty(false);
    setDraft(emptyCondition());
  }, [plugin.port]);

  useEffect(() => {
    if (!serverDoc || dirty) return;
    setDraft(serverDoc.condition ?? emptyCondition());
  }, [serverDoc, dirty]);

  if (!visible) return null;

  const warning = check(draft);
  const isBusy = !!gsl?.state && gsl.state.toLowerCase() !== "idle";
  const last = gsl?.lastEvaluation;
  const canEdit = online && supported && generalSlCondition.isSuccess && !saveGeneralSlCondition.isPending;

  function handleChange(next: Condition) {
    setDraft(next);
    setDirty(true);
    if (saveGeneralSlCondition.error) saveGeneralSlCondition.reset();
  }

  function revert() {
    setDraft(serverCondition ?? emptyCondition());
    setDirty(false);
    saveGeneralSlCondition.reset();
  }

  function save() {
    saveGeneralSlCondition.mutate(draft, {
      onSuccess: (savedDoc) => {
        setDraft(savedDoc.condition ?? emptyCondition());
        setDirty(false);
      },
    });
  }

  function clearAll() {
    saveGeneralSlCondition.mutate(null, {
      onSuccess: () => {
        setDraft(emptyCondition());
        setDirty(false);
      },
    });
  }

  const toggleInfo = !online
    ? "未连接"
    : !supported
      ? "接口未接入"
      : isBusy
        ? generalSlStateLabel(gsl.state)
        : gsl.enabled
          ? gsl.hasCondition
            ? "已开启"
            : "未设条件"
          : "已关闭";

  const statusText = !online
    ? "等待游戏连接后同步放行条件"
    : !supported
      ? "当前插件未提供通用 SL 接口"
      : generalSlCondition.isPending
        ? "正在读取插件放行条件…"
        : generalSlCondition.isError
          ? "读取放行条件失败，正在重试"
          : saveGeneralSlCondition.isPending
            ? "正在保存…"
            : warning
              ? serverCondition === null && !dirty
                ? "当前未设置放行条件（默认全部放行）"
                : warning
              : dirty
                ? "尚未保存"
                : serverCondition === null
                  ? "当前未设置放行条件（默认全部放行）"
                  : "已同步到插件";

  return (
    <main className="ac-content iy-page">
      <div className="ac-line">
        <h2>通用 SL</h2>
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
      {saveGeneralSlCondition.error && (
        <div className="ac-alert" role="alert">
          {message(saveGeneralSlCondition.error)}
          <button onClick={() => saveGeneralSlCondition.reset()}>关闭</button>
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
            ? "等待连接游戏。连接后可开关通用 SL 并编辑放行条件。"
            : !supported
              ? "当前插件版本尚未提供通用 SL 接口。"
              : last
                ? "最近判定 #" +
                  String(last.captureId) +
                  " · " +
                  generalDecisions[last.decision] +
                  " · " +
                  last.reason
                : gsl.hasCondition
                  ? `适用于除深渊与教学/试玩关卡外的战斗（未命中时自动战败并再挑战）。已判定 ${gsl.totalEvaluatedCount} · 保留 ${gsl.totalKeepCount} · 重试 ${gsl.totalRetryClickedCount}`
                  : "适用于除深渊与教学/试玩关卡外的战斗。当前未设置放行条件，所有战斗默认放行。"}
        </div>
      )}
      <section className="ac-sheet ac-rulepanel">
        <div className="ac-line ac-ruletop">
          <h3>放行条件</h3>
          <span className="ac-space" />
          {serverCondition !== null && (
            <button className="ac-textbtn" disabled={!canEdit} onClick={clearAll}>
              清空条件
            </button>
          )}
          {dirty && (
            <button className="ac-textbtn" disabled={saveGeneralSlCondition.isPending} onClick={revert}>
              还原
            </button>
          )}
          <button
            className="ac-cta"
            disabled={!canEdit || !!warning || !dirty}
            onClick={save}
          >
            保存
          </button>
        </div>
        <div className="ac-edit">
          <ConditionEditor itemsOnly plugin={plugin} value={draft} change={handleChange} />
        </div>
        <div className="ac-botinfo" role="status">
          {statusText}
        </div>
      </section>
    </main>
  );
}
