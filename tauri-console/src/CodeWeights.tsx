import { ChevronDown, SlidersHorizontal } from "lucide-react";
import { type ReactNode, useId } from "react";
import { CODE_EFFECT_META, type CodePolicyProfile, type CodeEffectKey } from "./codeModel";
import type { readCodeParty } from "./codePresets";
import type { Mode } from "./model";

function Weight({
  label,
  value,
  update,
  min = 0,
  max = 10,
  step = 0.1,
  suffix = "",
  note,
  children,
  tone,
  mark,
  ratio,
  hint,
}: {
  label: string;
  value: number;
  update: (value: number) => void;
  min?: number;
  max?: number;
  step?: number;
  suffix?: string;
  note?: string;
  children?: ReactNode;
  tone?: string;
  mark?: string;
  ratio?: string;
  hint?: string;
}) {
  const id = useId();
  return (
    <div className="weight" title={hint}>
      <label htmlFor={id} className={tone} data-mark={mark}>
        {label}
        {note && <small> {note}</small>}
      </label>
      {children}
      <input
        type="number"
        id={id}
        required
        min={min}
        max={max}
        step={ratio === undefined ? step : "any"}
        aria-label={label + suffix}
        value={ratio ?? (Number.isFinite(value) ? value : "")}
        disabled={ratio !== undefined}
        onChange={(event) => update(event.target.valueAsNumber)}
      />
    </div>
  );
}

const effects: CodeEffectKey[] = [
  "damageUp",
  "maxHp",
  "skillDamageUp",
  "takenDamageDown",
  "criticalDamage",
  "defence",
  "criticalRate",
  "chargeMana",
  "attack",
  "skillChargeRate",
  "comboRate",
  "skillCharge",
  "grantCrest",
];
const limits = [
  ["replaceMinGainThreshold", "替换最小净收益"],
  ["rerollThreshold", "重随阈值"],
  ["declineThreshold", "放弃阈值"],
] as const;
const labels = { passion: "情热", impact: "冲击", front: "前排", back: "后排" };

export function CodeWeights({
  mode,
  profile,
  party,
  change,
}: {
  mode: Mode;
  profile: CodePolicyProfile;
  party: ReturnType<typeof readCodeParty>;
  change: (profile: CodePolicyProfile) => void;
}) {
  const { advanced, erosion, system, position } = profile;
  const total = party.slots.length;
  const settings = { ...system, ...position };
  function adaptive(key: keyof typeof labels) {
    const setting = settings[key];
    const section = key === "passion" || key === "impact" ? "system" : "position";
    const update = (next: typeof setting) =>
      change({ ...profile, [section]: { ...profile[section], [key]: next } });
    const ratio = total ? (party.counts[key] / total).toFixed(2) : "1.0";
    const label = labels[key];
    return (
      <Weight
        label={label}
        suffix="权重"
        value={setting.value}
        update={(value) => update({ ...setting, value })}
        tone={key === "back" ? "backline" : key}
        mark={key === "front" ? "F" : key === "back" ? "B" : undefined}
        hint={key === "passion" ? "火 / 水 / 土" : key === "impact" ? "光 / 暗 / 无" : undefined}
        ratio={setting.mode === "adaptive" ? ratio : undefined}
      >
        <div className="seg" role="group" aria-label={label + "模式"}>
          {(["manual", "adaptive"] as const).map((value) => (
            <button
              key={value}
              aria-pressed={setting.mode === value}
              disabled={value === "adaptive" && !(setting.value >= 0 && setting.value <= 10)}
              onClick={() => update({ ...setting, mode: value })}
            >
              {value === "manual" ? "手动" : "自适应"}
            </button>
          ))}
        </div>
      </Weight>
    );
  }
  return (
    <>
      <section className="weights" aria-label="权重调节">
        <div className="row">
          <SlidersHorizontal className="ico section-icon" />
          <h2>权重调节</h2>
          <span className="space quiet">系数 0 – 10</span>
        </div>
        <div className="pair weight-groups">
          <div>
            <h3 className="sub">体系</h3>
            {adaptive("passion")}
            {adaptive("impact")}
          </div>
          <div>
            <h3 className="sub">站位</h3>
            {adaptive("front")}
            {adaptive("back")}
          </div>
        </div>
        <div className="pair erosion">
          <Weight
            label="侵蚀 · 线性联动"
            value={erosion.linear}
            update={(linear) => change({ ...profile, erosion: { ...erosion, linear } })}
          />
          <Weight
            label="侵蚀 · 阈值触发"
            value={erosion.threshold}
            hint="合并 10%、30%、50%、70%、100% 触发阈值"
            update={(threshold) => change({ ...profile, erosion: { ...erosion, threshold } })}
          />
        </div>
        {!total && Object.values(settings).some((s) => s.mode === "adaptive") && (
          <p id="fallback">尚未读取到当前编队，自适应系数暂按 1.0 计算。</p>
        )}
        <div className="effect-heading row">
          <h3 className="sub">效果底分</h3>
          <span className="space quiet">底分 0 – 1000</span>
        </div>
        <div className="pair" id="effects">
          {effects.map((key) => {
            const meta = CODE_EFFECT_META.find((effect) => effect.key === key)!;
            return (
              <Weight
                key={key}
                label={meta.label}
                suffix="底分"
                max={1000}
                step={1}
                value={profile.effects[key]}
                note={meta.nether1Only ? "仅一深渊常规卡" : meta.note}
                update={(value) => change({ ...profile, effects: { ...profile.effects, [key]: value } })}
              />
            );
          })}
          <Weight
            label="研究点获取提升"
            suffix="底分"
            note="局外收益"
            value={profile.meta.researchPoint}
            step={1}
            max={1000}
            update={(researchPoint) => change({ ...profile, meta: { researchPoint } })}
          />
        </div>
      </section>
      <details className="advanced">
        <summary className="row">
          <ChevronDown className="ico arrow" />
          高级参数<span className="quiet space">满槽替换、重随与放弃</span>
        </summary>
        <div className="more">
          {mode === "nether2" && (
            <>
              <h3 className="sub">
                第二深渊等级系数 <span className="quiet">大于 0，不超过 20，逐级不降低</span>
              </h3>
              <div className="levels">
                {advanced.levelMultipliers.map((value, i) => (
                  <Weight
                    label={"Lv" + (i + 1)}
                    key={i}
                    min={0.01}
                    max={20}
                    step={0.01}
                    value={value}
                    update={(n) =>
                      change({
                        ...profile,
                        advanced: {
                          ...advanced,
                          levelMultipliers: advanced.levelMultipliers.map((m, j) => (i === j ? n : m)),
                        },
                      })
                    }
                  />
                ))}
              </div>
            </>
          )}
          <div className="pair">
            <label className="check">
              <input
                type="checkbox"
                checked={advanced.allowReplaceOnFull}
                onChange={(event) =>
                  change({ ...profile, advanced: { ...advanced, allowReplaceOnFull: event.target.checked } })
                }
              />
              满槽允许择优替换
            </label>
            {limits.map(([key, label]) => (
              <Weight
                key={key}
                label={label}
                min={-1000}
                max={1000}
                step={1}
                value={advanced[key]}
                update={(value) => change({ ...profile, advanced: { ...advanced, [key]: value } })}
              />
            ))}
          </div>
        </div>
      </details>
    </>
  );
}
