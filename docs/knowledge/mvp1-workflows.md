# MVP1 日常业务链路与状态判据

MVP1 涵盖四个日常模块：**挂机收益**、**主页小人每日礼物**、**每日势力塔**、**每日灾厄**。

---

## 1. 挂机收益领取（Idle Exploration）

### 业务规则
- 在 `GlobalMenu` 可见场景（通常在 `Home` 主页执行）检查右下角挂机收益箱，非空时领取并关闭奖励演出弹窗。

### 关键节点与组件
- **服务视图组件**：`Engine/View/Canvas/Front/GlobalMenu/RootUI/Footer/BgL1` -> `Project.IdleExploration.IdleExplorationRewardsServiceView`
- **按钮路径**：`.../Footer/BgL1/Button_RewardsBox`（`Project.AppButton`）
- **状态判据（二选一或双重校验）**：
  1. 子节点激活态：
     - `Button_RewardsBox/RootUI/Base/Active/Anim/RewardsEmpty`：激活表示当前无挂机收益可领（直接跳过）。
     - `.../Anim/RewardsCharge` 或 `.../Anim/RewardsMax`：激活表示有累积收益或已满，可点击领取。
  2. 组件方法校验：`IdleExplorationRewardsServiceView` 内部维护探索解锁与宝箱状态。

### 交互闭环
1. 确认处于 `Home` 且无顶层弹窗，且 `RewardsCharge` 或 `RewardsMax` 处于 `activeInHierarchy`。
2. 点击 `Button_RewardsBox`。
3. 等待顶层出现 `Project.Outgame.RewardPopup`（`Popup_Rewards(Clone)`）。
4. 循环点击 `Box/Parent/FullScreenButton`（间隔约 `600ms`），第 1 次跳过掉落动画，第 2 次关闭弹窗，直至 `PopupService.HasOpenPopup() == false`。

---

## 2. 主页小人每日礼物（Home Character Daily Gift）

### 业务规则
- 在 `Home` 场景查找头顶带有**日常礼物事件**的小人并触发领奖。
- **严格避让带剧情的小人**：头顶气泡带有 `"EVENT"` 字样的限定剧情/角色事件小人**严禁点击交互**，以免进入长剧情演出或选项分支。

### 关键类与逆向判据
- **总控制器**：`Project.Home.AI.HomeCharacterController`（位于 `Home` 场景中）
  - 持有固定点位角色控制器 `_fixedController`（`Project.Home.AI.FixedCharacterController`）、漫步角色控制器 `_normalRouteController`、固定路线控制器 `_fixedRouteController`、角色父节点 `_characterParent`、相机 `_camera`（`Project.Home.HomeCamera`）以及交互门控字段 `_canTapCharacter` / `_isShow`。
- **单角色视图控制器**：
  - 固定小人：`Project.Home.AI.HomeFixedCharacterViewController`（**所有真实每日送礼与访客日常均挂载在此**）
  - 走动小人：`Project.Home.AI.HomeCharacterViewController`（其 `OpenDailyNormalEventPopup` / `OpenDailyLoveEventPopup` 内部仅调用 `NotImplementPopupUtility.ShowPopup`，属于未实现桩，**严禁调用**）
- **角色数据模型**：`Project.Home.HomeCharacterModel` / `Project.Home.HomeFixedCharacterModel`
  - `bool HasEvent { get; }`（`HomeFixedCharacterModel` 同时检查 `MHomeEventId > 0 || MHomeVisitorDailyGreetingId > 0`）
  - `Project.Master.HomeEventType HomeEventType { get; }`，基于 `GameAssembly.dll` 反汇编确认的真实语义如下：
    ```csharp
    public enum HomeEventType
    {
        None = 0,
        Limited = 1,                // 主页展示/活动角色（MHomeStageCharacters），无头顶气泡；点击打开 CharacterEventPopup（非日常礼物）
        DailyNormal = 2,            // 日常普通送礼（intimacy_level == 0 或访客日常 is_visitor != 0），_normalEventEmoteOriginal —— 唯一安全可领类型！
        DailyLove = 3,              // 日常好感剧情事件（intimacy_level > 0），_loveEventEmoteOriginal（即头顶 "EVENT" 气泡），会先弹 Project.Novel.Popup.NovelPopup（MNovelHomes）再领奖 —— 严禁交互！
        VisitorMissionDelegate = 5  // 访客委托切换入口（_collaboEventEmoteOriginal，打开 VisiterListPopup —— 跳过）
    }
    ```
- **退场幽灵陷阱（`FadeOutAsync` + `RemoveFixedCharacter`）**：
  - 固定小人领奖结束时，`HomeFixedCharacterViewController.OpenDailyEventPopup` 会**在 `await _view.FadeOutAsync()` 之前**就把 `_canOpenEventPopup` 重置为 `true`。
  - `FadeOutAsync` 将 `_emote._isForcing` 置为 `true`、禁用 `_collider`、把 `_characterColor._alpha` 淡出到 `0`，结束时还会重新启用 `_collider`；**既不会 `Destroy(gameObject)` 也不会 `SetActive(false)`**。
  - `FixedCharacterController.RemoveFixedCharacter` 仅将其从 `_fixedCharacterHash` 与 `_model.FixedCharacterModelList` 移除，**不会清空 `Model` 上的 `MHomeEventId` / `MHomeVisitorDailyGreetingId` / `HomeEventType`**。
  - 因此严禁直接全场景 `GetComponentsInChildren<HomeFixedCharacterViewController>`，必须以 `_fixedController._fixedCharacterHash`（游戏自身 `TryGetTapCharacter` 的唯一数据源）为准，并同步校验 `FixedCharacterModelList` 与非淡出/非隐藏状态。

### 交互闭环
1. 在 `Home` 场景定位 `HomeCharacterController`，确认 `_canTapCharacter && _isShow` 且 `_fixedController._fixedCharacterHash.Count > 0`。
2. **活跃存活与安全过滤**：
   - 仅收集同时满足 `activeInHierarchy`、`_canOpenEventPopup`、`_fixedCharacterHash.Contains(fc)`、模型仍在 `FixedCharacterModelList` 中，且视图未隐藏/未淡出（`_view._collider.enabled`、`_view._characterColor` 非强制隐藏且 `_alpha > 0.5f`、`_view._emote` 未 `_isForcing`）的 `HomeFixedCharacterViewController`。
   - 仅筛选 `model.HasEvent && model.HomeEventType == HomeEventType.DailyNormal (2)`（同时通过 `_view._emote._heartEmoteOriginal` 引用比对拦截 `_loveEventEmoteOriginal` 与 `_collaboEventEmoteOriginal`，并保留文本 `"EVENT"` 与贴图 `"limited"`/`"love"` 兜底检测）。
3. 调用 `fc.OpenDailyEventPopup(model)`，等待弹出 `Project.Outgame.SimpleRewardPopup`（`Popup_SimpleRewards(Clone)`）。
4. 点击 `Box/Parent/FullScreenCloseButton` 关闭弹窗，继续检查下一个活跃的 `DailyNormal` 固定小人，直至全部领完。

---

## 3. 每日势力塔（UnionRequest / 势力委托）

### 业务规则
- 每天可能开放 1 个或多个势力塔（如周末或特定轮换日多塔齐开）。
- **各开放势力塔的挑战次数彼此独立、互不共享**，插件需遍历当天**所有已开放且剩余次数 `> 0`** 的势力塔，逐一执行最大次数扫荡。

### 关键节点、组件与防坑点
1. **`QuestSelect` 入口（星期动态子节点陷阱）**：
   - 容器路径：`QuestSelect/UICanvas/RootUI/UIGroup/Scene_QuestTop/ButtonGroup/Button_Reinforcement`（挂载 `Project.SwitchObject`）。
   - 其下子节点按星期命名切换（例如周四为 `04_Thu/Button_04_Thu/Button`），**严禁写死星期名称**，必须遍历 `Button_Reinforcement` 子节点找到当前 `activeInHierarchy` 的 `Project.QuestSelect.Top.QuestSelectButton` / `Project.AppButton`。
   - 注意：`QuestSelect` 入口上的 `Button_Status/Value`（如 `"3/3"`）仅反映聚合或单塔达成数，若有剩余次数则点击进入 `UnionRequest` 场景逐塔核查。
2. **`UnionRequest` 列表页多塔遍历与满层判据**：
   - 容器：`UnionRequest/UICanvas/RootUI/UIGroup/ForceRequestTop`，挂载 `Project.UnionRequest.Top.SubViewController`（等待 `_model != null` 后再读取列表）。
   - 各势力条目：`List_Country_*`（如 `List_Country_Coalition`、`List_Country_Eldorana` 等），均挂载 `Project.UnionRequest.UnionRequestContentView`：
     - `_openRootObject`（子节点 `Open`）：`activeInHierarchy == true` 表示该势力今日开放且已解锁（未开放时 `_lockRootObject` 即 `Lock` 激活）。
     - `_challengeCountText`（或 `Open/ButtonChallenge/RootUI/Parts/Label/Layout/Text`）：格式如 `"3/3"`，解析分子 `> 0` 即表示该势力还有剩余次数。
     - `_challengeButton`（`Open/ButtonChallenge`）：点击打开该势力的详情弹窗。
   - **满层塔 `CanChallenge == false` 陷阱**：当某个势力塔已通关当前开放的最高层（如 STAGE 80）时，`UnionRequestContentModel.HasAvailableStage` 为 `false`，导致 `CanChallenge == false`，但 `HasSkipTargetStage` 为 `true`（`CanSkip == true`）。游戏自身 `UnionRequestContentView.SetModel` 以 **`model.CanChallenge || model.CanSkip`** 启用 `_challengeButton`，因此判断入口可点与扫荡资格时只能以 `CanSkip` 为准，绝不可要求 `CanChallenge == true`。
   - **无底栏返回**：`UnionRequest` 场景会隐藏全局底栏 `Footer`，全部势力塔处理完毕后需点击顶栏 `GlobalHeaderViewController._backButton` 退回 `QuestSelect`，再衔接到后续任务或回主页。
3. **详情窗 -> 扫荡拉满 -> 结算闭环**：
   - 当某塔仍有可打新层时，顶层弹窗为 `Project.UnionRequest.UnionRequestDetailPopup`（`Popup_UnionRequestDetail(Clone)`）：点击 `Box/Contents/Popup_ButtonSet2/Button_SkipMode`（若不可扫荡则跳过该塔并记录日志，不强行手打）。
   - 当某塔已打满最高层（如 STAGE 80，`CanChallenge == false && CanSkip == true`）时，点击 `ButtonChallenge` 会**跳过详情窗直接弹出** `Project.UnionRequest.UnionRequestSkipConfirmPopup`（`Popup_Comfirm_Skip_UnionRequest(Clone)`，注意原版拼写 `Comfirm`）：
     1. 点击 `Box/Contents/SliderValueMaxMin/Button_Max` 将扫荡次数设为上限。
     2. **一次性提交锁**：点击 `Box/Contents/Popup_ButtonSet2/Button_Confirm` 后必须置位提交中等待锁，严禁在等待 API 响应期间重复点击 `Button_Confirm`（否则在服务器扣完次数后再次发包会触发 **`Error Code: 290104` `【勢力依頼】本日の挑戦回数が上限に達した`**）。
   - 顶层弹窗变为 `Project.Outgame.QuestClearRewardNotifyPopup`（`Popup_ClearRewards(Clone)`）：点击 `Box/Parent/FullScreenCloseButton` 关闭奖励窗。
   - 若关闭后底层 `UnionRequestDetailPopup` / `UnionRequestSkipConfirmPopup` 仍打开则关闭它，返回 `ForceRequestTop` 继续检查下一个 `List_Country_*`，直至所有开放势力塔剩余次数归零。

---

## 4. 每日灾厄（Disaster）

### 业务规则
- **每日首打解锁扫荡**：每日进入灾厄时必须先**手打通关 1 次**小灾厄，之后其余小灾厄才会解锁扫荡（`Button_Skip`）。因此当小灾厄不可扫荡时，插件需自动点击出击进入战斗，依靠游戏内置 Auto 完成战斗并在结算页点下一步返回，随后对剩余次数执行扫荡。
- **严禁自动出击大灾厄（Special Boss）**：讨伐小灾厄会积攒灾厄量槽（`_disasterPointGaugeView`），槽满后会召唤出位于独立槽位的**大灾厄**。由于大灾厄依靠 Auto 极易翻车，**插件必须严格跳过大灾厄槽位**。

### 关键节点与双重安全判据
1. **`QuestSelect` 入口**：
   - 固定路径：`QuestSelect/UICanvas/RootUI/UIGroup/Scene_QuestTop/ButtonGroup/Button_Disaster/Button_Koma/Button`。
   - 次数预判：`RootUI/Parts/Button_Status/Value`（例如 `"3/3"`，迎击数为 `0/3` 时可直接跳过整个模块）。
2. **`DisasterTop` 槽位识别与大灾厄避让（双重保险）**：
   - 场景控制器：`Project.Disaster.Top.SubViewController`
     - 数据模型：`_disasterInfoModel`（`DisasterInfoModel`） -> `SlotModels`（`Il2CppReferenceArray<DisasterSlotModel>`）
     - 缩略图数组：`_disasterThumbnails`（`Il2CppReferenceArray<DisasterThumbnail>`）
   - **`DisasterSlotModel` 强类型字段**：
     - `bool IsDisasterSet { get; }`：该槽位当前是否存在灾厄 Boss。
     - `bool IsSpecialBoss { get; }`：**是否为大灾厄（Special Boss）！当 `IsSpecialBoss == true` 时绝对禁止点击！**
   - **UI 层双重校验**：
     - 仅在常规区域 `DisasterTop/UICanvas/RootUI/UIGroup/DisasterTop/ContentsR/DisasterArea/Area{1..3}/Disaster` 内选择 `Anim/Waiting` 激活（`Anim/None` 未激活）且 `DisasterThumbnail._specialLvTextRoot` 未激活的槽位。
     - 即使意外打开了 `DisasterQuestDetailPopup`，若检测到 `_disasterSpBossBadgeToggle` 处于激活/开启大灾厄状态，也立即取消关闭，绝不出击。
3. **详情弹窗分流（`Project.Disaster.DisasterQuestDetailPopup`）**：
   - **优先分支 A —— 扫荡（当 `_skipButton` 激活且可交互时）**：
     1. 点击 `_skipButton`（`Box/Contents/Popup_ButtonSet3/Button_Skip`）。
     2. 等待顶层弹出 `Project.Outgame.SimpleSkipConfirmPopup`（`Popup_Confirm_SkipSimple(Clone)`），点击 `Box/Contents/Popup_ButtonSet2/Button_Confirm`。
     3. 等待顶层弹出 `Project.Outgame.SkipRewardPopup`（`Popup_SkipRewards(Clone)`），点击 `Box/Parent/FullScreenButton` 两次（跳过动画 + 关闭弹窗）回到 `DisasterTop`。
   - **降级分支 B —— 手打出击（今日尚未首通，`_skipButton` 不可用时）**：
     1. 点击 `Box/Contents/Popup_ButtonSet3/Button_Confirm`（`"出撃"`，或 `popup.GetConfirmButton()`）。
     2. 若弹出二次确认框 `Project.Common.ConfirmNoteButtonTwoPopup`（`Popup_Confirm_NoteButton2(Clone)`），点击 `Box/Contents/Popup_ButtonSet2/Button_Confirm`（文本 `"決定"`）。
     3. 进入战斗场景后静默等待（不乱点战斗 UI，交由游戏内 Auto 执行，设置合理战斗超时阈值如 5 分钟）。
     4. 检测到进入 `DisasterResult` 场景后，等待并点击 `DisasterResult/UICanvas/UIRoot/UIGroup/RightContents/ButtonSet/Layout/Button_Next`（`"次へ"`）返回 `DisasterTop`。
4. **循环终止条件**：
   - 每日剩余迎击次数归零，或当前 `Area1..Area3` 常规小灾厄已全部清空（即使独立槽位仍有大灾厄也立即结束任务，通过 `GlobalMenu` 返回 `Home`）。
