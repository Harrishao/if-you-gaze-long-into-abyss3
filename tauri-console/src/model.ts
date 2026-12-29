export const modes = { nether1: "第一深渊", nether2: "第二深渊" };
export type Mode = keyof typeof modes;
export type Bucket = Mode | "combined";
export type Id = number | bigint;
export type Scope = "any" | "normal" | "strong" | "miniBoss" | "boss" | "event";
export const scopeNames: Record<Scope, string> = {
  any: "全部战斗",
  normal: "仅普通战斗",
  strong: "仅强敌",
  miniBoss: "MiniBoss",
  boss: "Boss",
  event: "事件",
};

export interface Catalog {
  dailyTasks?: TaskOption[];
  rewardTasks?: TaskOption[];
  rarities: { value: number; label: string }[];
  equipmentTypes: { value: number; label: string; group: string }[];
  battleScopes: { value: Scope; label: string }[];
  presetItems: { contentType: number; contentId: Id; label: string }[];
}
export interface Item {
  type: "item";
  contentIds: Id[];
  contentType?: number | null;
  label?: string | null;
  minCount: number;
}
export interface Bag {
  type: "equipment_bag";
  equipmentTypes?: number[] | null;
  rarity: number;
  minCount: number;
}
export type Condition =
  Bag | Item | { type: "and" | "or"; children: Condition[] } | { type: "not"; child: Condition };
export interface Rule {
  id: string;
  name: string;
  enabled: boolean;
  scope: { floorMin: number | null; floorMax: number | null; battleScope: Scope };
  condition: Condition;
}
export type Rules = Record<Mode, Rule[]>;
export interface Evaluation {
  decision: "keep" | "reroll" | "passThrough";
  captureId: Id;
  floorLevel: number | null;
  mode: Mode | null;
  reason: string;
  matchedRuleNames: string[];
  applicableRuleIds: string[];
  matchedDropIndices: number[];
  warnings: string[];
}
export interface AbyssStatus {
  enabled: boolean;
  defeatProtectionEnabled: boolean;
  state: string;
  statusMessage: string;
  isNetherBattleActive: boolean;
  activeMode: Mode | null;
  isCombatTimeFrozen: boolean;
  lastEvaluation: Evaluation | null;
}
export type Settings = Partial<Pick<AbyssStatus, "enabled" | "defeatProtectionEnabled">>;
export interface GeneralSlRule {
  id: string;
  name: string;
  enabled: boolean;
  condition: Condition;
}
export interface GeneralSlRulesDocument {
  schemaVersion: number;
  updatedAtUtc: string;
  rules: GeneralSlRule[];
}
export interface GeneralSlEvaluation {
  decision: "keep" | "reroll" | "passThrough";
  captureId: Id;
  source: string;
  questType: number;
  questId: Id;
  reason: string;
  applicableRuleIds?: string[];
  matchedRuleIds?: string[];
  matchedRuleNames?: string[];
  matchedDropIndices: number[];
  warnings: string[];
}
export interface GeneralSlStatus {
  enabled: boolean;
  state: string;
  statusMessage: string;
  isBattleActive: boolean;
  activeEngine: string | null;
  activeQuestType: number | null;
  activeQuestId: Id | null;
  isCombatTimeFrozen: boolean;
  hasCondition: boolean;
  ruleCount?: number;
  enabledRuleCount?: number;
  totalEvaluatedCount: number;
  totalKeepCount: number;
  totalRerollCount: number;
  totalPassThroughCount: number;
  totalDefeatTriggeredCount: number;
  totalRetryClickedCount: number;
  lastEvaluation: GeneralSlEvaluation | null;
}
export interface GeneralSlConditionDocument {
  schemaVersion: number;
  updatedAtUtc: string;
  condition: Condition | null;
}
export type GeneralSlSettings = Partial<Pick<GeneralSlStatus, "enabled">>;
export const generalDecisions = { keep: "命中保留", reroll: "战败再战", passThrough: "直接放行" } as const;
const generalSlStateLabels: Record<string, string> = {
  idle: "待命",
  waitingforbattlescene: "等待进战",
  waitingforbattleready: "等待就绪",
  waitingforretry: "等待再挑战",
};
export function generalSlStateLabel(state?: string | null): string {
  const key = (state ?? "").trim().toLowerCase();
  return generalSlStateLabels[key] ?? (state || "待命");
}
export type AbyssNavState =
  | "idle"
  | "running"
  | "yieldingToSl"
  | "pausedNoRoute"
  | "pausedNeedCodePicker"
  | "pausedWaitingBoost"
  | "pausedOutOfTickets"
  | "pausedTargetFloorReached"
  | "pausedUnsupportedMode"
  | "pausedError";

export const navStateLabels: Record<string, string> = {
  idle: "待命",
  running: "寻路中",
  yieldingtosl: "等待自动 SL",
  pausednoroute: "无可行路线",
  pausedneedcodepicker: "待选代码",
  pausedwaitingboost: "等待多倍",
  pausedoutoftickets: "门票不足",
  pausedtargetfloorreached: "已达目标层",
  pausedunsupportedmode: "不支持的模式",
  pausederror: "异常暂停",
};

export function normalizeNavState(state?: string | null): string {
  return (state ?? "").trim().toLowerCase();
}

export function navStateLabel(state?: string | null): string {
  const key = normalizeNavState(state);
  return navStateLabels[key] ?? (state || "待命");
}

export function isNavPausedState(state?: string | null): boolean {
  return normalizeNavState(state).startsWith("paused");
}

export interface AbyssNavStatus {
  enabled: boolean;
  state: string;
  statusMessage: string;
  activeMode: Mode | null;
  tripleTicketStartFloor: number;
  enableSmartTripleTicket: boolean;
  targetFloorLimit: number | null;
  floorLevel: number | null;
  erosionPoint: number | null;
  maxErosionPoint: number | null;
  isErosionAnomalous: boolean;
  aliveCount: number;
  partyMemberCount: number;
  minAliveHpPercent: number | null;
  maxAliveHpPercent: number | null;
  usedTicket: number | null;
  effectiveMultiplier: number;
  canNetherBoost: boolean | null;
  ticketCount: number | null;
  availablePlayCount: number | null;
  netherGold: number | null;
  treasureKey: number | null;
  hasFeasiblePlan: boolean;
  planSummary: string | null;
  codePickerEnabled?: boolean;
  codePickerObserveOnly?: boolean;
  codeTransactionState?: string;
  blueNetCount?: number | null;
  hasBlue5ErosionSkill?: boolean | null;
  erosionRiseDelta?: number | null;
  erosionFallDelta?: number | null;
  hasResolvedErosionModifiers?: boolean;
  lastCodePickSummary?: string | null;
}

export type AbyssNavSettings = Partial<
  Pick<
    AbyssNavStatus,
    | "enabled"
    | "tripleTicketStartFloor"
    | "enableSmartTripleTicket"
    | "targetFloorLimit"
    | "codePickerObserveOnly"
  >
>;

export interface ApiPartyMember {
  partyIndex: number;
  characterId: Id;
  partyPosition: number;
  isAlive: boolean;
  hpPercent: number | null;
  power: number;
  elementType?: number;
  manaType?: number;
}

export interface ApiTelemetry {
  floorLevel: number | null;
  floorIndex: number | null;
  erosionPoint: number | null;
  maxErosionPoint: number | null;
  peakErosionPoint?: number | null;
  isErosionAnomalous: boolean;
  erosionSource: string | null;
  partyMembers: ApiPartyMember[];
  aliveCount: number;
  minAliveHpPercent: number | null;
  maxAliveHpPercent: number | null;
  avgAliveHpPercent: number | null;
  netherGold: number | null;
  treasureKey: number | null;
  ticketCount: number | null;
  freeStack: number | null;
  availablePlayCount: number | null;
  usedTicket: number | null;
  effectiveMultiplier: number;
  canNetherBoost: boolean | null;
  hasErosionReduceCode30024: boolean;
  hasErosionEnhanceCode40024: boolean;
  blueNetCount?: number | null;
  hasBlue5ErosionSkill?: boolean | null;
  erosionRiseDelta?: number | null;
  erosionFallDelta?: number | null;
  hasResolvedErosionModifiers?: boolean;
  diagnostics: string[];
}

export interface ApiEventOption {
  partId: Id;
  slotIndex: number;
  selectText: string;
  effectText: string;
  officialSummaryText: string;
  targetType1: number;
  targetType2: number;
  targetType3: number;
  param1: number;
  param2: number;
  param3: number;
  contentType: number;
  contentId: Id;
  amount: number;
  isRoulette: boolean;
  rouletteSuccessRateText: string | null;
  isSelectable: boolean;
  notEnoughText: string | null;
}

export interface ApiShopItem {
  shopContentId: Id;
  slotIndex: number;
  contentType: number;
  contentId: Id;
  name: string;
  price: number;
  currencyType: number;
  rarity: number;
  amount: number;
  isEquipmentBag: boolean;
  equipmentType: number | null;
  bagRank: number | null;
  isAppraisalLens: boolean;
  soldOut: boolean;
  matchesSlRule: boolean;
}

export interface ApiMapNode {
  nodeKey: string;
  mapFloorId: Id;
  extendId: Id;
  floorLevel: number;
  floorIndex: number;
  floorPosition: number;
  rawFloorType: number;
  nodeType: string | number;
  isUnlocked: boolean;
  isVisited: boolean;
  isCurrent: boolean;
  codeDropRatio: number | null;
  nextKeys: string[];
  detailSummary: string;
  eventId: Id | null;
  eventOptions: ApiEventOption[];
  shopItems: ApiShopItem[];
}

export interface ApiNodeChoicePlan {
  nodeKey: string;
  nodeType: string | number;
  chosenKind: string;
  optionPartId: Id | null;
  optionSlotIndex: number | null;
  shopPurchaseIds: Id[];
  reason: string;
  projectedErosion: number | null;
  projectedAliveCount: number | null;
  projectedRisk: number | null;
}

export interface ApiRoutePlan {
  available: boolean;
  mode: Mode;
  isFeasible: boolean;
  failureReason: string | null;
  strongScore: number;
  normalScore: number;
  strongEnemyCount: number;
  normalBattleCount: number;
  shopMatchedBuyCount: number;
  keyedTreasureCount: number;
  effectiveMultiplier: number;
  endErosion: number | null;
  endAliveCount: number | null;
  endMinAliveHp: number | null;
  pathRisk: number;
  pathNodeKeys: string[];
  nodeChoices: ApiNodeChoicePlan[];
  diagnostics: string[];
}

export interface ApiMapSnapshot {
  available: boolean;
  mode: Mode;
  floorLevel: number | null;
  currentNodeKey: string | null;
  startFloorLevel: number | null;
  maxTotalFloorSize: number | null;
  visitedNodeKeys: string[];
  telemetry: ApiTelemetry | null;
  nodes: ApiMapNode[];
  plan: ApiRoutePlan | null;
  error: string | null;
}

export type Flow = "dailyRoutine" | "rewardClaim";
export interface TaskOption {
  key: string;
  label: string;
}
export interface AutomationCheckpoint {
  flow: string;
  currentTask: string | null;
  returningHomeAtEnd: boolean;
  remainingTasks: string[];
  completedTasks: string[];
  summaryNotes: string[];
  interruptedStatus: string;
  reason: string;
  interruptedAtUtc: string;
}
export interface Automation {
  status: string;
  statusMessage: string;
  currentFlow: string | null;
  lastFlow: string | null;
  currentTask: string | null;
  runSeq: Id;
  hasDailyCheckpoint?: boolean;
  dailyCheckpoint?: AutomationCheckpoint | null;
  autoDismissPopupsEnabled: boolean;
  autoDismissStatusMessage: string;
  autoDismissCount: number;
  tasks: Record<string, boolean>;
  completedTasks: string[];
  summaryNotes: string[];
  recentActivities: { id: Id; timestampUtc: string; kind: string; message: string }[];
}
export type AutomationCommand =
  | "stop"
  | "resume"
  | "discard"
  | { flow: Flow }
  | { settings: Record<string, boolean> };
export interface EventCatalogItem {
  eventId: Id;
  name: string;
  phase: "opening" | "receivingPeriod" | "closed";
  canStart: boolean;
  unavailableReason?: string | null;
}
export interface EventCatalog {
  ready: boolean;
  events: EventCatalogItem[];
}
export interface EventClearingStatus {
  status: string;
  runSeq: Id;
  skipStory: boolean;
  targetEventId?: Id | null;
  targetEventName?: string | null;
  currentStageName?: string | null;
  statusMessage: string;
  stopReason?: string | null;
  blockedByGeneralSl: boolean;
  recentActivities: Automation["recentActivities"];
}
export type EventClearingCommand = "stop" | { skipStory: boolean; eventId?: Id };
export type LogLevel = "info" | "warn" | "error";
export interface LogPage {
  totalBuffered: number;
  capacity: number;
  latestId: Id;
  items: { id: Id; timestampUtc: string; level: LogLevel; message: string }[];
}
export interface Status {
  automation?: Automation;
  eventClearing?: EventClearingStatus;
  activeScene?: string;
  abyssSl: AbyssStatus;
  generalSl?: GeneralSlStatus;
  abyssNav?: AbyssNavStatus;
  loot: {
    captureEnabled: boolean;
    statsEnabled: boolean;
    recentCount: number;
    nether1Battles: number;
    nether2Battles: number;
  };
}
export interface LedgerItem {
  key: string;
  kind: "item" | "bag";
  rarity: number;
  contentId: Id | null;
  equipmentType: number | null;
  displayName: string;
  totalAmount: number;
  updateSeq: number;
  battleAppearCount: number;
}
export const qualityKeys = ["none", "r", "sr", "ssr", "le", "unique"] as const;
export const qualityNames = ["无", "R", "SR", "SSR", "LE", "UQ"];
export interface Stats {
  totalBattles: number;
  totalDropAmount: number;
  highestBagRarityBattles: Record<(typeof qualityKeys)[number], number>;
  appraisalLensBattles: number;
  items: LedgerItem[];
}
export interface Capture {
  captureId: Id;
  capturedAtUtc?: string;
  questId?: Id;
  source: string;
  floorLevel: number | null;
  battleCategory: string;
  drops: { name: string; contentId: Id; amount: number; rarity: number }[];
}
export const decisions = { keep: "命中保留", reroll: "返回地图", passThrough: "直接放行" };

export function parseId(value: string): Id {
  if (!/^[1-9][0-9]{0,18}$/.test(value)) return 0;
  const n = BigInt(value);
  if (n > 9223372036854775807n) return 0;
  return n <= Number.MAX_SAFE_INTEGER ? Number(n) : n;
}

export function lens(catalog?: Catalog): Item {
  const preset = catalog?.presetItems[0];
  return {
    type: "item",
    contentIds: [preset?.contentId ?? 110001],
    contentType: preset?.contentType ?? 31,
    label: preset?.label ?? "鉴定透镜",
    minCount: 1,
  };
}
export function bag(): Bag {
  return { type: "equipment_bag", rarity: 3, equipmentTypes: [], minCount: 1 };
}
export function makeRule(catalog?: Catalog): Rule {
  return {
    id: "",
    name: "新建规则",
    enabled: false,
    scope: { floorMin: null, floorMax: null, battleScope: "any" },
    condition: { type: "or", children: [lens(catalog)] },
  };
}

export function makeGeneralSlRule(): GeneralSlRule {
  return {
    id: "",
    name: "新建规则",
    enabled: false,
    condition: {
      type: "or",
      children: [{ type: "item", contentIds: [0], contentType: null, minCount: 1 }],
    },
  };
}

export function generalRuleSummary(condition: Condition): string {
  const leaf =
    (condition.type === "or" || condition.type === "and") && condition.children.length === 1
      ? condition.children[0]
      : condition;
  if (leaf.type === "item") {
    const validIds = leaf.contentIds.filter((id) => !!parseId(String(id)));
    if (!validIds.length) return "待填写物品 ID";
    const head = leaf.label?.trim() || validIds.map(String).join(" / ");
    return `${head} × ${leaf.minCount}`;
  }
  if (leaf.type === "equipment_bag") {
    const rarity = qualityNames[leaf.rarity] ?? String(leaf.rarity);
    return `${rarity} 及以上装备袋 × ${leaf.minCount}`;
  }
  if (leaf.type === "not") {
    return "排除条件";
  }
  const op = leaf.type === "and" ? "全部满足" : "满足任一";
  return `${op} · ${leaf.children.length} 项条件`;
}

const positive = (n: number) => Number.isInteger(n) && n > 0 && n <= 2147483647;
export function conditionError(condition: Condition): string | undefined {
  function check(n: Condition, depth: number): string | undefined {
    if (depth > 16) return "条件嵌套不能超过 16 层";
    switch (n.type) {
      case "and":
      case "or":
        if (!n.children.length) return "请为每个条件组添加至少一条条件";
        for (const child of n.children) {
          const error = check(child, depth + 1);
          if (error) return error;
        }
        return;
      case "not":
        return check(n.child, depth + 1);
      case "item":
        if (!n.contentIds.length || n.contentIds.some((id) => !parseId(String(id))))
          return "请输入有效的正整数物品 ID";
        break;
      case "equipment_bag":
        if (!positive(n.rarity) || n.rarity > 5) return "请选择装备袋品质";
        break;
      default:
        return "无法识别的条件类型";
    }
    if (!positive(n.minCount)) return "数量需为正整数";
  }
  return check(condition, 0);
}

export function generalRuleError(rule: GeneralSlRule): string | undefined {
  if (!rule.name.trim()) return "请填写规则名称";
  return conditionError(rule.condition);
}

export function ruleError(rule: Rule): string | undefined {
  if (!rule.name.trim()) return "请填写规则名称";
  const { floorMin, floorMax } = rule.scope;
  if ([floorMin, floorMax].some((n) => n != null && !positive(n))) return "楼层需填写正整数或留空";
  if (floorMin != null && floorMax != null && floorMin > floorMax) return "起始楼层不能高于结束楼层";
  return conditionError(rule.condition);
}

export function buildPreview(saved: Rule[], edited: Rule) {
  return edited.id ? saved.map((r) => (r.id === edited.id ? edited : r)) : [...saved, edited];
}
export type Order = "rarity" | "totalAmount" | "updateSeq" | "displayName" | "contentId";
export function filterLedgerItems(items: LedgerItem[], equipmentOnly: boolean): LedgerItem[] {
  return equipmentOnly ? items.filter((item) => item.kind === "bag") : items;
}

export function sortedItems(items: LedgerItem[], by: Order) {
  return [...items].sort((a, b) => {
    if (by === "displayName") return a.displayName.localeCompare(b.displayName, "zh");
    if (by === "contentId")
      return (
        Number((a.contentId ?? 0) > (b.contentId ?? 0)) - Number((a.contentId ?? 0) < (b.contentId ?? 0))
      );
    return b[by] - a[by] || a.key.localeCompare(b.key);
  });
}
