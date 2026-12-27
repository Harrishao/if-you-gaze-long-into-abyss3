# MVP2 扩展业务链路与安全规范

MVP2 在 MVP1（挂机箱、主页礼物、每日势力塔、每日灾厄）基础上新增四个模块：**每日免费钻**、**常规任务板领奖**、**礼物箱（邮箱）双页签领奖**，以及**独立常驻首登自动关弹窗助手**。

批量日常执行总顺序：
`IdleRewards (挂机箱) -> HomeGifts (送礼小人) -> FreeGems (每日免费钻) -> UnionRequest (势力塔) -> Disaster (灾厄) -> Mission (任务奖励) -> PresentBox (邮箱奖励)`

---

## 1. 每日免费钻（`PaymentShop` 免费礼包）

### 业务规则
- 从全局顶栏金币/宝石旁加号按钮（`GlobalHeaderResourceView` 中 `ResourceType == Gold` 的 `AddButton`）直接进入 `Shop` 的 `PaymentShop` 子场景（若停留在 `ShopTop` 则点击 `PaymentButton` 进入）。
- 遍历付费商店子页签（如每日 `Daily`、每周 `Weekly`、每月 `Monthly`），领取所有当前可买且价格严格为 0 的免费礼包。

### 防误氪金硬防线（三重校验）
1. **列表项筛选**：仅当 `PaymentCommonItemContentViewModel` / `IPaymentItemViewModel` 满足 `IsFree == true && Cost == 0 && IsRemainingStock == true`，且 `PaymentItemContentView._soldOutObject` 与 `_purchasedObject` 均未激活、`_button` 可点击时才允许触发。
2. **执行前复核**：`GameActionExecutor.ClickPaymentFreeItem` 在派发点击前再次校验 `IsFree && Cost == 0 && IsRemainingStock` 与 `_soldOutObject`/`_purchasedObject`。
3. **确认弹窗强拦截**：顶层为 `PaymentConfirmPopup` 时，必须通过 `IsFree == true && Cost == 0 && _model.IsRemainingStock` 以及价格文本等于 `"0"` 的校验（`TopPopupPaymentIsSafeFree == true`）才点击 `Button_Confirm`；否则立即点击 `Button_Cancel` 并将对应 `PaymentMasterId` 加入本次运行黑名单。
4. **提交锁与叠层防重**：点击 `Button_Confirm` 后置位 `_freeGemPurchaseSubmitPending` 锁等待 `ItemReceivedPopup`（`"OK"`）；若关闭 `ItemReceivedPopup` 后底层 `PaymentConfirmPopup` 仍短暂暴露则直接点击取消，禁止重复确认。

---

## 2. 常规任务板领奖（`Home.Mission`）

### 业务规则与范围
- 仅覆盖常规任务板（`Home/UICanvas/RootUI/Mission`），不包含 `MissionPass`（通行证）、`SpMission`（特别任务）与 `VisiterMission`（访客委托）。
- `MissionViewController.OnClickAllReceive()` 会聚合领取所有页签中处于 `MissionStatusType.Unreceived` 状态的任务，无需手动逐页签切换。

### 关键节点与防坑点
- **入口预判**：在 `Home` 主页读取 `Home.ButtonViewController._model.HasClearMission`；若明确为 `false`，直接跳过任务模块。
- **子场景识别与退出**：任务板与主页共用 Unity 场景名 `Home`，通过 `Project.Home.Mission.SubScene` 激活状态识别为 `GameSceneKind.HomeMission`。离开 `HomeMission` 返回主页大厅时优先点击顶栏返回键 `Header.Back`。
- **二波元数据任务与升级弹窗兜底**：一键领取第一波日常任务后可能解锁诸如“完成全部日常任务”的汇总任务，状态机允许最多连续一键领取 3 轮（同时以未领数量未减少作为防死循环熔断）。领取后保留 `0.8s` 静默等待窗口以捕获异步弹出的 `Project.Home.Mission.PlayerLvUpPopup` 并关闭。

---

## 3. 礼物箱（邮箱）双页签领奖（`PresentBox`）

### 业务规则与关键节点
- 入口预判：在 `Home` 主页读取 `ButtonViewController._model.PresentCountText` / `_presentBox._badge`；当明确为 `0` 时直接跳过。
- 打开 `Popup_PresentBox(Clone)`（`Project.PresentBox.PresentBoxPopup`）后，依次处理 **有期限（`PresentBoxTabIndex.Deadline = 0`）** 与 **无期限（`PresentBoxTabIndex.NonDeadline = 1`）** 两个页签（跳过 `ReceiveHistory = 2`）。
- **原版拼写陷阱**：一键领取按钮字段在 `PresentBoxPopupView` 中为 **`_reciveButton`**（缺少字母 `e`）。

### 异常与上限防护
- 若仓库/体力/装备满导致无法领取，游戏会弹出 `Project.PresentBox.PresentBoxSingleNotePopup`（含 `PresentBoxSingleNoteView._closeButton`），且原列表的一键领取按钮未必自动变灰。
- 状态机记录单页签提交前 `DisplayedUnclaimedCount`（解析自 `PresentBoxPopupView._remaindText`），一旦遇到 `PresentBoxSingleNotePopup` 或领取后剩余数量未减少（或单页签尝试达 5 次），立即标记该页签已耗尽并切换下一页签/关闭弹窗，避免死循环。

---

## 4. 独立常驻自动关弹窗（`PopupAutoDismissController`）

### 运行方式与面板位置
- **独立常驻机制**：由 `PluginConfig.EnableAutoDismissPopups` 控制，在 IMGUI 控制面板中位于 **“开始运行/停止运行”按钮** 与 **运行状况区域** 之间；不加入 `DailyRoutineCoordinator` 批处理队列，也不受“开始运行/停止运行”启停影响。
- **主循环协作**：当检测到受管首登弹窗时，由 `PopupAutoDismissController` 负责处理并在该帧短路 `_coordinator.Tick`，防止批处理状态机因意外首登弹窗触发熔断。

### 严格白名单与安全红线
仅在 **`LoginBonus`** 与 **`Home`** 场景下处理以下白名单弹窗：
- `LoginBonus` 场景：`LoginBonusPopup`、`SimpleRewardPopup`（优先点击跳过按钮，最多 2 次后降级点击关闭/触控区）。
- `Home` 场景：
  - `ImageBannerPopup`：闭关按钮可点时关闭，否则先点击 `PagerView._rightButton` 翻页。
  - `ConfirmButtonTwoPopup`：**仅当正文同时匹配浏览器与公告关键词**（日文含 `ブラウザ`/`ウェブブラウザ` + `お知らせ`，或中文含 `浏览器` + `公告`）时识别为 `BrowserNewsConfirm` 并点击 **`Button_Cancel`**；其余 `ConfirmButtonTwoPopup` 一律视作 `Unknown` 不自动点击！
  - `FriendPointGetPopup` / `LoginLimitedDaysBonusRewardsPopup` / `SubscriptionUpdatePopup` / `ConvertItemPopup`：关闭。
  - `ExpiresSoonLimitedItemPopup`：仅点击取消/关闭，绝不触发 `_useButton` 或确认。
- **常驻助手排除** `Unknown`、战斗恢复确认弹窗、报错弹窗、验证码弹窗、非 `LoginBonus` 场景的奖励弹窗、以及所有常规业务流程弹窗（邮箱/购买确认/物品领取等）。自动寻路和日常任务运行期间，推荐礼包与单按钮通信重试由[独立的弹窗恢复逻辑](./ui-and-navigation.md#43-自动寻路与日常任务的弹窗恢复)处理。
