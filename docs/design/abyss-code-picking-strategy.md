# 深渊代码（Abyss Code）抓取策略、替换系统与寻路侵蚀联动技术设计文档

> **文档状态**：v2（已依据 Gemini + GPT-6.3-astra 双模型联合审查结论修订，待 Phase 0 只读实机核验后分阶段开工）  
> **基准数据**：`abyss-codes-dump.md` / `abyss-codes-dump.json`（UTC `2026-12-25T09:18:01.6315357+00:00`，206 条代码 / 24 条分类技能 / 586 条等级记录 / 220 条 Buff 记录）  
> **范围说明**：本文件为纯技术设计规格，本次修订仅更新本设计文档，未修改任何源代码、测试、前端文件、`docs/api/http-api-v1.md` 或用户个人笔记 `随手的笔记.md`。  
> **关联规则**：遵循仓库 `AGENTS.md`（纯 C# 核心层禁引 Unity/IL2CPP/Project/Absf/Absl、TDD `Red -> Green -> Refactor`、IL2CPP 禁用 `foreach`、使用 `GetIl2CppType()?.FullName` 与 `TryCast<T>()`）。

---

## 1. 背景、目标与非目标

### 1.1 背景
当前 `IfYouGazeLongIntoAbyss3` 已具备深渊地图读取、路线规划（`AbyssRoutePlanner`）、自动寻路状态机（`AbyssNavCoordinator`）、常见弹窗执行器（`AbyssActionExecutor`）以及全量深渊代码主表导出能力（`AbyssCodeCatalogReader` / `GET /api/v1/abyss-nav/codes/catalog`），但在遇到 `AbyssCodeSelectPopup` 时仍使用 `PauseForManualCodePicker` 暂停等待人工操作。同时，`AbyssRoutePlanner` 目前仅通过硬编码的 `30024` / `40024` 判断侵蚀修正，尚未按模式隔离、未纳入 `130024` / `140024` 等级参数，也尚未纳入蓝 5 分类技能抵消后的叠加效果。

### 1.2 核心目标
1. **可解释、低心智负担的评分体系**：基于实机导出的 206 条代码结构化字段，收敛为五栏核心权重 + 默认收起的高级参数。
2. **双深渊模式隔离与开关解耦**：
   - `nether1` 与 `nether2` 各自独立维护完整策略配置，支持跨模式权重复制（隔离 `pinIds`/`banIds` 与 `enabled`）与预设管理。
   - **自动抓码开关与自动寻路总开关解耦**：`profiles.{mode}.enabled` 与 `AbyssNavSettings.Enabled` 相互独立。在非战斗、非 SL、非探索场景且未被人工暂停锁阻断时，只要当前活动模式的 `profiles.{mode}.enabled == true`，即自动执行代码选择/升级/替换/结果弹窗事务；因此 **`nether2` 虽然暂不开放自动寻路地图推进，但可在 `profiles.nether2.enabled == true` 时独立启用自动抓码**。
   - 当 `profiles.{mode}.enabled == false` 且自动寻路运行中遇到选卡/替换弹窗时，维持暂停 `PausedNeedCodePicker` 等待人工操作。
3. **完整覆盖选择与替换闭环**：支持正常三选一、重随（Reroll）、放弃（Decline）、`nether2` 升级净收益计算、满槽择优替换、直接授予/溢出替换（无前置 `CodeSelectPopup`）、`nether2` 负面码（`Happening`）强制挑选与合法替换清除。
4. **编队人数占比自适应**：`system`（情热/冲击）与 `position`（前排/后排）均支持逐项独立 `[手动输入 / 自适应]` 切换，并带联合零覆盖保护。
5. **寻路侵蚀修正联动与缓存失效**：按模式隔离持有读取，优先复用游戏分类收益接口计算蓝紫抵消与蓝 5 技能，并叠加 `30024`/`130024` 与 `40024`/`140024` 的实际等级修正量；持有代码变化后强制使地图与路线缓存失效。

### 1.3 非目标（明确不做）
- **稀有度不参与主公式**：实机核验证明稀有度与强度非强相关，仅在必要时由效果底分/等级上限自然体现。
- **不引入凑羁绊 / 凑蓝 5 权重参数**：蓝 5 仅被动反馈到寻路侵蚀模拟，不加入抓取打分公式，避免公式过重不可控。
- **不加入“首张充能高优先级/衰减”开关**：`AbilityEffectChargeMana` 等直接归入对应效果底分。
- **负面码不按数值幅度加权**：`Happening` 仅取对应正面效果底分的负值，不乘数值额度（例如 `-30%` 不乘 `1.5`），且负面专用破局链不使用 `TieBreakerMagnitude`。
- **自适应不使用战力（`Power`）**：游戏内战力指标参考性弱，仅采用主战编队人数占比。
- **本阶段暂不开放 `nether2` 自动寻路主体**：`AbyssRoutePlanner` 对 `nether2` 仍维持现状（地图透视可用），但代码策略数据结构、评估器、事务状态机与 API 完整支持 `nether2` 独立自动抓码。
- **分类技能不参与抓取打分**：下文所称“`nether2` 无 `chargeMana` / `damageUp`”**仅指可抓取普通代码**；`nether2` 的 `MNetherCodeCategorySkills` 分类技能中存在此二类效果（如红 15 / 黄 15 / 蓝 15 / 紫 15）。

---

## 2. 实机全量数据真相（206 条代码 + 24 条分类技能核验）

数据来源：`C:\Users\Harrishao\Apps\dotabyss_x_cl\BepInEx\plugins\IfYouGazeLongIntoAbyss3\data\abyss-codes-dump.json`（及 `.md`）。导出时 `AbilityStoreReady` 为 `False`，但通过 `NetherCodeModel.CreateModel(row.id, 1)` 仍实现 `178 / 178` 条 `NetherAbility` 全量结构化解析（24 条分类技能中 22 条 Ability 亦已解析）；其余 `28` 条代码为 `24` 条研究点收益（`EffectType == 12`）与 `4` 条侵蚀修正（`EffectType == 6` / `7`）。

### 2.1 双深渊规模表与等级语义

`MNethers` 主表定义：
- `id = 1, type = 1`（`nether1`）：`深淵リリース~6月末`，`nether_code_amount = 20`（最大携带 20 张）
- `id = 2, type = 2`（`nether2`）：`新深渊`，`nether_code_amount = 15`（最大携带 15 张）

代码分布（`1=红/Technique`、`2=黄/Strength`、`3=蓝/ErosionResistance`、`4=紫/ErosionEnhancement`）：

| 模式 | 代码类型 | 红 (1) | 黄 (2) | 蓝 (3) | 紫 (4) | 小计 | 静态等级表观测与运行时待核验项 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| `nether1` | `Normal` (1) | 31 (`20000~20030`) | 31 (`10000~10030`) | 28 (`30000~30027`) | 28 (`40000~40027`) | 118 | 主表 `LevelEffects` 共 2 级且数值字段完全相同（静态表明无升级增益；重复获取后 `NetherCodeData.Amount` / `NetherCodeLevel` 与 `Current/Max` 槽位占用规则**须在 Phase 0 实机核验**） |
| `nether2` | `Normal` (1) | 18 | 18 | 14 | 14 | 64 | `CatalogMaxLevel`：R（22 张）/ SR（24 张）为 `5`（末两行数值字段相同，共 4 档有效数值）；SSR（18 张）为 `4`（末两行数值字段相同，共 3 档有效数值）。但有 **15 张**卡末两级存在名称或描述差异（含 `110023`、`130020` Lv4 改名、12 张研究点卡措辞差异与 `140024` 反转文案）。运行时**必须**以 `NetherUtility.GetNetherCodeMaxLevel(id)` / `GetNetherCodeGrantPreviewLevel(id)` / `CanLevelUpNetherCode(id)` 为准 |
| `nether2` | `Happening` (2) | 6 (`120029~120034`) | 6 (`110029~110034`) | 6 (`130028~130033`) | 6 (`140028~140033`) | 24 | 全员 `Power = -1000`，`LevelEffects` 共 2 级且完全相同（无升级，强制挑选） |
| **合计** | — | **55** | **55** | **48** | **48** | **206** | 另含 `MNetherCodeCategorySkills` 24 条（双模式 × 4 色 × 3 档 `Counter=5/10/15`） |

`EffectType` 分布（主表 `MNetherCodes`）：
- `NetherAbility (1)`：178 条（`nether1`: 104，`nether2`: 74）
- **数值 `12`（结算研究点提升）**：24 条（双模式每色各 3 条）。
  - **枚举警告**：`Project.NetherCodeEffectType` 中**不存在 `Unknown` 成员，也不存在值为 `12` 的命名成员**（导出文件中的 `Unknown(12)` 仅为 [AbyssCodeCatalogFormatter.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssCodeCatalogFormatter.cs#L494-L495) 的显示文本）；代码判断**必须直接比较数值 `EffectType == 12`**。
  - **双模式实际百分比差异**：
    - `nether1`（12 张）：固定 R/SR/SSR = **`+5% / +10% / +15%`**（`Param2 = 50 / 100 / 150`）。
    - `nether2`（12 张）：随 `LevelEffects.Param2` 递增——**R：`3% / 4% / 5% / 7%`**（Lv1..4），**SR：`4% / 6% / 8% / 10%`**（Lv1..4），**SSR：`5% / 10% / 20%`**（Lv1..3）。严禁使用顶层 `MNetherCodes.effect_parameter_2`（其值为旧静态值 `50/100/150`）。
- `ErosionAdditionDown (7)`：2 条（`nether1` `30024`，`nether2` `130024`）
- `ErosionAdditionUp (6)`：2 条（`nether1` `40024`，`nether2` `140024`）

**关键主表结构提示**：
- `nether2` 顶层 `MNetherCodes.power` 与 Lv1 **全部不一致（64/64）**：主表存的是满级值（R=`1000` / SR=`2000` / SSR=`3000`），而 Lv1 实际 `LevelEffects.Power` 为 `100 / 200 / 300`。另 44/64 张普通卡主表 `Param2`、2/64 张侵蚀卡主表 `Param1`、64/64 张描述均与 Lv1 不同；估价与破局 `PowerDelta` **必须读取目标等级 `LevelEffects.Power`（或游戏运行时计算值）**。
- `MNetherCodes` 主表本身**没有 `MaxLevel` 字段**；[AbyssCodeCatalogReader.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Unity/AbyssCodeCatalogReader.cs#L177-L188) 中的 `MaxLevel` 仅是对 `LevelEffects` 取 `max(Level)` 生成的 `CatalogMaxLevel`，不可直接等同运行时上限 `RuntimeMaxLevel`。
- **24 条分类技能 ID 与普通代码 100% 重号（24/24）**（例如 `30000`、`130001`、`20000`、`120001` 均同时存在于 `MNetherCodes` 与 `MNetherCodeCategorySkills`）。**严禁**共用单一 `Dictionary<long, ...>` 索引，必须分表按 `(ModeKey, CodeId)` 与 `(ModeKey, Category, Counter)` 建立索引。

### 2.2 维度收敛结论
基于 170 条 `AbilityScopePlayerSide` 与 8 条 `AbilityScopeEnemySide` 全量统计，可安全剪枝无效维度：
1. **全放行冗余维度（不设权重项）**：`Union`（5 项）、`Weapon`（8 项）、`JobGroup`（24 项）、`JobSpecies`（6 项）、`Scope.ManaType`（2 项）在全部 170 条我方代码中均为 100% 全放行。
2. **属性与纹章严格 1:1 等价**：不存在单属性限制；仅存在全部 6 属性（92 条）与两组互斥属性组：
   - **情热（`Passion`）** ↔ `Fire` / `Water` / `Earth`（39 条）
   - **冲击（`Impact`）** ↔ `Artifact` / `Light` / `Dark`（39 条）
3. **站位维度仅三态**：`All`（含 `Front/Back/Supporter`，90 条）、`Front`（40 条）、`Back`（40 条），不存在 `Supporter` 专属代码（旗标统计：`Front=130, Back=130, Supporter=90`）。
4. **侵蚀与单排站位零重叠**：同时具有侵蚀条件（`AbilityEffectErosionLinkedBuff` / `BattleSituationAboveErosion` / `BattleSituationBelowErosion`）且站位受限于单排（`Front` 或 `Back`）的代码数量为 **`0`**。
5. **位掩码枚举与成员枚举禁止直比**：`AbilityScope` 使用的是 Flags 枚举（`Project.Master.CharacterPartyPositionFlag`: `Front=2, Back=4, Supporter=8`；`ElementTypeFlag`: `Artifact=2..Dark=64`；`ManaTypeFlag`: `Passion=4, Impact=8`），而队伍成员 `NetherPartyCharacterModel` 使用非 Flags 枚举（`Project.Common.CharacterPartyPosition`: `None=0, Front=1, Back=2, Assist=3`；`Project.ElementType`: `None=0, Artifact=1, Fire=2, Water=3, Earth=4, Light=5, Dark=6, All=99`；`Project.Master.ManaType`: `None=0, General=1, Passion=2, Impact=3`）。两者数值不同，严禁直接按整数比较。

### 2.3 已核实实机陷阱（T1–T8）

| 陷阱编号 | 涉及 ID / 模块 | 实机事实 | 设计对策 |
| --- | --- | --- | --- |
| **T1 本地化误译** | `nether2` `120018`（起步冲刺・改）、`120019`（充能储备・改） | 中文描述写“纹章：冲击”，但结构化数据为 `Elements = Fire,Water,Earth`、`Buffs = CrestPassion` | 特征提取**绝对禁止解析描述文本**，必须以结构化 `PlayerScope.Elements` 和 `BuffType` 为准 |
| **T2 `140024` 主表与 Lv4 倒挂** | `nether2` `140024`（深渊汲取・真） | 三处定义不一致：① `MNetherCodes.description` 写“侵蚀率达到100以上时，上升-5/下降+5”；② `LevelEffects` Lv1/2/3 为 `EffectType=6, Param1=1/3/5`（上升 `+1/+3/+5`、下降 `-1/-3/-5`）；③ Lv4 仍为 `EffectType=6, Param1=5`，但描述无“100以上”条件且反转成“上升减少5/下降增加5” | 默认**仅把 `nether1` `40024` 放入黑名单**，`nether2` 默认 `banIds: []`；在 **Phase 0** 实机核验 `140024` 的 `RuntimeMaxLevel` 与各可达等级真实方向，并保留诊断告警 |
| **T3 `130024` 渐进幅度** | `nether2` `130024`（不可侵犯・真） | `LevelEffects` Lv1/2/3 为 `EffectType = ErosionAdditionDown(7)`、`Param1 = 1/3/5`，Lv4 为 `5` | 侵蚀修正读取必须按当前持有等级读取 `LevelEffects.Param1`，不能写死固定值 `5` |
| **T4 蓝 5 分类技能与叠加（待实机确认）** | `MNetherCodeCategorySkills` `30000`（`nether1`）、`130001`（`nether2`） | 主表规定 `Counter = 5`、`ErosionAdditionDown(7)`、`Param1 = 5`；`Project.dll` 存在 `CreateBenefitLevelSumByCategoryFromPossessedCodes` 与 `GetExclusiveBenefitLevelRaw`。但**具体按独立卡张数还是等级/数量之和计算、`Happening` 是否计入、以及蓝 5 与 `30024`/`130024` 是否线性叠加**无法仅靠 interop DLL 证实 | Phase 0 通过只读日志与**高侵蚀净化（`-35` vs `-40`）**对照实测确认；Unity 运行时直接调用游戏分类收益接口，纯 C# 沙盒保留显式模拟规则 |
| **T5 Reader 缺失结构化触发与数值字段** | [AbyssCodeCatalogReader.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Unity/AbyssCodeCatalogReader.cs#L633-L694)（及第 `802-813` 行） | ① `ExtractSituation` 未提取 `BattleSituationReceiveBuff`、`BattleSituationSpendBuff` 及 `BattleSituationActivateForceChainAssignedOnlyOnStart` 的 `bool _specifyBuffType`、`BuffType _buffType`（与 `_stackCount`），导致 **46 张战斗代码**（`nether1` 30 张 + `nether2` 16 张）与 6 条分类技能丢失纹章归属；② 14 张 `AbilityEffectStackLinkedBuff` 仅以字符串 `ExtraDetail="linkedBuff=..."` 导出；③ `ChargeMana`（8 张）与 `SkillCharge`（8 张）仅以字符串导出 | **Phase 0 前置补全** Reader 与 [AbyssCodeCatalogModels.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssCodeCatalogModels.cs)（新增 `SpecifyBuffType`/`BuffTypeValue`/`BuffTypeName`/`StackCount`、`LinkedBuffTypeValue`、`ManaEnergy`、`SkillChargePermille`、`CrestGrantCount`）并重导 catalog；`_specifyBuffType == false` 时不得把默认值当作限定纹章 |
| **T6 N1/N2 FC 代码差异** | `nether1` `20026/20027/10026/10027` vs `nether2` `120024/120025/110024/110025` | `nether1` 四张卡为全 6 属性且触发条件为 `BattleSituationActivateForceChain`；`nether2` 四张卡严格限定三属性且使用 `BattleSituationActivateForceChainAssignedOnlyOnStart` | `nether1` 四张 FC 卡映射为 `SystemKind = None`（体系系数 `1.0`）；`nether2` 四张 FC 卡按属性集合映射到 `Passion`/`Impact` |
| **T7 N2 无 `DamageUp` 正面卡** | `nether2` `Happening` `110030/120030/130029/140029` | 敌方防御提升 `300‰`，但 `nether2` 普通可抓取卡中 `DamageUp(41)` 数量为 **`0`** | 改映射至 `-effects.attack`；同时明确当用户主动将 `effects.attack = 0` 时，8 张负面卡得到 `0` 惩罚属于用户显式偏好 |
| **T8 分类技能重号 & 顶层 Power 偏差** | `MNetherCodeCategorySkills` 全 24 条、`MNetherCodes` `nether2` 全 64 张普通卡 | 24 条分类技能 ID 与普通代码 100% 重号；`nether2` 普通卡主表 `Power` 为满级值且与 Lv1 全部不同（64/64） | 严禁合并字典索引（必须按 `(ModeKey, CodeId)` 与 `(ModeKey, Category, Counter)` 分表）；`PowerDelta` 必须按目标等级 `LevelEffects.Power` 计算 |

---

## 3. 核心评分与决策模型

### 3.1 两条评分公式与特殊类别语义

所有缺失维度系数默认为 `1.0`，稀有度不参与计算；全部浮点比较（`NetGain`、阈值、同分判定）统一使用容差 **`ScoreTieTolerance = 1e-9`**：

```text
战斗类基础分 BaseScore = effectBase * system * position * erosion
局外收益类基础分 BaseScore = meta.researchPoint
```

严格区分 4 类特殊状态（不得混淆）：
1. **`KnownZeroScore`（合法 0 分卡）**：例如默认 `meta.researchPoint = 0.0`、自适应占比为 `0.0`、或主动关闭某效果底分（设为 `0.0`）。属于已知且合法的 `BaseScore = 0.0` 候选。
2. **`ErosionModifier`（`EffectType == 6 || 7`，即 `30024`、`40024`、`130024`、`140024`）**：主流程由 `pinIds`（必抓白名单）与 `banIds`（黑名单）管控；未 Pin 且未 Ban 时默认 `BaseScore = 0.0`（文档与 UI 明确提示：若想主动抓取 `30024`/`130024`，需将其加入 `pinIds`；已持有的 `Pin` 卡默认受保护不被主动替换，见 §3.6）。
3. **`Happening`（`CodeType == 2`）**：不乘 `system` / `position` / `erosion`，专用 `(ScopeType, BuffTypeValue)` 映射直接取对应正面底分负值（见 §3.5）。
4. **`UnknownEffect` / `IncompleteFeature`（无法解析的未知代码或结构缺失）**：**不等价于合法 0 分卡**（防止未知卡以 `0 - (-22) = +22` 替换掉负面卡或误抓未知效果）。默认不参与主动抓取或主动替换并输出诊断日志；仅当全部候选均为未知且既无法重随也无法放弃时，触发 `Pause`（`PausedNeedCodePicker`）并输出原始 ID、类型与诊断信息。

### 3.2 五栏权重规格表

#### 栏 1：体系权重 `system`（逐项独立支持手动 / 自适应）
| Key | 中文标签 | 匹配条件 | 默认值 | 默认模式 |
| --- | --- | --- | ---: | --- |
| `passion` | 情热（火/水/土） | 属性集仅含 `{Fire, Water, Earth}`，或 `BuffType == CrestPassion`，或 `LinkedBuffTypeValue == CrestPassion`，或触发 `Situations[]` 满足 `SpecifyBuffType == true && BuffTypeValue == CrestPassion` | `1.0` | `nether1`: `manual` / `nether2`: `adaptive` |
| `impact` | 冲击（光/暗/无） | 属性集仅含 `{Artifact, Light, Dark}`，或 `BuffType == CrestImpact`，或 `LinkedBuffTypeValue == CrestImpact`，或触发 `Situations[]` 满足 `SpecifyBuffType == true && BuffTypeValue == CrestImpact` | `1.0` | `nether1`: `manual` / `nether2`: `adaptive` |

#### 栏 2：站位权重 `position`（逐项独立支持手动 / 自适应）
| Key | 中文标签 | 匹配条件 | 默认值 | 默认模式 |
| --- | --- | --- | ---: | --- |
| `front` | 前排 | `PartyPositions` 仅包含 `Front` | `1.0` | `nether1`: `manual` / `nether2`: `adaptive` |
| `back` | 后排 | `PartyPositions` 仅包含 `Back` | `1.0` | `nether1`: `manual` / `nether2`: `adaptive` |

#### 栏 3：侵蚀度权重 `erosion`（蓝紫共用，颜色筛选由 4 色门禁负责）
| Key | 中文标签 | 匹配条件 | 默认值 | 说明 |
| --- | --- | --- | ---: | --- |
| `linear` | 侵蚀线性联动 | `EffectClass == "AbilityEffectErosionLinkedBuff"` | `1.0` | 覆盖“侵蚀越低/越高越强”类（36 张） |
| `threshold` | 侵蚀阈值触发 | `Situations` 含 `BattleSituationAboveErosion` 或 `BattleSituationBelowErosion` | `1.0` | 故意合并 `10%/30%/50%/70%/100%` 阈值以控制配置复杂度（32 张） |

#### 栏 4：效果底分 `effects`（13 项，全量覆盖 154 张正面 Combat 代码）
| # | Key | 中文标签 | 结构化映射规则（`BuffType` / `EffectClass`） | 建议默认值 | 备注 |
| ---: | --- | --- | --- | ---: | --- |
| 1 | `maxHp` | 最大生命 | `MaxHpRateUp (80)` | `10.0` | 负面 `MaxHpRateDown (81)` 取 `-maxHp` |
| 2 | `takenDamageDown` | 受到伤害降低 | `TakenDamageDown (52)` | `15.0` | 负面敌方 `AttackUp1 (10)` 取 `-takenDamageDown` |
| 3 | `defence` | 防御力 | `DefenceUp (20)` | `12.0` | 负面我方 `DefenceDown (21)` 取 `-defence` |
| 4 | `chargeMana` | 法力充能 | `AbilityEffectChargeMana` | `30.0` | 仅 `nether1` 普通可抓取卡存在，无首张优先级/衰减开关 |
| 5 | `skillChargeRate` | 技能充能效率 | `SkillChargeQuantityUp (120)` | `20.0` | — |
| 6 | `skillCharge` | 即时技能充能 | `AbilityEffectSkillCharge` | `20.0` | — |
| 7 | `damageUp` | 造成伤害提升 | `DamageUp (41)` | `35.0` | 仅 `nether1` 普通可抓取卡存在（4 张） |
| 8 | `skillDamageUp` | 技能伤害提升 | `SkillDamageUp (140)` | `30.0` | — |
| 9 | `criticalDamage` | 暴击伤害 | `CriticalDamageRateUp (32)` | `28.0` | 含 `ActivateForceChain*` 触发，已归并 |
| 10 | `attack` | 攻击力 | `AttackUp1 (10)` | `22.0` | 负面敌方 `DefenceUp (20)` 与我方 `AttackDown (11)` 均取 `-attack` |
| 11 | `criticalRate` | 暴击率 | `CriticalUp (30)` | `18.0` | 负面我方 `CriticalDown (31)` 取 `-criticalRate` |
| 12 | `comboRate` | 连击率 | `AttackContinuousProbabilityUp (90)` | `18.0` | — |
| 13 | `grantCrest` | 赋予纹章（情热/冲击合并） | `CrestPassion (10000001)` 或 `CrestImpact (10000002)` | `25.0` | 含开局与 `BattleSituationDuration(30000ms)` 每 30 秒触发，已归并 |

#### 栏 5：局外收益权重 `meta`（1 项）
| Key | 中文标签 | 匹配条件 | 默认值 | 说明 |
| --- | --- | --- | ---: | --- |
| `researchPoint` | 研究点获取提升 | 数值 `EffectType == 12`（非枚举名） | `0.0` | 默认 0（纯战力导向）；刷研究点预设可上调 |

### 3.3 `AbyssCodeFeatureExtractor` 特征提取规范

输入：单条 `AbyssCodeEntryDto` + 可选目标等级 `targetLevel`（默认 `1`）。  
输出：`AbyssCodeFeature`（纯 C# 记录/类）：

```csharp
public enum AbyssCodeDomainKind { Unknown, Combat, MetaReward, ErosionModifier, Happening }
public enum AbyssCodeSystemKind { None, Passion, Impact }
public enum AbyssCodePositionKind { All, Front, Back }
public enum AbyssCodeErosionKind { None, Linear, Threshold }
```

字段判定优先级（严格使用结构化字段，禁止解析文本及 `ExtraDetail` 字符串）：
1. **分类与专用分支判定 (`DomainKind`)**（**`Happening` 必须优先于普通 `BuffType` 映射**）：
   - `CodeType == 2` → `Happening`（直接进入 §3.5 `(ScopeType, BuffTypeValue)` 专用 6 类映射；未命中则标记 `UnknownEffect`）。
   - `EffectType == 12` → `MetaReward`（研究点提升，破局幅度取目标等级 `LevelEffects.Param2`）。
   - `EffectType == 6 || EffectType == 7` → `ErosionModifier`（侵蚀修正幅度取目标等级 `LevelEffects.Param1`）。
   - `Ability != null` 且 `!string.IsNullOrEmpty(Ability.EffectClass)` → `Combat`。
   - 否则 → `Unknown`（标记为 `UnknownEffect`，不参与主动选择）。
2. **体系判定 (`SystemKind`)**（仅 `Combat`）：
   - 检查 `Ability.PlayerScope.Elements`：非空且全部属于 `{Fire, Water, Earth}` → `Passion`；非空且全部属于 `{Artifact, Light, Dark}` → `Impact`；含全部 6 属性则继续看下文（避免误伤 `nether1` `20026/20027/10026/10027`）。
   - 检查 `Ability.Buffs` 中 `BuffTypeValue`、`Ability.LinkedBuffTypeValue`（结构化，替代 `ExtraDetail` 字符串）以及 `Ability.Situations[]` 中 **`SpecifyBuffType == true`** 的 `BuffTypeValue`：含 `CrestPassion (10000001)` → `Passion`，含 `CrestImpact (10000002)` → `Impact`。
   - 若遇到 `BattleSituationReceiveBuff` / `BattleSituationSpendBuff` 但缺少 `SpecifyBuffType`（旧版未重导快照），标记 `IsFeatureIncomplete = true` 并回退 `None` + 诊断警告。
   - 否则 → `None`（体系系数取 `1.0`）。
3. **站位判定 (`PositionKind`)**（仅 `Combat`）：
   - 检查 `Ability.PlayerScope.PartyPositions`：仅含 `Front` → `Front`；仅含 `Back` → `Back`；否则 → `All`（站位系数取 `1.0`）。
4. **侵蚀条件判定 (`ErosionKind`)**（仅 `Combat`）：
   - 若 `Ability.EffectClass == "AbilityEffectErosionLinkedBuff"` → `Linear`；
   - Else 若 `Ability.Situations` 包含 `BattleSituationAboveErosion` 或 `BattleSituationBelowErosion` → `Threshold`；
   - Else → `None`（侵蚀系数取 `1.0`）。
5. **效果键判定 (`EffectKey`) 与同分破局幅度 (`TieBreakerMagnitude`)**：
   - 若 `Buffs.Count > 0` 按 `BuffTypeValue` 映射到 §3.2 表（并校验多条 Buff 的 `BuffTypeValue` 是否一致，若不一致标记 `UnknownEffect` 并告警）。
   - 否则按 `EffectClass`：`AbilityEffectChargeMana` → `chargeMana`、`AbilityEffectSkillCharge` → `skillCharge`。
   - **`TieBreakerMagnitude` 提取规则（必须使用结构化数值，仅限同 `EffectKey` 内比较）**：
     - **`AbilityEffectErosionLinkedBuff`（36 张双端点卡，全部 18 张紫卡 `Buffs[0]` 为 `0`）**：遍历全部 `Buffs` 项，取 `max(abs(RatePerMille ?? FixedPermille ?? FixedValue ?? 0))` 作为静态峰值幅度。
     - **常规单一 Buff**：取 `abs(RatePerMille ?? FixedPermille ?? FixedValue ?? AbnormalPermille ?? 0)`。
     - **`grantCrest`（12 张 Buff 数值全空卡）**：取目标等级 `CrestGrantCount` / `LevelEffects.Param2`。
     - **`AbilityEffectChargeMana`（8 张）**：取原生 `Ability.ManaEnergy`（浮点充能值，不解析 `ExtraDetail`）。
     - **`AbilityEffectSkillCharge`（8 张）**：取原生 `Ability.SkillChargePermille`（如 `130016` 为 `30‰`，不可误用主表 `Param2=1`）。
     - **`MetaReward`**：取目标等级 `LevelEffects.Param2`（千分比）。

### 3.4 编队人数占比自适应与联合零覆盖保护

- **数据读取**：优先调用 `NetherPartyModel.GetValidCharacterModels()`（若为空则遍历 `CharacterModels` 并过滤 `ch != null && ch.MCharacterId > 0`），**仅统计主战成员** `PartyPosition ∈ {Front(1), Back(2)}`（排除 `Assist(3)` 与 `None(0)`），**使用静态编队配置，不因战斗中阵亡而动态漂移**。
- **成员体系解析**：
  - 优先看 `ElementType`（`Project.ElementType`）：`{Fire(2), Water(3), Earth(4)}` → `Passion`；`{Artifact(1), Light(5), Dark(6)}` → `Impact`。
  - 若遇到 `None(0)` / `All(99)`，回退检查 `ManaType`（`Project.Master.ManaType`：`Passion(2)` / `Impact(3)`）并记录诊断；若仍无法判定，该成员计入 `mainCount` 但不计入任一体系。
- **系数公式**（设主战总人数 `mainCount`，若队伍快照不可用或 `mainCount == 0`，全部自适应系数回退为 `1.0` 并附带诊断）：
  - `effectiveSystem(passion) = passionCount / (double)mainCount`
  - `effectiveSystem(impact) = impactCount / (double)mainCount`
  - `effectivePosition(front) = frontCount / (double)mainCount`
  - `effectivePosition(back) = backCount / (double)mainCount`
  - 四项系数支持逐项独立 `manual` / `adaptive`（例如可只开 `passion=adaptive`，`impact=manual`）。
- **联合零覆盖保护（Joint Zero-Coverage Guard）**：
  - 当一张卡**同时**具有结构化硬性属性组限制（`Elements` 仅限情热或仅限冲击）**且**具有单排站位限制（`Front` 或 `Back`），并且对应两项权重**均处于 `adaptive` 模式**且队伍快照有效时：
  - 若主战成员中**同时满足该属性组与该站位**的人数为 `0`（例如“2 冲击前排 + 2 情热后排”面对 `120018` 火水土前排），强制将该卡 `BaseScore = 0.0`（避免边际乘积 `0.5 × 0.5 = 0.25` 虚高评分）。

### 3.5 负面码（`Happening`）6 类专用取反映射表

`nether2` 全部 24 张 `Happening` 卡均为 `BattleSituationGameStart` 且作用于全体（`Power = -1000`），必须按 `(ScopeType, BuffTypeValue)` 专用映射（**先于正面 `BuffType` 映射执行**）：

| 涉及 ID（红/黄/蓝/紫） | `ScopeType` | 结构化 Buff 效果 | 描述摘要 | 评分公式 |
| --- | --- | --- | --- | --- |
| `120029 / 110029 / 130028 / 140028` | `EnemySide` | `AttackUp1 (10, 200‰)` | 敌方全体攻击力 `+20%` | `-effects.takenDamageDown` |
| `120030 / 110030 / 130029 / 140029` | `EnemySide` | `DefenceUp (20, 300‰)` | 敌方全体防御力 `+30%` | `-effects.attack` |
| `120031 / 110031 / 130030 / 140030` | `PlayerSide` | `AttackDown (11, 200‰)` | 我方全体攻击力 `-20%` | `-effects.attack` |
| `120032 / 110032 / 130031 / 140031` | `PlayerSide` | `DefenceDown (21, 300‰)` | 我方全体防御力 `-30%` | `-effects.defence` |
| `120033 / 110033 / 130032 / 140032` | `PlayerSide` | `CriticalDown (31, 200‰)` | 我方全体暴击率 `-20%` | `-effects.criticalRate` |
| `120034 / 110034 / 130033 / 140033` | `PlayerSide` | `MaxHpRateDown (81, 200‰)` | 我方全体最大生命 `-20%` | `-effects.maxHp` |

**负面卡专用破局链**：不使用 `TieBreakerMagnitude`（防止 `110030` `300‰` 与 `110031` `200‰` 同为 `-22` 时仍按幅度排序），仅按：`NetGain`（高者胜，容差 `1e-9`）→ `PowerDelta`（高者胜）→ `SlotIndex`（小者胜）。

### 3.6 高级参数、6 层优先级链、合法替换集与校验规则

高级参数默认在前端收起：
- `levelMultipliers`（仅 `nether2` 升级与替换估价使用，对应 `Lv1..Lv4`）：默认 `[1.0, 1.8, 2.6, 3.2]`。索引取值做安全钳制：`L(lv) = levelMultipliers[Math.Clamp(lv - 1, 0, levelMultipliers.Length - 1)]`。
- `allowReplaceOnFull`：默认 `true`（未满槽新增；满槽时允许主动择优替换；`false` 时满槽禁止主动替换新卡——含常规与候选 `Pin`，仅允许 `nether2` 同卡升级或重随/放弃；强制授予场景例外）。
- `replaceMinGainThreshold`：默认 `0.0`（主动满槽替换新卡时要求 `NetGain > replaceMinGainThreshold + 1e-9`；若用户显式设为负数，允许受控负收益替换）。
- `rerollThreshold`：默认 `0.0`（无合法可执行候选，或最优 **`NetGain <= rerollThreshold + 1e-9`** 且 `canReroll` 时触发重随；**修复 0 分直接放弃不重随的漏洞**）。
- `declineThreshold`：默认 `0.0`（未触发重随，且无合法可执行候选，或最优 **`NetGain <= declineThreshold + 1e-9`** 且 `canDecline` 时触发放弃）。

#### 6 层决策优先级链（从高到低，消除规则冲突）
1. **游戏硬限制**：弹窗未就绪 / `_touchGuardRoot` 激活 / 不可交互 / `nether2` 已持有且已满级（**条件必须写成 `mode == Nether2 && ownedLevel > 0 && !canLevelUp`**，绝不能裸用 `!CanLevelUpNetherCode(id)`）/ 无合法替换目标。
2. **强制授予 / 不可放弃兜底**：`RequiresAbyssCodeGrantCompletion == true` 或稳定态下 `!canDecline && !canReroll`（见 §3.7 强制降级阶梯）。
3. **`allowReplaceOnFull == false` 主动替换限制**：满槽时禁止非强制的新卡主动替换（含常规与候选 `Pin`）。
4. **已持有 `Pin` 保护**：已持有的 `pinIds` 代码默认从常规 `EligibleRemoveTargets` 中排除（防止 `30024` / `130024` 等 `BaseScore = 0` 的必抓卡在满槽后立刻被替换删除）；仅当强制替换且常规目标池为空时才放宽作为最终兜底池。
5. **候选 `Pin` 优先**：通过硬限制与可执行性校验的 `Pin` 候选优先于所有常规候选，跳过 `replaceMinGainThreshold`（开启 `pinOverridesColorGate` 时亦跳过颜色门禁）。**同窗多张 `Pin` 并存时**，按 `pinIds` 列表先后顺序优先，其次按 `NetGain` → `PowerDelta` → `SlotIndex`。
6. **常规候选门禁与净收益评分**。

#### 合法替换目标集合 (`EligibleRemoveTargets`)
```text
EligibleRemoveTargets =
    当前模式已持有代码
    ∩ 游戏允许移除（CanRemoveNetherCodeOnReplace / CanSelectAsReplaceRemoveTarget；若 _allowHappeningAsReplaceSource 或 CanRemoveHappeningCodeOnGrant 为 true，则包含可移除的 Happening）
    ∩ 缩略图可交互（IsInteractable）
    ∩ 排除当前授予目标 ID（replaceRemoveExcludeMNetherCodeId）
    ∩ 排除受保护的已持有 Pin（强制替换且常规池为空时除外）
```
- **允许移除 `Happening` 的净收益最大化**：当游戏允许移除负面码时，`Happening` 自然纳入 `EligibleRemoveTargets`，以其负分（如 `-22`）参与 `ΔScore = Score_new - Score_removed`，天然优先替换清除负面码（例如用 `+20` 新卡替掉 `-22` 负面码得 `ΔScore = +42`）。
- **空集合兜底**：主动替换时若 `EligibleRemoveTargets` 为空，该新卡候选标记不可执行（转入升级/重随/放弃）；强制替换时先尝试放宽已持有 `Pin` 保护，若仍为空（如全持有不可替换负面码），则暂停并报告诊断（`PausedNeedCodePicker`），绝不崩溃或死循环。

#### 净收益 `ΔScore` 与等级感知 `PowerDelta` 计算表

| 模式 | 槽位与候选情况 | `NetGain (ΔScore)` | `PowerDelta`（等级感知） | 替换目标选择 |
| --- | --- | --- | --- | --- |
| `nether1` | 未满 + 新卡（或槽位规则待 Phase 0 确认） | `BaseScore_new` | `Power(grantLevel)` | 无需替换 |
| `nether1` | 已满 + 新卡（且 `allowReplaceOnFull`） | `BaseScore_new - Score_removed` | `Power(grantLevel) - Power(removedLevel)` | `EligibleRemoveTargets` 中 `Score_removed` 最低者（需 `ΔScore > replaceMinGainThreshold + 1e-9`） |
| `nether2` | 已持有同卡且 `canLevelUp`（`ownedLevel` → `grantPreviewLevel`） | 若数值字段完全相同（末级哨兵）则 `0.0`；否则 `BaseScore_new * (L(grant) - L(owned))` | `Power(grantPreviewLevel) - Power(ownedLevel)` | 升级不占新槽、不触发替换、不受 `replaceMinGainThreshold` 限制 |
| `nether2` | 已持有同卡且 `!canLevelUp` | 不可选 → 跳过 | — | 过滤（必须先满足 `ownedLevel > 0`） |
| `nether2` | 未满 + 新卡（`grantPreviewLevel`） | `BaseScore_new * L(grant)` | `Power(grantPreviewLevel)` | 无需替换 |
| `nether2` | 已满 + 新卡（且 `allowReplaceOnFull`） | `BaseScore_new * L(grant) - Score_removed`（已持有普通卡取 `BaseScore_y * L(owned_y)`，负面卡取负底分） | `Power(grantPreviewLevel) - Power(removedLevel)` | `EligibleRemoveTargets` 中 `Score_removed` 最低者（需 `ΔScore > replaceMinGainThreshold + 1e-9`） |
| 任意 | 可执行 `Pin` 候选 | 同上（跳过 `replaceMinGainThreshold`） | 同上 | 如需替换，从 `EligibleRemoveTargets` 选最低分者 |
| `nether2` | `Happening` 强制挑选 | 候选自身负分（需替换时为 `Score_happening - Score_removed`） | 同上 | 从 `EligibleRemoveTargets` 选最低分者（若允许删负面则优先换掉已有负面） |

> 注：`nether2` `Power(level)` 一律读取 `LevelEffects.Power`（或游戏运行时 `DetailViewModels[i].Item3` 提供的实际差值），严禁使用顶层 `MNetherCodes.power`（满级值）。

#### 完整同分破局链（Tie-breaker）
- **常规候选**：
  1. `NetGain`（高者胜，容差 `1e-9`）
  2. `TieBreakerMagnitude`（高者胜；**仅当两张卡 `EffectKey` 相同时比较**，不同 `EffectKey` 直接跳过此级，防止 `ChargeMana × 1000` 碾压其他效果）
  3. `PowerDelta`（高者胜，使用等级感知差值）
  4. `SlotIndex`（小者胜，保持确定性）
- **`Happening` 候选**：
  1. `NetGain`（高者胜，容差 `1e-9`）
  2. `PowerDelta`（高者胜）
  3. `SlotIndex`（小者胜）

#### 策略校验规则（`AbyssCodePolicyValidator`）
- 所有浮点权重、底分、系数、阈值必须满足 `double.IsFinite`（拒绝 `NaN`/`Infinity`）。
- `system`/`position`/`erosion` 的 `mode` 仅允许 `"manual"` 或 `"adaptive"`（拒绝非法值）。
- `system`/`position`/`erosion` 手动权重范围：`[0.0, 10.0]`；`effects`/`meta` 底分范围：`[0.0, 1000.0]`。
- `allowedCategories` 去重且每项位于 `1..4`；空数组 `[]` 允许写入但输出警告（表示主动过滤所有非豁免卡）。
- `pinIds` 与 `banIds` 自动去重，**不能存在交集**（返回校验错误）；在 catalog 可用时，拒绝不属于对应 `ModeKey` 的代码 ID。
- `levelMultipliers` 长度必须为 `4`，全部有限正数且**强制非递减 `0 < L1 <= L2 <= L3 <= L4 <= 20`**（防止升级变负收益）。
- `replaceMinGainThreshold`、`rerollThreshold`、`declineThreshold` 范围：`[-1000.0, 1000.0]`；当 `rerollThreshold < declineThreshold` 时发出警告。
- `ModeKey` 仅允许 `nether1` / `nether2`；预设 `id` 必须唯一、`name` 非空、`sourceMode` 为 `nether1`/`nether2`/`null`；未知 `schemaVersion` 或损坏 JSON 时安全回退默认并保留原文件备份路径提示。

### 3.7 决策漏斗（无死胡同完整版 Mermaid）

```mermaid
flowchart TD
    A["进入代码选择弹窗 (AbyssCodeSelectPopup)"] --> R{"弹窗就绪且 _touchGuardRoot 未激活?"}
    R -- "否" --> WAIT["返回 Wait 等待稳定"]

    R -- "是" --> F0["逐卡计算特征与合法性: 剔除不可交互、UnknownEffect、nether2 已持有且满级、需替换但无合法目标、allowReplaceOnFull=false 的主动新卡替换"]
    F0 --> F1["按每张卡自身类型独立打分: Happening 用专用负分表; 其余按战斗/局外/侵蚀公式 (含自适应联合零覆盖保护)"]
    F1 --> F2["剔除 Ban 黑名单 (构造常规候选池 NormalPool 与白名单候选池 PinPool)"]
    F2 --> G["颜色门禁 (4色开关); 若 pinOverridesColorGate 开启则保留被颜色门禁拦住的 Pin 候选"]

    G --> P{"PinPool 存在可执行候选?"}
    P -- "是" --> PS["按 pinIds 顺序优先 (其次 NetGain -> PowerDelta -> SlotIndex) 选出最优 Pin"]
    PS --> EXEC["提交选卡/升级/替换事务"]

    P -- "否" --> RR{"canReroll 且 (NormalPool 为空 或 BestNetGain <= rerollThreshold + 1e-9)?"}
    RR -- "是" --> DO_RR["执行 RerollCodeOptions 并记录重随指纹"]
    RR -- "否" --> DC{"canDecline 且 (NormalPool 为空 或 BestNetGain <= declineThreshold + 1e-9)?"}
    DC -- "是" --> DO_DC["执行 DeclineCodeSelect"]
    DC -- "否" --> HAS{"NormalPool 存在合法可执行最优候选?"}
    HAS -- "是" --> EXEC

    HAS -- "否 (不可放弃且无常规候选)" --> FB1["强制降级 1: 放宽 replaceMinGainThreshold 与 allowReplaceOnFull"]
    FB1 --> FB2["强制降级 2: 放宽颜色门禁"]
    FB2 --> FB3["强制降级 3: 放宽 Ban 黑名单"]
    FB3 --> FB4["强制降级 4: 仍需替换且常规 EligibleRemoveTargets 为空时放宽已持有 Pin 保护"]
    FB4 --> FB5{"存在任意合法且可识别候选 (含 Happening)?"}
    FB5 -- "是" --> FB_PICK["选 NetGain 最大 (损害最小) 候选 (Happening 按专用破局链)"]
    FB_PICK --> EXEC
    FB5 -- "否 (全 Unknown 或游戏无合法替换目标)" --> PAUSE["暂停 PausedNeedCodePicker 并输出诊断"]
```

---

## 4. 自动寻路侵蚀修正联动

### 4.1 现状缺口
目前代码仅硬编码读取 `30024` 与 `40024` 且未按模式隔离：
- [AbyssStateAndMapReader.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Unity/AbyssStateAndMapReader.cs) 的 `SafeHasCode(netherDataStore, 30024L / 40024L)` 未限定 `netherType`，且异常时静默返回 `false`。
- [AbyssNavModels.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssNavModels.cs) 的 `ComputeErosionDeltas(bool has30024, bool has40024)` 仅支持固定 `(±5)`。
- [AbyssRoutePlanner.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssRoutePlanner.cs) 四处（第 `180-182`、`280-282`、`314-316`、`391-393` 行）直接调用 `ComputeErosionDeltas`。

### 4.2 模式隔离读取、游戏收益接口与叠加公式
1. **按模式隔离读取持有代码**：
   - Unity 层统一调用 `netherDataStore.GetPossessionNetherCodeDataEnumerable(netherType)`（并校验 `MNetherId`），**禁止**调用不带 `netherType` 的 `HasPossessionNetherCode(long)`。
   - `nether1` 仅检测 `30024` / `40024` 与蓝 5 技能 `30000`；`nether2` 仅检测 `130024` / `140024` 与蓝 5 技能 `130001`。
   - 对于 `130024` / `140024`，`Param1` 按当前持有 `NetherCodeLevel` 从 `LevelEffects` 读取（Lv1/2/3/4 = `1/3/5/5`）。
   - `CategorySkills` 必须按 `(ModeKey, Category, Counter)` 独立索引，不得与 `MNetherCodes` 共用字典。
2. **蓝 5 分类计数优先调用游戏 API**：
   - Unity 层调用 `NetherUtility.CreateBenefitLevelSumByCategoryFromPossessedCodes(possessedCodes, mNetherCodes)` 获得 `Il2CppSystem.Collections.Generic.Dictionary<NetherCodeCategoryType, int>`；
   - **IL2CPP 转换铁律**：`Il2CppSystem.Collections.Generic.Dictionary<K, V>` 托管包装层不直接实现 `IReadOnlyDictionary<K, V>`，调用 `NetherUtility.GetExclusiveBenefitLevelRaw` / `GetExclusiveBenefitLevel` 时**必须先执行 `.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<NetherCodeCategoryType, int>>()` 并判空**。
   - `BlueNetCount` 与 `HasBlue5ErosionSkill`（`BlueNetCount >= 5`）的具体累加规则（重复 `Amount`、`nether2` 等级总和、`Happening` 是否计入）及线性叠加，须在 **Phase 0** 实机核验确认；纯 C# 沙盒保留明确标注的模拟计算。
3. **单项侵蚀修正叠加公式**（在 Phase 0 证实线性叠加成立的前提下生效）：
   - `RiseDelta = -(hasReduce ? reduceParam : 0) + (hasEnhance ? enhanceParam : 0) - (hasBlue5Skill ? 5 : 0)`
   - `FallDelta = +(hasReduce ? reduceParam : 0) - (hasEnhance ? enhanceParam : 0) + (hasBlue5Skill ? 5 : 0)`
   - 示例：`nether1` 同时持有 `30024` 与蓝 5 时，得到 **`RiseDelta = -10`、`FallDelta = +10`**（`BaseBattleErosionGain = 5` 下战斗侵蚀 `Math.Max(0, 5 - 10) = 0`，净化回复 `30 + 10 = 40`）。

### 4.3 模型改造、零值歧义消除与缓存失效
- 在 `AbyssTelemetrySnapshot`（[AbyssNavModels.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssNavModels.cs)）新增**可空字段 + 显式就绪标记**（彻底区分“未读取”与“真实抵消后为 `0`”）：
  - `public int? BlueNetCount { get; set; }`
  - `public bool? HasBlue5ErosionSkill { get; set; }`
  - `public int? ErosionRiseDelta { get; set; }`
  - `public int? ErosionFallDelta { get; set; }`
  - `public bool HasResolvedErosionModifiers { get; set; }`
  - 保留 `HasErosionReduceCode30024` / `HasErosionEnhanceCode40024` 向后兼容。
- `AbyssNavHelpers.ResolveErosionDeltas(AbyssTelemetrySnapshot? telemetry)` 规则：
  - 若 `telemetry != null && telemetry.HasResolvedErosionModifiers && telemetry.ErosionRiseDelta.HasValue && telemetry.ErosionFallDelta.HasValue`，**直接返回 `(ErosionRiseDelta.Value, ErosionFallDelta.Value)`**（即使值为 `(0, 0)` 也直接信任，绝不重复叠加蓝 5）。
  - 否则回退旧版 `ComputeErosionDeltas(has30024, has40024)` 以兼容旧快照与旧单测。
- 将 [AbyssRoutePlanner.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Core/AbyssRoutePlanner.cs) 4 处 `ComputeErosionDeltas` 统一替换为 `ResolveErosionDeltas(telemetry)`。
- **持有变更后的路线缓存失效**：任何代码领取、升级、替换完成并确认持有数据刷新后，**必须**：
  1. 调用 `AbyssNavHooks.MarkMapDirty()` 跳过 0.5 秒地图缓存；
  2. 清空 `AbyssNavCoordinator.LastPlan` 与 `_rememberedChoices`；
  3. 重新规划后再点击下一个地图节点。

---

## 5. 数据持久化 Schema 与纯 C# 模块划分

### 5.1 持久化文件 `data/abyss-code-policy.json`

路径：`C:\Users\Harrishao\Apps\dotabyss_x_cl\BepInEx\plugins\IfYouGazeLongIntoAbyss3\data\abyss-code-policy.json`（临时文件原子写入）。

```json
{
  "schemaVersion": 1,
  "updatedAtUtc": "2026-12-26T00:00:00Z",
  "profiles": {
    "nether1": {
      "enabled": true,
      "allowedCategories": [1, 2, 3, 4],
      "pinOverridesColorGate": true,
      "pinIds": [],
      "banIds": [40024],
      "system": {
        "passion": { "mode": "manual", "value": 1.0 },
        "impact": { "mode": "manual", "value": 1.0 }
      },
      "position": {
        "front": { "mode": "manual", "value": 1.0 },
        "back": { "mode": "manual", "value": 1.0 }
      },
      "erosion": {
        "linear": 1.0,
        "threshold": 1.0
      },
      "effects": {
        "maxHp": 10.0,
        "takenDamageDown": 15.0,
        "defence": 12.0,
        "chargeMana": 30.0,
        "skillChargeRate": 20.0,
        "skillCharge": 20.0,
        "damageUp": 35.0,
        "skillDamageUp": 30.0,
        "criticalDamage": 28.0,
        "attack": 22.0,
        "criticalRate": 18.0,
        "comboRate": 18.0,
        "grantCrest": 25.0
      },
      "meta": {
        "researchPoint": 0.0
      },
      "advanced": {
        "levelMultipliers": [1.0, 1.8, 2.6, 3.2],
        "allowReplaceOnFull": true,
        "replaceMinGainThreshold": 0.0,
        "rerollThreshold": 0.0,
        "declineThreshold": 0.0
      }
    },
    "nether2": {
      "enabled": false,
      "allowedCategories": [1, 2, 3, 4],
      "pinOverridesColorGate": true,
      "pinIds": [],
      "banIds": [],
      "system": {
        "passion": { "mode": "adaptive", "value": 1.0 },
        "impact": { "mode": "adaptive", "value": 1.0 }
      },
      "position": {
        "front": { "mode": "adaptive", "value": 1.0 },
        "back": { "mode": "adaptive", "value": 1.0 }
      },
      "erosion": {
        "linear": 1.0,
        "threshold": 1.0
      },
      "effects": {
        "maxHp": 10.0,
        "takenDamageDown": 15.0,
        "defence": 12.0,
        "chargeMana": 30.0,
        "skillChargeRate": 20.0,
        "skillCharge": 20.0,
        "damageUp": 35.0,
        "skillDamageUp": 30.0,
        "criticalDamage": 28.0,
        "attack": 22.0,
        "criticalRate": 18.0,
        "comboRate": 18.0,
        "grantCrest": 25.0
      },
      "meta": {
        "researchPoint": 0.0
      },
      "advanced": {
        "levelMultipliers": [1.0, 1.8, 2.6, 3.2],
        "allowReplaceOnFull": true,
        "replaceMinGainThreshold": 0.0,
        "rerollThreshold": 0.0,
        "declineThreshold": 0.0
      }
    }
  },
  "presets": [
    {
      "id": "preset-default-combat",
      "name": "均衡战力（示例）",
      "description": "默认均衡权重，适合开荒/常规推层",
      "sourceMode": null,
      "profile": { "...": "同单个 mode profile 结构" }
    }
  ]
}
```

**跨模式复制与预设应用规则**（`nether1` 与 `nether2` 代码 ID 100% 不相交，且 `+100000` 偏移会产生 50 缺失 / 24 变质 / 4 变负面）：
1. 跨模式复制仅深拷贝可复用权重与高级参数（`allowedCategories`、`pinOverridesColorGate`、`system`、`position`、`erosion`、`effects`、`meta`、`advanced`）。
2. **保留目标模式原有的 `enabled` 状态**（防止复制配置意外启动自动抓码）。
3. **默认保留目标模式原有的 `pinIds` / `banIds`**（也可显式选择清空），绝不把 `nether1` 的 ID 塞入 `nether2` 或执行 `+100000` 猜测映射。
4. 预设新增 `sourceMode`（`"nether1" | "nether2" | null`）；跨模式应用预设时同样过滤不兼容 ID 并保留目标 `enabled`。

### 5.2 纯 C# 模块文件划分（`src/AbyssNav/Core/`）

全部新文件严格禁止引用 `UnityEngine`、`TMPro`、`BepInEx`、`Il2CppInterop`、`Project`、`Absf`、`Absl`：

| 文件 | 职责 |
| --- | --- |
| `src/AbyssNav/Core/AbyssCodeCatalogModels.cs`（扩展） | `AbyssCodeSituationDto` 新增 `SpecifyBuffType`、`BuffTypeValue`、`BuffTypeName`、`StackCount`；`AbyssCodeAbilityDetailDto` 新增 `LinkedBuffTypeValue`、`ManaEnergy`、`SkillChargePermille`、`CrestGrantCount`；`AbyssCodeEntryDto` 保留 `CatalogMaxLevel` 语义说明 |
| `src/AbyssNav/Core/AbyssCodePolicyModels.cs` | 策略文档、Profile、预设（含 `SourceMode`）、`AbyssCodeDecisionKind`（`Wait`/`Pause`/`Select`/`Upgrade`/`Replace`/`Reroll`/`Decline`）、`AbyssCodeReplaceContext`、评分拆解与命令计划模型 |
| `src/AbyssNav/Core/AbyssCodePolicyStore.cs` | JSON 原子读写、默认配置生成、跨模式隔离复制、预设 CRUD、未知版本/损坏 JSON 兜底 |
| `src/AbyssNav/Core/AbyssCodePolicyValidator.cs` | 有限值/范围/枚举/非递减等级系数/Pin-Ban 交集及模式归属校验、警告输出 |
| `src/AbyssNav/Core/AbyssCodeFeatureExtractor.cs` | 结构化特征提取（`Happening` 优先映射、无文本/无 `ExtraDetail` 解析、`ErosionLinkedBuff` 双端点取 max、分表索引） |
| `src/AbyssNav/Core/AbyssCodeScoringEngine.cs` | 两条公式、自适应比例与联合零覆盖保护、6 层优先级链、合法替换集、等级感知 `PowerDelta`、`1e-9` 容差、重随/放弃/强制降级决策 |
| `src/AbyssNav/Core/WeightedAbyssCodePicker.cs` | 实现扩展后的 `IAbyssCodePicker`，衔接评分引擎与策略快照 |
| `src/AbyssNav/Core/AbyssCodeTransactionStateMachine.cs` | 独立纯 C# 多步代码事务子状态机（覆盖选卡、领取、重随指纹等待、放弃、切页替换、二次确认 ID 校验、结果窗关闭、持有刷新与失败恢复） |
| `src/AbyssNav/Core/AbyssNavModels.cs`（扩展） | `AbyssPartyMemberSnapshot` 新增 `ElementType`、`ManaType`；`AbyssTelemetrySnapshot` 新增可空侵蚀字段与 `HasResolvedErosionModifiers`；扩展 `AbyssNavPopupKind`、`AbyssNavCommandKind`、`AbyssCodePickContext`、`AbyssCodePickDecision`、`AbyssNavFrameInput`、`AbyssNavCommand` |
| `src/AbyssNav/Core/AbyssRoutePlanner.cs`（扩展） | 4 处 `ComputeErosionDeltas` 改为 `ResolveErosionDeltas(telemetry)` |
| `src/AbyssNav/Core/AbyssNavCoordinator.cs`（扩展） | 调整执行顺序以解耦 `nether2` 独立抓码；接入 `AbyssCodeTransactionStateMachine`；持有变更后清空 `LastPlan` 与 `_rememberedChoices` |

### 5.3 `AbyssNavCoordinator` 执行顺序与多步事务状态机

**`AbyssNavCoordinator.Tick` 修订顺序**：
1. 全局安全检查与人工暂停锁。
2. 战斗 / SL / 探索场景让渡（`YieldingToSl`）。
3. **代码选择 / 替换 / 结果弹窗事务（只要当前模式 `profiles.{mode}.enabled == true` 且非人工暂停，无论 `AbyssNavSettings.Enabled` 或 `nether2` 均执行；若 `profiles.{mode}.enabled == false` 且 `AbyssNavSettings.Enabled == true` 则暂停为 `PausedNeedCodePicker`）**。
4. `AbyssNavSettings.Enabled == false` → `Idle`。
5. `nether2` 自动寻路限制 → `PausedUnsupportedMode`。
6. 常规 `nether1` 地图寻路。

**`AbyssCodeTransactionStateMachine` 核心状态流**：
- `Idle` → `WaitingForSelectionReady` → `SelectingCard` → `WaitingForCardSelected` → `ReceivingCard` → `WaitingForGrantResult` → （`WaitingForReplaceList` → `SwitchingReplaceTab` → `SelectingReplaceTarget` → `ClickingReplace` → `WaitingForReplaceConfirm` → `ConfirmingReplacement`）→ `DismissingResult` → `WaitingForInventoryRefresh` → `Idle`（以及 `Rerolling` → `WaitingForRerollResult`、`Declining`、`Paused`）。
- **重随防重入指纹**：派发重随前记录 `(PopupInstanceId, RemainingReroll, CandidateIds, IssuedAt)`；必须等待 `RemainingReroll` 递减/模型刷新完成且 `_touchGuardRoot` 失活后才重新进入 `WaitingForSelectionReady`（**不依赖 `_popupElapsed`，也不要求新旧候选 ID 必须不同**）。
- **直接授予 / 溢出替换入口**：当无前置 `CodeSelectPopup` 直接弹出 `AbyssCodeListPopup(Replace)`（如 `OpenForcedGrantNetherCodePopupsIfNeededAsync` / `OpenOverflowNetherCodeReplacePopupIfNeededAsync`）时，事务可直接从 `Idle` 进入 `SwitchingReplaceTab` 并基于实时 `_afterMNetherCodeId` 与持有列表独立选出合法替换目标。
- **无结果弹窗完成判定**：`OpenAbyssCodeSelectPopupIfNeededAsync` 支持 `showAbyssCodeReceivedPopup = false`；因此 `WaitingForGrantResult` 同时支持“捕获到结果窗”或“弹窗关闭且持有数据已变更”两种完成出口。

---

## 6. Unity / IL2CPP 适配与执行器改造细则

### 6.1 Harmony Hook 扩展（`AbyssNavHooks.cs`）

在既有 `AbyssCodeSelectPopupController`（`SetupPopupEvent` + `InitializePopupAsync`）与 `AbyssCodeReceivedPopupController`（`SetupPopupEvent`）基础上（[AbyssNavHooks.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Unity/AbyssNavHooks.cs#L165-L188)），新增 **5 组** Hook（全部已在 `Project.dll` 核实）：

| 目标类型 | 方法签名 | 用途 |
| --- | --- | --- |
| `Project.Nether.NetherAbyssCodeListPopup.AbyssCodeListPopupController` | `SetupPopupEvent(AbyssCodeListPopup popup, Il2CppSystem.Action close)` | 捕获代码列表/替换选择弹窗（`AbyssCodeListPopupType`: `Normal=0, Change=1, Replace=2`） |
| `Project.Nether.NetherAbyssCodeListPopup.AbyssCodeListPopupController` | `InitializePopupAsync(AbyssCodeListPopup popup)` | 补齐异步初始化捕获（与 Select 一致） |
| `Project.Nether.AbyssCodeReplacePopup.AbyssCodeReplacePopupController` | `SetupPopupEvent(AbyssCodeReplacePopup popup, Il2CppSystem.Action close)` | 捕获替换二次确认弹窗 |
| `Project.Nether.AbyssCodeReplaceCompletePopup.AbyssCodeReplaceCompletePopupController` | `SetupPopupEvent(AbyssCodeReplaceCompletePopup popup, Il2CppSystem.Action close)` | 捕获替换完成弹窗 |
| `Project.Nether.AbyssCodeLevelUpPopup.AbyssCodeLevelUpPopupController` | `SetupPopupEvent(AbyssCodeLevelUpPopup popup, Il2CppSystem.Action close)` | 捕获 `nether2` 代码升级演出弹窗 |

> **异步就绪态**：对 `SimpleAsyncPopupControllerBase<T>`（Select / List），`InitializePopupAsync` 返回 `UniTask` 仅代表任务启动，不代表完成。统一以 `Captured -> Initializing -> Ready -> Closing` 判定就绪（Select：`_model?.DetailViewModels != null`、`popup._abyssCodeDetailViews != null` 且 `_touchGuardRoot` 未激活；List：`_modelDictionary != null`、`_popup != null` 且 `popup.gameObject.activeInHierarchy`）。

### 6.2 顶层弹窗优先级、防穿透与快照读取

顶层弹窗判定优先级（**禁止穿透**：当 `frontMost` 为 `AbyssCodeListPopup(Normal/Change)`、`AbyssCodeBuffListPopup` 或其他未识别弹窗时，返回 `UnknownBlockingPopup` 并阻断自动操作，**绝不**回退操作背后缓存的 `CodeSelectPopup`）：
1. `CodeReplaceCompletePopup` / `CodeLevelUpPopup` / `CodeReceivedPopup`（结果提示 → 自动关闭）
2. `CodeReplacePopup`（替换二次确认 → 强校验前后 ID 后确认）
3. `AbyssCodeListPopup`（`_popupType == Replace` → `CodeReplaceListPopup`；`Normal`/`Change` → `UnknownBlockingPopup` 阻断）
4. `AbyssCodeSelectPopup`（三选一主弹窗）
5. 其他未识别顶层弹窗 → `UnknownBlockingPopup`（阻断）

**`ReadCodeSelectContext`（读取自 `AbyssCodeSelectPopupController` / `AbyssCodeSelectPopup` / `NetherUtility`）**：
- 候选 ID 与模型：`ctrl._selectableMNetherCodeIds` 与 `ctrl._model?.DetailViewModels`（`Il2CppSystem.ValueTuple<AbyssCodeDetailViewModel, bool, int>`，读取 `Item1.ThumbnailModel` 的 `MNetherCodeId`、`IsSelected`、`IsInteractable`）。
- UI 状态：包装数组 `popup._abyssCodeDetailViews` 元素类型为 `AbyssCodeSelectPopup.AbyssCodeDetailViewWithNew`，**真实卡按钮路径为 `view._abyssCodeDetailView._thumbnail._button`**；同时读取 `_receiveButton`、`_rerollButton`、`_declineButton`、`_touchGuardRoot.activeInHierarchy`、`ctrl._model?.RemainingReroll`、`popup.RerollDisplayUpdateDelaySeconds`。
- 权限与上限语义：`NetherUtility.IsPendingHappeningAbyssCodeSelect(netherType)`、`IsHappeningMNetherCode(id)`、`RequiresAbyssCodeGrantCompletion(netherType, id)`、`NeedsReplaceBeforeGrantNetherCode(netherType, id)`、`GetNetherCodeMaxLevel(id)`、`GetNetherCodeGrantPreviewLevel(id)`、`CanLevelUpNetherCode(id)`、`HasReplaceableNetherCode(netherType, allowHappening, excludeId)`、`CanRemoveHappeningCodeOnGrant(netherType, excludeId)`。
- 队伍快照：`ctrl._partyModel.GetValidCharacterModels()`（空则回退 `CharacterModels` 过滤空槽位），读取 `PartyPosition`（`Project.Common.CharacterPartyPosition`）、`ElementType`（`Project.ElementType`）、`ManaType`（`Project.Master.ManaType`）。
- 持有与侵蚀修正：按 §4.2 通过 `GetPossessionNetherCodeDataEnumerable(netherType)` 与 `CreateBenefitLevelSumByCategoryFromPossessedCodes` 读取，并在传给 `GetExclusiveBenefitLevelRaw` 前显式调用 `.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<NetherCodeCategoryType, int>>()`。

**`ReadCodeReplaceListSnapshot`（读取自 `AbyssCodeListPopupController` / `AbyssCodeListPopup`）**：
- 校验 `ctrl.IsReplaceMode`（`_popupType == AbyssCodeListPopupType.Replace`）。
- 读取 `_afterMNetherCodeId`、`_canCancelReplace`、`_allowHappeningAsReplaceSource`、`_benefitLevelSumByCategory`、`popup.CurrentIndex`、`popup._tabGroupView.CurrentIndex`。
- **严禁假设 `tabIndex == Category - 1`**：按 4 种分类通过静态字典 `AbyssCodeListPopupController.TabIndexes.TryGetValue(category, out int tabIndex)` 获取页签索引，再从 `_modelDictionary.TryGetValue(tabIndex, out var list)` 用索引 `for` 循环读取 `AbyssCodeThumbnailModel`（`MNetherCodeId`、`NetherCodeType`、`NetherCodeCategoryType`、`NetherCodeLevel`、`MaxNetherCodeLevel`、`IsInteractable`、`IsSelected`），并调用 `ctrl.CanSelectAsReplaceRemoveTarget(id)` 判定可移除性。

### 6.3 `AbyssActionExecutor` 分步命令表

注意：仓库中实际按钮调用签名为 `TryInvokeAppButton(AppButton? button, string label)`（见 [AbyssActionExecutor.cs](file:///c:/Users/Harrishao/Desktop/repository/if-you-gaze-long-into-abyss3/src/AbyssNav/Unity/AbyssActionExecutor.cs#L701)）；调用前除 `activeInHierarchy` 与 `interactable` 外，需检查 `IsInteractable()`、`RaycastActiveSelf` 及 `_touchGuardRoot` 未激活。`Project.AppButton` 内置 `OnTapAsObservable(double throttleMs = 500.0)` 节流，因此选卡与领取必须拆步派发。

| `AbyssNavCommandKind` | 目标弹窗 | 执行动作与硬校验 |
| --- | --- | --- |
| `SelectCodeOption` | `AbyssCodeSelectPopup` | 核对 `DetailViewModels[slotIndex]` 对应计划 ID → 点击 `popup._abyssCodeDetailViews[slotIndex]._abyssCodeDetailView._thumbnail._button`（禁止继续用 `GetComponentInChildren<AppButton>(false)`）；等待 `IsSelected == true` |
| `ConfirmCodeReceive`（新增） | `AbyssCodeSelectPopup` | 再次确认选中 ID == 计划 ID、`_touchGuardRoot` 失活且 `_receiveButton` 可点击 → `TryInvokeAppButton(popup._receiveButton, "CodeSelect.Receive")` |
| `RerollCodeOptions`（新增） | `AbyssCodeSelectPopup` | `_touchGuardRoot` 失活且 `_rerollButton` 可点击 → `TryInvokeAppButton(popup._rerollButton, "CodeSelect.Reroll")`，交由状态机等待重随指纹更新 |
| `DeclineCodeSelect`（新增） | `AbyssCodeSelectPopup` | `_touchGuardRoot` 失活且 `_declineButton` 可点击 → `TryInvokeAppButton(popup._declineButton, "CodeSelect.Decline")` |
| `SwitchReplaceTab`（新增） | `AbyssCodeListPopup` (`Replace`) | 点击 `popup._tabGroupView.GetTabView(tabIndex).ToggleView._button`（避免直接调 `OnChangeTab` 造成页签不同步），等待 `popup.CurrentIndex == tabIndex && popup._tabGroupView.CurrentIndex == tabIndex` |
| `SelectReplaceThumbnail`（新增） | `AbyssCodeListPopup` (`Replace`) | 仅在 `CurrentIndex == tabIndex` 后调用 `ctrl.OnClickThumbnail(modelIndex)`（或回退点击 ScrollView 缩略图按钮），等待 `ctrl.GetSelectedThumbnailModel(tabIndex)?.MNetherCodeId == targetRemoveId && popup._replace.interactable` |
| `ClickReplaceOnList`（新增） | `AbyssCodeListPopup` (`Replace`) | 再次核对选中 ID 与 `_afterMNetherCodeId` → `TryInvokeAppButton(popup._replace, "CodeList.Replace")`（或 `ctrl.OnClickReplace()`） |
| `ConfirmCodeReplace`（新增） | `AbyssCodeReplacePopup` | **硬核验**：`ctrl._beforeMNetherCodeId == plannedRemoveId && ctrl._afterMNetherCodeId == plannedGrantId` 且模式匹配 → 点击 `ResolveConfirmButton(popup)`；**任一不匹配立即停止提交并暂停告警** |
| `DismissPopup`（扩展） | `CodeReceivedPopup` / `CodeReplaceCompletePopup` / `CodeLevelUpPopup` | 复用既有弹窗关闭逻辑（实机确认三类结果窗各自实际关闭控件） |

---

## 7. Local HTTP API v1 扩展协议

复用现有 `/api/v1/abyss-nav/...` 路由风格（`ApiRouter.HandleAbyssNav`），同步更新 `docs/api/http-api-v1.md`（补录已实现的 `codes/catalog` 端点）：

| 方法与路径 | 状态 | 用途 |
| --- | --- | --- |
| `GET /api/v1/abyss-nav/codes/catalog?export=true\|1` | **已实现**（待补文档） | 获取全量 206 代码 + 24 分类技能主表快照（可选导出 JSON/MD） |
| `GET /api/v1/abyss-nav/codes/policy` | 待新增 | 读取完整 `abyss-code-policy.json`（双模式 Profile + 预设列表） |
| `PUT /api/v1/abyss-nav/codes/policy` | 待新增 | 整体校验并覆盖保存策略文档 |
| `GET /api/v1/abyss-nav/codes/policy/{mode}` | 待新增 | 读取指定模式（`nether1` / `nether2`）Profile |
| `PUT /api/v1/abyss-nav/codes/policy/{mode}` | 待新增 | 校验并更新指定模式 Profile |
| `POST /api/v1/abyss-nav/codes/policy/{mode}/copy` | 待新增 | 将 `{mode}` 权重与高级参数复制至 `targetMode`（若 `targetMode == mode` 返回 `400`；默认保留目标 `enabled` 与 `pinIds`/`banIds`，可选 `clearLists: true`） |
| `GET /api/v1/abyss-nav/codes/presets` | 待新增 | 列出所有已保存预设（含 `sourceMode`） |
| `POST /api/v1/abyss-nav/codes/presets` | 待新增 | 新建预设 |
| `PUT /api/v1/abyss-nav/codes/presets/{presetId}` | 待新增 | 更新预设名称/说明/内容 |
| `DELETE /api/v1/abyss-nav/codes/presets/{presetId}` | 待新增 | 删除预设 |
| `POST /api/v1/abyss-nav/codes/evaluate-preview` | 待新增 | 沙盒试算：基于**缓存的不可变纯 C# 目录快照**计算（禁止每次请求重解析 IL2CPP 主表），支持传入 `mode`、临时 `profile`、候选 `codeIds`、`ownedCodes`（含等级）、`partyMembers`（省略则回退实时遥测）、以及可注入权限 flags（`canReroll`、`remainingReroll`、`canDecline`、`isForcedGrant`、`allowHappeningAsReplaceSource`） |

**仓库集成必改清单**：
- `src/WebApi/Core/ApiModels.cs`（扩展 `IApiBackend`）
- `src/WebApi/Core/ApiRouter.cs`（新增路由与参数校验）
- `src/WebApi/Unity/PluginApiBackend.cs`（实现后端转发）
- `src/AbyssNav/Unity/AbyssNavRuntimeHost.cs`（**务必同步更新手工 `CloneStatus`**，否则新增状态字段会在 API 响应中丢失）
- `tests/IfYouGazeLongIntoAbyss3.Tests/WebApi/ApiRouterTests.cs`（同步更新 `FakeBackend : IApiBackend` 并覆盖新端点测试）

**`AbyssNavStatusSnapshot` 扩展字段**：
- `CodePickerEnabled`（当前活动模式 `profiles.{mode}.enabled`）
- `CodeTransactionState`（当前纯 C# 代码事务子状态名称）
- `BlueNetCount`（`int?`）、`HasBlue5ErosionSkill`（`bool?`）、`ErosionRiseDelta`（`int?`）、`ErosionFallDelta`（`int?`）、`HasResolvedErosionModifiers`（`bool`）
- `LastCodePickSummary`（最近一次抓码/升级/重随/放弃/替换决策摘要）

---

## 8. 前端 UI 交互方案（`tauri-console`）

在深渊导航视图内新增「代码策略」子页签，分为 5 个清晰区块：
1. **顶部工具栏**：模式切换（`nether1` / `nether2`）、**独立自动抓码开关**（明确提示 `nether2` 可独立于寻路开启）、保存 / 还原、`复制权重到另一深渊` 按钮（弹窗明确提示保留目标 `enabled` 与 `pinIds`/`banIds`）、预设选择器（展示 `sourceMode` 标签）。
2. **门禁与特例区**：4 色复选框（红/黄/蓝/紫）、`必抓白名单优先级高于颜色门禁` 复选框、Pin / Ban 多选搜索列表（展示结构化纹章标签、`120018/120019` 误译提示、`140024` 预警提示，以及提示“**侵蚀修正卡 `30024`/`130024` 默认 0 分，如需主动抓取与防误删请加入 Pin**”；Pin 列表支持调整先后优先级；冲突实时标红）。
3. **五栏核心权重区**：
   - `体系（纹章/属性）`：`情热（火/水/土）`、`冲击（光/暗/无）`，各带独立 `[输入框 / 自适应]` 切换。
   - `站位`：`前排`、`后排`，各带独立 `[输入框 / 自适应]` 切换。
   - `侵蚀度`：`线性联动`、`阈值触发`（标注已合并 `10%/30%/50%/70%/100%`）。
   - `效果底分`：13 项紧凑双列网格（标出 `grantCrest` 合并及 `damageUp`/`chargeMana` 仅 `nether1` 普通可抓取卡存在）。
   - `局外收益`：`研究点获取提升`（提示 `nether2` 实际等级收益为 R `3/4/5/7%`、SR `4/6/8/10%`、SSR `5/10/20%`）。
4. **高级参数抽屉（默认收起）**：`nether2` 等级系数 `Lv1..Lv4`（强校验非递减）、`满槽允许择优替换`、`替换最小净收益阈值`（提示负值允许受控负收益替换）、`重随阈值`（`<=` 优先重随）、`放弃阈值`。
5. **三选一沙盒试算器**：选择最多 3 张候选卡，可模拟已持有列表与等级、满槽状态、`canReroll`/`remainingReroll`/`canDecline`/`isForcedGrant`/`allowHappeningAsReplaceSource` 权限开关，直观展示逐卡公式拆解、`ΔScore`、联合零覆盖标记、门禁/Pin/Ban 状态、最终动作与拟替换目标。

---

## 9. 分阶段实施路线图与验收标准

### Phase 0：只读实机观测前置（务实拆分：必做 + 可跳过）
- **必做（零随机性，可直接完成）**：
  1. 补全 `AbyssCodeCatalogReader` 的 T5 结构化字段（`SpecifyBuffType`、`BuffTypeValue`、`BuffTypeName`、`StackCount`、`LinkedBuffTypeValue`、`ManaEnergy`、`SkillChargePermille`、`CrestGrantCount`）与 `RuntimeMaxLevel`（调用 `NetherUtility.GetNetherCodeMaxLevel`），开机自动重导全量 206 条 `abyss-codes-dump.json`。
  2. 接入轻量被动去重只读日志 `AbyssCodeObserver`（零干预，正常游玩时自动采样持有/分类收益与选卡弹窗状态，不要求刻意刷局）。
- **可跳过 / 随缘被动观测（高随机性，不阻塞进入 Phase 1/2）**：
  - `nether1` 重复获取同代码后的 `Amount`、`NetherCodeLevel`、持有条目数与 `Current / Max`；
  - `nether2` R/SR/SSR 运行时 `GetNetherCodeMaxLevel`、`GetNetherCodeGrantPreviewLevel` 与 `CanLevelUpNetherCode`；
  - 分类收益规则（`CreateBenefitLevelSumByCategoryFromPossessedCodes` 字典原值、`GetExclusiveBenefitLevelRaw`、`GetExclusiveBenefitLevel` 及多等级蓝卡/`Happening` 变化）；
  - 蓝 5 + `30024` 四组高侵蚀净化对照（`-35` vs `-40`；若未来主动验证，仍不可使用仅 `+5` 的战斗）；
  - `nether2` `140024` 各可达等级在侵蚀 `< 100` 与 `>= 100` 时的真实方向。
  - 上述项在日常游玩遇到时由 `AbyssCodeObserver` 自动记录；运行时代码防御性直接调用游戏 `NetherUtility` 接口。

### Phase 1：纯 C# 核心层、事务状态机与寻路侵蚀联动（强制 TDD）
- 实现 §5.2 列出的全部纯 C# 核心模块与 `AbyssRoutePlanner` 4 处侵蚀联动改造。
- **验收标准**：`dotnet test IfYouGazeLongIntoAbyss3.sln -v normal` 全绿，覆盖以下 **18 类 xUnit 测试**：
  1. 特征提取器全量覆盖（154 Combat + 24 MetaReward + 4 ErosionModifier + 24 Happening，0 `Unknown`）及 `120018/120019` 误译修正。
  2. T5 补全后 46 张 Receive/SpendBuff 卡体系精准映射，`_specifyBuffType == false` 不误判，以及 14 张 `StackLinkedBuff` 不依赖 `ExtraDetail`。
  3. `nether1` vs `nether2` FC 暴伤差异与 `EffectType == 12` 数值判断（不依赖 `Unknown` 枚举）。
  4. 两条评分公式、稀有度无关性、`1e-9` 浮点容差（如 `20 × (3.2 - 2.6)` vs `12 × 1.0`）。
  5. `UnknownEffect` 不等价于合法 0 分卡（不会替换负面卡，全未知强制场景安全 `Pause`）。
  6. 编队人数占比自适应：排除 `Assist`/`None`、阵亡不漂移、`0` 人回退 `1.0`、逐项独立 `manual`/`adaptive`、**联合零覆盖保护**（2 冲击前排 + 2 情热后排面对 `120018` 归零）。
  7. 负面 `Happening` 6 类优先于普通 `BuffType` 映射、不乘幅度、专用破局链不使用 `TieBreakerMagnitude`。
  8. 颜色门禁、`pinOverridesColorGate`、同窗多 `Pin` 按 `pinIds` 顺序排序。
  9. **6 层优先级链**：`allowReplaceOnFull == false` 禁止主动 `Pin` 替换、已持有 `Pin`（含 0 分 `30024`）免于主动替换删卡、允许移除 `Happening` 时优先删负面码、空 `EligibleRemoveTargets` 兜底与暂停。
  10. `nether2` 等级系数越界钳制、非递减校验、末级哨兵数值不变时升级净收益 `0.0`、以及 `ownedLevel > 0 && !canLevelUp` 过滤条件。
  11. **0 分优先重随**（`<= rerollThreshold`）与 §3.7 决策图 **144 组边界组合全出口验证**（0 死胡同、无普通分支误入负面分支）。
  12. `ErosionLinkedBuff` 双端点取 max（18 张紫卡不为 0）、同 `EffectKey` 才比较 `TieBreakerMagnitude`、等级感知 `PowerDelta`（含 `nether2` R Lv1→2 vs SSR Lv1）。
  13. 策略校验器（`NaN`/`Infinity`、非法 `mode`、Pin/Ban 交集及模式归属、非递减 `levelMultipliers`、预设 ID 唯一）与跨模式复制隔离（保留目标 `enabled`/`pinIds`/`banIds`）。
  14. 24 条分类技能与普通代码分表索引（验证 `30000`/`130001` 重号不冲突）。
  15. 寻路侵蚀联动：可空 `ErosionRiseDelta`/`ErosionFallDelta` 区分 `(0, 0)` 抵消与未填充状态、防蓝 5 双重叠加、`30024 + 蓝5` 得 `(-10, +10)`、向后兼容旧 `ComputeErosionDeltas`。
  16. `AbyssCodeTransactionStateMachine`：重随指纹等待（不因 `_popupElapsed` 重入、允许重随出同 ID）、两步选卡与领取、`showAbyssCodeReceivedPopup == false` 凭持有变更完成。
  17. 直接授予/溢出替换（无前置 `CodeSelectPopup`）与二次确认 ID 不匹配安全中断。
  18. `AbyssNavCoordinator` 解耦：`nether2` 自动抓码可独立运行同时保持寻路暂停；持有变更后清空 `LastPlan` 与 `_rememberedChoices`。

### Phase 2：Unity / IL2CPP 适配层（含观察模式）与 Local HTTP API v1
- 新增 §6.1 五组 Harmony Hook、异步就绪态管理、§6.2 防穿透顶层弹窗判定与严格索引快照读取（含 `TryCast<IReadOnlyDictionary<...>>()`）。
- 实现 §6.3 分步命令执行器、观察模式开关（仅输出决策日志不实际点击，便于首轮实机比对），以及 `MarkMapDirty()` 缓存失效。
- 扩展 §7 全部 API 端点、`IApiBackend`、`PluginApiBackend`、`AbyssNavRuntimeHost.CloneStatus`、`ApiRouterTests.FakeBackend`，同步更新 `docs/api/http-api-v1.md`。
- **验收标准**：`ApiRouterTests` 新增全部新端点测试并通过；`dotnet build IfYouGazeLongIntoAbyss3.csproj -c Release` 零错误并部署。

### Phase 3：Tauri 前端与实机验收清单
- 实现 `tauri-console` 代码策略面板，通过 Vitest 与 Vite 构建。
- **实机验收清单（按复现成本拆分）**：
  - **核心必验（5 项，低随机性、易复现）**：
    1. **`AbyssCodeSelectPopup` 两步选卡与 `AppButton` 节流**：确认真实按钮路径 `_abyssCodeDetailView._thumbnail._button` 选中后 `IsSelected == true`，且领取按钮在 500ms 节流与 `_touchGuardRoot` 解除后稳定生效。
    2. **重随一次时间线与防重入**：记录点击 `_rerollButton` 后 `_touchGuardRoot`、`RemainingReroll` 与 `_selectableMNetherCodeIds` 刷新时机，确认重随过程无误领旧卡。
    3. **满槽替换页签同步与二次确认 ID 双核验**：跨分类切换页签时验证 `popup.CurrentIndex` 与 `popup._tabGroupView.CurrentIndex` 同步更新后再点击缩略图，并确认 `AbyssCodeReplacePopupController._beforeMNetherCodeId` 与 `_afterMNetherCodeId` 严格匹配计划。
    4. **未知 / `Normal` / `Change` 弹窗防穿透**：在 `CodeSelectPopup` 之上打开 `AbyssCodeListPopup(Normal)` 或 `AbyssCodeBuffListPopup`，验证不会穿透点击背后的选卡窗口。
    5. **`Nether2` 独立自动抓码**：确认 `profiles.nether2.enabled == true` 时自动选卡/升级/替换正常工作，且地图自动寻路仍维持 `PausedUnsupportedMode`。
  - **可选 / 随缘观测（5 项，高随机性，允许跳过）**：
    6. **直接授予 / 溢出替换入口**：遇到无前置 `CodeSelectPopup` 的 `AbyssCodeListPopup(Replace)` 时，验证独立重算并完成替换。
    7. **无领取结果窗完成路径**：遇到 `showAbyssCodeReceivedPopup == false` 时，确认状态机可凭持有变更正常收尾并推进。
    8. **`Nether2` 强制 `Happening` 与 `_allowHappeningAsReplaceSource`**：遇到时确认权限状态准确识别，允许删负面时优先清除负面码、不允许删时绝不选中负面码。
    9. **蓝 5 + `30024` 净化叠加与缓存刷新**：遇到高侵蚀净化（`-35` vs `-40`）场景时核对实际侵蚀减少值，并确认替换掉 `30024` 后地图路线立即重新规划。
    10. **`140024` 满级实测**：遇到时确认实际等级上限与侵蚀变化方向。
