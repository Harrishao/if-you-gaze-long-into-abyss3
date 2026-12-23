# 掉落捕获、统计与深渊双模式接口（2026-12-21 `Project.dll` 实测）

本页归档 MVP 1（`LootCapture` / `LootStats`）及后续 SL / 自动驾驶所依赖的最新版 `BepInEx\interop\Project.dll` 静态反编译结果。

## 1. 玩法与场景枚举

### `Project.Api.BattleQuestType`
| 值 | 名称 | 说明 |
| ---: | :--- | :--- |
| 2 | `ChapterQuest` | 主线关卡 |
| 3 | `ChapterRepeatQuest` | 主线周回 |
| 4 | `DisasterQuest` | 每日灾厄 |
| 5 | `EncounterQuest` | 探索遭遇 |
| 6 | `UnionRequest` | 势力塔 |
| 100~108 | `Event*Quest` | 活动关卡（其中 `102 = EventDisasterQuest`） |
| 110 | `Nether1` | 第一深渊 |
| 111 | `Nether2` | 第二深渊（2026 年底更新新增） |

### `Project.Api.BattleStageType`
- `Dungeon = 1`, `Disaster = 2`, `Mining = 3`, `Nether = 4`, `Undefined = 99`

### `Project.Master.NetherType`
- `Nether1 = 1`, `Nether2 = 2`

---

## 2. 战斗掉落捕获入口

### 2.1 Exploration 体系（覆盖 `Nether1`、`Nether2`、`EncounterQuest`、主线、势力塔、活动本）
- 类型：`Project.Ingame.Exploration.StageDetailData`
- 入口：`public void Initialize(BattleSessionStatusResponseEntity responseEntity, long dungeonId)`
- 参数实体 `Project.Api.BattleSessionStatusResponseEntity` 关键字段：`quest_type`、`quest_id`、`stage_type`、`stage_detail`
- 掉落模型读取：
  - `CalcAllFloorsDropModels()` → `Il2CppSystem.Collections.Generic.List<StageDetailDropModel>`
  - `CalcAllFloorsRewardDropModels()` → `Il2CppSystem.Collections.Generic.List<StageDetailDropModel>`
- `Project.Ingame.StageDetailDropModel` 字段：`sid`、`content_type` (`ContentType`)、`content_id`、`amount`、`rarity_level` (`DropRarityLevel`)、`is_rare_drop`
- 若模型列表为空且 `stage_detail` JSON 中包含 `"drops"`，可作为兜底解析源。

### 2.2 Disaster 体系（覆盖 `DisasterQuest = 4`、`EventDisasterQuest = 102`）
- 类型：`Project.Ingame.Disaster.StageDetailData`
- 入口：`public void Initialize(BattleSessionStatusResponseEntity entity)`
- 掉落数据通过 `entity.stage_detail` 中的 `"drops"` JSON 数组解析（字段：`sid`, `content_type`, `content_id`, `amount`, `rarity_level`, `is_rare_drop`）。
- 注意：Disaster 体系无 `ExplorationAreaManager.ResultDefeat()`。

---

## 3. 物品元数据与装备袋识别

- `Project.ContentInfoProvider.ContentInfoProviderService.GetProvider(ContentType)` → `IContentInfoProvider`
  - `GetName(long contentId)`
  - `GetRarity(long contentId)` → `Project.Master.ContentRarity`（`0=None, 1=R, 2=SR, 3=SSR, 4=LE, 5=Unique`）
- 当 `ContentType == NetherItem (31)` 时可 `TryCast<Project.ContentInfoProvider.NetherItemInfoProvider>()`：
  - `_mItems`（`Project.Common.MRecordCache<MItems, long>`）：`Get(contentId)` 的 `type == (long)ItemType.NetherEquipment (91)` 判定装备袋；
  - `GetEquipmentType(long contentId)` → `Project.Master.EquipmentType`（`1010..1080` 武器、`2010..2030` 护甲、`3010` 饰品）。
- 统计聚合时装备袋按 `(rarity, equipmentType)` 合并不同 Rank（`bag:{rarity}:{equipmentType}`），其他物品严格按 `(contentType, contentId)` 聚合（`item:{contentType}:{contentId}`），避免受 `AbyssMod` 汉化词条变动影响。

---

## 4. 深渊上下文与后续 SL / 智能多倍票参考

- `UserData.NetherDataStore.GetNetherData(NetherType)` → `Project.User.NetherData`（含 `FloorLevel`、`FloorIndex`、`MNetherMapFloorId`、`ErosionPoint`、`MaxErosionPoint`、`DifficultyLevel`、`UsedTicket`、`UsedTicketDay`）。
- 场景模型兜底：`Project.Nether.FloorSelection.SubViewController._netherModel`（含 `NetherType`、`CurrentFloorModel`、`PartyModel.GetValidCharacterModels()`）。
- 节点类型权威主表：`MNetherMapFloors`（`id` → `type`，对应 `Project.Master.NetherFloorType`：`1=Battle`, `2=BattleBoss`, `3=BattleMiniBoss`, `4=Event`）。
- 后续阶段（SL / 自动驾驶）可用 API：
  - `Project.Nether.NetherUtility.TransitionNetherFloorSelectionScene(NetherType netherType, bool isFromNetherSkip = false, NetherSkipRewardsModel netherSkipRewards = null)`（相较旧版新增必传 `NetherType` 参数）
  - `Project.Nether.NetherUtility.CanNetherBoost(NetherType netherType)`
  - `Project.Nether.NetherUtility.GetFreeStack(NetherType netherType)` / `GetAvailablePlayCount(NetherType netherType)`
