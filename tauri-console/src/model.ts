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
export interface Status {
  abyssSl: AbyssStatus;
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

const positive = (n: number) => Number.isInteger(n) && n > 0 && n <= 2147483647;
export function ruleError(rule: Rule): string | undefined {
  if (!rule.name.trim()) return "请填写规则名称";
  const { floorMin, floorMax } = rule.scope;
  if ([floorMin, floorMax].some((n) => n != null && !positive(n))) return "楼层需填写正整数或留空";
  if (floorMin != null && floorMax != null && floorMin > floorMax) return "起始楼层不能高于结束楼层";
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
  return check(rule.condition, 0);
}

export function buildPreview(saved: Rule[], edited: Rule) {
  return edited.id ? saved.map((r) => (r.id === edited.id ? edited : r)) : [...saved, edited];
}
export type Order = "rarity" | "totalAmount" | "updateSeq" | "displayName" | "contentId";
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
