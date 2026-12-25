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
- 装备袋等阶解码范围已扩展至 `210001..210999`（校验 `(contentId - 210001) % 100 < 40`）：`0=Rank3`、`1=Rank4`、`2=Rank5`、`3=浸食Rank5`、`4=Rank6`（`Nether2` 实测 `210401`/`210402`/`210413`/`210421`），更高阶按 `Rank{bagRank + 2}` 格式化（`LootItemClassifier.FormatBagRankLabel`）。
- `HighestBagRarityCounts.Total` 已标记 `[JsonIgnore]`，避免 `loot-stats.json` 写出冗余 `"total"` 字段。

---

## 4. 深渊上下文、`battleCategory` 解析坑点与后续参考

- **IL2CPP Harmony 限制（重要）**：
  - `ExplorationService..ctor(IExplorationSceneTransitionParam)` 在 IL2CPP 下无法使用 Harmony 补丁，会报 `Failed to init IL2CPP patch backend ... Derived classes must provide an implementation.`，原生构造调用不会触发。
  - 改为在 `Exploration.StageDetailData.Initialize` Postfix 中直接通过 `Resources.FindObjectsOfTypeAll<ExplorationScene>()` 读取存活实例的 `ExplorationScene._service.ExplorationParam`（`TryCast<ExplorationService.NetherParam>()`，优先匹配 `StageDetailData.Pointer`），并辅以非构造函数、非 `UniTask` 钩子：
    - `NetherUtility.ChangeSceneToNetherBattle(ExplorationService.NetherParam)`（Prefix）
    - `ExplorationScene.Setting(ExplorationService.IExplorationSceneTransitionParam)`（Prefix）
    - `ExplorationService.SetExplorationParam(ExplorationService.IExplorationSceneTransitionParam)`（Postfix）
    - `NetherMapViewController.UpdateView(NetherType, NetherMapModel, NetherFloorModel, int)`（Postfix）
- **`NetherFloorModel` 双坐标系差异（禁止 `±1` 模糊匹配）**：
  - `NetherFloorModel` 同时暴露 UI/列表坐标（`FloorLevel` / `FloorIndex`）与服务端 API 坐标（`ApiFloorLevel` / `ApiFloorIndex`）。
  - 此前 `SubViewController.OnFloorClickedEventAsync` 只比对 `FloorIndex` 并对 `floorLevel ± 1` 做容错扫描，导致整层类型错位。
  - 地图快照现严格按 `(netherTypeCode, ApiFloorLevel, ApiFloorIndex)` 精确建索引，且 `NetherContextResolver` 严禁做 `±1` 邻层猜测；若仍无法解析（`Unknown`），会输出仅含上下文 ID（不含掉落明细）的诊断日志，并探测 `MNetherFloorBattles` 的 `id` / `m_nether_battle_stage_id` 对应关系。
- `UserData.NetherDataStore.GetNetherData(NetherType)` → `Project.User.NetherData`（**禁止**用可能滞留旧 Boss 节点的 `MNetherMapFloorId` 判断 `battleCategory`，仅作 `FloorLevel` / `FloorIndex` 兜底；亦含 `ErosionPoint`、`MaxErosionPoint`（实为服务端 `max_erosion_point` 本轮历史峰值侵蚀度，映射为 `peakErosionPoint`，**非**上限；`Nether1` 上限固定为 `100`）、`DifficultyLevel`、`UsedTicket`、`UsedTicketDay`）。
- 场景模型兜底：`Project.Nether.FloorSelection.SubViewController._netherModel`（含 `NetherType`、`MapModel`、`CurrentFloorModel`、`PartyModel.GetValidCharacterModels()`）。
- 节点类型权威主表：`MNetherMapFloors`（`id` → `type`，对应 `Project.Master.NetherFloorType`：`1=Battle`, `2=BattleBoss`, `3=BattleMiniBoss`, `4=Event`）。
- 后续阶段（SL / 自动驾驶）可用 API：
  - `Project.Nether.NetherUtility.TransitionNetherFloorSelectionScene(NetherType netherType, bool isFromNetherSkip = false, NetherSkipRewardsModel netherSkipRewards = null)`（相较旧版新增必传 `NetherType` 参数）
  - `Project.Nether.NetherUtility.CanNetherBoost(NetherType netherType)`
  - `Project.Nether.NetherUtility.GetFreeStack(NetherType netherType)` / `GetAvailablePlayCount(NetherType netherType)`
