import { useMemo, useRef, useState } from "react";
import { Ban, ChevronDown, ChevronUp, Layers, Pin, Plus, X } from "lucide-react";
import { Dialog, CodeBottle } from "./CodeControls";
import {
  CODE_CATEGORIES,
  SPECIAL_CODE_NOTES,
  extractCatalogCardTags,
  type CodeCatalogEntry,
  type CodePolicyProfile,
} from "./codeModel";
import { setCodeList, type CodeList } from "./codePresets";
import type { Id, Mode } from "./model";
import type { Plugin } from "./plugin";

const lists = {
  pinIds: { name: "Pin", title: "必抓", kind: "pin", icon: Pin },
  banIds: { name: "Ban", title: "排除", kind: "ban", icon: Ban },
} as const;

function CatalogDialog({
  plugin,
  entries,
  profile,
  target,
  accept,
  close,
}: {
  plugin: Plugin;
  entries: CodeCatalogEntry[];
  profile: CodePolicyProfile;
  target: CodeList;
  accept: (ids: Id[]) => void;
  close: () => void;
}) {
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState(0);
  const [selected, setSelected] = useState(() => new Set(profile[target]));
  const opposite = profile[target === "pinIds" ? "banIds" : "pinIds"];
  const { name, kind } = lists[target];
  const title = "添加 " + name;
  const moved = opposite.filter((id) => selected.has(id)).length;
  const results = useRef<HTMLDivElement>(null);
  const items = useMemo(
    () =>
      entries.map((entry) => {
        const tags = extractCatalogCardTags(entry);
        const note = SPECIAL_CODE_NOTES[Number(entry.id)]?.text;
        const color = CODE_CATEGORIES.find((c) => c.value === entry.category)?.label;
        const info = [
          color ?? entry.categoryLabel,
          entry.rarityLabel,
          tags.domain,
          tags.systemLabel,
          tags.positionLabel,
          tags.erosionLabel,
          entry.description,
        ]
          .filter(Boolean)
          .join(" · ");
        return {
          entry,
          info,
          note,
          search: [entry.id, entry.name, entry.categoryLabel, info, note].join(" ").toLowerCase(),
        };
      }),
    [entries],
  );
  const needle = query.trim().toLowerCase();
  const matches = items.filter(
    (item) => (!category || category === item.entry.category) && item.search.includes(needle),
  );
  const catalog = plugin.codeCatalog;
  return (
    <Dialog title={title} close={close} list={kind}>
      <header className="row">
        <h2>{title}</h2>
        <button className="space icon-btn" aria-label="关闭目录" onClick={close}>
          <X className="ico" />
        </button>
      </header>
      <div className="search">
        <input
          type="search"
          placeholder="搜索名称、ID、颜色或效果"
          aria-label="搜索代码"
          value={query}
          onChange={(event) => {
            setQuery(event.target.value);
            results.current?.scrollTo(0, 0);
          }}
        />
        <div className="row">
          <span className="quiet">代码目录 · {matches.length} 张</span>
          <select
            className="space"
            aria-label="筛选颜色"
            value={category}
            onChange={(event) => {
              setCategory(+event.target.value);
              results.current?.scrollTo(0, 0);
            }}
          >
            <option value={0}>全部颜色</option>
            {CODE_CATEGORIES.map((c) => (
              <option key={c.value} value={c.value}>
                {c.label}
              </option>
            ))}
          </select>
        </div>
      </div>
      <div className="results" ref={results}>
        {!catalog.data?.available ? (
          <p className="status-line">
            {catalog.data?.error || (catalog.isFetching ? "正在读取目录…" : "代码目录暂不可用")}
            <button disabled={catalog.isFetching} onClick={() => void catalog.refetch()}>
              重新读取
            </button>
          </p>
        ) : (
          !matches.length && <p className="empty">没有匹配的代码，请更换名称或颜色。</p>
        )}
        {matches.map(({ entry, info, note }) => {
          const checked = selected.has(entry.id);
          return (
            <button
              key={String(entry.id)}
              className="result"
              aria-pressed={checked}
              onClick={() => {
                const next = new Set(selected);
                if (checked) next.delete(entry.id);
                else next.add(entry.id);
                setSelected(next);
              }}
            >
              <CodeBottle category={entry.category} />
              <span>
                <span>
                  {entry.name} · {String(entry.id)}
                </span>
                <small>{info}</small>
                {note && <small className="notice">{note}</small>}
              </span>
              <span className="pick">{checked ? "已选" : opposite.includes(entry.id) ? "移入" : "添加"}</span>
            </button>
          );
        })}
      </div>
      <footer className="row">
        <span className="quiet" aria-live="polite">
          已选 {selected.size} 张{moved ? "，从另一栏移入 " + moved + " 张" : ""}
        </span>
        <button className="btn space" onClick={close}>
          取消
        </button>
        <button className="btn primary" onClick={() => accept([...selected])}>
          确定
        </button>
      </footer>
    </Dialog>
  );
}

export function CodeLists({
  plugin,
  mode,
  profile,
  change,
}: {
  plugin: Plugin;
  mode: Mode;
  profile: CodePolicyProfile;
  change: (profile: CodePolicyProfile) => void;
}) {
  const [target, setTarget] = useState<CodeList>();
  const pair = useRef<HTMLDivElement>(null);
  const catalog = plugin.codeCatalog.data;
  const entries = useMemo(
    () => (catalog?.available ? catalog.codes.filter((e) => e.modeKey.trim().toLowerCase() === mode) : []),
    [catalog, mode],
  );
  const directory = useMemo(() => new Map(entries.map((e) => [e.id, e])), [entries]);
  const { allowedCategories: colors, pinOverridesColorGate: override } = profile;
  const blocked = profile.pinIds.some(
    (id) => directory.has(id) && !colors.includes(directory.get(id)!.category),
  );
  const warning = !colors.length
    ? override
      ? "未选择颜色，仅允许 Pin 中的代码。"
      : "未选择颜色，所有常规代码都将被过滤。"
    : blocked && !override
      ? "部分 Pin 代码受颜色限制，常规抓取时会被过滤。"
      : "";
  function update(key: CodeList, index: number, delta: number) {
    const ids = [...profile[key]];
    const [id] = ids.splice(index, 1);
    if (delta) ids.splice(index + delta, 0, id);
    change({ ...profile, [key]: ids });
    requestAnimationFrame(() => {
      const row = pair.current?.querySelectorAll('[data-list="' + lists[key].kind + '"] .entry')[
        Math.min(index + delta, ids.length - 1)
      ];
      row?.scrollIntoView({ block: "nearest" });
    });
  }
  return (
    <section className="choices" aria-label="抓取范围">
      <div className="row">
        <Layers className="ico section-icon" />
        <h2>抓取范围</h2>
        <label className="space check">
          <input
            type="checkbox"
            checked={override}
            onChange={() => change({ ...profile, pinOverridesColorGate: !override })}
          />
          白名单不受颜色限制
        </label>
      </div>
      <div className="colors" role="group" aria-label="允许抓取的颜色">
        {CODE_CATEGORIES.map(({ value, shortLabel }) => (
          <label key={value} className="color-choice" data-color={value}>
            <input
              type="checkbox"
              value={value}
              checked={colors.includes(value)}
              onChange={(event) =>
                change({
                  ...profile,
                  allowedCategories: event.target.checked
                    ? [...colors, value].sort()
                    : colors.filter((c) => c !== value),
                })
              }
            />
            <b><span>{shortLabel}</span><CodeBottle category={value} /></b>
          </label>
        ))}
      </div>
      {warning && (
        <p id="gate-warn" role="status">
          {warning}
        </p>
      )}
      <div className="pair lists" ref={pair}>
        {(["pinIds", "banIds"] as const).map((key) => {
          const { title, name, kind, icon: Icon } = lists[key];
          const pin = key === "pinIds";
          const List = pin ? "ol" : "ul";
          const ids = profile[key];
          return (
            <section
              key={key}
              className="list"
              data-list={kind}
              aria-label={pin ? "必抓白名单" : "排除黑名单"}
            >
              <div className="list-head row">
                <Icon className="ico" />
                <h3 title={pin ? "越靠前越优先" : "从常规候选中排除"}>
                  {title} <span>{name}</span>
                </h3>
                <output>{ids.length}</output>
                <button
                  className="space"
                  aria-label={"添加 " + name}
                  aria-haspopup="dialog"
                  onClick={() => setTarget(key)}
                >
                  <Plus className="ico" />
                  <span>添加</span>
                </button>
              </div>
              <List aria-label={pin ? "按优先级排列的必抓代码" : "排除代码"}>
                {!ids.length && <li className="empty">暂无代码</li>}
                {ids.map((id, i) => {
                  const item = directory.get(id);
                  const label = item?.name || "#" + id;
                  return (
                    <li
                      className="entry"
                      key={String(id)}
                      title={"#" + id + " · " + label + " " + (item?.description ?? "")}
                    >
                      {pin && <span className="rank">{i + 1}</span>}
                      <CodeBottle category={item?.category ?? 0} />
                      <span className="name">{label}</span>
                      {item && <code>{String(id)}</code>}
                      <div className="actions">
                        {pin && (
                          <>
                            <button
                              className="icon-btn"
                              title={"上移 " + label}
                              aria-label={"上移 " + id}
                              disabled={!i}
                              onClick={() => update(key, i, -1)}
                            >
                              <ChevronUp className="ico" />
                            </button>
                            <button
                              className="icon-btn"
                              title={"下移 " + label}
                              aria-label={"下移 " + id}
                              disabled={i === ids.length - 1}
                              onClick={() => update(key, i, 1)}
                            >
                              <ChevronDown className="ico" />
                            </button>
                          </>
                        )}
                        <button
                          className="icon-btn remove"
                          title={"移除 " + label}
                          aria-label={"移除 " + name + " " + id}
                          onClick={() => update(key, i, 0)}
                        >
                          <X className="ico" />
                        </button>
                      </div>
                    </li>
                  );
                })}
              </List>
            </section>
          );
        })}
      </div>
      {target && (
        <CatalogDialog
          plugin={plugin}
          entries={entries}
          profile={profile}
          target={target}
          close={() => setTarget(undefined)}
          accept={(ids) => {
            change(setCodeList(profile, target, ids));
            setTarget(undefined);
            if (ids.some((id) => !profile[target].includes(id))) {
              requestAnimationFrame(() => {
                const list = pair.current?.querySelector(
                  '[data-list="' + lists[target].kind + '"] :is(ol,ul)',
                );
                list?.scrollTo(0, list.scrollHeight);
              });
            }
          }}
        />
      )}
    </section>
  );
}
