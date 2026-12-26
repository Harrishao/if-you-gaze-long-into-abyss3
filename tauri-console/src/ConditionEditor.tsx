import { useEffect, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, Search, ShoppingBag, X } from "lucide-react";
import { bag, lens, parseId, qualityNames, type Bag, type Item, type Condition, type Id } from "./model";
import { colors } from "./Statistics";
import { useDebounced, type Plugin } from "./plugin";

interface Props<T extends Condition = Condition> {
  itemsOnly?: boolean;
  value: T;
  plugin: Plugin;
  change: (value: T, immediate?: boolean) => void;
  flush?: () => void;
  remove?: () => void;
}

function BagFields({ value, change, plugin }: Props<Bag>) {
  const [multiple, setMultiple] = useState(false);
  const equipment = plugin.catalog.data?.equipmentTypes ?? [];
  const rarities =
    plugin.catalog.data?.rarities ?? qualityNames.slice(1).map((label, i) => ({ value: i + 1, label }));
  const types = value.equipmentTypes ?? [];
  const multi = multiple || types.length > 1;
  return (
    <>
      <span className="ac-symbol">
        <ShoppingBag size={16} />
      </span>
      <select
        className="ac-bagtype"
        aria-label="装备类别"
        value={multi ? "multi" : (types[0] ?? "")}
        onChange={(e) => {
          const id = e.target.value;
          setMultiple(id === "multi");
          if (id !== "multi") change({ ...value, equipmentTypes: id ? [Number(id)] : [] }, true);
        }}
      >
        <option value="">任意装备袋</option>
        {equipment.map((t) => (
          <option key={t.value} value={t.value}>
            {t.label}袋
          </option>
        ))}
        {types.length === 1 && !equipment.some((e) => e.value === types[0]) && (
          <option value={types[0]}>类别 {types[0]}</option>
        )}
        <option value="multi">多选类型{multi ? " (" + types.length + ")" : ""}</option>
      </select>
      <select
        className="ac-quality"
        aria-label="最低品质"
        value={value.rarity}
        onChange={(e) => change({ ...value, rarity: Number(e.target.value) }, true)}
      >
        {rarities.map((q) => (
          <option key={q.value} value={q.value}>
            {q.label} 及以上
          </option>
        ))}
      </select>
      {multi && (
        <div className="ac-line ac-wrap ac-equipment">
          {equipment.map((t) => (
            <button
              key={t.value}
              aria-pressed={types.includes(t.value)}
              onClick={() => {
                setMultiple(true);
                change(
                  {
                    ...value,
                    equipmentTypes: types.includes(t.value)
                      ? types.filter((id) => id !== t.value)
                      : [...types, t.value],
                  },
                  true,
                );
              }}
            >
              {t.label}
            </button>
          ))}
          {!types.length && <small>未选时匹配任意装备袋</small>}
        </div>
      )}
    </>
  );
}

function ItemInput({
  plugin,
  id,
  type,
  label,
  change,
  flush,
}: {
  plugin: Plugin;
  id: Id;
  type?: number | null;
  label?: string | null;
  change: (id: Id) => void;
  flush?: () => void;
}) {
  const [typed, setTyped] = useState(id ? String(id) : "");
  useEffect(() => {
    setTyped((previous) => (parseId(previous) === id ? previous : id ? String(id) : ""));
  }, [id]);
  const stable = useDebounced(id, 350);
  const lookup = useQuery({
    queryKey: [plugin.port, "item", type ?? "auto", String(stable)],
    enabled: plugin.online && !!stable && stable === id,
    queryFn: ({ signal }) => plugin.client.resolve(stable, type, signal),
    staleTime: 300000,
  });
  const preset = plugin.catalog.data?.presetItems?.find(
    (p) => p.contentId === id && (type == null || p.contentType === type),
  );
  const name = (id === stable ? lookup.data?.name : null) || preset?.label || label || "物品 ID";
  return (
    <span className="ac-line ac-iteminput">
      <strong title={name}>{name}</strong>
      <input
        aria-label="物品 ID"
        className="ac-itemid"
        inputMode="numeric"
        placeholder="物品 ID"
        aria-invalid={!id}
        value={typed}
        onChange={(e) => {
          const text = e.target.value.trim();
          setTyped(text);
          change(parseId(text));
        }}
        onBlur={flush}
      />
    </span>
  );
}

function ItemFields({ value, change, flush, plugin }: Props<Item>) {
  return (
    <>
      <span className="ac-symbol">
        <Search size={16} />
      </span>
      {value.contentIds.map((id, i) => (
        <span className="ac-line ac-idrow" key={i}>
          {i > 0 && <small>或</small>}
          <ItemInput
            id={id}
            plugin={plugin}
            type={value.contentType ?? null}
            label={value.contentIds.length === 1 ? value.label : null}
            flush={flush}
            change={(updated) =>
              change(
                {
                  ...value,
                  label: null,
                  contentIds: value.contentIds.map((v, index) => (index === i ? updated : v)),
                },
                false,
              )
            }
          />
        </span>
      ))}
      <button
        className="ac-textbtn"
        onClick={() => change({ ...value, contentIds: [...value.contentIds, 0] }, true)}
      >
        + ID
      </button>
      {value.contentIds.length > 1 && (
        <button
          className="ac-textbtn"
          onClick={() => change({ ...value, contentIds: value.contentIds.slice(0, -1) }, true)}
        >
          移除末项
        </button>
      )}
    </>
  );
}

function ConditionNode({ value, plugin, change, flush, remove, itemsOnly }: Props) {
  const [adding, setAdding] = useState(false);
  const close = remove && (
    <button aria-label="移除条件" className="ac-square" onClick={remove}>
      <X size={15} />
    </button>
  );
  const flip = (
    <button
      className="ac-textbtn"
      title="将此条件取反"
      onClick={() => change({ type: "not", child: value }, true)}
    >
      非
    </button>
  );
  if (value.type === "not")
    return (
      <div className="ac-group">
        <div className="ac-ghead">
          <strong>不满足</strong>
          <span className="ac-space" />
          <button className="ac-textbtn" onClick={() => change(value.child, true)}>
            取消取反
          </button>
          {close}
        </div>
        <div className="ac-branches">
          <ConditionNode
            value={value.child}
            itemsOnly={itemsOnly}
            plugin={plugin}
            flush={flush}
            change={(child, immediate) => change({ ...value, child }, immediate)}
          />
        </div>
      </div>
    );
  if (value.type === "equipment_bag" || value.type === "item") {
    return (
      <div className="ac-atom" style={{ "--loot": colors[value.type === "item" ? 3 : value.rarity] }}>
        {value.type === "item" ? (
          <ItemFields value={value} change={change} flush={flush} plugin={plugin} />
        ) : (
          <BagFields value={value} change={change} flush={flush} plugin={plugin} />
        )}
        <span className="ac-space" />
        <label className="ac-count">
          ×{" "}
          <input
            aria-label="最少数量"
            type="number"
            className="ac-number"
            min={1}
            value={value.minCount || ""}
            onChange={(e) => change({ ...value, minCount: Number(e.target.value) }, false)}
            onBlur={flush}
          />
        </label>
        {close}
      </div>
    );
  }

  const add = (n: Condition) => {
    change({ ...value, children: [...value.children, n] }, true);
    setAdding(false);
  };
  const newItem = (): Item => itemsOnly
    ? { type: "item", contentIds: [0], contentType: null, minCount: 1 }
    : lens(plugin.catalog.data);
  return (
    <div className={"ac-group" + (remove ? "" : " ac-rootgroup")}>
      <div className="ac-ghead">
        {!remove && <h4>掉落要求</h4>}
        <select
          aria-label="条件组关系"
          className="ac-op"
          value={value.type}
          onChange={(e) => change({ ...value, type: e.target.value === "and" ? "and" : "or" }, true)}
        >
          <option value="or">满足任一</option>
          <option value="and">全部满足</option>
        </select>
        {value.type === "and" && <span className="ac-note">同一件只计一次</span>}
        <span className="ac-space" />
        {flip}
        <button className="ac-textbtn" aria-expanded={adding} onClick={() => setAdding(!adding)}>
          <Plus size={14} />
          添加
        </button>
        {close}
      </div>
      {adding && (
        <div className="ac-addline">
          {!itemsOnly && <button onClick={() => add(bag())}>装备袋</button>}
          <button onClick={() => add(newItem())}>物品</button>
          <button onClick={() => add({ type: "and", children: [itemsOnly ? newItem() : bag()] })}>条件组</button>
          <button onClick={() => add({ type: "not", child: newItem() })}>排除物品</button>
          <button className="ac-square" aria-label="取消添加" onClick={() => setAdding(false)}>
            <X size={14} />
          </button>
        </div>
      )}
      <div className="ac-branches">
        {value.children.map((child, i) => (
          <ConditionNode
            key={i + child.type}
            itemsOnly={itemsOnly}
            plugin={plugin}
            value={child}
            flush={flush}
            change={(updated, immediate) =>
              change(
                { ...value, children: value.children.map((c, index) => (index === i ? updated : c)) },
                immediate,
              )
            }
            remove={() =>
              change(
                { ...value, children: value.children.filter((_, index) => index !== i) },
                true,
              )
            }
          />
        ))}
      </div>
    </div>
  );
}

export function ConditionEditor(props: Props) {
  const { value, change } = props;
  let wrap: ReactNode;
  if (value.type !== "and" && value.type !== "or")
    wrap = (
      <div className="ac-line">
        <h4>掉落要求</h4>
        <button className="ac-textbtn" onClick={() => change({ type: "or", children: [value] }, true)}>
          转为条件组
        </button>
      </div>
    );
  return (
    <>
      {wrap}
      <ConditionNode {...props} />
    </>
  );
}
