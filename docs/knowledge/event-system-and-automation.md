# 活动系统架构、模板评估与 `StoryEvent` 自动开荒链路

本文汇总基于 `BepInEx\interop\Project.dll` / `Absf.dll` 静态反编译与 `logs/ui-dumps_0013.log`、`ui-dumps_0014.log`、`ui-dumps_0015.log` 实机采样的活动体系调研结论，作为后续「自动开荒新活动」模块设计的基准参考。

> **定位铁律（重申）**：因本地汉化插件导致 UI 文本中日混杂（如 `"挑戦"` / `"出撃"` / `"スキップ"` 与 `"确定"` / `"取消"` / `"下一步"` 并存），自动化定位**严禁**将 `TMP_Text.text` 的显示字符串作为唯一判据，应优先使用 IL2CPP 强类型组件与公开字段（如 `StoryEventQuestDetailPopup._skip`、`TopView._buttonSkip`），其次使用稳定节点结构名。

---

## 1. 活动发现与入口接口

游戏同时提供「任意场景全局查询」与「场景内 Banner 视图」两条获取当前活动的途径。

### 1.1 全局主表 + 服务器时间（推荐，不依赖切入 `QuestSelect`）

| 用途 | 类型 / 接口 | 关键字段与说明 |
| :--- | :--- | :--- |
| **活动主表** | `Engine.Get<MasterDataStore>().GetCache<MEvents>()`（`Project.Master.NoaMessagePack.MEvents`） | `id`, `name`, `type`, `m_mission_term_category_group`, `m_exchange_category_id`, `m_gacha_group_id`, `m_event_boss_ticket_id`, `m_event_stage_effect_assignment_group_no`, `open_at`, `end_at`, `close_at`, `cue_sheet`, `cue_id` |
| **活动横幅表** | `Engine.Get<MasterDataStore>().GetCache<MEventBanners>()`（`Project.Master.NoaMessagePack.MEventBanners`） | `id`, `m_event_id`, `asset_id`, `display_order`, `start_at`, `end_at` |
| **活动资源表** | `Engine.Get<MasterDataStore>().GetCache<MEventAssets>()`（`Project.Master.NoaMessagePack.MEventAssets`） | `id`, `m_event_id`, `tips_asset_id`, `logo_asset_id`, `bg_asset_id` |
| **服务器时间** | `Engine.Get<IServerTimeAccessor>().NowTime`（`Absf.IServerTimeAccessor` / `Project.AppServerTimeAccessor`） | 权威服务器当前时间 |
| **官方筛选与期次判定** | `Project.QuestSelect.SpecialQuest.SpecialQuestModel`（静态） | `GetDisplayableEventBanners(mEventBanners, mEventsById, now)`、`IsEventOpening(mEvent, now)`、`IsWithinEventDisplayPeriod(mEvent, now)`、`IsWithinBannerDisplayPeriod(mEventBanner, now)` |
| **功能解锁判定** | `Engine.Get<UserData>().FeatureLockDataStore.IsAlreadyUnlocked(FeatureLockType)` | `Project.Master.EventType`（`1~11`）与 `Project.Master.FeatureLockType`（`EventMining = 1001` ~ `EventWorldRaid = 1011`）一一对应 |
| **场景跳转接口** | `Project.Outgame.Event.EventCommon`（静态） | `TryChangeEventScene(long mEventId, CancellationToken ct)` / `TryChangeAnyEventScene(EventType eventType, CancellationToken ct)` |

### 1.2 场景内视图（`QuestSelect` 与各活动 `TopScene`）

- **`QuestSelect` 场景**（`logs/ui-dumps_0013.log`）：
  - 控制器：`EventBannerViewController._specialQuestModel.EventBannerViewModels`（`List<EventBannerViewModel>`，每页含 `Left` / `Right` 两个 `EventModel`）。
  - 入口节点：`QuestSelect/UICanvas/RootUI/UIGroup/Scene_QuestTop/ButtonGroup/EventBannerList/List/Area/Set1/EventBanner (0)/Button`
  - 父节点 `EventBanner (0)` 挂载 `Project.QuestSelect.SpecialQuest.EventContentView`，其 `_model`（`EventModel`）直接暴露：
    - `MEventId`、`EventType`、`DisplayOrder`
    - `EventEndTerm`、`EventCloseTerm`（`Project.DateTimeTerm`）
    - `HasReceivableMission`、`IsNew`、`IsFeatureLocked`、`FeatureLockType`
- **活动场景内**：各模板的 `TopScene._model.MEventId` 与 `SubViewController._mEvent` 直接持有当前活动 ID 与 `MEvents` 对象。

---

## 2. 活动状态与进度判定（3 层状态体系）

### 2.1 生命周期时间 4 阶段

依赖 `MEvents.{open_at, end_at, close_at}`、`Project.DateTimeTerm`（`IsBeforeStart` / `IsBetweenNow` / `IsAfterEnd` / `HasRemainingTimeUntilEnd` / `TimeUntilStart` / `TimeUntilEnd`）以及 `EventCommon.IsEnd(id)` / `EventCommon.IsClosed(id)`：

| 阶段 | 时间区间 | 官方接口判定 | UI 表现实证 |
| :--- | :--- | :--- | :--- |
| **未开始** | `now < open_at` | `!SpecialQuestModel.IsEventOpening(mEvent, now)` | 不展示横幅 |
| **进行中（可开荒）** | `open_at <= now < end_at` | `SpecialQuestModel.IsEventOpening(mEvent, now) == true` 且 `!EventCommon.IsEnd(id)`；活动内 `SubViewController.IsStageOpen()` / `EventPeriodViewController.IsOpen()` 为 `true` | 正常展示关卡列表与挑战按钮 |
| **已结束・报酬领取期间** | `end_at <= now < close_at` | `EventCommon.IsEnd(id) == true && !EventCommon.IsClosed(id)`（且 `IsWithinEventDisplayPeriod == true`） | `EventContentView` 激活 `_closeAtRoot` / `ListEmpty`（`ui-dumps_0013.log` 实见 `Text="報酬受取期間"`）；活动内激活 `_receivingPeriod` |
| **已彻底关闭** | `now >= close_at` | `EventCommon.IsClosed(id) == true` | 不可进入（强进弹 `EventCommon.OpenOutsidePeriodPopupAsync` 过期提示窗） |

### 2.2 参与、引导、资产与任务状态

- **通用活动用户数据（`UserData.EventDataStore`）**：
  - `IsJoined(long mEventId)`：是否已首次参加该活动（未参加时首进触发 `RequestJoinAsync`，并可能自动播开场剧情/引导图）。
  - `GetEventData()`、`GetEventCurrencyAmount(long mEventCurrencyId)`、`GetBossTicketDataByMEventId(long mEventId)`、`GetBossTicketAmount(long mEventBossTicketId)`、`GetEventTimedParameterData(long mEventId[, int type])`、`GetEventStageEffectLevelData(long mEventId)`。
- **玩法引导已读**：`EventCommon.IsGuidePopupShown(long eventId)`；说明弹窗由 `EventCommon.OpenHowToPopupAsync` 打开（`ImageBannerPopup`）。
- **活动任务可领数**：`QuestTopResponseEntity.receivable_event_missions`（即 `EventModel.HasReceivableMission`），或通过 `EventCommon.RequestMissionCountAsync(MEvents mEvent, CancellationToken ct)` 实时查询。

### 2.3 关卡进度状态与数据同步边界

7 个拥有专属 `UserData.*EventDataStore` 的关卡制模板均接入 `Project.Api.RecordEntity` 中的 `t_event_*` 字段，并共用**完全一致的 4 值状态枚举**：

| 枚举值 | 数值 | 含义 |
| :--- | :---: | :--- |
| `Unreleased` | `0` | 未解锁 |
| `Unseen` | `1` | 新解锁未查看/未点击 |
| `UnCleared` | `2` | 已解锁未通关 |
| `Cleared` | `99` | 已通关 |

- **对应 `DataStore` 与枚举**：`StoryEventDataStore`（`StoryEventStageStatus`，另含 `TryGetUnreadFirstNovelId`）、`TrainingEventDataStore`（`TrainingEventStageStatus`，含 `TryGetUnreadFirstNovelId`）、`MiningEventDataStore`（`MiningEventQuestStatus`）、`DisasterEventDataStore`（`DisasterEventQuestStatus`）、`HuntEventDataStore`（`HuntEventQuestStatus`，含 `TryGetUnreadFirstNovelId`）、`CommissionEventDataStore`（`CommissionEventQuestStatus`）、`SpeedRunEventDataStore`（`SpeedRunEventQuestStatus`）。
- **登录即全量预加载（已实机验证，2026-12-29）**：经只读探针 `GET /api/v1/debug/event-preload` 与 `UserData.Apply(RecordEntity)` Postfix 钩子实测，在 `TitleLoading` 阶段首次 `UserData.Apply(RecordEntity)` 时，服务端即一次性下发当期/展示期活动的通用记录（`t_events: 4`、`t_novel_events: 68`、`t_event_currencies: 35`、`t_event_boss_tickets: 1`、`t_event_timed_parameters: 2`）与常驻活动 `DataStore` 记录（`t_event_story_stages: 4`、`t_event_disaster_quests: 5`、`t_event_box_gachas: 1`）。对比 `QuestSelect`（未进活动）与 `StoryEvent`（进活动后、`isJoined == true`），进活动前后 `totalApplyCount` 始终保持 `4`（`eventApplyCount: 1`），未触发额外下发，各 Store 计数与 `GetStatus(id)` 分布完全一致。
- **客户端自动补算完整状态**：服务端仅下发已有记录的关卡条目（如 `StoryEvent 300008` 仅下发 4 条，主表共 24 关），但 `GetStatus(id)` 会结合主表解锁条件自动补算出全部 24 关状态（实测 `cleared: 2, unCleared: 2, unreleased: 20`），因此在登录后任意场景（如 `Home` 或控制台）即可直接读取准确关卡进度。
- **接口与初始化边界**：
  - `WorldDrop`、`WorldRaid`、`TreasureBoard` 无常驻关卡 `UserData.*DataStore`，仍须进入活动请求 `RequestTopAsync` / `RequestStatusAsync`。
  - `SpeedRunEventDataStore` 不提供 `GetStatus(long)` 方法，仅暴露 `_questDataStore` 与 `DataList`（`SpeedRunEventQuestData.{MEventSpeedrunQuestId, Status}`），查询时需按 `DataList` 建表。
  - `Title` 场景下 `Engine.Get<MasterDataStore>()` 实例已非空但主表尚未加载。读取活动主表用 `GetCache<T>()`，将缺表的 `KeyNotFoundException` 视为尚未就绪。当前 `Project.dll` 中的 `TryGetCache<T>(out var rows)` 会在返回非空数组时构造抽象类 `Il2CppArrayBase<T>`，导致活动列表报 HTTP 500（`Instances of abstract classes cannot be created.`）。`GetCache<T>()` 则调用 `WrapNativeGenericArrayPointer`，与已验证的活动探针一致。
  - `IServerTimeAccessor.NowTime` 实测为 JST（UTC+9），与 `MEvents.{open_at, end_at, close_at}` 时区一致。
  - `IsJoined(id) == false` 的新活动仍须在进场时完成 `RequestJoinAsync` 与开场剧情/引导接管。

---

## 3. 通用活动骨架与 11 套业务模板全览

### 3.1 公共外围骨架与底层收敛

- **公共外围骨架（`Project.Outgame.Event.*`）**：
  - 统一生命周期与接口：`EventCommon`、`EventApiDataStore`、`EventDataStore`。
  - 统一顶栏与功能区组件：`EventInfoViewController` 下挂 `EventViewControllerBase` 子类：`EventPeriodViewController`、`EventCurrencyViewController`、`EventMissionButtonController`、`EventExchangeButtonController`、`EventGachaButtonController`、`EventSpecialEffectButtonController`、`EventLogoViewController`、`EventBgController`、`EventCharaStandViewController`。
  - 统一列表与页签控件：`StoryScrollViewController`、`StoryContentView`、`EventStageLockTabView`、`DifficultyTypeTabView`、`LockButton`。
- **公共附带突袭玩法（`Project.Outgame.Event.BonusQuest.*`）**：
  - 由 `EventBonusQuestService` 与 `EventBonusQuestDataStore`（`AnyActive()` / `TryGetActive`）统一驱动，详情弹窗为 `EventBonusQuestDetailPopup`。
  - 挂载在消耗体力掉落类活动（`TreasureBoard`、`BoxGacha`）及常驻 `SideStory` 上。
- **统一战斗与剧情底层**：
  - `Project.Api.BattleQuestType` 汇总全部活动战斗类型：`EventMinerQuest = 100`、`EventStoryQuest = 101`、`EventDisasterQuest = 102`、`EventHuntQuest = 103`、`EventCommissionQuest = 104`、`EventTrainingQuest = 105`、`EventBonusQuest = 106`、`EventSpeedRunQuest = 107`、`EventWorldRaidQuest = 108`。
  - 底层 `Project.Api.BattleStageType` 仅复用两套战斗与结算场景：
    - `ExplorationScene` -> `ExploreResult*`（`Project.BattleResult.ExplorationResult.TopScene`）；其中 `MiningEventBattleArea` 继承自 `SimpleBattleAreaInternal`，仍为自动探索战斗（附带矿车/逃跑怪逻辑）。
    - `DisasterScene` -> `DisasterResult`（`Project.BattleResult.DisasterResult.TopScene`）。
  - 全部活动剧情共用唯一场景：`Project.Novel.TopScene`（`Novel*`）。
- **旁路系统说明（非限时活动）**：`Project.SideStory.Event.*` 是常驻化往期活动（侧线故事），使用独立 `MSideStory*` 主表与 `SideStoryApiDataStore`，不在 `MEvents` 限时活动体系内，但复用类似的 Stage / Novel / BonusQuest 结构。

### 3.2 全部 11 套 `Project.Master.EventType` 模板与自动化评估

| `EventType` | 值 | `FeatureLockType` | 命名空间 / `TopScene` | 核心玩法、页签与消耗 | 战斗底层 | 支持扫荡 | 自动开荒可行性与优先级 |
| :--- | :---: | :---: | :--- | :--- | :--- | :---: | :--- |
| **`Story`** | 3 | `EventStory` (1003) | `Project.StoryEvent` | `StageType` 5 种（`Novel`/`Quest`/`Challenge`/`Boss`/`Disaster`）+ `DifficultyType`（`Normal`/`Hard`/`Nightmare`）；消耗 `StageCostType`（`None`/`Stamina`/`Ticket`） | `Exploration`（`Disaster` 型走 `Disaster`） | 是 | **极高（P0）**：最典型开荒模板，跳过剧情 + 逐难度/逐关首通自动战斗 |
| **`Training`** | 8 | `EventTraining` (1008) | `Project.TrainingEvent` | `StageType`（`Novel`/`Quest`/`Tryout`）；与 `Story` 高度同构，`Quest` 带每日次数上限，`Tryout` 为固定编队试用关 | `Exploration` | 是（`Quest`） | **极高（P0）**：可与 `Story` 共享大半状态机，仅需额外适配 `TrainingEventTryoutQuestDetailPopup` |
| **`Miner`** | 1 | `EventMining` (1001) | `Project.MiningEvent` | `DivisionType` 双页签（普通/挑战），无剧情；每日补给挑战次数 | `Exploration`（`MiningEventBattleArea`） | 是 | **高（P1）**：纯自动战斗开荒，注意禁点 `_recoveryButton` |
| **`Hunt`** | 5 | `EventHunt` (1005) | `Project.HuntEvent` | `QuestType`（`Event=2`/`Boss=3`/`Challenge=4`，Boss 含子页签）+ 剧情列表 + 可选活动 Buff 升级（`HuntEventEffectPopup`）；消耗活动货币/门票 | `Exploration` | 是 | **高（P1）**：普通关与 Boss 关详情窗分离（`HuntEventQuestDetailPopup` / `HuntEventBossQuestDetailPopup`），需处理门票余额 |
| **`WorldRaid`** | 11 | `EventWorldRaid` (1011) | `Project.WorldRaidEvent` | 单 Boss 多等级（随全服进度解锁，左右箭头切换）+ 积分领奖页；直接复用 `DisasterQuestDetailPopup` | `Disaster` | 是 | **中高（P1~P2）**：复用灾厄战斗结算，自动推进已解锁等级；需处理进场个人领奖/新等级解锁提示弹窗 |
| **`SpeedRun`** | 9 | `EventSpeedRun` (1009) | `Project.SpeedRunEvent` | `DivisionType`（`Normal`/`Hard`/`Challenge`）三页签 + 独立剧情按钮；竞速计时 | `Exploration` | 否 | **中高（P2）**：常规首通可自动（战败即停），不适合凹分/极限配队 |
| **`Commission`** | 7 | `EventCommission` (1007) | `Project.CommissionEvent` | 关卡列表 + 补给 Buff（`MEventCommissionSuppliedItems`）+ 专属委托任务 | `Exploration` | 否 | **中高（P2）**：战斗可复用探索自动流，补给 Buff/任务详情窗需实机补 dump |
| **`Mutant`** | 2 | `EventMutant` (1002) | `Project.DisasterEvent` | `DisasterStageType`（`EventStage`/`ChallengeStage`）、`DisasterEventDifficulty` 5 档（`Normal`..`ChaosPlus`）、每日讨伐次数 + 排行；带 `is_sortie_restrict`（多队出击限制） | `Disaster` | 是（普通） | **中（P2，条件自动）**：低难常规关可复用日常灾厄流；高难挑战有多队限制与排行，受限/战败即熔断 |
| **`TreasureBoard`** | 4 | `EventTreasureBoard` (1004) | `Project.TreasureBoard` | **无活动专属推图关**（跳主线刷体力掉币 `MEventStaminaDrops`）；活动页翻牌/换盘 + `EventBonusQuest` | 仅 BonusQuest | 仅 BonusQuest | **非推图（辅助自动化）**：仅可做自动翻牌/换盘及通用 `EventBonusQuest` 清关 |
| **`BoxGacha`** | 6 | `EventBoxGacha` (1006) | `Project.BoxGachaEvent` | **无活动专属推图关**（`ToMainStory()` 刷体力掉币）；活动页抽箱子/重置 + `EventBonusQuest` | 仅 BonusQuest | 仅 BonusQuest | **非推图（辅助自动化）**：仅可做自动抽箱/重置及通用 `EventBonusQuest` 清关 |
| **`WorldDrop`** | 10 | `EventWorldDrop` (1010) | `Project.WorldDropEvent` | **无活动专属推图关**（`ToMainStory()`）；展示全服/个人掉落里程碑并自动弹领奖窗（`OpenReceivedPopupAsync`） | 无 | 否 | **无需开荒**：只需进页面领一次个人阶段奖励 |

---

## 4. `StoryEvent` 完整实机链路详解

以下路径与组件均经 `logs/ui-dumps_0013.log`、`ui-dumps_0014.log`、`ui-dumps_0015.log` 实机验证。

### 4.1 场景层级、页签与列表结构

- **场景与根控制器**：`StoryEvent*`（`Project.StoryEvent.TopScene`）-> `StoryEvent/UICanvas/RootUI/UIGroup/Top`（`Project.StoryEvent.Top.SubScene` / `SubViewController`）-> `ContentsR/Content`（`Project.StoryEvent.Top.StageSelectViewController`）。
- **主页签**：`Content/TabH_Three/Tab1..Tab3`（`Project.StoryEvent.Top.StageTypeTabView`）。
  - 解锁态点击 `Button_Tab`。
  - **锁定态差异**：底层 `Button_Tab` 仍可被射线命中，而是由同级激活的 `Lock`（`Project.Outgame.LockButton` + `AppButton(interactable=True)`）覆盖拦截。
- **难度子页签**：`Content/Anim/List_Stage/SubTabH_Two/SubTab_1..2`（`Project.Outgame.DifficultyTypeTabView`），锁定态同样采用覆盖层 `Lock`。
- **关卡列表**：`Content/Anim/List_Stage`（`Project.StoryEvent.Top.StageScrollViewController`）-> `ScrollerV`（`EnhancedScroller` 虚拟化列表）-> `CellView(Clone)/List_EventQuest`（`Project.StoryEvent.Top.StageContentView`）。
  - 挑战按钮：`List_EventQuest/Button_Confirm`（未解锁关卡直接设置 `interactable=False`，与页签 `Lock` 遮罩机制不同）。
  - 消耗图标：`Button_Confirm/RootUI/Parts/ChallengingTimes/{Icon_Stamina, Icon_Ticket}` 与 `Text`（如 `"40"`）。
- **剧情列表**：`Content/Anim/List_Story`（`Project.Outgame.Event.StoryScrollViewController`）-> `ScrollerV`（`EnhancedScroller`）-> `CellView(Clone)/List_EventStory`（`Project.Outgame.Event.StoryContentView`）。
  - 播放按钮：`List_EventStory/Button_Confirm`（`StoryContentView._playButton`）。

> [!WARNING]
> **Prefab 残余组件陷阱**：实测 `List_Stage/ScrollerV` 与 `List_Story/ScrollerV` 上均挂载了一个未清理的 `Project.MiningEvent.Top.StageScrollViewController`。识别活动类型**严禁**依据场景内是否存在某模板的 `StageScrollViewController`，必须以 `TopScene` 类型或 `MEvents.type` 为准。

### 4.2 剧情播放与通用跳过链路

1. **点击剧情条目**：`List_EventStory/Button_Confirm`（`StoryContentView._playButton`）。
2. **播放二次确认弹窗**：`Engine/View/Canvas/Front/PopupService/NormalRoot/Popup_Confirm_Button2(Clone)`（`Project.ConfirmButtonTwoPopup`）
   - 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（实测文本 `"再生"`）。
   - **安全边界**：`ConfirmButtonTwoPopup` 在全局属于高危通用弹窗，**只可在「活动自动化刚触发剧情播放」的受控上下文内点击确认**，绝不可加入全局自动确认白名单。
3. **进入剧情场景 `Novel*`**：根节点 `Novel` 挂载 `Project.Novel.TopScene` 与 `Project.Novel.TopView`（此场景下 `GlobalMenu` 隐藏）。
   - 跳过按钮：`Novel/NovelRoot/UICanvas/UIRoot/NovelUI/MenuArea/Skip/Button_Skip`（`TopView._buttonSkip`，常驻激活且 `interactable=True, raycast=True`，**无需先展开菜单**；点击前应检查 `TopView._isButtonEnable`）。
4. **剧情跳过确认弹窗**：`Popup_NovelSkip(Clone)`（`Project.Novel.NovelSkipPopup`）
   - 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（实测文本 `"确定"`，亦兼容 `PopupBase.GetConfirmButton()`）。
5. **返回 `StoryEvent*` 并关首通奖励通知**：首读/首通弹出 `Popup_ClearRewards(Clone)`（`Project.Outgame.QuestClearRewardNotifyPopup`）-> 点击 `Box/Parent/FullScreenCloseButton`（复用现有 `TopPopupKind.ClearReward`）。

> `StoryEvent`、`TrainingEvent`、`HuntEvent`、`SpeedRunEvent` 及新活动首进开场剧情均共用此套 `Novel*` + `Popup_NovelSkip(Clone)`。

### 4.3 手打出击、战斗与结算链路

1. **打开关卡详情窗**：点击 `List_EventQuest/Button_Confirm` -> 弹出 `Popup_QuestDetail_StoryEvent(Clone)`（`Project.StoryEvent.StoryEventQuestDetailPopup`）。
2. **详情窗关键节点**（`Box/Contents/Popup_ButtonSet3/`）：
   - `Button_Cancel`：取消（`"キャンセル"`）
   - **`ButtonParty`：实际是扫荡按钮**（实测 `Text="スキップ"`，对应强类型字段 `StoryEventQuestDetailPopup._skip`）——**严禁按节点名 `Button_Skip` 查找！**
   - `Button_Confirm`：出击（`"出撃"`，`PopupBase.GetConfirmButton()`）
   - 编队与消耗：左侧 `Box/Contents/L/QuestParty/Button_Party` 与 `PullDownPartyName/Button`；右侧消耗对比 `Box/Contents/R/QuestDetailConsume/Comparison/{ValueBefore, ValueAfter}`。
3. **自动战斗**：点击 `Button_Confirm` 进入 `ExplorationScene`（若为 `StageType.Disaster` 则进 `DisasterScene`）。
4. **结算场景**：实测场景名为 `ExploreResult*`，根节点 `ExploreResult` 挂载 `Project.BattleResult.ExplorationResult.TopScene`（控制器 `OthersBattleResultViewController`）。
   - 下一步按钮：`ExploreResult/UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next`（战败则立即熔断中止）。
5. **返回 `StoryEvent*` 后的通知与动画**：首通弹出 `Popup_ClearRewards(Clone)`（`Project.Outgame.QuestClearRewardNotifyPopup`）-> 点击 `Box/Parent/FullScreenCloseButton`；随后可能通过 `StoryEventNotifyService.ShowNotifyAsync` / `TextPopupController` 弹出 `Popup_SS_Single(Clone)`（`Project.Outgame.TextPopup`，见 `logs/ui-dumps_0016.log`，实测标题 `"確認"`、正文 `"新しい難易度が解放されました。"`，仅有单关闭按钮 `Box/Popup_Close`），并可能触发 `PlayUnlockDifficultyAsync` / `PlayUnlockStageAsync` 解锁动画。

### 4.4 扫荡与扫荡结算链路

1. **点击扫荡入口**：在 `Popup_QuestDetail_StoryEvent(Clone)` 点击 `StoryEventQuestDetailPopup._skip`（节点名 `ButtonParty`）。
2. **扫荡次数确认窗（叠层弹出）**：`Popup_Confirm_Skip(Clone)`（`Project.Outgame.SkipConfirm.SkipConfirmPopup`；此时底层详情窗 `activeInHierarchy` 仍为 `true`）。
   - 次数控件：`Box/Contents/SliderValueMaxMin/{Button_Min, Button_Max, SliderValue/Button_Minus, SliderValue/Button_Plus}`。
   - 体力回复快捷入口：`Box/Contents/Amount_Comparison/Button_AddPurchasePoint`（`"回復"`，**默认禁点**）。
   - 确认扫荡：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（`"スキップ"`）。
3. **扫荡结算奖励窗（三层叠层）**：`Popup_Rewards(Clone)`（`Project.Outgame.RewardPopup` + `RewardPopupAnimation`；底层 `Popup_Confirm_Skip` 与 `Popup_QuestDetail_StoryEvent` 仍保持 `active`）。
   - 点击 `Box/Parent/FullScreenButton`（最多 2 次：跳过演出 + 关闭）。
   - 实测扫荡掉落同时包含装备与道具（`"装備 6 個"`），因此扫荡与出击均需兼容装备满仓自动分解弹窗（`MileageResultPopup` / `MileageLevelUpPopup` / `ConfirmMaxEquipmentPopup` / `ConfirmAutoDisassemblyPopup`）。

### 4.5 体力不足的两种实测分支

| 触发路径 | 弹窗 / 控件 | 实测表现（例：体力 `23 < 40`） | 自动化默认安全动作 |
| :--- | :--- | :--- | :--- |
| **扫荡路径** | `Popup_Confirm_Skip(Clone)` | `Button_Confirm` 自动置灰（`interactable=False, raycast=True`，`RootUI/Base/Inactive` 激活）；`Button_Min` / `Button_Max` / `Button_Minus` / `Button_Plus` 全为 `interactable=False`；仅 `Button_AddPurchasePoint`（`"回復"`）保持可点 | 检测到 `Button_Confirm` 不可交互即点 `Button_Cancel` 退回并安全结束，**严禁点 `"回復"`** |
| **出击路径** | `Popup_QuestDetail_StoryEvent(Clone)` -> **`Popup_StaminaRecovery(Clone)`** | `Button_Confirm`（`"出撃"`）**不会置灰**，点击后叠层弹出 `Project.MainStory.StaminaRecovery.StaminaRecoveryPopup` | 点击 `Box/Contents/Popup_ButtonSet3/Button_Cancel`（`"キャンセル"`）止损，再关闭详情窗并停止开荒 |

`Popup_StaminaRecovery(Clone)` 按钮明细：
- `Box/Contents/Popup_ButtonSet3/Button_Cancel`（`"キャンセル"`）：取消（**默认安全动作**）。
- `Box/Contents/Popup_ButtonSet3/Button_A`（`"使用する"`）：消耗体力恢复药（未获用户显式授权前**禁止点击**）。
- `Box/Contents/Popup_ButtonSet3/Button_Jem`（`"アビスジェムで回復する"`）：消耗深渊宝石恢复体力（实测未选钻石时为 `[inactive]`；**绝对安全红线，严禁点击**）。

---

## 5. 活动相关弹窗速查与安全红线

| 预制体 / 类型 | 强类型组件 | 处理原则 |
| :--- | :--- | :--- |
| `Popup_Confirm_Button2(Clone)` | `Project.ConfirmButtonTwoPopup` | **受控上下文确认**：仅在活动开荒刚点击剧情播放时点 `Button_Confirm`；全局默认禁自动确认 |
| `Popup_NovelSkip(Clone)` | `Project.Novel.NovelSkipPopup` | `Novel*` 场景下点击 `Box/Contents/Popup_ButtonSet2/Button_Confirm` |
| `Popup_QuestDetail_StoryEvent(Clone)` | `Project.StoryEvent.StoryEventQuestDetailPopup` | 扫荡读 `_skip`（节点名 `ButtonParty`），出击点 `Button_Confirm` |
| `Popup_Confirm_Skip(Clone)` | `Project.Outgame.SkipConfirm.SkipConfirmPopup` | `Button_Confirm` 可点时提交扫荡；置灰则点 `Button_Cancel`；禁点 `Button_AddPurchasePoint` |
| `Popup_Rewards(Clone)` | `Project.Outgame.RewardPopup` | 点击 `Box/Parent/FullScreenButton` 跳过演出并关闭 |
| `Popup_ClearRewards(Clone)` | `Project.Outgame.QuestClearRewardNotifyPopup` | 点击 `Box/Parent/FullScreenCloseButton` 关闭（复用 `TopPopupKind.ClearReward`） |
| `Popup_SS_Single(Clone)` | `Project.Outgame.TextPopup` | 新难度解锁等单按钮通知（`logs/ui-dumps_0016.log`，仅含 `Box/Popup_Close`）；非致命提示由 `GlobalPopupGuard` 与活动开荒 `SafeNoticeText` 安全点击关闭 |
| `Popup_StaminaRecovery(Clone)` | `Project.MainStory.StaminaRecovery.StaminaRecoveryPopup` | 默认仅点 `Button_Cancel` 止损；禁自动点 `Button_A`（喝药），**严禁点 `Button_Jem`（花钻）** |
| `Popup_ImageBanner(Clone)` | `Project.Outgame.ImageBannerPopup` | 首进活动玩法引导图；关闭 `_closeButtonObject`（多页非循环先翻页） |
| （消耗点数确认） | `Project.Outgame.UsePurchasePointPopup` | **绝对红线**：仅点取消，严禁花钻恢复挑战次数 |
| （装备分解相关） | `MileageResultPopup` / `MileageLevelUpPopup` / `ConfirmMaxEquipmentPopup` / `ConfirmAutoDisassemblyPopup` | 沿用现有规则：结果窗安全关闭（禁点 `_history`），上限/分解确认仅取消；未进战/未出奖前再现则熔断 |

**核心安全红线汇总**：
1. 严禁花钻（`Button_Jem`、`UsePurchasePointPopup`、各模板 `_recoveryButton`）。
2. 未经显式配置授权，默认严禁自动消耗体力恢复药（`Button_A`、`Button_AddPurchasePoint`）。
3. 任一关卡战败立即停止该活动开荒，防止反复翻车浪费体力/门票。
4. 首进新活动（`IsJoined(id) == false`）可能自动触发开场剧情与引导图，状态机须先接管再进入选关循环。
5. 叠层弹窗必须严格以顶层激活弹窗为准（见 [ui-and-navigation.md](./ui-and-navigation.md) 第 4 节）。
6. `ConfirmButtonTwoPopup` 只在受控剧情播放上下文内允许确认。

---

## 6. 待后续实机补证的边角项

> **已证清项**：登录预加载范围、主表就绪边界、`IServerTimeAccessor` 时区与 `GetStatus(id)` 行为已于 2026-12-29 实机证清（见第 2.3 节）。临时只读探针 `GET /api/v1/debug/event-preload` 与 `UserData.Apply(RecordEntity)` 日志钩子暂留待后续联调（如观察通关后增量刷新），完成后再行清理。

- **解锁动画阻塞检测**：新难度/新页签解锁播放 `PlayUnlockDifficultyAsync` / `PlayUnlockStageAsync` 期间，`RaycastMask` / `Transition` 是否自动接管输入拦截。
- **Boss 票与灾厄子关卡**：`StoryEvent` 中 `StageType.Boss`（`Icon_Ticket` 门票消耗）与 `StageType.Disaster` 子关卡的详情窗及门票不足提示弹窗。
- **其它模板实机样本**：后续活动轮换至 `Training` / `Miner` / `Hunt` / `WorldRaid` 等模板时，按需各补采 1 份详情窗与列表 dump。
