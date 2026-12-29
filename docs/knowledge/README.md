# DotAbyss X（像素深渊）逆向知识库

本目录归档从 `BepInEx\interop\*.dll` 静态反编译与游戏内 `UiHoverDumper` 动态采集中确认的游戏机制、组件结构与自动化防坑准则，作为后续状态机与业务模块开发的基准参考。

## 目录索引

- [全局 UI 体系、跨场景导航与弹窗机制](./ui-and-navigation.md)
  - 双层拾取体系（UGUI `GraphicRaycaster` vs 世界空间 `Camera` + `Physics` / `Physics2D`）
  - `Project.AppButton` 交互特征与点击节流
  - `GlobalMenu` 常驻导航与 `PopupService` 模态弹窗栈
- [装备再鉴定（洗词条）接口与交互](./equipment-reappraisal.md)
  - 编队换装、装备详情与列表的实例定位，槽位判定和完整候选库
  - 镜片消耗、待确认结果、二次确认及付费分支
- [MVP1 日常业务链路与状态判据](./mvp1-workflows.md)
  - 挂机收益领取（`IdleExploration`）
  - 主页小人每日礼物（`HomeCharacterController` 与剧情小人避让）
  - 每日势力塔全扫荡（`UnionRequest` 动态星期入口与独立次数）
  - 每日灾厄清剿（`Disaster` 首打解锁扫荡与大灾厄 `IsSpecialBoss` 避让）
- [MVP2 扩展业务链路与安全规范](./mvp2-workflows.md)
  - 每日免费钻（`PaymentShop` 三重 `IsFree && Cost == 0` 校验防误氪金）
  - 常规任务板领奖（`Home.Mission` 子场景识别、二波任务与升级弹窗兜底）
  - 礼物箱双页签领奖（`PresentBox` 有期限/无期限全清与上限防死循环）
  - 独立常驻首登自动关弹窗（`PopupAutoDismissController` 白名单与安全红线）
- [探索遭遇关卡业务链路与规范](./encounter-quest-workflow.md)
  - `IdleExploration` 双子场景与 `EnhancedScroller` 虚拟化列表读取/定位
  - 奖励资源强类型识别（`ItemType.ExplorationInstantClaimCharacterExp = 62`）与选关优先级
  - 扫荡与不可扫荡回退手打兜底、战败熔断及 `UsePurchasePointPopup` 禁氪防线
- [掉落捕获、统计与深渊双模式接口](./loot-capture-and-stats.md)
  - `BattleQuestType`（含 `Nether1=110` / `Nether2=111`）与两套 `StageDetailData.Initialize` 挂钩点
  - `NetherItemInfoProvider` 强类型元数据查询与稳定聚合 Key 口径
  - `NetherDataStore.GetNetherData(NetherType)` 与新版 `NetherUtility` 签名变更
- [深渊 Boss 结算超时卡死排查与修复](./boss-settlement-timeout.md)
  - `#257` / `#258` 对照实证与 `Il2CppInterop.HarmonySupport 1.5.3` Windows x64 值类型参数缺陷
  - 全仓 `CancellationToken` Hook 审计移除与 `ApiManager.Result(HttpResult)` 来源跟踪替代方案
- [活动系统架构、模板评估与 `StoryEvent` 自动开荒链路](./event-system-and-automation.md)
  - 全局活动发现接口（`MEvents` / `SpecialQuestModel` / `EventCommon`）与 4 阶段生命周期判定
  - 11 套 `EventType` 模板全览、底层复用结构与自动开荒优先级评估
  - `StoryEvent` 与 `Novel*` 实机全链路（含 `ButtonParty` 扫荡键陷阱、残余组件与低体力安全防线）

---

## 全局环境与本地化特殊说明

### 1. 汉化插件导致的中日文混杂现象
本地客户端安装了汉化插件 `C:\Users\Harrishao\Apps\dotabyss_x_cl\BepInEx\plugins\AbyssMod`（翻译源：`https://raw.giteeusercontent.com/inv1ncible/quiet-rapture/raw/master/Backroom`）。
受限于翻译词条覆盖率与异步文本刷新时机，运行时 UI 会同时出现已汉化文本（如 `"冒险"`、`"达成数"`、`"迎击数"`）与日文原文（如 `"挑戦"`、`"周回"`、`"決定"`、`"出撃"`、`"スキップ"`、`"次へ"`）。

> **自动化定位铁律**：
> 1. **严禁**将 `TMP_Text.text` 的中文或日文显示字符串作为按钮查找或页面判定的唯一依据（仅允许解析纯数字状态，例如 `"3/3"` 次数文本，或明确的非翻译英文标识如气泡 `"EVENT"` 辅助校验）。
> 2. **优先**使用 IL2CPP 强类型组件及公开字段（如 `DisasterQuestDetailPopup._skipButton`、`HomeCharacterModel.HomeEventType`、`DisasterSlotModel.IsSpecialBoss`），其次使用稳定的节点层级结构名（如 `Button_Skip`、`Button_Confirm`、`FullScreenCloseButton`）。
