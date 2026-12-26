import { useEffect, useMemo, useRef, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, ChevronDown, ChevronRight, Copy, Plus, Save, Trash2, X } from "lucide-react";
import { stringify } from "lossless-json";
import { Dialog, CodeBottle, PartyBar } from "./CodeControls";
import { CodeLists } from "./CodeLists";
import { CodeWeights } from "./CodeWeights";
import {
  CODE_CATEGORIES,
  validateCodePolicyProfile,
  type CodePolicyPreset,
  type CodePolicyProfile,
} from "./codeModel";
import {
  changeLibrary,
  newCodePreset,
  prepareLibrary,
  readCodeParty,
  type PresetAction,
  type PresetLibrary,
} from "./codePresets";
import { modes, type Mode } from "./model";
import { message, type Plugin } from "./plugin";

interface Editor {
  original: CodePolicyPreset;
  draft: CodePolicyPreset;
  library: PresetLibrary;
  creating: boolean;
}

interface PanelProps {
  plugin: Plugin;
  visible: boolean;
  active: boolean;
  theme: string;
  onBack: () => void;
}

export function CodePolicyPanel({ plugin, visible, active, theme, onBack }: PanelProps) {
  const cache = useQueryClient();
  const { port, codePolicy, online } = plugin;
  const [mode, setMode] = useState<Mode>("nether1");
  const [editor, setEditor] = useState<Editor>();
  const [pendingSelection, setPendingSelection] = useState<string>();
  const [copyId, setCopyId] = useState<string>();
  const [confirm, setConfirm] = useState<"discard" | CodePolicyPreset>();
  const [notice, setNotice] = useState("");
  const panel = useRef<HTMLDivElement>(null);
  const data = codePolicy.data;
  const library = useMemo(
    () =>
      data?.profiles?.nether1 && data.profiles.nether2 && Array.isArray(data.presets)
        ? prepareLibrary(data)
        : undefined,
    [data],
  );
  const current = editor?.library ?? library;
  const items = current?.presets.filter((item) => item.sourceMode === mode) ?? [];
  const activeId = pendingSelection ?? current?.activePresetIds[mode];
  const other = mode === "nether1" ? "nether2" : "nether1";
  const draft = editor?.draft;
  const dirty = editor && (editor.creating || stringify(editor.original) !== stringify(editor.draft));
  const nameError = !draft
    ? ""
    : !draft.name.trim()
      ? "请输入预设名称。"
      : items.some((p) => p.id !== draft.id && p.name === draft.name.trim())
        ? "这个深渊已有同名预设。"
        : "";
  const validation = useMemo(
    () => draft && validateCodePolicyProfile(draft.profile, mode, plugin.codeCatalog.data),
    [draft, mode, plugin.codeCatalog.data],
  );
  const party = readCodeParty(online && !plugin.navMap.isError ? plugin.navMap.data : undefined, mode);
  const partyBar = <PartyBar plugin={plugin} mode={mode} slots={party.slots} />;
  const save = useMutation({
    mutationFn: ({ doc }: { doc: PresetLibrary; notice: string }) => plugin.client.saveCodePolicy(doc),
    onSuccess: (response, variables) => {
      cache.setQueryData([port, "codePolicy"], response.document);
      setEditor(undefined);
      setNotice(variables.notice);
    },
    onError: () => {
      panel.current?.scrollTo(0, 0);
      void codePolicy.refetch();
    },
    onSettled: () => setPendingSelection(undefined),
  });
  const stale = !!editor && editor.library.updatedAtUtc !== data?.updatedAtUtc;
  const locked = !online || !data?.activePresetIds || !library || save.isPending || stale;
  const cannotSave = locked || !!nameError || !!validation?.errors.length;

  function persist(action: PresetAction, text: string) {
    if (!current || locked) return;
    setCopyId(undefined);
    setConfirm(undefined);
    setNotice("");
    if (action.type === "select") setPendingSelection(action.id);
    save.mutate({ doc: changeLibrary(current, action), notice: text });
  }
  function edit(item?: CodePolicyPreset) {
    if (!library) return;
    const original = item ?? newCodePreset(library.presets, mode);
    setCopyId(undefined);
    save.reset();
    setNotice("");
    setEditor({ library, original, draft: original, creating: !item });
  }
  function change(profile: CodePolicyProfile) {
    if (editor) setEditor({ ...editor, draft: { ...editor.draft, profile } });
  }
  function saveDraft() {
    if (draft && !cannotSave)
      persist({ type: "save", mode, preset: draft }, "已保存「" + draft.name.trim() + "」");
  }
  function discard() {
    setConfirm(undefined);
    setEditor(undefined);
    save.reset();
  }
  function back() {
    if (save.isPending) return;
    if (dirty) setConfirm("discard");
    else if (editor) discard();
    else {
      setCopyId(undefined);
      save.reset();
      onBack();
    }
  }

  useEffect(() => {
    if (!visible || !active) return;
    function escape(event: KeyboardEvent) {
      if (
        event.defaultPrevented ||
        event.isComposing ||
        event.key !== "Escape" ||
        event.target instanceof HTMLOptionElement ||
        document.querySelector("dialog[open]")
      )
        return;
      event.preventDefault();
      if (copyId) setCopyId(undefined);
      else back();
    }
    document.addEventListener("keydown", escape);
    return () => document.removeEventListener("keydown", escape);
  });
  useEffect(() => {
    if (!notice) return;
    const id = setTimeout(() => setNotice(""), 2400);
    return () => clearTimeout(id);
  }, [notice]);
  const editingId = draft?.id;
  useEffect(() => {
    if (!visible) return;
    panel.current?.scrollTo(0, 0);
    if (editingId) {
      if (editor?.creating) panel.current?.querySelector<HTMLInputElement>("#preset-name")?.select();
      else panel.current?.querySelector<HTMLButtonElement>(".back")?.focus({ preventScroll: true });
    }
  }, [editingId, visible, mode]);

  if (!visible) return null;
  const title = editor ? (editor.creating ? "新建预设" : "编辑预设") : "代码抓取规则";
  const backLabel = editor ? "返回预设列表" : "返回";
  const deletion = confirm && confirm !== "discard" ? confirm : undefined;
  const index = items.findIndex((item) => item === deletion);
  const next = items[index + 1] ?? items[index - 1];
  const deleteNote =
    deletion?.id !== activeId
      ? ""
      : next
        ? "删除后将选用「" + next.name + "」。"
        : "删除后此深渊将使用默认抓取规则。";
  const error = !online
    ? "未连接游戏，暂时无法保存预设。"
    : codePolicy.error
      ? message(codePolicy.error)
      : save.error
        ? message(save.error)
        : stale
          ? "预设已更新，请返回列表后重新编辑。"
          : data && !data.activePresetIds
            ? "请更新并重启游戏插件以使用分深渊预设。"
            : "";

  return (
    <div className="ac-code ac-configbody" ref={panel} data-theme={theme}>
      <header className="policy-header row">
        <button
          className="btn back"
          aria-label={backLabel}
          title={backLabel + " (Esc)"}
          onClick={back}
          disabled={save.isPending}
        >
          {theme === "game" ? (
            <svg viewBox="0 0 30 32" aria-hidden="true">
              <path d="M0 16 21 0v8l-7 8 7 8v8zM16 16l7-7 7 7-7 7z" />
            </svg>
          ) : (
            <>
              <ArrowLeft size={16} />
              返回
            </>
          )}
        </button>
        <h1>{title}</h1>
        <span className="space" />
        {editor ? (
          <div className="row">
            {dirty && <span id="dirty">未保存</span>}
            <button
              className="btn"
              title="还原至打开时的配置"
              disabled={!dirty || save.isPending}
              onClick={() => setEditor({ ...editor, draft: editor.original })}
            >
              还原
            </button>
            <button className="btn primary" id="save" disabled={cannotSave} onClick={saveDraft}>
              <Save className="ico" />
              {save.isPending ? "保存中" : "保存预设"}
            </button>
          </div>
        ) : (
          <button className="btn primary" disabled={locked} onClick={() => edit()}>
            <Plus className="ico" />
            新建预设
          </button>
        )}
      </header>

      <section aria-label="代码抓取规则" aria-busy={save.isPending}>
        {error && (
          <div className="status-line" role="alert">
            {error}
            {online && !editor && (
              <button
                onClick={() => {
                  save.reset();
                  void codePolicy.refetch();
                }}
              >
                重新载入
              </button>
            )}
          </div>
        )}
        {editor && draft ? (
          <fieldset disabled={save.isPending}>
            <div className="row name-row">
              <label htmlFor="preset-name">预设名称</label>
              <input
                type="text"
                id="preset-name"
                maxLength={32}
                required
                autoComplete="off"
                value={draft.name}
                aria-invalid={!!nameError}
                aria-describedby={nameError ? "name-error" : undefined}
                onChange={(event) => setEditor({ ...editor, draft: { ...draft, name: event.target.value } })}
              />
              <strong id="editor-mode">{modes[mode]}</strong>
            </div>
            {nameError && (
              <p id="name-error" role="alert">
                {nameError}
              </p>
            )}
            <CodeLists plugin={plugin} mode={mode} profile={draft.profile} change={change} />
            {partyBar}
            <CodeWeights mode={mode} profile={draft.profile} change={change} party={party} />
            {validation && validation.errors.length > 0 && (
              <p id="validation" role="alert">
                {validation.errors.join(" · ")}
              </p>
            )}
            {validation && !validation.errors.length && validation.warnings.length > 0 && (
              <p className="warning" id="validation">
                {validation.warnings.join(" · ")}
              </p>
            )}
          </fieldset>
        ) : (
          <section aria-label="抓取预设">
            <div className="control-row row">
              <div className="seg modes" role="group" aria-label="选择深渊模式">
                {(["nether1", "nether2"] as const).map((value) => (
                  <button
                    key={value}
                    aria-pressed={mode === value}
                    disabled={save.isPending}
                    onClick={() => {
                      setMode(value);
                      setCopyId(undefined);
                    }}
                  >
                    {modes[value]}
                  </button>
                ))}
              </div>
              <span className="quiet">自动驾驶使用所选预设</span>
            </div>
            <div id="preset-list" role="radiogroup" aria-label={modes[mode] + "预设"}>
              {!items.length && !error && (
                <p className="empty">{library ? "暂无预设，自动驾驶使用默认规则。" : "正在读取预设…"}</p>
              )}
              {items.map((item) => {
                const { id, name, profile } = item;
                const copying = copyId === id;
                return (
                  <div className="preset-row" key={id}>
                    <label className="pick-one" title={"选用「" + name + "」"}>
                      <input
                        type="radio"
                        name="active-preset"
                        aria-label={"选用" + name}
                        value={id}
                        checked={activeId === id}
                        disabled={locked}
                        onChange={() => persist({ type: "select", mode, id }, "已选用「" + name + "」")}
                      />
                    </label>
                    <button
                      className="open-preset"
                      aria-label={"编辑" + name}
                      title={item.description || "编辑「" + name + "」"}
                      disabled={save.isPending}
                      onClick={() => edit(item)}
                    >
                      <span className="preset-info">
                        <strong>{name}</strong>
                        <span className="preset-meta">
                          <span
                            className="bottles"
                            title={
                              CODE_CATEGORIES.filter((c) => profile.allowedCategories.includes(c.value))
                                .map((c) => c.label)
                                .join("、") || "未选择颜色"
                            }
                          >
                            {CODE_CATEGORIES.map((c) => (
                              <CodeBottle
                                key={c.value}
                                category={c.value}
                                omitted={!profile.allowedCategories.includes(c.value)}
                              />
                            ))}
                          </span>
                          <span className="pin-total">Pin {profile.pinIds.length}</span>
                          <span className="ban-total">Ban {profile.banIds.length}</span>
                        </span>
                      </span>
                      <ChevronRight className="ico" />
                    </button>
                    <div className="row-tools">
                      <button
                        className="btn copy-preset"
                        aria-label={"复制" + name}
                        aria-expanded={copying}
                        disabled={locked}
                        onClick={() => setCopyId(copying ? undefined : id)}
                      >
                        <Copy className="ico" />
                        复制
                        <ChevronDown className="ico" />
                      </button>
                      <button
                        className="icon-btn delete-preset"
                        title="删除预设"
                        aria-label={"删除" + name}
                        disabled={locked}
                        onClick={() => {
                          setCopyId(undefined);
                          setConfirm(item);
                        }}
                      >
                        <Trash2 className="ico" />
                      </button>
                    </div>
                    {copying && library && (
                      <div className="copy-to">
                        <span>复制到</span>
                        {([mode, other] as const).map((target) => (
                          <button
                            key={target}
                            className="btn"
                            disabled={locked}
                            onClick={() => {
                              const preset = newCodePreset(library.presets, target, item);
                              persist(
                                { type: "save", mode: target, preset },
                                mode === target
                                  ? "已创建「" + preset.name + "」"
                                  : "已复制到" + modes[target] + "，副本不含 Pin 和 Ban",
                              );
                            }}
                          >
                            {target === mode ? "当前深渊" : modes[target]}
                          </button>
                        ))}
                        <small>跨深渊复制不含 Pin 和 Ban</small>
                        <button
                          className="icon-btn space"
                          aria-label="取消复制"
                          onClick={() => setCopyId(undefined)}
                        >
                          <X className="ico" />
                        </button>
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
            {partyBar}
          </section>
        )}
      </section>
      {notice && (
        <div role="status" id="toast">
          {notice}
        </div>
      )}
      {confirm && (
        <Dialog title={deletion ? "删除预设" : "尚未保存"} close={() => setConfirm(undefined)}>
          <header>
            <h2>{deletion ? "删除预设" : "尚未保存"}</h2>
          </header>
          <p className="confirm-body">
            {deletion
              ? "删除" + modes[mode] + "的「" + deletion.name + "」？" + deleteNote
              : "返回预设列表前，是否保存本次修改？"}
          </p>
          <footer className="row confirm-footer">
            <button className="btn" onClick={() => setConfirm(undefined)}>
              取消
            </button>
            {deletion ? (
              <button
                className="btn remove-now"
                disabled={locked}
                onClick={() =>
                  persist({ type: "delete", mode, id: deletion.id }, "已删除「" + deletion.name + "」")
                }
              >
                确认删除
              </button>
            ) : (
              <>
                <button className="btn remove-now" onClick={discard}>
                  放弃修改
                </button>
                <button className="btn primary" disabled={cannotSave} onClick={saveDraft}>
                  保存并返回
                </button>
              </>
            )}
          </footer>
        </Dialog>
      )}
    </div>
  );
}
