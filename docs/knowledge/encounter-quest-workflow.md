# 探索遭遇关卡（`IdleExploration` EncounterQuest）业务链路与规范

探索遭遇关卡是探索队中定期刷出并可堆积的限时关卡，每日共享固定的挑战次数（如 `6/6`）。在日常批处理中排在 **每日灾厄（`Disaster`）之后、常规任务（`Mission`）之前**。

---

## 1. 入口与双子场景结构（`IdleExploration`）

- **全局底栏入口**：
  - 组件路径：`GlobalFooterViewController._explorationButton`（`Project.Outgame.FeatureLockableGlobalFooterButton`） -> `_featureLockableButton._normalButton`
  - 节点路径：`Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgS2/Exploration/Button_Exploration`
  - **注意**：实测即使已有 12 个堆积遭遇关卡，`Button_Exploration/Badge_Mark` 仍可能为 `[inactive]`，因此**不可仅凭底栏红点跳过**。
- **子场景 1 —— 探索主页（`Project.IdleExploration.Top.SubScene` / `SubViewController`）**：
  - `_model.EncounterCount`：当前堆积的遭遇关卡数量（`0` 时直接跳过）。
  - `EncounterUtility.GetEncounterChallengeSupply(_userData)`：读取 `TimedParameterData.Amount`（今日剩余挑战次数，`0` 时直接跳过）。
  - 二级入口按钮：`_encounterQuestButton`（`IdleExploration/UICanvas/RootUI/UIGroup/Top/Right/Button_EncountQuest`）。
- **子场景 2 —— 遭遇关卡列表（`Project.IdleExploration.EncounterQuestList.SubScene` / `SubViewController`）**：
  - `_encounterQuestModels`（`List<EncounterQuestModel>`）：包含列表全部遭遇关卡数据，顺序与界面从左到右一致。
  - `_encounterSupplyData`（`TimedParameterData`）：`Amount / Capacity` 表示当前剩余与每日最大挑战次数。
  - 列表视图服务：`_encounterQuestListViewService`（`EncounterQuestListViewService : SimpleListViewServiceBase<EncounterQuestContentView>`），底层为 `EnhancedUI.EnhancedScroller.EnhancedScroller` 虚拟化横向滚动列表。
    - 屏幕外卡片没有挂载激活的 `GameObject`，点击前若目标不在 `ContentViewList` 激活视图中，需先调用 `_enhancedScroller.JumpToDataIndex(...)` 将其滚入视口，再点击 `EncounterQuestContentView._challengeButton`。

---

## 2. 奖励解析与选关优先级（方案 A）

- **奖励数据源**：使用 `EncounterQuestModel.EncounterQuestRewards`（`MEncounterQuestRewards[]`），不同于无数量的掉落预览 `EncounterQuestViewDrops`。
- **经验值道具强类型判定**：
  - 通过 `Project.Common.IItemModel.FetchItemType((ContentType)reward.content_type, reward.content_id)` 获取 `Project.Master.ItemType`：
    - `ItemType.ExplorationInstantClaimGold = 61`（金币类收益道具）
    - **`ItemType.ExplorationInstantClaimCharacterExp = 62`（角色经验值收益道具 —— 首选）**
    - `ItemType.ExplorationInstantClaimCharacterLevelUp = 63`（角色突破材料类收益道具）
  - 同时兼容 `ContentType.CharacterExp = 110`。
- **选关排序规则**（过滤 `EncounterQuestTimeLimitUtility.IsEncounterQuestTimeOver(model.EndAt, withDepartMargin: true)` 的过期关卡后，`CanSkip` 不参与排序）：
  1. **关卡类型（`EncountType`）**：`CampaignBonus (2)` > `Campaign (1)` > `Default (0)`
  2. **奖励资源种类**：包含经验值道具 > 不含经验值道具
  3. **道具数量**：同类型同经验属性下，数量多者优先（经验关按经验道具数量降序，非经验关按总奖励数量降序）
  4. **列表顺序**：上述均相同时，列表内从左到右（`Index` 升序）

---

## 3. 扫荡与不可扫荡兜底出击链路

点击卡片 `Button_Challenge` 弹出 **`Project.MainStory.ExplorationQuestDetail.ExplorationQuestDetailPopup`**（`Popup_QuestDetail_Exploration(Clone)`）：

1. **优先分支 —— 扫荡（`_skipButton` 可点击时）**：
   - 点击 `ExplorationQuestDetailPopup._skipButton`（`Box/Contents/Popup_ButtonSet3/Button_Skip`）。
   - 弹出 `Project.Outgame.SimpleSkipConfirmPopup`（`Popup_Confirm_SkipSimple(Clone)`），使用**一次性提交锁**点击 `Button_Confirm`（防止重复发包）。
   - 弹出 `Project.Outgame.SkipRewardPopup`（`Popup_SkipRewards(Clone)`），点击 `Box/Parent/FullScreenButton` 跳过演出并关闭。
   - 叠层暴露的 `SimpleSkipConfirmPopup` 与 `ExplorationQuestDetailPopup` 依次取消关闭，返回遭遇关卡列表。
2. **兜底分支 —— 手打出击（不可扫荡时扫荡键隐藏）**：
   - 直接点击 `Button_Confirm`（`"出撃"`，无二次确认弹窗）。
   - 进入探索战斗场景 **`Project.Ingame.Exploration.ExplorationScene`**，沿用默认编队与游戏内 Auto 自动推进战斗（适用长超时 `BattleTimeoutSeconds`）。
   - 进入结算场景 **`Project.BattleResult.ExplorationResult.TopScene`**（内部控制器为 `Project.BattleResult.OthersBattleResultViewController`）：
     - 若判定胜利（`Win` / `DefeatWin` / `QuestFinish`）：点击 `OthersBattleResultViewController._nextButton` 返回 `IdleExploration` 继续循环。
     - 若判定失败（`Lose` / `TimeUp` / `Retire`）：**立即熔断中止（`Halted`）**，防止无谓反复翻车。

---

## 4. 防坑与安全硬防线

- **严禁花钻买次数**：挑战前与点击前均校验 `RemainingChallengeCount > 0`；同时 `GameStateObserver` 与 `GameActionExecutor` 显式拦截 `Project.Outgame.UsePurchasePointPopup`，绝不点击确认，只取消并安全结束任务。
- **进场自动通知与过期提示**：探索主页进入时可能自动弹出 `ExplorationLvUpPopup`、`ExplorationLvPopup`、`ExplorationAreaClearPopup`、`EncounterEventDetailPopup`、`EncounterBonusQuestPopup`；过期跳转或列表清空时可能弹出 `Project.Outgame.TextPopup`（仅限探索/探索结算场景下自动关闭，避免掩盖其它模块的异常弹窗）。
- **装备满仓自动分解弹窗（首次关闭重试，再次出现熔断）**：
  - 点击出击或扫荡时，若装备栏接近或达到上限，游戏会通过 `Project.Equipment.AutoDisassemblyPopupService` 自动分解并弹出 `Project.Equipment.MileageResultPopup`（及后续 `Project.Equipment.MileageLevelUpPopup`），或弹出 `ConfirmMaxEquipmentPopup` / `ConfirmAutoDisassemblyPopup`。
  - 处理策略：首次遇到分解结果弹窗时等待动画可关闭后安全关闭（不点击 `_history` 按钮；遇到上限/分解确认弹窗仅点取消），同步清除出击/扫荡过渡锁并重新尝试点击出击或扫荡；若在尚未进入战斗或获得扫荡奖励前**再次出现**装备分解弹窗，立即 `Halt` 中断任务；一旦进入战斗或成功扫荡出奖则重置该计数。
