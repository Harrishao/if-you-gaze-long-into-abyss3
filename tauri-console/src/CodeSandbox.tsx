import { useEffect, useMemo, useRef, useState } from "react";
import { Calculator, Plus, RefreshCw, Sparkles, Trash2, Users, X } from "lucide-react";
import {
  CODE_CATEGORIES,
  cloneCodePolicyProfile,
  extractCatalogCardTags,
  formatDecisionKind,
  type CodeCandidateBreakdown,
  type CodeCandidateSnapshot,
  type CodeCatalogEntry,
  type CodeCatalogSnapshot,
  type CodeEvaluatePreviewRequest,
  type CodeEvaluationResult,
  type CodeOwnedCodeSnapshot,
  type CodePolicyProfile,
} from "./codeModel";
import type { ApiPartyMember, Id, Mode } from "./model";
import { message, useDebounced, type Plugin } from "./plugin";
import { Toggle } from "./ui";

export interface CandidateLevelMeta {
  ownedLevel: number;
  grantPreviewLevel: number;
  canLevelUp: boolean;
  isHappening: boolean;
}

export function inferCandidateLevelMeta(
  codeId: Id,
  mode: Mode,
  ownedCodes: CodeOwnedCodeSnapshot[],
  catalog?: CodeCatalogSnapshot,
): CandidateLevelMeta {
  const key = String(codeId);
  const entry = catalog?.codes.find(
    (item) => (item.modeKey ?? "").trim().toLowerCase() === mode && String(item.id) === key,
  );
  const isHappening = entry?.codeType === 2;
  const owned = ownedCodes.find((item) => String(item.codeId) === key);
  const rawOwnedLevel = owned && Number.isFinite(owned.level) ? Math.max(0, Math.floor(owned.level)) : 0;
  const catalogMax =
    entry?.runtimeMaxLevel != null && entry.runtimeMaxLevel > 0
      ? entry.runtimeMaxLevel
      : entry?.maxLevel != null && entry.maxLevel > 0
        ? entry.maxLevel
        : 0;
  const ownedMax = owned && owned.maxLevel > 0 ? owned.maxLevel : 0;
  const effectiveMax = Math.max(1, catalogMax || ownedMax || 1);

  if (rawOwnedLevel <= 0) {
    return {
      ownedLevel: 0,
      grantPreviewLevel: 1,
      canLevelUp: false,
      isHappening,
    };
  }

  if (mode === "nether2") {
    const canLevelUp = !isHappening && rawOwnedLevel < effectiveMax;
    return {
      ownedLevel: rawOwnedLevel,
      grantPreviewLevel: canLevelUp ? Math.min(effectiveMax, rawOwnedLevel + 1) : rawOwnedLevel,
      canLevelUp,
      isHappening,
    };
  }

  return {
    ownedLevel: rawOwnedLevel,
    grantPreviewLevel: 1,
    canLevelUp: false,
    isHappening,
  };
}

export interface BuildPreviewRequestInput {
  mode: Mode;
  profile: CodePolicyProfile;
  candidateIds: Array<Id | null | undefined>;
  ownedCodes: CodeOwnedCodeSnapshot[];
  useLiveParty: boolean;
  customPartyMembers: ApiPartyMember[];
  catalog?: CodeCatalogSnapshot;
  maxCodeCount?: number | null;
  canReroll: boolean;
  remainingReroll: number;
  canDecline: boolean;
  isForcedGrant: boolean;
  allowHappeningAsReplaceSource: boolean;
  simulateFullSlots?: boolean;
}

function getDefaultMaxCodeCount(mode: Mode, catalog?: CodeCatalogSnapshot): number {
  const fromCatalog = catalog?.nethers.find(
    (item) => (item.modeKey ?? "").trim().toLowerCase() === mode,
  )?.maxCodeCount;
  if (fromCatalog != null && fromCatalog > 0) return fromCatalog;
  return mode === "nether2" ? 15 : 20;
}

export function buildPreviewRequestFromDraft(
  input: BuildPreviewRequestInput,
): CodeEvaluatePreviewRequest {
  const seen = new Set<string>();
  const sanitizedIds: Id[] = [];

  for (const raw of input.candidateIds) {
    if (raw == null) continue;
    if (typeof raw === "number" && (!Number.isFinite(raw) || raw <= 0)) continue;
    if (typeof raw === "bigint" && raw <= 0n) continue;
    const key = String(raw);
    if (seen.has(key)) continue;
    seen.add(key);
    sanitizedIds.push(raw);
    if (sanitizedIds.length >= 3) break;
  }

  const candidates: CodeCandidateSnapshot[] = sanitizedIds.map((codeId, slotIndex) => {
    const meta = inferCandidateLevelMeta(codeId, input.mode, input.ownedCodes, input.catalog);
    return {
      slotIndex,
      codeId,
      isInteractable: true,
      isSelected: false,
      isHappening: meta.isHappening,
      ownedLevel: meta.ownedLevel,
      grantPreviewLevel: meta.grantPreviewLevel,
      canLevelUp: meta.canLevelUp,
    };
  });

  const resolvedMaxCount =
    input.maxCodeCount != null && input.maxCodeCount > 0
      ? Math.floor(input.maxCodeCount)
      : input.simulateFullSlots
        ? Math.max(1, input.ownedCodes.length)
        : getDefaultMaxCodeCount(input.mode, input.catalog);

  const sanitizedRemainingReroll = input.canReroll
    ? Math.max(0, Math.floor(Number.isFinite(input.remainingReroll) ? input.remainingReroll : 0))
    : 0;

  const req: CodeEvaluatePreviewRequest = {
    mode: input.mode,
    profile: cloneCodePolicyProfile(input.profile),
    codeIds: sanitizedIds,
    candidates,
    ownedCodes: input.ownedCodes.map((item) => ({ ...item })),
    maxCodeCount: resolvedMaxCount,
    canReroll: input.canReroll,
    remainingReroll: sanitizedRemainingReroll,
    canDecline: input.canDecline,
    isForcedGrant: input.isForcedGrant,
    allowHappeningAsReplaceSource: input.allowHappeningAsReplaceSource,
  };

  if (!input.useLiveParty) {
    req.partyMembers = input.customPartyMembers.map((member) => ({ ...member }));
  }

  return req;
}

function formatBaseNumber(value: number): string {
  if (!Number.isFinite(value)) return "0";
  return Math.abs(value - Math.round(value)) < 1e-6 ? String(Math.round(value)) : value.toFixed(2);
}

export function formatFormulaLine(breakdown: CodeCandidateBreakdown): string {
  const domain = (breakdown.domainKind ?? "").trim().toLowerCase();
  if (breakdown.isUnknownEffect || domain === "unknown") {
    return "未知效果（跳过）";
  }

  if (breakdown.isNegatedHappening || domain === "happening") {
    return `负面底分 ${breakdown.baseScore.toFixed(2)}`;
  }

  if (domain === "metareward" || domain === "meta") {
    const levelMult = breakdown.levelMultiplierApplied;
    const hasLevelScale = Number.isFinite(levelMult) && Math.abs(levelMult - 1) > 1e-6;
    if (breakdown.ownedScore > 0 || hasLevelScale) {
      const scaled = `${formatBaseNumber(breakdown.baseScore)} × ${levelMult.toFixed(2)}`;
      return breakdown.ownedScore > 0
        ? `研究点 ${scaled} - ${breakdown.ownedScore.toFixed(2)} = ${breakdown.netGain.toFixed(2)}`
        : `研究点 ${scaled} = ${breakdown.netGain.toFixed(2)}`;
    }
    return `研究点 ${breakdown.baseScore.toFixed(2)}`;
  }

  if (domain === "erosionmodifier" || domain === "erosion") {
    return `侵蚀修正 ${breakdown.baseScore.toFixed(2)}`;
  }

  const baseFormula =
    `${formatBaseNumber(breakdown.effectBase)} × ` +
    `${breakdown.systemMultiplier.toFixed(2)} × ` +
    `${breakdown.positionMultiplier.toFixed(2)} × ` +
    `${breakdown.erosionMultiplier.toFixed(2)} = ${breakdown.baseScore.toFixed(2)}`;

  const levelMult = breakdown.levelMultiplierApplied;
  const hasLevelScale = Number.isFinite(levelMult) && Math.abs(levelMult - 1) > 1e-6;
  if (breakdown.ownedScore > 0) {
    return `${baseFormula} (升级 Δ ${breakdown.netGain.toFixed(2)})`;
  }
  if (hasLevelScale) {
    return `${baseFormula} × L${levelMult.toFixed(2)} = ${(breakdown.baseScore * levelMult).toFixed(2)}`;
  }
  return baseFormula;
}

interface SandboxState {
  candidateIds: [Id | null, Id | null, Id | null];
  ownedCodes: CodeOwnedCodeSnapshot[];
  useLiveParty: boolean;
  customPartyMembers: ApiPartyMember[];
  canReroll: boolean;
  remainingReroll: number;
  canDecline: boolean;
  isForcedGrant: boolean;
  allowHappeningAsReplaceSource: boolean;
}

function createInitialSandboxState(): SandboxState {
  return {
    candidateIds: [null, null, null],
    ownedCodes: [],
    useLiveParty: true,
    customPartyMembers: [
      { partyIndex: 0, characterId: 1001, partyPosition: 1, isAlive: true, hpPercent: 100, power: 1000, elementType: 5, manaType: 3 },
      { partyIndex: 1, characterId: 1002, partyPosition: 1, isAlive: true, hpPercent: 100, power: 1000, elementType: 5, manaType: 3 },
      { partyIndex: 2, characterId: 1003, partyPosition: 2, isAlive: true, hpPercent: 100, power: 1000, elementType: 2, manaType: 2 },
      { partyIndex: 3, characterId: 1004, partyPosition: 2, isAlive: true, hpPercent: 100, power: 1000, elementType: 2, manaType: 2 },
    ],
    canReroll: false,
    remainingReroll: 1,
    canDecline: false,
    isForcedGrant: false,
    allowHappeningAsReplaceSource: false,
  };
}

function getCategoryAccent(category: number): "red" | "yellow" | "blue" | "purple" | undefined {
  return CODE_CATEGORIES.find((c) => c.value === category)?.accent;
}

function makeOwnedFromEntry(entry: CodeCatalogEntry, level: number, modelIndex: number): CodeOwnedCodeSnapshot {
  const maxLevel = Math.max(
    1,
    entry.runtimeMaxLevel != null && entry.runtimeMaxLevel > 0 ? entry.runtimeMaxLevel : entry.maxLevel || 1,
  );
  const clampedLevel = Math.max(1, Math.min(maxLevel, level));
  const levelEffect = entry.levelEffects.find((item) => item.level === clampedLevel);
  return {
    codeId: entry.id,
    level: clampedLevel,
    maxLevel,
    category: entry.category,
    isHappening: entry.codeType === 2,
    canRemoveOnReplace: true,
    isInteractable: true,
    isSelected: false,
    tabIndex: Math.max(0, entry.category - 1),
    modelIndex,
    power: levelEffect?.power ?? entry.power,
  };
}

export function describePartyMemberSystem(member: ApiPartyMember): "情热" | "冲击" | "未知" {
  switch (member.elementType) {
    case 2:
    case 3:
    case 4:
      return "情热";
    case 1:
    case 5:
    case 6:
      return "冲击";
    default:
      if (member.manaType === 2) return "情热";
      if (member.manaType === 3) return "冲击";
      return "未知";
  }
}

export interface CodeSandboxProps {
  plugin: Plugin;
  mode: Mode;
  draft: CodePolicyProfile;
  catalog?: CodeCatalogSnapshot;
  modeEntries: CodeCatalogEntry[];
}

export function CodeSandbox({ plugin, mode, draft, catalog, modeEntries }: CodeSandboxProps) {
  const [stateByMode, setStateByMode] = useState<Record<Mode, SandboxState>>(() => ({
    nether1: createInitialSandboxState(),
    nether2: createInitialSandboxState(),
  }));
  const [pickerSearch, setPickerSearch] = useState("");
  const [ownedPickId, setOwnedPickId] = useState<string>("");
  const [ownedPickLevel, setOwnedPickLevel] = useState<number>(1);
  const [newMemberPos, setNewMemberPos] = useState<number>(1);
  const [newMemberSys, setNewMemberSys] = useState<"passion" | "impact">("passion");

  const [result, setResult] = useState<CodeEvaluationResult | null>(null);
  const [resultMode, setResultMode] = useState<Mode | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const reqSeqRef = useRef(0);
  const abortRef = useRef<AbortController | null>(null);

  const state = stateByMode[mode];
  const maxCodeCount = getDefaultMaxCodeCount(mode, catalog);

  const updateState = (updater: (prev: SandboxState) => SandboxState) => {
    setStateByMode((prev) => ({
      ...prev,
      [mode]: updater(prev[mode]),
    }));
  };

  const entryById = useMemo(() => {
    const map = new Map<string, CodeCatalogEntry>();
    for (const entry of modeEntries) {
      map.set(String(entry.id), entry);
    }
    return map;
  }, [modeEntries]);

  const filteredOptions = useMemo(() => {
    const q = pickerSearch.trim().toLowerCase();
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
  }, [modeEntries, pickerSearch]);

  const previewRequest = useMemo(
    () =>
      buildPreviewRequestFromDraft({
        mode,
        profile: draft,
        candidateIds: state.candidateIds,
        ownedCodes: state.ownedCodes,
        useLiveParty: state.useLiveParty,
        customPartyMembers: state.customPartyMembers,
        catalog,
        maxCodeCount,
        canReroll: state.canReroll,
        remainingReroll: state.remainingReroll,
        canDecline: state.canDecline,
        isForcedGrant: state.isForcedGrant,
        allowHappeningAsReplaceSource: state.allowHappeningAsReplaceSource,
      }),
    [mode, draft, state, catalog, maxCodeCount],
  );

  const requestKey = useMemo(() => {
    const normalizeId = (id: Id | null | undefined) => (id == null ? null : String(id));
    return JSON.stringify({
      mode: previewRequest.mode,
      profile: previewRequest.profile,
      codeIds: previewRequest.codeIds?.map(normalizeId),
      candidates: previewRequest.candidates?.map((c) => ({
        ...c,
        codeId: String(c.codeId),
        replaceRemoveExcludeCodeId: normalizeId(c.replaceRemoveExcludeCodeId),
      })),
      ownedCodes: previewRequest.ownedCodes?.map((o) => ({
        ...o,
        codeId: String(o.codeId),
      })),
      maxCodeCount: previewRequest.maxCodeCount,
      partyMembers: previewRequest.partyMembers?.map((m) => ({
        ...m,
        characterId: String(m.characterId),
      })),
      canReroll: previewRequest.canReroll,
      remainingReroll: previewRequest.remainingReroll,
      canDecline: previewRequest.canDecline,
      isForcedGrant: previewRequest.isForcedGrant,
      allowHappeningAsReplaceSource: previewRequest.allowHappeningAsReplaceSource,
    });
  }, [previewRequest]);

  const debouncedKey = useDebounced(requestKey, 250);
  const previewReqRef = useRef(previewRequest);
  previewReqRef.current = previewRequest;
  const hasCandidates = (previewRequest.candidates?.length ?? 0) > 0;

  const runEvaluation = async (force = false) => {
    const currentReq = previewReqRef.current;
    if (!plugin.online) {
      if (force) setError("未连接游戏插件，无法执行试算");
      return;
    }
    if (!currentReq.candidates || currentReq.candidates.length === 0) {
      if (force) setError("请先选择至少 1 张候选代码卡");
      setResult(null);
      setResultMode(null);
      return;
    }

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;
    const seq = ++reqSeqRef.current;
    setLoading(true);
    setError(null);
    try {
      const response = await plugin.client.codeEvaluatePreview(currentReq, controller.signal);
      if (seq !== reqSeqRef.current) return;
      setResult(response);
      setResultMode(mode);
    } catch (err) {
      if (controller.signal.aborted || seq !== reqSeqRef.current) return;
      setError(err instanceof Error ? message(err) : String(err));
    } finally {
      if (seq === reqSeqRef.current) {
        setLoading(false);
      }
    }
  };

  useEffect(() => {
    if (!plugin.online || !hasCandidates) {
      if (!hasCandidates) {
        setResult(null);
        setResultMode(null);
        setError(null);
      }
      return;
    }
    void runEvaluation(false);
    return () => {
      abortRef.current?.abort();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [debouncedKey, plugin.online, hasCandidates]);

  const livePartyMembers = plugin.navMap.data?.telemetry?.partyMembers ?? [];
  const livePartyMatchesMode = plugin.navMap.data?.mode === mode && livePartyMembers.length > 0;

  const handleSetCandidate = (slot: 0 | 1 | 2, rawValue: string) => {
    const entry = rawValue ? entryById.get(rawValue) : undefined;
    updateState((prev) => {
      const next: [Id | null, Id | null, Id | null] = [...prev.candidateIds];
      next[slot] = entry ? entry.id : null;
      return { ...prev, candidateIds: next };
    });
  };

  const handleAddOwned = () => {
    const entry = ownedPickId ? entryById.get(ownedPickId) : filteredOptions[0];
    if (!entry) return;
    updateState((prev) => {
      if (prev.ownedCodes.some((o) => String(o.codeId) === String(entry.id))) {
        return prev;
      }
      const nextOwned = makeOwnedFromEntry(entry, mode === "nether2" ? ownedPickLevel : 1, prev.ownedCodes.length);
      return { ...prev, ownedCodes: [...prev.ownedCodes, nextOwned] };
    });
  };

  const handleSimulateFullSlots = () => {
    updateState((prev) => {
      const existing = new Set(prev.ownedCodes.map((o) => String(o.codeId)));
      const next = [...prev.ownedCodes];
      const pool = modeEntries
        .filter((e) => e.codeType !== 2 && !existing.has(String(e.id)))
        .sort((a, b) => a.rarity - b.rarity || Number(a.id) - Number(b.id));

      for (const entry of pool) {
        if (next.length >= maxCodeCount) break;
        next.push(makeOwnedFromEntry(entry, 1, next.length));
        existing.add(String(entry.id));
      }
      return { ...prev, ownedCodes: next };
    });
  };

  const handleUpdateOwnedLevel = (codeId: Id, level: number) => {
    updateState((prev) => ({
      ...prev,
      ownedCodes: prev.ownedCodes.map((item) => {
        if (String(item.codeId) !== String(codeId)) return item;
        const entry = entryById.get(String(codeId));
        const clamped = Math.max(1, Math.min(item.maxLevel || 1, Math.floor(level) || 1));
        const levelEffect = entry?.levelEffects.find((le) => le.level === clamped);
        return {
          ...item,
          level: clamped,
          power: levelEffect?.power ?? item.power,
        };
      }),
    }));
  };

  const handleAddCustomMember = () => {
    updateState((prev) => {
      const nextIndex = prev.customPartyMembers.length;
      const member: ApiPartyMember = {
        partyIndex: nextIndex,
        characterId: 2000 + Date.now() % 100000 + nextIndex,
        partyPosition: newMemberPos,
        isAlive: true,
        hpPercent: 100,
        power: 1000,
        elementType: newMemberSys === "passion" ? 2 : 5,
        manaType: newMemberSys === "passion" ? 2 : 3,
      };
      return { ...prev, customPartyMembers: [...prev.customPartyMembers, member] };
    });
  };

  const shownResult = resultMode === mode ? result : null;
  const isFullSlot = state.ownedCodes.length >= maxCodeCount;

  return (
    <section className="ac-code-section" aria-label="三选一沙盒试算器">
      <div className="ac-code-sec-head">
        <h4 className="ac-line">
          <Calculator size={16} />
          三选一沙盒试算器
        </h4>
        <div className="ac-line ac-wrap">
          <small>
            使用当前<strong>未保存草稿</strong>实时试算 · 槽位 {state.ownedCodes.length}/{maxCodeCount}
            {isFullSlot ? "（已满槽）" : ""}
          </small>
          <button
            type="button"
            className="ac-cta ac-code-btn-sm"
            disabled={!plugin.online || !hasCandidates || loading}
            onClick={() => void runEvaluation(true)}
          >
            <RefreshCw size={13} />
            {loading ? "试算中…" : "立即试算"}
          </button>
        </div>
      </div>

      {/* 候选三卡选择 */}
      <div className="ac-code-search-bar">
        <input
          type="search"
          aria-label="筛选沙盒候选卡片"
          placeholder={`筛选 ${mode === "nether1" ? "第一深渊" : "第二深渊"} 候选卡（ID / 名称 / 标签）`}
          value={pickerSearch}
          onChange={(e) => setPickerSearch(e.target.value)}
        />
        <small>
          匹配 {filteredOptions.length} / {modeEntries.length} 张
        </small>
      </div>

      <div className="ac-code-slot-grid">
        {([0, 1, 2] as const).map((slot) => {
          const selectedId = state.candidateIds[slot];
          const selectedEntry = selectedId != null ? entryById.get(String(selectedId)) : undefined;
          const levelMeta =
            selectedId != null
              ? inferCandidateLevelMeta(selectedId, mode, state.ownedCodes, catalog)
              : undefined;
          const optionList =
            selectedEntry && !filteredOptions.some((o) => String(o.id) === String(selectedEntry.id))
              ? [selectedEntry, ...filteredOptions.slice(0, 120)]
              : filteredOptions.slice(0, 120);
          return (
            <div className="ac-code-slot-box" key={slot}>
              <div className="ac-line">
                <strong>候选 {slot + 1}</strong>
                <span className="ac-space" />
                {selectedId != null && (
                  <button
                    type="button"
                    className="ac-square"
                    aria-label={`清空候选 ${slot + 1}`}
                    onClick={() => handleSetCandidate(slot, "")}
                  >
                    <X size={13} />
                  </button>
                )}
              </div>
              <select
                aria-label={`选择候选 ${slot + 1}`}
                value={selectedId != null ? String(selectedId) : ""}
                onChange={(e) => handleSetCandidate(slot, e.target.value)}
              >
                <option value="">（留空）</option>
                {optionList.map((entry) => (
                  <option key={String(entry.id)} value={String(entry.id)}>
                    [{entry.categoryLabel}/{entry.rarityLabel}] {String(entry.id)} {entry.name}
                  </option>
                ))}
              </select>
              {selectedEntry && (
                <div className="ac-code-tags">
                  <span className="ac-code-dot" data-accent={getCategoryAccent(selectedEntry.category)} />
                  {(() => {
                    const tags = extractCatalogCardTags(selectedEntry);
                    return (
                      <>
                        <span className="ac-code-tag">{tags.domain}</span>
                        <span className="ac-code-tag">{tags.systemLabel}</span>
                        <span className="ac-code-tag">{tags.positionLabel}</span>
                        {tags.erosionLabel && (
                          <span className="ac-code-tag" data-tone="purple">
                            {tags.erosionLabel}
                          </span>
                        )}
                      </>
                    );
                  })()}
                  {levelMeta && levelMeta.ownedLevel > 0 && (
                    <span className="ac-code-tag" data-tone={levelMeta.canLevelUp ? "ok" : "warn"}>
                      {levelMeta.canLevelUp
                        ? `Lv${levelMeta.ownedLevel}→Lv${levelMeta.grantPreviewLevel}`
                        : `已持有Lv${levelMeta.ownedLevel}`}
                    </span>
                  )}
                </div>
              )}
            </div>
          );
        })}
      </div>

      {/* 已持有列表 & 编队模拟 */}
      <div className="ac-code-sandbox-controls">
        <div className="ac-code-list-box">
          <div className="ac-code-list-head">
            <strong>
              已持有模拟（{state.ownedCodes.length}/{maxCodeCount}）
            </strong>
            <div className="ac-line">
              <button
                type="button"
                className="ac-outline ac-code-btn-sm"
                disabled={modeEntries.length === 0 || isFullSlot}
                onClick={handleSimulateFullSlots}
              >
                <Sparkles size={12} />
                模拟满槽
              </button>
              <button
                type="button"
                className="ac-outline ac-code-btn-sm"
                disabled={state.ownedCodes.length === 0}
                onClick={() => updateState((prev) => ({ ...prev, ownedCodes: [] }))}
              >
                清空
              </button>
            </div>
          </div>
          <div className="ac-code-subpanel-row">
            <select
              aria-label="添加已持有代码"
              value={ownedPickId}
              onChange={(e) => setOwnedPickId(e.target.value)}
              style={{ flex: "1 1 150px" }}
            >
              <option value="">选择要添加的已持有卡</option>
              {filteredOptions.slice(0, 120).map((entry) => (
                <option key={String(entry.id)} value={String(entry.id)}>
                  [{entry.categoryLabel}/{entry.rarityLabel}] {String(entry.id)} {entry.name}
                </option>
              ))}
            </select>
            {mode === "nether2" && (
              <label className="ac-line" style={{ fontSize: 11 }}>
                Lv
                <input
                  type="number"
                  min={1}
                  max={4}
                  className="ac-code-num"
                  style={{ width: 48 }}
                  aria-label="已持有代码等级"
                  value={ownedPickLevel}
                  onChange={(e) => setOwnedPickLevel(Math.max(1, Math.min(4, Number(e.target.value) || 1)))}
                />
              </label>
            )}
            <button
              type="button"
              className="ac-outline ac-code-btn-sm"
              disabled={!ownedPickId && filteredOptions.length === 0}
              onClick={handleAddOwned}
            >
              <Plus size={12} />
              添加
            </button>
          </div>
          <div className="ac-code-owned-list">
            {state.ownedCodes.length === 0 ? (
              <div className="ac-code-empty-inline">暂无模拟已持有卡片</div>
            ) : (
              state.ownedCodes.map((owned) => {
                const entry = entryById.get(String(owned.codeId));
                const isPinned = draft.pinIds.some((id) => String(id) === String(owned.codeId));
                return (
                  <div className="ac-code-list-item" key={String(owned.codeId)}>
                    <span className="ac-code-dot" data-accent={getCategoryAccent(owned.category)} />
                    <span className="ac-code-id">{String(owned.codeId)}</span>
                    <span className="ac-code-list-name" title={entry?.name}>
                      {entry?.name ?? "未知卡"}
                    </span>
                    {owned.isHappening && (
                      <span className="ac-code-tag" data-tone="danger">
                        负面
                      </span>
                    )}
                    {isPinned && (
                      <span className="ac-code-tag" data-tone="key">
                        Pin
                      </span>
                    )}
                    {mode === "nether2" && (
                      <input
                        type="number"
                        min={1}
                        max={owned.maxLevel || 4}
                        aria-label={`修改 ${owned.codeId} 等级`}
                        className="ac-code-num"
                        style={{ width: 44, height: 24 }}
                        value={owned.level}
                        onChange={(e) => handleUpdateOwnedLevel(owned.codeId, Number(e.target.value))}
                      />
                    )}
                    <button
                      type="button"
                      className="ac-square"
                      aria-label={`移除已持有 ${owned.codeId}`}
                      style={{ width: 24, minHeight: 24 }}
                      onClick={() =>
                        updateState((prev) => ({
                          ...prev,
                          ownedCodes: prev.ownedCodes.filter(
                            (item) => String(item.codeId) !== String(owned.codeId),
                          ),
                        }))
                      }
                    >
                      <Trash2 size={12} />
                    </button>
                  </div>
                );
              })
            )}
          </div>
        </div>

        <div className="ac-code-list-box">
          <div className="ac-code-list-head">
            <strong className="ac-line">
              <Users size={14} />
              编队模拟
            </strong>
            <div className="ac-segment ac-code-mini-seg" role="group" aria-label="试算编队来源">
              <button
                type="button"
                aria-pressed={state.useLiveParty}
                onClick={() => updateState((prev) => ({ ...prev, useLiveParty: true }))}
              >
                使用游戏实时编队
              </button>
              <button
                type="button"
                aria-pressed={!state.useLiveParty}
                onClick={() => updateState((prev) => ({ ...prev, useLiveParty: false }))}
              >
                自定义编队模拟
              </button>
            </div>
          </div>

          {state.useLiveParty ? (
            <div className="ac-code-empty-inline" style={{ textAlign: "left" }}>
              {livePartyMatchesMode ? (
                <>
                  当前读取实时编队（共 {livePartyMembers.length} 条快照，试算时将省略请求中的{" "}
                  <code>partyMembers</code> 由后端读取实时遥测）：
                  <div className="ac-code-tags" style={{ marginTop: 6 }}>
                    {livePartyMembers
                      .filter((m) => m.partyPosition === 1 || m.partyPosition === 2)
                      .map((m) => (
                        <span className="ac-code-tag" key={m.partyIndex}>
                          {m.partyPosition === 1 ? "前排" : "后排"} · {describePartyMemberSystem(m)}
                        </span>
                      ))}
                  </div>
                </>
              ) : (
                "当前无匹配模式的实时编队遥测，试算将省略 partyMembers，由后端回退实时遥测或 1.0。"
              )}
            </div>
          ) : (
            <>
              <div className="ac-code-subpanel-row">
                <select
                  aria-label="自定义成员站位"
                  value={newMemberPos}
                  onChange={(e) => setNewMemberPos(Number(e.target.value))}
                >
                  <option value={1}>前排</option>
                  <option value={2}>后排</option>
                </select>
                <select
                  aria-label="自定义成员体系"
                  value={newMemberSys}
                  onChange={(e) => setNewMemberSys(e.target.value as "passion" | "impact")}
                >
                  <option value="passion">情热（火/水/土）</option>
                  <option value="impact">冲击（光/暗/无）</option>
                </select>
                <button type="button" className="ac-outline ac-code-btn-sm" onClick={handleAddCustomMember}>
                  <Plus size={12} />
                  添加成员
                </button>
                <button
                  type="button"
                  className="ac-outline ac-code-btn-sm"
                  onClick={() =>
                    updateState((prev) => ({
                      ...prev,
                      customPartyMembers: createInitialSandboxState().customPartyMembers,
                    }))
                  }
                >
                  2冲击前+2情热后
                </button>
              </div>
              <div className="ac-code-owned-list">
                {state.customPartyMembers.length === 0 ? (
                  <div className="ac-code-empty-inline">0 名主战成员（自适应将回退 1.0）</div>
                ) : (
                  state.customPartyMembers.map((member, idx) => (
                    <div className="ac-code-list-item" key={`${member.characterId}-${idx}`}>
                      <span className="ac-code-id">#{idx + 1}</span>
                      <span className="ac-code-list-name">
                        {member.partyPosition === 1 ? "前排" : "后排"} · {describePartyMemberSystem(member)}
                      </span>
                      <button
                        type="button"
                        className="ac-square"
                        aria-label={`移除成员 ${idx + 1}`}
                        style={{ width: 24, minHeight: 24 }}
                        onClick={() =>
                          updateState((prev) => ({
                            ...prev,
                            customPartyMembers: prev.customPartyMembers.filter((_, i) => i !== idx),
                          }))
                        }
                      >
                        <Trash2 size={12} />
                      </button>
                    </div>
                  ))
                )}
              </div>
            </>
          )}
        </div>
      </div>

      {/* 权限开关 */}
      <div className="ac-code-perm-grid">
        <div className="ac-code-switch-group">
          <Toggle
            active={state.canReroll}
            label="可重随"
            onToggle={() => updateState((prev) => ({ ...prev, canReroll: !prev.canReroll }))}
          />
          <span>可重随</span>
        </div>
        <label className="ac-line" style={{ gap: 6 }}>
          剩余次数
          <input
            type="number"
            min={0}
            max={99}
            aria-label="剩余重随次数"
            className="ac-code-num"
            style={{ width: 54 }}
            disabled={!state.canReroll}
            value={state.remainingReroll}
            onChange={(e) =>
              updateState((prev) => ({
                ...prev,
                remainingReroll: Math.max(0, Math.floor(Number(e.target.value) || 0)),
              }))
            }
          />
        </label>
        <div className="ac-code-switch-group">
          <Toggle
            active={state.canDecline}
            label="可放弃"
            onToggle={() => updateState((prev) => ({ ...prev, canDecline: !prev.canDecline }))}
          />
          <span>可放弃</span>
        </div>
        <div className="ac-code-switch-group">
          <Toggle
            active={state.isForcedGrant}
            label="强制授予"
            onToggle={() => updateState((prev) => ({ ...prev, isForcedGrant: !prev.isForcedGrant }))}
          />
          <span>强制授予</span>
        </div>
        <div className="ac-code-switch-group">
          <Toggle
            active={state.allowHappeningAsReplaceSource}
            label="允许替换移除负面码"
            onToggle={() =>
              updateState((prev) => ({
                ...prev,
                allowHappeningAsReplaceSource: !prev.allowHappeningAsReplaceSource,
              }))
            }
          />
          <span>允许替换移除负面码</span>
        </div>
      </div>

      {error && (
        <div className="ac-code-banner ac-code-banner-error" role="alert">
          {error}
        </div>
      )}

      {/* 试算结果 */}
      {!shownResult ? (
        <div className="ac-code-empty-inline">
          {!plugin.online
            ? "连接游戏插件后即可实时试算。"
            : !hasCandidates
              ? "选择 1–3 张候选卡后将自动触发试算（防抖 250ms）。"
              : loading
                ? "正在请求后端试算…"
                : "点击「立即试算」查看逐卡公式拆解。"}
        </div>
      ) : (
        <>
          <div
            className="ac-code-result-banner"
            data-pause={shownResult.decision.shouldPause ? "true" : undefined}
          >
            <div className="ac-line ac-wrap">
              <strong>决策：{formatDecisionKind(shownResult.decision.decisionKind)}</strong>
              {shownResult.decision.selectedCodeId != null && (
                <span className="ac-code-tag" data-tone="ok">
                  #{String(shownResult.decision.selectedCodeId)}{" "}
                  {entryById.get(String(shownResult.decision.selectedCodeId))?.name ?? ""}
                </span>
              )}
              {shownResult.fallbackTierUsed > 0 && (
                <span className="ac-code-tag" data-tone="warn">
                  降级层 T{shownResult.fallbackTierUsed}
                </span>
              )}
              {shownResult.usedForcedFallback && (
                <span className="ac-code-tag" data-tone="danger">
                  强制降级
                </span>
              )}
              <span className="ac-space" />
              <small>{shownResult.decision.reason}</small>
            </div>
            <div className="ac-code-coverage-bar">
              <span>
                主战 <b>{shownResult.partyCoverage.mainMemberCount}</b> 人
              </span>
              <span>
                情热 <b>×{shownResult.partyCoverage.effectivePassion.toFixed(2)}</b> (
                {shownResult.partyCoverage.passionCount}/{shownResult.partyCoverage.mainMemberCount})
              </span>
              <span>
                冲击 <b>×{shownResult.partyCoverage.effectiveImpact.toFixed(2)}</b> (
                {shownResult.partyCoverage.impactCount}/{shownResult.partyCoverage.mainMemberCount})
              </span>
              <span>
                前排 <b>×{shownResult.partyCoverage.effectiveFront.toFixed(2)}</b> (
                {shownResult.partyCoverage.frontCount}/{shownResult.partyCoverage.mainMemberCount})
              </span>
              <span>
                后排 <b>×{shownResult.partyCoverage.effectiveBack.toFixed(2)}</b> (
                {shownResult.partyCoverage.backCount}/{shownResult.partyCoverage.mainMemberCount})
              </span>
              {!shownResult.partyCoverage.isSnapshotValid && (
                <span className="ac-code-tag" data-tone="warn">
                  快照无效（回退 1.0）
                </span>
              )}
            </div>
          </div>

          <div className="ac-code-cards-grid">
            {shownResult.candidates.map((cand) => {
              const entry = entryById.get(String(cand.codeId));
              const isSelected = shownResult.decision.selectedIndex === cand.slotIndex;
              const removeEntry =
                cand.plannedRemoveCodeId != null
                  ? entryById.get(String(cand.plannedRemoveCodeId))
                  : undefined;
              return (
                <div
                  className="ac-code-cand-card"
                  key={`${cand.slotIndex}-${String(cand.codeId)}`}
                  data-selected={isSelected ? "true" : undefined}
                >
                  <div className="ac-code-card-head">
                    {entry && (
                      <span className="ac-code-dot" data-accent={getCategoryAccent(entry.category)} />
                    )}
                    <span className="ac-code-id">{String(cand.codeId)}</span>
                    <strong>{entry?.name ?? "未知代码"}</strong>
                    <span className="ac-space" />
                    {isSelected && (
                      <span className="ac-code-tag" data-tone="ok">
                        选中
                      </span>
                    )}
                  </div>

                  <div className="ac-code-formula">{formatFormulaLine(cand)}</div>

                  <div className="ac-code-metrics">
                    <div className="ac-code-metric">
                      <span>BaseScore</span>
                      <strong>{cand.baseScore.toFixed(2)}</strong>
                    </div>
                    <div className="ac-code-metric">
                      <span>NetGain (Δ)</span>
                      <strong>{cand.netGain.toFixed(2)}</strong>
                    </div>
                    <div className="ac-code-metric">
                      <span>PowerDelta</span>
                      <strong>{cand.powerDelta >= 0 ? `+${cand.powerDelta}` : cand.powerDelta}</strong>
                    </div>
                  </div>

                  <div className="ac-code-tags">
                    {cand.statusLabel && <span className="ac-code-tag">{cand.statusLabel}</span>}
                    {cand.isJointZeroCoverageTriggered && (
                      <span className="ac-code-tag" data-tone="warn">
                        联合零覆盖归零
                      </span>
                    )}
                    {cand.isPinned && (
                      <span className="ac-code-tag" data-tone="key">
                        Pin #{cand.pinOrderIndex + 1}
                      </span>
                    )}
                    {cand.isBanned && (
                      <span className="ac-code-tag" data-tone="danger">
                        Ban
                      </span>
                    )}
                    {cand.isBlockedByColorGate && (
                      <span className="ac-code-tag" data-tone="warn">
                        颜色门禁
                      </span>
                    )}
                    {cand.isMaxLevelBlocked && (
                      <span className="ac-code-tag" data-tone="warn">
                        已满级
                      </span>
                    )}
                    {cand.isUnknownEffect && (
                      <span className="ac-code-tag" data-tone="danger">
                        未知
                      </span>
                    )}
                    {cand.isBlockedByAllowReplaceOnFull && (
                      <span className="ac-code-tag" data-tone="warn">
                        禁止满槽替换
                      </span>
                    )}
                    {cand.isBlockedByNoReplaceTarget && (
                      <span className="ac-code-tag" data-tone="danger">
                        无合法替换目标
                      </span>
                    )}
                    {cand.usedFallbackTier > 0 && (
                      <span className="ac-code-tag" data-tone="warn">
                        T{cand.usedFallbackTier}
                      </span>
                    )}
                  </div>

                  {cand.requiresReplace && cand.plannedRemoveCodeId != null && (
                    <div className="ac-code-replace-line">
                      <span>
                        +{String(cand.codeId)} ⇄ -{String(cand.plannedRemoveCodeId)}
                      </span>
                      {removeEntry && <span>({removeEntry.name})</span>}
                      {cand.plannedRemoveScore != null && (
                        <small>旧分 {cand.plannedRemoveScore.toFixed(2)}</small>
                      )}
                    </div>
                  )}

                  {cand.diagnostics.length > 0 && (
                    <small style={{ fontSize: 11 }}>{cand.diagnostics.join(" · ")}</small>
                  )}
                </div>
              );
            })}
          </div>
        </>
      )}
    </section>
  );
}
