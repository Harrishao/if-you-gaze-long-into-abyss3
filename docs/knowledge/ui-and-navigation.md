# 全局 UI 体系、跨场景导航与弹窗机制

## 1. 双层渲染与拾取体系

本作存在两套独立的交互拾取体系：

| 体系 | 典型出现场景 | 核心组件 / 检测方式 | 备注 |
| :--- | :--- | :--- | :--- |
| **UGUI 射线体系** | 绝大多数外围菜单、列表、弹窗、底部导航栏 | `EventSystem.current.RaycastAll` + `Absl.UI.RaycastReceiver` + `Project.AppButton` | 按钮通常将无网格透明组件 `RaycastReceiver` 挂在子节点 `Ray` 上，父节点挂 `Project.AppButton`。 |
| **世界空间相机拾取体系** | `Home` 主页走动小人、固定访客小人、主页设施建筑等 | `Project.Home.HomeCamera` + `Collider` / `Collider2D` + `SpriteRenderer` | `EventSystem.RaycastAll` **无法命中**此类对象；需通过激活 `Camera.ScreenPointToRay` 配合 `Physics.RaycastAll` / `Physics2D.GetRayIntersectionAll` 或直接查询业务 Controller。 |

---

## 2. `Project.AppButton` 交互与节流规则

`Project.AppButton` 继承自 `UnityEngine.UI.Button`，全游戏绝大部分业务逻辑（约 970+ 处）并非直接注册 `Button.onClick`，而是通过 UniRx 扩展方法订阅：

- `AppButton.OnTapAsObservable(double throttleMs = 500.0, BuiltinSeType seType = BuiltinSeType.Ok)`
- `AppButton.SetSingleTapOnClickAsObservable(double throttleMs = 500.0, ...)`
- 关键状态属性：
  - `button.interactable`（继承自 `Selectable`）
  - `appButton.HasRaycastReceiver` / `appButton.RaycastActiveSelf`（部分按钮不改 `interactable`，而是通过关闭子节点 `Ray` 禁用点击，或切换 `RootUI/Base/Active` 与 `RootUI/Base/Inactive`）
  - `AppButton.ButtonClickThrottleMs`（全局默认节流窗口 `500ms`）

**自动化派发建议**：
- 判断可点击性时，应同时检查 `gameObject.activeInHierarchy && appButton.interactable && (!appButton.HasRaycastReceiver || appButton.RaycastActiveSelf)`（必要时检查 `RootUI/Base/Inactive` 未激活）。
- 触发点击时，优先对射线接收节点（`appButton._raycastReceiver?.gameObject ?? appButton.gameObject`）完整派发 `PointerDown` -> `PointerUp` -> `PointerClick` 事件链，并在连续点击间保留 `>= 550ms` 间隔（使用 `Time.unscaledDeltaTime` 计时），避免被 `500ms` 节流吞掉。

---

## 3. 场景结构与常驻 `GlobalMenu` 导航

### 3.1 常见场景名（`SceneManager`）与子场景
- `Title`（`Project.Title.TopScene` / `Project.Title.TopView`）：标题封面与开屏 PV 场景。据 `logs/ui-dumps_0017.log` 实测，播放 PV 期间 `Title/UICanvas/RootUI/MovieSkip`（`Depth=20`，`_movieSkipButton`）与 `Title/UICanvas/RootUI/TouchArea`（`Depth=0`，`_startButton`）**同时激活且 `interactable=True`**；自动化必须优先检查 `_movieSkipButton` / `_movieRoot` 并在 `_movieComplete == true` 且无弹窗、非 `_splashRoot`、非 `_isChangingToHomeScene`、非维护状态（`MaintenanceModel.IsMaintenance` 或 `MaintenanceViewController._soft`/`_hard` 激活，不可仅看控制器根节点）时才允许点击封面登入。常驻守卫中封面自动登入每次启动仅单次消费，开屏 PV 跳过不受此锁限制；不接管 `Project.Movie.TopScene`。
- `LoginBonus`：首登奖励演出场景
- `Home`：主页顶层场景（`Project.Home.TopScene`），内部包含多个同场景 `SubScene`：
  - `Home/UICanvas/RootUI/Home`（`Project.Home.Top.SubScene`）：主页大厅
  - `Home/UICanvas/RootUI/Mission`（`Project.Home.Mission.SubScene`）：常规任务板（**注意：`ActiveScenes` 仍为 `Home*`，离开任务板返回主页需优先点击顶栏 `Header.Back`**）
- `Shop`：商店场景（`Project.Shop.TopScene`），内部包含子场景：
  - `Project.Shop.ShopTop.SubScene`：商店总览页（含 `PaymentButton`）
  - `Shop/UICanvas/RootUI/UIGroup/Scene_ShopPay`（`Project.Shop.PaymentShop.SubScene`）：付费/免费礼包商店页
- `QuestSelect`：冒险/玩法总入口场景（`Project.QuestSelect.TopScene`）
- `UnionRequest`：每日势力塔（势力委托）列表场景（`Project.UnionRequest.TopScene`）
- `DisasterTop`：每日灾厄主场景（`Project.Disaster.TopScene`）
- `DisasterResult`：灾厄手打结算场景（`Project.BattleResult.DisasterResult.TopScene`）
- `IdleExploration`：探索队场景（`Project.IdleExploration.TopScene`），内部包含子场景：
  - `IdleExploration/UICanvas/RootUI/UIGroup/Top`（`Project.IdleExploration.Top.SubScene`）：探索主页
  - `IdleExploration/UICanvas/RootUI/UIGroup/EncounterQuest`（`Project.IdleExploration.EncounterQuestList.SubScene`）：遭遇关卡列表页
- `Exploration`（`Project.Ingame.Exploration.ExplorationScene`）：探索/遭遇关卡自动战斗场景
- `ExplorationResult`（`Project.BattleResult.ExplorationResult.TopScene`）：探索/遭遇关卡结算场景（挂载 `OthersBattleResultViewController`）
- 深渊战斗结算在 `logs/ui-dumps_0010.log` 中的场景名为 `ExplorarionNetherResult`，也兼容 `ExplorationNetherResult`。根节点 `ExploreNetherResult` 挂载 `Project.BattleResult.NetherResult.TopScene`。自动寻路等 SL 让出控制权、弹窗和遮罩消失后，点击 `ExploreNetherResult/UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next`（下一步）。

### 3.2 常驻全局导航（`GlobalMenu` / `Header` / `Footer`）
- 根节点路径：`Engine/View/Canvas/Front/GlobalMenu`（挂载 `Project.Outgame.GlobalMenuViewController`）
- 顶栏控制器：`GlobalMenuViewController._headerViewController`（`Project.Outgame.GlobalHeaderViewController`），在 `HeaderDisplayMode = Default` 时激活左上方返回按钮 `GlobalMenuViewController.BackButton`（`_backButton`）。
- 底栏控制器：`Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer`（挂载 `Project.Outgame.GlobalFooterViewController`）
- **注意场景差异**：`GlobalMenu` 根节点在 `Home`、`QuestSelect`、`UnionRequest`、`DisasterTop` 中保持激活，但 `UnionRequest` 的 `GlobalMenuParameter.FooterDisplayMode` 为 `GlobalFooterUtility.DisplayMode.None (0)`，因此 **`GlobalMenu/RootUI/Footer` 会在 `UnionRequest` 场景被主动隐藏**，离开 `UnionRequest` 必须点击顶栏返回键 `GlobalHeaderViewController._backButton`（通过 `SceneHistory.Back()` 返回 `QuestSelect`），不可死等 `Footer`。
- 已确认顶栏/底栏关键入口：
  - **顶栏宝石加号（快速直达免费礼包商店）**：`HeaderRoot/Header/Default/InfomationBar/Gold/Body/Button_AddGold`（对应 `GlobalHeaderViewController._resourceViews` 中 `ResourceType == Gold` 的 `AddButton`）
  - **挂机收益箱**：`Footer/BgL1/Button_RewardsBox`（父节点 `BgL1` 挂有 `Project.IdleExploration.IdleExplorationRewardsServiceView`）
  - **冒险（QuestSelect）**：`Footer/BgS2/Button_QuestSelect`（挂有 `Project.Outgame.GlobalFooterButton`）
  - **回主页 / 其它主模块**：`GlobalFooterViewController` 内部提供 `GetButton(TransitionSceneId)` 及主页、编队、酒馆、冒险、扭蛋、商店、探索等底栏按钮，可直接跨场景跳转，无需层层点击返回键。

### 3.3 全局加载与阻塞遮罩（`Absf.Loading` / `RaycastMask` / `Transition`）
- 场景过渡与射线屏蔽：`Engine/View`（`Project.SystemView`）挂载 `RaycastMask`（`IsShown`）与 `Transition`（`_showingTransitionTypes.Count > 0`）。
- **HTTP API 请求遮罩**：服务器通信（如扫荡提交 `UnionRequestApiDataStore.RequestSkipQuestAsync`）主要使用挂载在 `Engine` 子树下的 **`Absf.Loading`**（`_runningElementInfos.Count > 0` 或 `_loadingDisplay.activeInHierarchy`）。由于代码通过 `ExecuteEvents.Execute` 派发点击会绕过 UGUI 物理遮罩，自动化输入阻塞检测必须同时检查 `Absf.Loading`、`RaycastMask` 与 `Transition`。

---

## 4. `PopupService` 模态弹窗栈与顶层优先原则

### 4.1 弹窗挂载层级与叠层现象
- 服务根节点：`Engine/View/Canvas/Front/PopupService`（挂载 `Project.PopupService`，提供 `HasOpenPopup()` 与 `GetFrontMostPopup()` 方法）。
- 常规弹窗容器：`Engine/View/Canvas/Front/PopupService/NormalRoot`。
- **关键叠层现象**（已在 `ui-dumps_0002.log` 与 `ui-dumps_0003.log` 实测确认）：
  当子弹窗（如扫荡确认窗、扫荡结算奖励窗）叠加弹出时，**底层的父弹窗（如关卡详情窗、扫荡次数确认窗）的 `GameObject.activeInHierarchy` 仍然为 `true`**，仅通过层级顺序与 `TouchArea` 遮罩阻断底层射线。
- **判定铁律**：
  识别当前激活弹窗时，**严禁**发现某个 Popup `activeInHierarchy == true` 就直接当作当前焦点；应优先按真实层叠顺序检查 `PopupService._exitPopup` -> `PopupService._errorPopup` -> `PopupService.GetFrontMostPopup()`（配合校验 `activeInHierarchy`），或逆序选取 `_exitPopupRoot` / `_errorPopupRoot` / `_normalPopupRoot` 下 **Hierarchy 顺序最后（最顶层）且激活的 `Project.PopupBase` 实例**。

### 4.2 已确认通用与业务弹窗速查表

| 预制体实例名 | 核心组件类型（`Project.*`） | 交互/关闭方式 | 备注 |
| :--- | :--- | :--- | :--- |
| `Popup_SimpleRewards(Clone)` | `Project.Outgame.SimpleRewardPopup` | 点击 `Box/Parent/FullScreenCloseButton` **1 次** | 主页小人每日礼物等简单奖励弹窗 |
| `Popup_Rewards(Clone)` | `Project.Outgame.RewardPopup` + `RewardPopupAnimation` | 点击 `Box/Parent/FullScreenButton` **2 次**（第 1 次跳过演出，第 2 次关闭） | 挂机探索奖励领取弹窗 |
| `Popup_ClearRewards(Clone)` | `Project.Outgame.QuestClearRewardNotifyPopup` | 点击 `Box/Parent/FullScreenCloseButton`（直至弹窗消失） | 势力塔扫荡奖励结算弹窗 |
| `Popup_SkipRewards(Clone)` | `Project.Outgame.SkipRewardPopup` + `RewardPopupAnimation` | 点击 `Box/Parent/FullScreenButton` **2 次**（加速演出 + 关闭） | 灾厄扫荡奖励结算弹窗 |
| `Popup_Confirm_NoteButton2(Clone)` | `Project.Common.ConfirmNoteButtonTwoPopup`（继承 `TextNoticePopup` / `PopupBase`） | 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（文本 `"決定"`）；亦可通过 `PopupBase.GetConfirmButton()` / `GetCancelButton()` 获取 | 通用双按钮提示确认框（灾厄手打出击前会出现） |
| `Popup_UnionRequestDetail(Clone)` | `Project.UnionRequest.UnionRequestDetailPopup` | 扫荡入口：`Box/Contents/Popup_ButtonSet2/Button_SkipMode`（`"周回"`） | 势力塔关卡详情窗 |
| `Popup_Comfirm_Skip_UnionRequest(Clone)` | `Project.UnionRequest.UnionRequestSkipConfirmPopup` | 次数拉满：`Box/Contents/SliderValueMaxMin/Button_Max` -> 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（`"決定"`） | 注意原版预制体拼写就是 **`Comfirm`**，务必按组件类型识别 |
| `Popup_QuestDetail_Disaster(Clone)` | `Project.Disaster.DisasterQuestDetailPopup` | 扫荡：`_skipButton`（`Popup_ButtonSet3/Button_Skip`）；手打出击：`Popup_ButtonSet3/Button_Confirm`（`"出撃"`） | 灾厄关卡详情窗 |
| `Popup_QuestDetail_Exploration(Clone)` | `Project.MainStory.ExplorationQuestDetail.ExplorationQuestDetailPopup` | 扫荡：`_skipButton`（`Popup_ButtonSet3/Button_Skip`）；手打出击：`Popup_ButtonSet3/Button_Confirm`（`"出撃"`） | 探索遭遇关卡详情窗（不可扫荡时扫荡键隐藏） |
| `Popup_Confirm_SkipSimple(Clone)` | `Project.Outgame.SimpleSkipConfirmPopup` | 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`（`"スキップ"`） | 灾厄 / 探索遭遇单次扫荡确认窗 |
| （消耗点数确认） | `Project.Outgame.UsePurchasePointPopup` | **高危安全拦截**：禁止确认，仅点取消 | 挑战次数耗尽尝试挑战时弹出（避免误花宝石恢复次数） |
| （装备分解结算/上限确认） | `Project.Equipment.MileageResultPopup` / `MileageLevelUpPopup` / `ConfirmMaxEquipmentPopup` / `ConfirmAutoDisassemblyPopup` | 结果/升级弹窗点关闭（禁点 `_history`）；上限/分解确认弹窗仅点取消 | 装备满仓自动分解时弹出；关闭后可重试 1 次出击/扫荡，若未进战/未结算再次出现则熔断 |
| （探索进场/过期提示） | `ExplorationLvUpPopup` / `ExplorationLvPopup` / `ExplorationAreaClearPopup` / `EncounterEventDetailPopup` / `EncounterBonusQuestPopup` / 探索内 `TextPopup` | 关闭（`ExplorationAreaClearPopup._closeButton` 或通用关闭） | 探索主页自动弹窗、关卡过期或清空提示 |
| `Popup_Confirm_Purchase(Clone)` | `Project.Shop.PaymentShop.PaymentConfirmPopup` | 确认：`Box/Contents/Popup_ButtonSet2/Button_Confirm`；取消：`Button_Cancel` | 商店礼包购买确认窗（点击前必须强校验 `IsFree && Cost == 0`） |
| `Popup_Confirm_Received(Clone)` | `Project.Outgame.ItemReceivedPopup` | 确认：`Box/Contents/Popup_ButtonSet/Button_Confirm`（`"OK"`） | 通用物品领取确认窗（使用 `Popup_ButtonSet` 而非 `ButtonSet2`） |
| `Popup_PresentBox(Clone)` | `Project.PresentBox.PresentBoxPopup` | 一键领取：`PresentBoxPopupView._reciveButton`（原版拼写少一个 `e`）；关闭：`Button_Cancel` | 礼物箱弹窗（含 `Deadline=0`、`NonDeadline=1`、`ReceiveHistory=2` 三页签） |
| （单条提示） | `Project.PresentBox.PresentBoxSingleNotePopup` | 关闭：`PresentBoxSingleNoteView._closeButton` | 礼物箱道具达上限无法领取时弹出 |
| `Popup_LoginBonus(Clone)` | `Project.LoginAnnouncement.LoginBonusPopup` | 跳过：`_skipButton`；下一步/关闭：`_nextFullScreenTouchArea` | 首登签到弹窗（常叠加 `SimpleRewardPopup`） |
| （音量提醒） | `Project.Notice.SoundCautionPopup` | 仅点确认（`PopupBase.GetConfirmButton()`）；**禁止**点击 `_optionButton` 或取消 | 启动/标题阶段音量确认弹窗；由常驻守卫纯 UI 点击处理，不挂 Harmony Hook |
| `Popup_ImageBanner(Clone)` | `Project.Outgame.ImageBannerPopup` | 关闭：`_closeButtonObject`（`Content/Button_Close`）；翻页：`_pagerView._rightButton` | 首页公告/活动横幅（非循环多页可能需先翻页才解锁关闭） |
| `Popup_Confirm_Button2(Clone)` | `Project.ConfirmButtonTwoPopup` | **高危通用弹窗**：仅在文本匹配浏览器公告跳转时点 `Button_Cancel` | 禁止无条件全局自动关闭 |
| `Popup_FullScreen_FriendPt(Clone)` | `Project.Outgame.FriendPointGetPopup` | 点击 `Box/Parent/FullScreenCloseButton` | 首页协助迎击友情点通知 |
| （升级提示） | `Project.Home.Mission.PlayerLvUpPopup` | `PopupBase` 通用关闭/确认按钮 | 任务或日常领取玩家经验升级时触发 |
| （首登其他） | `LoginLimitedDaysBonusRewardsPopup` / `ExpiresSoonLimitedItemPopup` / `SubscriptionUpdatePopup` / `ConvertItemPopup` | `ExpiresSoonLimitedItemPopup` 仅点取消（禁点使用）；其余点关闭 | `Home.TopScene` 进场流可能弹出的首登提示 |
| `Popup_Recommend(Clone)` / `Popup_RecommendSkin(Clone)` / `Popup_RecommendInfo(Clone)` | `Project.Shop.Recommend.NormalRecommendPopup` / `SkinRecommendPopup` / `Project.RecommendInfoPopup.RecommendInfoPopup` | **仅点关闭键**（如 `Anim/ButtonSet/Button_Close` / `PopupBaseButtonGroup._closeButton`）；**严禁回退 Confirm / `Button_Buy`** | 推荐礼包弹窗；控制器 `_isNotify == true` 表示系统自动推送 |
| `Popup_SystemMessage(Clone)` | `Project.ErrorPopup`（由 `Project.ExceptionService` 创建，挂载在 `Engine/View/Canvas/System UI/ErrorPopupRoot`） | 仅可重试路径（`ShowApiClientTimeoutRetryOnlyPopupAsync` 或可重试 `FatalException` 且未命中致命黑名单）绕过 `IsInputBlocked` 点击 `"リトライ"`；维护/跨日/顶号/版本更新/重启（void `RequestErrorPopup`）**强制暂停** | 层级高于 `NormalRoot`；等待重试期间底层 `Absf.Loading` / `RaycastMask` / `Transition` 仍可能激活 |
| （人机验证） | `Project.WafCaptcha.WafCaptchaPopup` | **严禁点击/绕过**，强制安全暂停等待人工完成 | WAF 反爬验证码弹窗 |
| （中断战局/退出/VIP/奖励关卡） | `BattleSessionConfirmPopup` / `ExitPopup` / `VipRankUpPopup` / `EventBonusQuestPopup` | 前两者强制暂停；`VipRankUpPopup` 与 `EventBonusQuestPopup` 安全关闭（后者可先跳过演出） | 跨场景/任务期间常见常规与系统弹窗 |
| （侵蚀度提醒/警告） | `ErosionPointNotificationPopup` / `NetherErosionCautionPopup` | 由 `AbyssNavCoordinator` 仅在 Nether2 场景下按规则处理（其他场景等待手动） | 参见 `040d6cd` Nether2 自动寻路逻辑 |
| `Popup_HintBoxNetherEvent(Clone)` | `Project.Nether.NetherFloorEventHintBox.NetherFloorEventHintBoxPopup` | 优先点击唯一的 `FullScreenCloseButton`，兼容普通 UGUI 按钮和 `AppButton` | `logs/ui-dumps_0010.log` 和 `0012` 的类型与按钮路径相同，事件文本与背后地图射线命中不同。 |
| `Popup_SelectItemSendBase(Clone)` | `Project.Nether.NetherReturnItemSelectionPopup.NetherReturnItemSelectionPopup` | 按列表顺序补齐送回物资，点击 `Anim/Contnet/ItemList/Popup_ButtonSet2/Button_Confirm`（送る）继续 | `logs/ui-dumps_0011.log` 中的 `Contnet` 是游戏原拼写。`Button_Cancel` 表示不送回。 |

跨层送回物资时，`CellView(Clone)` 会复用缩略图名称。按 `ReturnableItemScrollViewController` 的数据索引调用 `OnThumbnailClicked(index)`，每次重读 `SelectedContentIndexList` 并跳过已选项。当已选数量达到 `_maxSelectedCount` 与 `_contentModelList.Count` 的较小值且大于零时，才可点击送回。处理请求期间等待，保留原有继续探索与用票策略。

深渊单键提示仅在 `Nether` 场景的普通顶层弹窗生效。识别 `Project.Outgame.HintBoxPopup`，以及类型名含 `HintBox` 或对象名以 `Popup_HintBox` 开头的 `Project.Nether.*` 弹窗。子树中只能有一个 `Selectable`（含未激活控件），且必须是 `FullScreenCloseButton`。不匹配事件文本或固定父路径。

若直接点击后提示仍在，或直接按钮不可用，已知楼层事件提示及明确允许背景关闭的同类弹窗可尝试 `NormalRoot/TouchArea`。执行前复核顶层实例、输入遮罩和射线首个命中对象。每个连续显示的实例最多操作三次，随后等待手动处理。日志 `[AbyssNav] Hint` 记录按钮组件类型和点击目标。

## 深渊代码目录兼容性（2026-12-29）

代码抓取弹窗报告缺少 `AbyssCodeCatalogIndex` 时，选择器尚未开始给候选评分。该索引由当前进程读取游戏主表后构建，磁盘上的 `abyss-codes-dump.json` 仅供导出分析。本次弹窗的 20011、10013、10008 均见于更新前的导出。

本次更新移除了 `Project.Nether.NetherCodeModel.AbilityEffect`。用已部署的旧 DLL 和更新后的 `Project.dll` 在 .NET 6 下对 `TryResolveCodeAbility` 执行 `RuntimeHelpers.PrepareMethod`，可复现 `MissingMethodException`。方法体内的异常处理尚未执行，外层 `ReadCatalogSnapshot` 捕获后返回不可用快照，旧版预加载直接跳过了索引构建。

新版读取 `NetherCodeModel.CreateModel(id, 1).Effects`，通过 IL2CPP 的 `IReadOnlyCollection<NetherCodeEffectEntryModel>` 获取数量，再按索引读取 `AbilityEffect`。当前目录每条代码仅记录第一个带有效 `Effect` 的能力，未合并多项能力。检查 `LogOutput.log` 中的 `[AbyssNav] Code catalog ready` 可确认索引已构建，`abilities` 表示解析到的能力数。预加载失败时查看 `Warm abyss code catalog cache failed` 后的原因。
