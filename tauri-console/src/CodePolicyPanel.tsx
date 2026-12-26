import { useEffect, useMemo, useRef, useState } from "react";
import { useQueryClient } from "@tanstack/react-query";
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  BookmarkPlus,
  Copy,
  Info,
  Play,
  RotateCcw,
  Save,
  ShieldAlert,
  Trash2,
  X,
} from "lucide-react";
import {
  CODE_CATEGORIES,
  CODE_EFFECT_META,
  SPECIAL_CODE_NOTES,
  cloneCodePolicyProfile,
  extractCatalogCardTags,
  validateCodePolicyProfile,
  type CodeCatalogEntry,
  type CodePolicyDocument,
  type CodePolicyPreset,
  type CodePolicyProfile,
} from "./codeModel";
import { CodeSandbox, describePartyMemberSystem } from "./CodeSandbox";
import { modes, normalizeNavState, type Id, type Mode } from "./model";
import { message, type Plugin } from "./plugin";
import { Toggle } from "./ui";

const CATALOG_RENDER_CAP = 60;

interface NumericFieldProps {
  id?: string;
  value: number;
  ariaLabel: string;
  min?: number;
  max?: number;
  step?: number;
  disabled?: boolean;
  className?: string;
  onChange: (value: number) => void;
}

function NumericField({
  id,
  value,
  ariaLabel,
  min,
  max,
  step = 0.1,
  disabled,
  className,
  onChange,
}: NumericFieldProps) {
  const [text, setText] = useState(() => (Number.isFinite(value) ? String(value) : ""));
  const focusedRef = useRef(false);

  useEffect(() => {
    if (!focusedRef.current) {
      setText(Number.isFinite(value) ? String(value) : "");
    }
  }, [value]);

  return (
    <input
      id={id}
      type="number"
      aria-label={ariaLabel}
      className={className}
      min={min}
      max={max}
      step={step}
      disabled={disabled}
      value={text}
      onFocus={() => {
        focusedRef.current = true;
      }}
      onChange={(e) => {
        const next = e.target.value;
        setText(next);
        if (next === "" || next === "-" || next === "." || next === "-.") return;
        const parsed = Number(next);
        if (Number.isFinite(parsed)) {
          onChange(parsed);
        }
      }}
      onBlur={() => {
        focusedRef.current = false;
        if (text.trim() === "" || text === "-" || text === "." || text === "-.") {
          setText(Number.isFinite(value) ? String(value) : "0");
          return;
        }
        const parsed = Number(text);
        if (Number.isFinite(parsed)) {
          onChange(parsed);
          setText(String(parsed));
        } else {
          setText(Number.isFinite(value) ? String(value) : "0");
        }
      }}
    />
  );
}

function formatSourceModeTag(sourceMode: Mode | null | undefined): string {
  if (sourceMode === "nether1") return "[第一深渊]";
  if (sourceMode === "nether2") return "[第二深渊]";
  return "[通用]";
}

function makePresetId(): string {
  return `preset-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 6)}`;
}

function getCategoryAccent(category: number): "red" | "yellow" | "blue" | "purple" | undefined {
  return CODE_CATEGORIES.find((c) => c.value === category)?.accent;
}

export interface CodePolicyPanelProps {
  plugin: Plugin;
  visible: boolean;
}

export function CodePolicyPanel({ plugin, visible }: CodePolicyPanelProps) {
  const queryClient = useQueryClient();
  const [mode, setMode] = useState<Mode>("nether1");
  const [drafts, setDrafts] = useState<Partial<Record<Mode, CodePolicyProfile>>>({});
  const [dirty, setDirty] = useState<Record<Mode, boolean>>({ nether1: false, nether2: false });
  const [serverWarnings, setServerWarnings] = useState<Record<Mode, string[]>>({
    nether1: [],
    nether2: [],
  });
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [flash, setFlash] = useState<string | null>(null);

  // Copy panel state
  const [copyOpen, setCopyOpen] = useState(false);
  const [copyClearLists, setCopyClearLists] = useState(false);

  // Preset panel state
  const [selectedPresetId, setSelectedPresetId] = useState<string>("");
  const [applyClearLists, setApplyClearLists] = useState(false);
  const [newPresetOpen, setNewPresetOpen] = useState(false);
  const [newPresetName, setNewPresetName] = useState("");
  const [newPresetDesc, setNewPresetDesc] = useState("");
  const [newPresetSource, setNewPresetSource] = useState<"current" | "generic">("current");
  const [deletePresetConfirm, setDeletePresetConfirm] = useState(false);

  // Code browser search
  const [search, setSearch] = useState("");

  const policyDoc = plugin.codePolicy.data;
  const catalog = plugin.codeCatalog.data;
  const presets = plugin.codePresets.data?.items ?? [];

  // Keep per-mode drafts synchronized with server data when not dirty.
  useEffect(() => {
    if (!policyDoc?.profiles) return;
    setDrafts((prev) => {
      let changed = false;
      const next = { ...prev };
      for (const m of ["nether1", "nether2"] as const) {
        const serverProfile = policyDoc.profiles[m];
        if (!serverProfile) continue;
        if (!dirty[m] || !next[m]) {
          next[m] = cloneCodePolicyProfile(serverProfile);
          changed = true;
        }
      }
      return changed ? next : prev;
    });
  }, [policyDoc, dirty]);

  // Keep preset selection valid.
  useEffect(() => {
    if (presets.length === 0) {
      if (selectedPresetId) setSelectedPresetId("");
      return;
    }
    if (!selectedPresetId || !presets.some((p) => p.id === selectedPresetId)) {
      setSelectedPresetId(presets[0].id);
    }
  }, [presets, selectedPresetId]);

  const draft = drafts[mode] ?? (policyDoc?.profiles[mode] ? cloneCodePolicyProfile(policyDoc.profiles[mode]) : undefined);
  const otherMode: Mode = mode === "nether1" ? "nether2" : "nether1";

  // Strictly filter catalog.codes to active mode; NEVER read catalog.categorySkills.
  const modeEntries = useMemo<CodeCatalogEntry[]>(() => {
    if (!catalog?.codes) return [];
    return catalog.codes
      .filter((entry) => (entry.modeKey ?? "").trim().toLowerCase() === mode)
      .sort((a, b) => a.category - b.category || Number(a.id) - Number(b.id));
  }, [catalog, mode]);

  const entryById = useMemo(() => {
    const map = new Map<string, CodeCatalogEntry>();
    for (const entry of modeEntries) {
      map.set(String(entry.id), entry);
    }
    return map;
  }, [modeEntries]);

  const filteredCatalog = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return modeEntries;
    return modeEntries.filter((entry) => {
      const tags = extractCatalogCardTags(entry);
      return (
        String(entry.id).includes(q) ||
        entry.name.toLowerCase().includes(q) ||
        entry.categoryLabel.toLowerCase().includes(q) ||
        entry.rarityLabel.toLowerCase().includes(q) ||
        tags.domain.toLowerCase().includes(q) ||
        tags.systemLabel.toLowerCase().includes(q) ||
        tags.positionLabel.toLowerCase().includes(q) ||
        tags.erosionLabel.toLowerCase().includes(q)
      );
    });
  }, [modeEntries, search]);

  const validation = useMemo(
    () => (draft ? validateCodePolicyProfile(draft, mode, catalog) : { errors: [], warnings: [] }),
    [draft, mode, catalog],
  );

  const mergedWarnings = useMemo(() => {
    const out: string[] = [];
    const seen = new Set<string>();
    for (const w of [...validation.warnings, ...serverWarnings[mode]]) {
      if (!w || seen.has(w)) continue;
      seen.add(w);
      out.push(w);
    }
    return out;
  }, [validation.warnings, serverWarnings, mode]);

  const livePartyStats = useMemo(() => {
    const mapData = plugin.navMap.data;
    if (!mapData || mapData.mode !== mode) return null;
    const members = (mapData.telemetry?.partyMembers ?? []).filter(
      (m) => Number(m.characterId) > 0 && (m.partyPosition === 1 || m.partyPosition === 2),
    );
    if (members.length === 0) return null;
    let passion = 0;
    let impact = 0;
    let front = 0;
    let back = 0;
    for (const m of members) {
      if (m.partyPosition === 1) front++;
      else back++;
      const sys = describePartyMemberSystem(m);
      if (sys === "情热") passion++;
      else if (sys === "冲击") impact++;
    }
    return { total: members.length, passion, impact, front, back };
  }, [plugin.navMap.data, mode]);

  if (!visible) return null;

  const updateDraft = (updater: (current: CodePolicyProfile) => CodePolicyProfile) => {
    setDrafts((prev) => {
      const base =
        prev[mode] ?? (policyDoc?.profiles[mode] ? cloneCodePolicyProfile(policyDoc.profiles[mode]) : undefined);
      if (!base) return prev;
      return { ...prev, [mode]: updater(cloneCodePolicyProfile(base)) };
    });
    setDirty((prev) => ({ ...prev, [mode]: true }));
    setActionError(null);
    setFlash(null);
  };

  const nav = plugin.status?.abyssNav;
  const navState = normalizeNavState(nav?.state);
  const observeOnly = !!nav?.codePickerObserveOnly;
  const needsResume = navState === "pausedneedcodepicker";

  const selectedPreset: CodePolicyPreset | undefined = presets.find((p) => p.id === selectedPresetId);

  const handleSave = async () => {
    if (!draft || !plugin.online || validation.errors.length > 0 || !dirty[mode]) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      const res = await plugin.client.saveCodePolicyProfile(mode, draft);
      queryClient.setQueryData<CodePolicyDocument>([plugin.port, "codePolicy"], (old) =>
        old
          ? {
              ...old,
              profiles: {
                ...old.profiles,
                [res.mode]: cloneCodePolicyProfile(res.profile),
              },
            }
          : old,
      );
      setDrafts((prev) => ({ ...prev, [res.mode]: cloneCodePolicyProfile(res.profile) }));
      setDirty((prev) => ({ ...prev, [res.mode]: false }));
      setServerWarnings((prev) => ({ ...prev, [res.mode]: res.warnings ?? [] }));
      setFlash(`已保存${modes[res.mode]}代码抓取策略`);
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleRevert = () => {
    const serverProfile = policyDoc?.profiles[mode];
    if (!serverProfile) return;
    setDrafts((prev) => ({ ...prev, [mode]: cloneCodePolicyProfile(serverProfile) }));
    setDirty((prev) => ({ ...prev, [mode]: false }));
    setServerWarnings((prev) => ({ ...prev, [mode]: [] }));
    setActionError(null);
    setFlash(`已还原${modes[mode]}为服务器配置`);
  };

  const handleCopy = async () => {
    if (!plugin.online) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      const res = await plugin.client.copyCodePolicy(mode, otherMode, copyClearLists);
      queryClient.setQueryData<CodePolicyDocument>([plugin.port, "codePolicy"], res.document);
      setDrafts((prev) => ({ ...prev, [res.targetMode]: cloneCodePolicyProfile(res.profile) }));
      setDirty((prev) => ({ ...prev, [res.targetMode]: false }));
      setServerWarnings((prev) => ({ ...prev, [res.targetMode]: res.warnings ?? [] }));
      setCopyOpen(false);
      setFlash(
        `已复制权重到${modes[res.targetMode]}（已保留目标启用状态${copyClearLists ? "，已清空目标白/黑名单" : "与白/黑名单"}）`,
      );
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleApplyPreset = async () => {
    if (!plugin.online || !selectedPreset) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      const res = await plugin.client.applyCodePreset(selectedPreset.id, mode, applyClearLists);
      queryClient.setQueryData<CodePolicyDocument>([plugin.port, "codePolicy"], (old) =>
        old
          ? {
              ...old,
              profiles: {
                ...old.profiles,
                [res.targetMode]: cloneCodePolicyProfile(res.profile),
              },
            }
          : old,
      );
      void queryClient.invalidateQueries({ queryKey: [plugin.port, "codePolicy"] });
      setDrafts((prev) => ({ ...prev, [res.targetMode]: cloneCodePolicyProfile(res.profile) }));
      setDirty((prev) => ({ ...prev, [res.targetMode]: false }));
      setServerWarnings((prev) => ({ ...prev, [res.targetMode]: res.warnings ?? [] }));
      setFlash(`已将预设「${selectedPreset.name}」应用到${modes[res.targetMode]}（已保留目标启用状态）`);
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleCreatePreset = async () => {
    if (!plugin.online || !draft || !newPresetName.trim()) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      const preset: CodePolicyPreset = {
        id: makePresetId(),
        name: newPresetName.trim(),
        description: newPresetDesc.trim(),
        sourceMode: newPresetSource === "current" ? mode : null,
        profile: cloneCodePolicyProfile(draft),
      };
      const res = await plugin.client.createCodePreset(preset);
      await queryClient.invalidateQueries({ queryKey: [plugin.port, "codePresets"] });
      setSelectedPresetId(res.preset.id);
      setNewPresetOpen(false);
      setNewPresetName("");
      setNewPresetDesc("");
      setServerWarnings((prev) => ({ ...prev, [mode]: res.warnings ?? [] }));
      setFlash(`已另存预设「${res.preset.name}」`);
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleUpdatePreset = async () => {
    if (!plugin.online || !draft || !selectedPreset) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      const updated: CodePolicyPreset = {
        ...selectedPreset,
        profile: cloneCodePolicyProfile(draft),
      };
      const res = await plugin.client.updateCodePreset(selectedPreset.id, updated);
      await queryClient.invalidateQueries({ queryKey: [plugin.port, "codePresets"] });
      setServerWarnings((prev) => ({ ...prev, [mode]: res.warnings ?? [] }));
      setFlash(`已更新预设「${res.preset.name}」`);
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleDeletePreset = async () => {
    if (!plugin.online || !selectedPreset) return;
    setBusy(true);
    setActionError(null);
    setFlash(null);
    try {
      await plugin.client.deleteCodePreset(selectedPreset.id);
      await queryClient.invalidateQueries({ queryKey: [plugin.port, "codePresets"] });
      setDeletePresetConfirm(false);
      setFlash(`已删除预设「${selectedPreset.name}」`);
    } catch (err) {
      setActionError(err instanceof Error ? message(err) : String(err));
    } finally {
      setBusy(false);
    }
  };

  if (!draft) {
    return (
      <section className="ac-sheet ac-empty" aria-label="代码抓取规则">
        {!plugin.online
          ? "连接游戏后即可配置代码抓取策略"
          : plugin.codePolicy.isError
            ? `读取代码策略失败：${message(plugin.codePolicy.error as Error)}`
            : "正在读取代码抓取策略…"}
      </section>
    );
  }

  const pinSet = new Set(draft.pinIds.map((id) => String(id)));
  const banSet = new Set(draft.banIds.map((id) => String(id)));
  const conflictSet = new Set<string>();
  for (const id of pinSet) {
    if (banSet.has(id)) conflictSet.add(id);
  }

  const toggleCategory = (catValue: number) => {
    updateDraft((cur) => {
      const exists = cur.allowedCategories.includes(catValue);
      const next = exists
        ? cur.allowedCategories.filter((c) => c !== catValue)
        : [...cur.allowedCategories, catValue].sort((a, b) => a - b);
      return { ...cur, allowedCategories: next };
    });
  };

  const addPin = (id: Id) => {
    const key = String(id);
    updateDraft((cur) => ({
      ...cur,
      pinIds: cur.pinIds.some((x) => String(x) === key) ? cur.pinIds : [...cur.pinIds, id],
      banIds: cur.banIds.filter((x) => String(x) !== key),
    }));
  };

  const addBan = (id: Id) => {
    const key = String(id);
    updateDraft((cur) => ({
      ...cur,
      banIds: cur.banIds.some((x) => String(x) === key) ? cur.banIds : [...cur.banIds, id],
      pinIds: cur.pinIds.filter((x) => String(x) !== key),
    }));
  };

  const removePin = (id: Id) => {
    const key = String(id);
    updateDraft((cur) => ({ ...cur, pinIds: cur.pinIds.filter((x) => String(x) !== key) }));
  };

  const removeBan = (id: Id) => {
    const key = String(id);
    updateDraft((cur) => ({ ...cur, banIds: cur.banIds.filter((x) => String(x) !== key) }));
  };

  const movePin = (index: number, delta: -1 | 1) => {
    updateDraft((cur) => {
      const target = index + delta;
      if (target < 0 || target >= cur.pinIds.length) return cur;
      const next = [...cur.pinIds];
      const [item] = next.splice(index, 1);
      next.splice(target, 0, item);
      return { ...cur, pinIds: next };
    });
  };

  const renderAdaptiveCaption = (count: number, label: string) =>
    livePartyStats ? (
      <small>
        实时占比：{label} {count}/{livePartyStats.total} ={" "}
        <strong>{(count / livePartyStats.total).toFixed(2)}</strong>
      </small>
    ) : (
      <small>自适应（按主战人数占比）</small>
    );

  const visibleCatalog = filteredCatalog.slice(0, CATALOG_RENDER_CAP);

  return (
    <section className="ac-sheet ac-code-panel" aria-label="代码抓取规则">
      {/* 区块 1：顶部工具栏 */}
      <div className="ac-code-topbar">
        <div className="ac-code-toprow">
          <div className="ac-segment" role="group" aria-label="选择深渊模式">
            {(Object.keys(modes) as Mode[]).map((m) => (
              <button
                key={m}
                type="button"
                aria-pressed={m === mode}
                onClick={() => {
                  setMode(m);
                  setCopyOpen(false);
                  setActionError(null);
                  setFlash(null);
                }}
              >
                {modes[m]}
                {dirty[m] ? " *" : ""}
              </button>
            ))}
          </div>

          <div className="ac-code-switch-group">
            <Toggle
              active={draft.enabled}
              label={`${modes[mode]}自动抓码开关`}
              onToggle={() => updateDraft((cur) => ({ ...cur, enabled: !cur.enabled }))}
            />
            <strong>自动抓码</strong>
          </div>

          <div className="ac-code-switch-group">
            <Toggle
              active={observeOnly}
              label="观察模式"
              disabled={!plugin.online || !nav || plugin.navControls.isPending}
              onToggle={() => plugin.navControls.mutate({ codePickerObserveOnly: !observeOnly })}
            />
            <span>观察模式</span>
          </div>

          {needsResume && (
            <button
              type="button"
              className="ac-outline ac-code-btn-sm"
              disabled={!plugin.online || plugin.resumeCodePicker.isPending}
              onClick={() => plugin.resumeCodePicker.mutate()}
            >
              <Play size={13} />
              恢复抓码
            </button>
          )}

          <span className="ac-space" />

          {dirty[mode] && <span className="ac-code-dirty">未保存修改</span>}

          <button
            type="button"
            className="ac-outline ac-code-btn-sm"
            disabled={!dirty[mode] || busy}
            onClick={handleRevert}
          >
            <RotateCcw size={13} />
            还原
          </button>

          <button
            type="button"
            className="ac-cta ac-code-btn-sm"
            disabled={!plugin.online || validation.errors.length > 0 || !dirty[mode] || busy}
            onClick={() => void handleSave()}
          >
            <Save size={13} />
            {busy ? "保存中…" : "保存更改"}
          </button>

          <button
            type="button"
            className="ac-outline ac-code-btn-sm"
            disabled={!plugin.online || busy}
            aria-expanded={copyOpen}
            onClick={() => setCopyOpen((v) => !v)}
          >
            <Copy size={13} />
            复制权重到另一深渊
          </button>
        </div>

        {mode === "nether2" && (
          <div className="ac-code-hint">第二深渊自动抓码可独立于自动寻路运行</div>
        )}

        {copyOpen && (
          <div className="ac-code-subpanel" role="region" aria-label="复制权重确认">
            <div>
              仅复制权重与高级参数（至 <strong>{modes[otherMode]}</strong>），保留目标模式的启用状态；默认保留目标白/黑名单。
            </div>
            <div className="ac-code-subpanel-row">
              <label className="ac-line" style={{ cursor: "pointer" }}>
                <input
                  type="checkbox"
                  checked={copyClearLists}
                  onChange={(e) => setCopyClearLists(e.target.checked)}
                />
                同时清空目标模式的白/黑名单
              </label>
              <span className="ac-space" />
              <button
                type="button"
                className="ac-outline ac-code-btn-sm"
                disabled={busy}
                onClick={() => setCopyOpen(false)}
              >
                取消
              </button>
              <button
                type="button"
                className="ac-cta ac-code-btn-sm"
                disabled={!plugin.online || busy}
                onClick={() => void handleCopy()}
              >
                确认复制到{modes[otherMode]}
              </button>
            </div>
          </div>
        )}

        {/* 预设管理栏 */}
        <div className="ac-code-presets" aria-label="预设管理">
          <strong>预设</strong>
          <select
            aria-label="选择策略预设"
            value={selectedPresetId}
            onChange={(e) => {
              setSelectedPresetId(e.target.value);
              setDeletePresetConfirm(false);
            }}
            disabled={presets.length === 0}
          >
            {presets.length === 0 ? (
              <option value="">（暂无预设）</option>
            ) : (
              presets.map((p) => (
                <option key={p.id} value={p.id} title={p.description}>
                  {formatSourceModeTag(p.sourceMode)} {p.name}
                </option>
              ))
            )}
          </select>

          <label className="ac-line" style={{ cursor: "pointer", fontSize: 11 }}>
            <input
              type="checkbox"
              checked={applyClearLists}
              onChange={(e) => setApplyClearLists(e.target.checked)}
            />
            应用时清空白/黑名单
          </label>

          <button
            type="button"
            className="ac-outline ac-code-btn-sm"
            disabled={!plugin.online || !selectedPreset || busy}
            onClick={() => void handleApplyPreset()}
          >
            应用预设
          </button>

          <button
            type="button"
            className="ac-outline ac-code-btn-sm"
            disabled={!plugin.online || busy}
            onClick={() => {
              setNewPresetOpen((v) => !v);
              setDeletePresetConfirm(false);
            }}
          >
            <BookmarkPlus size={13} />
            另存为新预设
          </button>

          <button
            type="button"
            className="ac-outline ac-code-btn-sm"
            disabled={!plugin.online || !selectedPreset || validation.errors.length > 0 || busy}
            onClick={() => void handleUpdatePreset()}
          >
            更新当前预设
          </button>

          <button
            type="button"
            className="ac-outline ac-code-btn-sm ac-danger"
            disabled={!plugin.online || !selectedPreset || busy}
            onClick={() => {
              setDeletePresetConfirm((v) => !v);
              setNewPresetOpen(false);
            }}
          >
            <Trash2 size={13} />
            删除预设
          </button>
        </div>

        {newPresetOpen && (
          <div className="ac-code-subpanel" role="region" aria-label="另存为新预设">
            <div className="ac-code-subpanel-row">
              <input
                type="text"
                aria-label="预设名称"
                placeholder="预设名称（必填）"
                value={newPresetName}
                onChange={(e) => setNewPresetName(e.target.value)}
                style={{ flex: "1 1 160px" }}
              />
              <input
                type="text"
                aria-label="预设说明"
                placeholder="预设说明（可选）"
                value={newPresetDesc}
                onChange={(e) => setNewPresetDesc(e.target.value)}
                style={{ flex: "2 1 220px" }}
              />
              <select
                aria-label="预设来源模式"
                value={newPresetSource}
                onChange={(e) => setNewPresetSource(e.target.value as "current" | "generic")}
              >
                <option value="current">绑定 {modes[mode]}</option>
                <option value="generic">通用（无模式绑定）</option>
              </select>
            </div>
            <div className="ac-code-subpanel-row">
              <span className="ac-space" />
              <button
                type="button"
                className="ac-outline ac-code-btn-sm"
                onClick={() => setNewPresetOpen(false)}
              >
                取消
              </button>
              <button
                type="button"
                className="ac-cta ac-code-btn-sm"
                disabled={!plugin.online || !newPresetName.trim() || validation.errors.length > 0 || busy}
                onClick={() => void handleCreatePreset()}
              >
                保存预设
              </button>
            </div>
          </div>
        )}

        {deletePresetConfirm && selectedPreset && (
          <div className="ac-code-subpanel" role="region" aria-label="删除预设确认">
            <div className="ac-code-subpanel-row">
              <span>
                确认删除预设「<strong>{selectedPreset.name}</strong>」？
              </span>
              <span className="ac-space" />
              <button
                type="button"
                className="ac-outline ac-code-btn-sm"
                onClick={() => setDeletePresetConfirm(false)}
              >
                取消
              </button>
              <button
                type="button"
                className="ac-outline ac-code-btn-sm ac-danger"
                disabled={busy}
                onClick={() => void handleDeletePreset()}
              >
                确认删除
              </button>
            </div>
          </div>
        )}
      </div>

      {/* 校验与反馈提示栏 */}
      {(actionError || validation.errors.length > 0) && (
        <div className="ac-code-banner ac-code-banner-error" role="alert">
          <div className="ac-line">
            <ShieldAlert size={14} />
            <strong>{actionError ? "操作失败" : "存在校验错误（已禁止保存）"}</strong>
          </div>
          <ul>
            {actionError && <li>{actionError}</li>}
            {validation.errors.map((err, i) => (
              <li key={i}>{err}</li>
            ))}
          </ul>
        </div>
      )}

      {mergedWarnings.length > 0 && (
        <div className="ac-code-banner ac-code-banner-warn" role="status">
          <div className="ac-line">
            <AlertTriangle size={14} />
            <strong>提示与警告</strong>
          </div>
          <ul>
            {mergedWarnings.map((w, i) => (
              <li key={i}>{w}</li>
            ))}
          </ul>
        </div>
      )}

      {flash && (
        <div className="ac-code-banner ac-code-banner-ok" role="status">
          <span>{flash}</span>
          <button
            type="button"
            className="ac-square"
            aria-label="关闭提示"
            style={{ width: 24, minHeight: 24 }}
            onClick={() => setFlash(null)}
          >
            <X size={13} />
          </button>
        </div>
      )}

      {/* 区块 2：门禁与特例区 */}
      <section className="ac-code-section" aria-label="门禁与特例">
        <div className="ac-code-sec-head">
          <h4>门禁与特例</h4>
          <label className="ac-line" style={{ fontSize: 12, cursor: "pointer" }}>
            <input
              type="checkbox"
              checked={draft.pinOverridesColorGate}
              onChange={(e) =>
                updateDraft((cur) => ({ ...cur, pinOverridesColorGate: e.target.checked }))
              }
            />
            必抓白名单优先级高于颜色门禁
          </label>
        </div>

        <div className="ac-code-cats" role="group" aria-label="允许抓取颜色分类">
          {CODE_CATEGORIES.map((cat) => {
            const active = draft.allowedCategories.includes(cat.value);
            return (
              <button
                key={cat.value}
                type="button"
                className="ac-code-cat-chip"
                data-accent={cat.accent}
                aria-pressed={active}
                onClick={() => toggleCategory(cat.value)}
              >
                <span className="ac-code-dot" data-accent={cat.accent} />
                {cat.label}
              </button>
            );
          })}
          {draft.allowedCategories.length === 0 && (
            <span className="ac-code-tag" data-tone="warn">
              未勾选颜色：将过滤所有非豁免卡
            </span>
          )}
        </div>

        <div className="ac-code-callout">
          <Info size={14} style={{ marginTop: 2 }} />
          <span>
            侵蚀修正卡 <strong>30024 / 130024</strong> 默认 0 分，如需主动抓取与防满槽误删请加入必抓白名单（Pin）
          </span>
        </div>

        {conflictSet.size > 0 && (
          <div className="ac-code-callout ac-code-callout-warn" role="alert">
            <AlertTriangle size={14} style={{ marginTop: 2 }} />
            <span>
              检测到 Pin 与 Ban 冲突 ID：{Array.from(conflictSet).join("、")}。请点击下方列表中的「移除 Pin」或「移除 Ban」解决冲突。
            </span>
          </div>
        )}

        <div className="ac-code-lists-grid">
          <div className="ac-code-list-box">
            <div className="ac-code-list-head">
              <strong>必抓白名单（Pin · {draft.pinIds.length}）</strong>
              <small>按顺序优先</small>
            </div>
            <div className="ac-code-chip-list">
              {draft.pinIds.length === 0 ? (
                <div className="ac-code-empty-inline">暂无 Pin 代码</div>
              ) : (
                draft.pinIds.map((id, idx) => {
                  const key = String(id);
                  const entry = entryById.get(key);
                  const isConflict = conflictSet.has(key);
                  const isWrongMode = !!catalog?.available && !entry;
                  return (
                    <div
                      className="ac-code-list-item"
                      key={key}
                      data-conflict={isConflict || isWrongMode ? "true" : undefined}
                    >
                      <span className="ac-code-tag" data-tone="key">
                        #{idx + 1}
                      </span>
                      {entry && (
                        <span className="ac-code-dot" data-accent={getCategoryAccent(entry.category)} />
                      )}
                      <span className="ac-code-id">{key}</span>
                      <span className="ac-code-list-name" title={entry?.name}>
                        {entry?.name ?? (isWrongMode ? "不属于当前模式" : "未知代码")}
                      </span>
                      {isConflict && (
                        <span className="ac-code-tag" data-tone="danger">
                          冲突
                        </span>
                      )}
                      <button
                        type="button"
                        className="ac-square"
                        aria-label={`上移 ${key}`}
                        title="上移"
                        disabled={idx === 0}
                        style={{ width: 24, minHeight: 24 }}
                        onClick={() => movePin(idx, -1)}
                      >
                        <ArrowUp size={12} />
                      </button>
                      <button
                        type="button"
                        className="ac-square"
                        aria-label={`下移 ${key}`}
                        title="下移"
                        disabled={idx === draft.pinIds.length - 1}
                        style={{ width: 24, minHeight: 24 }}
                        onClick={() => movePin(idx, 1)}
                      >
                        <ArrowDown size={12} />
                      </button>
                      <button
                        type="button"
                        className={isConflict ? "ac-outline ac-code-btn-sm ac-danger" : "ac-square"}
                        aria-label={`移除 Pin ${key}`}
                        style={isConflict ? undefined : { width: 24, minHeight: 24 }}
                        onClick={() => removePin(id)}
                      >
                        {isConflict ? "移除 Pin" : <X size={12} />}
                      </button>
                    </div>
                  );
                })
              )}
            </div>
          </div>

          <div className="ac-code-list-box">
            <div className="ac-code-list-head">
              <strong>黑名单（Ban · {draft.banIds.length}）</strong>
              <small>常规池剔除</small>
            </div>
            <div className="ac-code-chip-list">
              {draft.banIds.length === 0 ? (
                <div className="ac-code-empty-inline">暂无 Ban 代码</div>
              ) : (
                draft.banIds.map((id) => {
                  const key = String(id);
                  const entry = entryById.get(key);
                  const isConflict = conflictSet.has(key);
                  const isWrongMode = !!catalog?.available && !entry;
                  return (
                    <div
                      className="ac-code-list-item"
                      key={key}
                      data-conflict={isConflict || isWrongMode ? "true" : undefined}
                    >
                      {entry && (
                        <span className="ac-code-dot" data-accent={getCategoryAccent(entry.category)} />
                      )}
                      <span className="ac-code-id">{key}</span>
                      <span className="ac-code-list-name" title={entry?.name}>
                        {entry?.name ?? (isWrongMode ? "不属于当前模式" : "未知代码")}
                      </span>
                      {isConflict && (
                        <span className="ac-code-tag" data-tone="danger">
                          冲突
                        </span>
                      )}
                      <button
                        type="button"
                        className={isConflict ? "ac-outline ac-code-btn-sm ac-danger" : "ac-square"}
                        aria-label={`移除 Ban ${key}`}
                        style={isConflict ? undefined : { width: 24, minHeight: 24 }}
                        onClick={() => removeBan(id)}
                      >
                        {isConflict ? "移除 Ban" : <X size={12} />}
                      </button>
                    </div>
                  );
                })
              )}
            </div>
          </div>
        </div>

        {/* 可搜索目录浏览 */}
        <div className="ac-code-browser">
          <div className="ac-code-search-bar">
            <input
              type="search"
              aria-label="搜索当前模式代码目录"
              placeholder={`搜索${modes[mode]}代码（ID / 名称 / 颜色 / 标签：情热、冲击、前排、后排、负面、研究点、侵蚀修正）`}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <small>
              {catalog?.available
                ? `显示 ${visibleCatalog.length} / 共 ${filteredCatalog.length} 张匹配（目录共 ${modeEntries.length} 张）`
                : "代码目录尚未加载"}
            </small>
          </div>
          <div className="ac-code-catalog-scroll">
            {!catalog?.available ? (
              <div className="ac-code-empty-inline">等待游戏连接以加载当前模式代码目录</div>
            ) : visibleCatalog.length === 0 ? (
              <div className="ac-code-empty-inline">未找到匹配的代码卡</div>
            ) : (
              visibleCatalog.map((entry) => {
                const key = String(entry.id);
                const tags = extractCatalogCardTags(entry);
                const note = SPECIAL_CODE_NOTES[Number(entry.id)];
                const isPinned = pinSet.has(key);
                const isBanned = banSet.has(key);
                return (
                  <div className="ac-code-catalog-row" key={key}>
                    <span className="ac-code-dot" data-accent={getCategoryAccent(entry.category)} />
                    <div className="ac-code-catalog-meta">
                      <div className="ac-code-catalog-title">
                        <span className="ac-code-id">{key}</span>
                        <strong>{entry.name}</strong>
                        <span className="ac-code-tag">{entry.rarityLabel}</span>
                        <span className="ac-code-tag">{tags.domain}</span>
                        <span className="ac-code-tag">{tags.systemLabel}</span>
                        {tags.positionLabel !== "全体" && (
                          <span className="ac-code-tag">{tags.positionLabel}</span>
                        )}
                        {tags.erosionLabel && (
                          <span className="ac-code-tag" data-tone="purple">
                            {tags.erosionLabel}
                          </span>
                        )}
                        {note && (
                          <span
                            className="ac-code-tag"
                            data-tone={note.kind === "warn" ? "warn" : "info"}
                            title={note.text}
                          >
                            {note.label}
                          </span>
                        )}
                      </div>
                      {note && <small style={{ fontSize: 11 }}>{note.text}</small>}
                    </div>
                    <div className="ac-line" style={{ gap: 6 }}>
                      <button
                        type="button"
                        className="ac-outline ac-code-btn-sm"
                        aria-pressed={isPinned}
                        onClick={() => (isPinned ? removePin(entry.id) : addPin(entry.id))}
                      >
                        {isPinned ? "已 Pin" : "+ Pin"}
                      </button>
                      <button
                        type="button"
                        className="ac-outline ac-code-btn-sm ac-danger"
                        aria-pressed={isBanned}
                        onClick={() => (isBanned ? removeBan(entry.id) : addBan(entry.id))}
                      >
                        {isBanned ? "已 Ban" : "+ Ban"}
                      </button>
                    </div>
                  </div>
                );
              })
            )}
          </div>
        </div>
      </section>

      {/* 区块 3：五栏核心权重区 */}
      <section className="ac-code-section" aria-label="五栏核心权重">
        <div className="ac-code-sec-head">
          <h4>核心权重</h4>
          <small>系数范围 [0, 10] · 底分范围 [0, 1000]</small>
        </div>

        <div className="ac-code-weights-grid">
          {/* 1. 体系 */}
          <div className="ac-code-weight-card">
            <h5>体系（纹章/属性）</h5>
            {(
              [
                {
                  key: "passion" as const,
                  label: "情热（火/水/土）",
                  count: livePartyStats?.passion ?? 0,
                  short: "情热",
                },
                {
                  key: "impact" as const,
                  label: "冲击（光/暗/无）",
                  count: livePartyStats?.impact ?? 0,
                  short: "冲击",
                },
              ] as const
            ).map((item) => {
              const setting = draft.system[item.key];
              const isAdaptive = setting.mode === "adaptive";
              return (
                <div className="ac-code-adaptive-row" key={item.key}>
                  <div className="ac-code-adaptive-top">
                    <strong>{item.label}</strong>
                    <div className="ac-segment ac-code-mini-seg" role="group" aria-label={`${item.label}模式`}>
                      <button
                        type="button"
                        aria-pressed={!isAdaptive}
                        onClick={() =>
                          updateDraft((cur) => ({
                            ...cur,
                            system: {
                              ...cur.system,
                              [item.key]: { ...cur.system[item.key], mode: "manual" },
                            },
                          }))
                        }
                      >
                        手动
                      </button>
                      <button
                        type="button"
                        aria-pressed={isAdaptive}
                        onClick={() =>
                          updateDraft((cur) => ({
                            ...cur,
                            system: {
                              ...cur.system,
                              [item.key]: { ...cur.system[item.key], mode: "adaptive" },
                            },
                          }))
                        }
                      >
                        自适应
                      </button>
                    </div>
                    <NumericField
                      ariaLabel={`${item.label}权重`}
                      className="ac-code-num"
                      min={0}
                      max={10}
                      step={0.1}
                      disabled={isAdaptive}
                      value={setting.value}
                      onChange={(value) =>
                        updateDraft((cur) => ({
                          ...cur,
                          system: {
                            ...cur.system,
                            [item.key]: { ...cur.system[item.key], value },
                          },
                        }))
                      }
                    />
                  </div>
                  {isAdaptive && renderAdaptiveCaption(item.count, item.short)}
                </div>
              );
            })}
          </div>

          {/* 2. 站位 */}
          <div className="ac-code-weight-card">
            <h5>站位</h5>
            {(
              [
                { key: "front" as const, label: "前排", count: livePartyStats?.front ?? 0 },
                { key: "back" as const, label: "后排", count: livePartyStats?.back ?? 0 },
              ] as const
            ).map((item) => {
              const setting = draft.position[item.key];
              const isAdaptive = setting.mode === "adaptive";
              return (
                <div className="ac-code-adaptive-row" key={item.key}>
                  <div className="ac-code-adaptive-top">
                    <strong>{item.label}</strong>
                    <div className="ac-segment ac-code-mini-seg" role="group" aria-label={`${item.label}模式`}>
                      <button
                        type="button"
                        aria-pressed={!isAdaptive}
                        onClick={() =>
                          updateDraft((cur) => ({
                            ...cur,
                            position: {
                              ...cur.position,
                              [item.key]: { ...cur.position[item.key], mode: "manual" },
                            },
                          }))
                        }
                      >
                        手动
                      </button>
                      <button
                        type="button"
                        aria-pressed={isAdaptive}
                        onClick={() =>
                          updateDraft((cur) => ({
                            ...cur,
                            position: {
                              ...cur.position,
                              [item.key]: { ...cur.position[item.key], mode: "adaptive" },
                            },
                          }))
                        }
                      >
                        自适应
                      </button>
                    </div>
                    <NumericField
                      ariaLabel={`${item.label}权重`}
                      className="ac-code-num"
                      min={0}
                      max={10}
                      step={0.1}
                      disabled={isAdaptive}
                      value={setting.value}
                      onChange={(value) =>
                        updateDraft((cur) => ({
                          ...cur,
                          position: {
                            ...cur.position,
                            [item.key]: { ...cur.position[item.key], value },
                          },
                        }))
                      }
                    />
                  </div>
                  {isAdaptive && renderAdaptiveCaption(item.count, item.label)}
                </div>
              );
            })}
          </div>

          {/* 3. 侵蚀度 */}
          <div className="ac-code-weight-card">
            <h5>
              侵蚀度 <small>合并 10%/30%/50%/70%/100% 阈值</small>
            </h5>
            <div className="ac-code-effect-row">
              <div className="ac-code-effect-label">
                <strong>线性联动</strong>
              </div>
              <NumericField
                ariaLabel="线性联动权重"
                className="ac-code-num"
                min={0}
                max={10}
                step={0.1}
                value={draft.erosion.linear}
                onChange={(linear) =>
                  updateDraft((cur) => ({ ...cur, erosion: { ...cur.erosion, linear } }))
                }
              />
            </div>
            <div className="ac-code-effect-row">
              <div className="ac-code-effect-label">
                <strong>阈值触发</strong>
              </div>
              <NumericField
                ariaLabel="阈值触发权重"
                className="ac-code-num"
                min={0}
                max={10}
                step={0.1}
                value={draft.erosion.threshold}
                onChange={(threshold) =>
                  updateDraft((cur) => ({ ...cur, erosion: { ...cur.erosion, threshold } }))
                }
              />
            </div>
          </div>

          {/* 5. 局外收益 */}
          <div className="ac-code-weight-card">
            <h5>局外收益</h5>
            <div className="ac-code-effect-row">
              <div className="ac-code-effect-label">
                <strong>研究点获取提升</strong>
                <small>二深渊随等级提升：R 3/4/5/7% · SR 4/6/8/10% · SSR 5/10/20%</small>
              </div>
              <NumericField
                ariaLabel="研究点获取提升底分"
                className="ac-code-num"
                min={0}
                max={1000}
                step={1}
                value={draft.meta.researchPoint}
                onChange={(researchPoint) =>
                  updateDraft((cur) => ({ ...cur, meta: { researchPoint } }))
                }
              />
            </div>
          </div>

          {/* 4. 效果底分（13 项双列网格） */}
          <div className="ac-code-weight-card ac-code-weight-card-wide">
            <h5>效果底分（13 项）</h5>
            <div className="ac-code-effects-grid">
              {CODE_EFFECT_META.map((effect) => (
                <div className="ac-code-effect-row" key={effect.key}>
                  <div className="ac-code-effect-label">
                    <span>
                      <strong>{effect.label}</strong>
                      {effect.note && <span className="ac-code-tag">{effect.note}</span>}
                      {mode === "nether2" && effect.nether1Only && (
                        <span className="ac-code-tag" data-tone="warn">
                          仅一深渊常规卡
                        </span>
                      )}
                    </span>
                  </div>
                  <NumericField
                    ariaLabel={`${effect.label}底分`}
                    className="ac-code-num"
                    min={0}
                    max={1000}
                    step={1}
                    value={draft.effects[effect.key]}
                    onChange={(value) =>
                      updateDraft((cur) => ({
                        ...cur,
                        effects: { ...cur.effects, [effect.key]: value },
                      }))
                    }
                  />
                </div>
              ))}
            </div>
          </div>
        </div>
      </section>

      {/* 区块 4：高级参数抽屉（默认收起） */}
      <section className="ac-code-section" aria-label="高级参数">
        <details className="ac-code-drawer">
          <summary>高级参数（等级系数、满槽替换与重随/放弃阈值）</summary>
          <div className="ac-code-drawer-body">
            <div>
              <strong style={{ fontSize: 12 }}>
                第二深渊等级系数（Lv1..Lv4，须满足 0 &lt; L1 &lt;= L2 &lt;= L3 &lt;= L4 &lt;= 20）
              </strong>
              <div className="ac-code-mult-row" style={{ marginTop: 6 }}>
                {[0, 1, 2, 3].map((idx) => (
                  <div className="ac-code-field-stack" key={idx}>
                    <label htmlFor={`code-lvl-mult-${mode}-${idx}`}>Lv{idx + 1}</label>
                    <NumericField
                      id={`code-lvl-mult-${mode}-${idx}`}
                      ariaLabel={`等级系数 Lv${idx + 1}`}
                      min={0.01}
                      max={20}
                      step={0.1}
                      value={draft.advanced.levelMultipliers[idx] ?? 1}
                      onChange={(val) =>
                        updateDraft((cur) => {
                          const next = [...cur.advanced.levelMultipliers];
                          while (next.length < 4) next.push(1);
                          next[idx] = val;
                          return {
                            ...cur,
                            advanced: { ...cur.advanced, levelMultipliers: next },
                          };
                        })
                      }
                    />
                  </div>
                ))}
              </div>
            </div>

            <div className="ac-code-switch-group">
              <Toggle
                active={draft.advanced.allowReplaceOnFull}
                label="满槽允许择优替换"
                onToggle={() =>
                  updateDraft((cur) => ({
                    ...cur,
                    advanced: {
                      ...cur.advanced,
                      allowReplaceOnFull: !cur.advanced.allowReplaceOnFull,
                    },
                  }))
                }
              />
              <strong>满槽允许择优替换</strong>
            </div>

            <div className="ac-code-adv-grid">
              <div className="ac-code-field-stack">
                <label>替换最小净收益阈值</label>
                <NumericField
                  ariaLabel="替换最小净收益阈值"
                  min={-1000}
                  max={1000}
                  step={1}
                  value={draft.advanced.replaceMinGainThreshold}
                  onChange={(replaceMinGainThreshold) =>
                    updateDraft((cur) => ({
                      ...cur,
                      advanced: { ...cur.advanced, replaceMinGainThreshold },
                    }))
                  }
                />
                <small>设为负值可允许受控负收益替换</small>
              </div>
              <div className="ac-code-field-stack">
                <label>重随阈值</label>
                <NumericField
                  ariaLabel="重随阈值"
                  min={-1000}
                  max={1000}
                  step={1}
                  value={draft.advanced.rerollThreshold}
                  onChange={(rerollThreshold) =>
                    updateDraft((cur) => ({
                      ...cur,
                      advanced: { ...cur.advanced, rerollThreshold },
                    }))
                  }
                />
                <small>&lt;= 阈值优先重随</small>
              </div>
              <div className="ac-code-field-stack">
                <label>放弃阈值</label>
                <NumericField
                  ariaLabel="放弃阈值"
                  min={-1000}
                  max={1000}
                  step={1}
                  value={draft.advanced.declineThreshold}
                  onChange={(declineThreshold) =>
                    updateDraft((cur) => ({
                      ...cur,
                      advanced: { ...cur.advanced, declineThreshold },
                    }))
                  }
                />
                <small>不可重随且 &lt;= 阈值时放弃</small>
              </div>
            </div>
          </div>
        </details>
      </section>

      {/* 区块 5：三选一沙盒试算器 */}
      <CodeSandbox
        plugin={plugin}
        mode={mode}
        draft={draft}
        catalog={catalog}
        modeEntries={modeEntries}
      />
    </section>
  );
}
