# 装备再鉴定（洗词条）接口与交互

本次目标是识别当前一件装备的一个槽，读出候选库、当前效果和本次抽取结果。**抽取和最终确定是两次操作**。再次抽取会覆盖结果，镜片用完会转入消费点数的流程。插件应在准备点再鉴定前就检查预算，且只能在专用镜片弹窗授权一次抽取。

## 证据范围

- 现场记录为 `logs/ui-dumps_0009.log` 的 8 次悬停，全部在 `Party`。它记录了弹窗、层级和按钮状态，未记录点击事件、装备实例 ID、实际扣费和最终确认后的状态。
- 静态核对本机 `BepInEx/interop/Project.dll` 的 ILSpy 输出和元数据，按方法 token 对照 `GameAssembly.dll` 的 IL2CPP 实现及异步状态机。下文的原生调用关系来自这一版本，未取得原始 C# 工程。控制器内原本私有的方法在互操作层也可能公开。
- 主数据为本机 `LocalLow/EXNOA LLC_/ドットアビスX/DownloadCache` 中的 MessagePack 快照。三个文件的 SHA-256 前缀依次为 `b188a0f9f2af`、`9871e9ef588f`、`35e11204573c`。数据和代码均可能随版本更新。下文的读取示例已在插件引用环境编译，未实机运行或消费道具。

## 1. 确定页面和装备实例

用 `Engine/View/Canvas/Front/PopupService` 的 `Project.PopupService.HasOpenPopup()`、`GetFrontMostPopup()`、`TryCast<T>()` 确定顶层。只处理已激活且 `!IsClosing` 的目标弹窗。悬停记录中下层弹窗和列表仍有射线命中，不能用场景名或全局查找同名按钮来判断当前操作对象。

| 入口 | 读取装备的最佳位置 | 槽位按钮所在视图 |
| --- | --- | --- |
| 编队换装，日志 1–78 | `Project.Party.EquipmentSelect.EquipmentSelectConfirmPopup.UpdateView(EquipmentDetailModel equipping, EquipmentDetailModel select)` 的两个参数各有 `.EquipmentModel`。控制器 `EquipmentSelectConfirmPopupController` 的 `_equipping` 和 `_select` 也直接是模型 | 弹窗自身的 `_equipping` 和 `_select` 是 **View**，走所选一侧的 `_detailView._enchantViews[i]` |
| 独立详情弹窗，静态 | `Project.Outgame.EquipmentDetail.EquipmentDetailPopup.Setup(EquipmentModel model, CancellationToken ct)`，或 `Project.Outgame.EquipmentDetailPopupController._model` | `popup._enchantViews[i]` |
| 装备列表详情，静态 | `Project.Equipment.List.SubViewController._equipmentModel`，要求 `ListMode == EquipmentListMode.Default`、`_selectTId == model.TId`、详情已显示且没有其他弹窗遮挡 | `_equipmentDetailView._enchantViews[i]` |

日志 27–32、43–54、58–63 显示两栏同名、攻击力都为 994，各有三个同路径按钮，且两栏的第三个都可点。鼠标实际指向 **Select**。最外层的确定是更换装备。不要按名称、数值、路径或 `_isSameEquip` 选目标。每个 `List_Enchant_S` 都有 `EquipmentDetailEnchantView`，按数组索引找按钮，路径中的 `Default ` 还带尾空格。

推荐在对应的 `UpdateView` / `Setup` 做只读 Postfix，把视图实例 ID、左右侧、`ContentType + TId`、主数据 ID 关联起来。也可观察公共的 `Project.Outgame.EquipmentDetail.EquipmentDetailView.UpdateView`。控制器派生自 `SimplePopupControllerBase<T>`，不挂在弹窗 GameObject 上。若插件错过绑定，等下一次绑定再启用。关闭、切页、重绑定时使旧关联失效。用 `UpdateEnchant` 和用户数据刷新已洗槽，避免长期引用旧模型。

`Project.Common.EquipmentModel` 还提供 `ContentId / Name / Rank / Rarity / EquipmentType / ParamType / ParamValue / IsLock / NeedAppraisal / AppraisalCount / EnchantGroupIds`。通过 `Absf.Engine.Get<Project.User.UserData>().EquipmentDataStore.GetEquipmentData(contentType, tId)` 交叉核对 `TableId` 和 `MasterId`。两把相同主数据的武器仍须用各自的 `TId` 区分。

## 2. 哪个槽能洗

1. 以零基 `i` 访问 `model.EnchantGroupIds[i]`，先检查长度。原生 `GetEnchantData(i, ct)` 用这个组号查询当前效果列表。保留同槽全部 `IEquipmentEnchantmentData`，用 `AbilityOrder` 排序。多个效果可能属于同一词条。
2. 游戏有现成的静态判据 `Project.Equipment.EquipmentAppraisalPopupController.ShouldStartReappraisalFromEquipmentDetail(model, i, ct)`。本版对空列表返回 false，否则读取 `EnchantViewModel.Create(rows, ct).isReappraisalByEntity`。该方法会创建展示模型，适合在绑定或数据更新时读一次。原生 `OpenFromEquipmentDetailAsync` 还允许显式的 `fromSceneReappraisalButton` 进入再鉴定分支，不能靠调用打开方法做探测。
3. `WeaponEnchantmentData.IsAppraisalEnchant` 取决于槽主表的 `is_appraisal == 1`，`IsReappraisalByEntity` 取决于实例下发的 `is_appraised == 1`。前者表示槽属性，后者用于判断已有词条能否重洗。结果池里的 `AppraisalResultPoolData.IsReappraisalByEntity` 则转读 `IsReappraisalByMasterGroup`。不要把 `NeedAppraisal`、锁定状态、装备稀有度或技能数量当成重洗开关。
4. `Project.Equipment.EquipmentDetailEnchantView.SetEnchant` 根据 `isReappraisalByEntity` 显示 `_reappraisalButton`（`ButtonReEnchant`）。`_appraisalButton`（`ButtonEnchant`）是初次鉴定。建议首版只接受主表、实例、实际按钮三者一致的已鉴定槽。多槽同时可洗或关联不明时停止。

## 3. 读取完整词条库

- 无需展开列表。原生 `EnchantListPopupController.OpenPopupAsync` 校验索引后，直接调用 `Project.Outgame.EquipmentDetail.EnchantViewModel.CreateLotteryListModels(model.EnchantGroupIds[i], ct)`。每行有 `name / description / quality`。可按词条号调用 `GetLotteryQualities(enchantmentNo)` 和 `CreateLotteryRangeModel(enchantmentNo, quality, ct)`。
- 已打开列表时可读 `Project.Equipment.EnchantListPopup._listView._models`。日志 258–385 的 `EnhancedScroller` 有回收单元，屏幕上的几行无法代表完整词条库。候选池的范围描述也不能用于判断当前实际数值。
- 要为规则提供稳定 ID，可用 `Engine.Get<Project.Master.MasterDataStore>().GetCache<T>()` 读取 `Project.Master.NoaMessagePack` 下的表。先由主数据取得 ID，再生成指定 ID、品质的展示模型，避免依赖 UI 排序和翻译。

| 表 | 关联与用途 |
| --- | --- |
| `MWeaponEnchantmentGroups` / `MArmorEnchantmentGroups` / `MAccessoryEnchantmentGroups` | 对应的 `m_weapon_id / m_armor_id / m_accessory_id` 匹配装备 MasterId。区分行 `id`、槽序 `order`、组号 `enchantment_group_no` 和 `is_appraisal` |
| `MEnchantmentGroups` | 按组号取 `enchantment_no`、`weight`、`can_duplication`。客户端权重无法单独证明服务器实际概率或去重规则 |
| `MEnchantmentDetails` / `MEnchantments` | 通过 `enchantment_no` 分别取名称与模板、各 `enchantment_ability_no` 及 `display_order`。不要把 `MEnchantmentId` 当作词条号 |
| `MEnchantmentAbilities` | 按 `enchantment_ability_no` 取 `m_ability_effect_id / level / quality / weight`。本次缓存 1239 行中，能力号、效果 ID、等级的组合唯一 |

### 日志中的 Rank 5 深蚀步枪

本机两个 `深蝕のライフル` 主数据 ID `15050540`、`15050541` 的三组都是 `505041 / 505042 / 505043`。前者三个槽均为 0，后者第三槽的 `is_appraisal = 1`，对应行 ID `1100354`。日志与后者相符，无法由文本确定实例。当前缓存 186 个带鉴定槽的武器主数据各有一个鉴定槽，全部在第三槽，涉及 73 个组。防具、饰品未发现标记行。不要据此硬编码武器类型和索引 2。

组 `505043` 的八个候选均有品质 1、2、3。下表用简述区分同名效果。

| 词条号 | 效果 | 组内权重 |
| --- | --- | ---: |
| 101 | HP 提升 | 24 |
| 111 | 常驻攻击提升 | 24 |
| 121 | 防御提升 | 24 |
| 131 | 常驻暴击率提升 | 24 |
| 141 | 常驻连击率提升 | 24 |
| 161 | 暴击后 15 秒攻击提升 | 10 |
| 171 | 击败敌人后 15 秒暴击率提升 | 10 |
| 181 | 每攻击 10 次后 15 秒连击率提升 | 10 |

日志 295–300 的暴击后攻击提升对应 161，三个品质显示 5～12%、13～18%、19～20%。日志 419–420 为防御提升 12%，对应候选 121。**等级不等于百分比**，例如 121 的品质 2 在表中是效果 10006 的等级 1、2、3。数值规则可研究 `EnchantViewModel.Replacer.CollectValues`（输入按效果顺序排列的 `AbilityKey(mAbilityEffectId, level)` 和描述模板，返回三元组列表）。其内部取值路径包括 `AbilityAssetDataStore.GetAbilityEffectAsset`。三元组各位置、单位、多效果顺序需用实际结果校准。首版可先用词条号和最低品质判定。

## 4. 弹窗与交互顺序

| 阶段 | 入口、读数和动作 |
| --- | --- |
| 选定槽，日志 1–78 | 只点目标侧、目标索引的 `_reappraisalButton`。原生再鉴定入口会进入 `OpenReappraisalSubFlowAsync` |
| 余额分支，原生 | `UserData.ItemDataStore.GetByMasterId(110001L).Amount` 对应装备鉴定镜片，`ItemType.AppraisalTicket = 110`。读 `EquipmentDefine.AppraisalTicketCost`。本版数量大于 0 走镜片分支，否则创建 `Project.Outgame.UsePurchasePointPopup`，另有购买不足分支。遇到点数、购买或无法识别的弹窗立即停手 |
| 镜片确认，日志 80–256 | `Project.Equipment.EquipmentReAppraisalConfirmPopup`，预制体 `Popup_Confirm_ReEnchant_Ticket`。核对 `_beforeValueText / _afterValueText` 与实时库存、成本、预算一致，去掉富文本再解析数字。样本预览 485 → 484。可用 `GetCancelButton()` 退出，`GetConfirmButton()` 授权抽取。弹窗本身没有装备 ID，必须保留此前的目标关联 |
| 查看候选，可选，日志 258–385 | 镜片和结果弹窗均有 `_enchantListButton`。顶层变为 `EnchantListPopup` 后通过它的 `Box/Popup_Close` 返回，重新核对原弹窗 |
| 等待结果，日志 387–502 | `Project.Equipment.EquipmentAppraisalPopup`，预制体 `Popup_EquipmentAppraisal`。等待实际结果和动画结束。`SetLotteryEnchantViewAsync` 可能先展示旧词条再播放新效果，不能按第一帧判断 |
| 继续抽取，日志 579–650 | 结果页 `_reAppraisalButton`（`Button_ReAppraisal`）再次进入余额分支，可能在原结果弹窗上叠加镜片确认。预算用完时保留结果供用户处理 |
| 接受结果，日志 504–577 仅悬停 | 已抽取状态下 `GetConfirmButton()`（`Button_Confirm`）进入 `OpenAppraisalConfirmPopupAsync`，原生路径创建 `Project.Common.ConfirmNoteButtonTwoPopup`。取消事件在已抽取时也可进入确认流程，不能假定关闭可撤回。该通用二次确认框没有现场样本，首次接入应停在这里由用户确认 |
| 最终写入，原生 | 二次确认回调进入 `ExecuteAppraisalAsync`。完成后重新读取同一装备的已生效词条，对比待确认结果，并检查结果池是否已清除。最下层换装弹窗的确定不属于此流程 |

### 区分已生效、待确认和候选数据

- 已生效数据用最新模型的 `GetEnchantData(i, ct)`，或 `EquipmentDataStore.GetEnchantmentMap(contentType, tId)`。候选库按上一节的组号查。
- 待确认数据用 `EquipmentDataStore.GetLotteryEnchantmentData()`，返回可索引的 `List<AppraisalResultPoolData>`。按 `ContentType + TEquipmentId + GetEnchantmentIndex() + EnchantmentGroupNo` 核对，并核实 `MEquipmentEnchantmentGroupId` 对应目标槽行。原生槽索引按主表 `order - 1` 计算。带 `(contentType, tId)` 的重载返回 `IEnumerable<IEquipmentEnchantmentData>`，缺少直接读取 `QualityType` 和槽索引的便利。
- `StartLotteryAppraisalAsync` 调用 `EquipmentAppraisalService.EquipmentAppraisalLotteryAsync`，`ExecuteAppraisalAsync` 读取待确认数据后调用 `EquipmentAppraisalExecuteAsync`。服务在 `Project.Scripts.Outgame.Scenes.Equipment.Service`。两种请求实体都只见 `content_type` 和 `t_equipment_id`，没有指定槽的请求字段。让游戏处理流程，不自行派发请求。
- 开始时若已存在待确认数据，先让用户处理。列表控制器也有 `GetAppraisalInterruptionData()`。同样的词条可能连续出现。新一轮应以本轮回调、票数变化和匹配结果共同判定。超时或通信异常先停止并重新读状态，禁止盲目重发扣费操作。

## 5. 只读调用示例

下面的代码只用于验证接口，不负责选择目标、校验动作或发送点击。每次进入详情或数据变化时按需执行。使用游戏的 IL2CPP 取消令牌，避免逐帧创建模型。

```csharp
using Absf;
using Project;
using Project.Common;
using Project.Equipment;
using Project.Outgame.EquipmentDetail;
using Project.User;
using Token = Il2CppSystem.Threading.CancellationToken;

internal static class AppraisalInspection
{
    // 仅在主线程、详情稳定、model 与当前视图已核对后调用。
    internal static void Inspect(EquipmentModel model, int index, Token ct, System.Action<string> log)
    {
        var user = Engine.Get<UserData>();
        var store = user?.EquipmentDataStore;
        var ids = model.EnchantGroupIds;
        if (store == null || model.TId <= 0 || ids == null || index < 0 || index >= ids.Length)
            return;
        var data = store.GetEquipmentData(model.ContentType, model.TId);
        if (data == null || data.TableId != model.TId || data.MasterId != model.ContentId)
            return;
        long group = ids[index];
        var ticket = user?.ItemDataStore?.GetByMasterId(110001L);
        log($"{model.ContentType}/{model.TId} master={data.MasterId} slot={index} group={group}");
        log($"lenses={ticket?.Amount} cost={EquipmentDefine.AppraisalTicketCost}");
        var current = model.GetEnchantData(index, ct);
        if (current != null && current.Count > 0)
        {
            var vm = EnchantViewModel.Create(current, ct);
            log($"current={vm?.description} re={vm?.isReappraisalByEntity}");
        }
        var choices = EnchantViewModel.CreateLotteryListModels(group, ct);
        for (int i = 0; choices != null && i < choices.Count; i++)
        {
            var row = choices[i];
            if (row != null) log($"Q{row.quality} {row.name} {row.description}");
        }
    }

    // 独立读取本次待确认数据。仅输出匹配的行，不据此自动确认。
    internal static void InspectPending(EquipmentModel model, int index, System.Action<string> log)
    {
        var pool = Engine.Get<UserData>()?.EquipmentDataStore?.GetLotteryEnchantmentData();
        var ids = model.EnchantGroupIds;
        if (ids == null || index < 0 || index >= ids.Length) return;
        for (int i = 0; pool != null && i < pool.Count; i++)
        {
            var row = pool[i];
            if (row == null || row.ContentType != model.ContentType || row.TEquipmentId != model.TId ||
                row.EnchantmentGroupNo != ids[index] || row.GetEnchantmentIndex() != index) continue;
            log($"pending={row.EnchantmentNo} Q{row.QualityType} order={row.AbilityOrder} " +
                $"ability={row.EnchantmentAbilityNo} effect={row.MAbilityEffectId} level={row.AbilityEffectLevel}");
        }
    }
}
```

## 6. 接入和实机验收

- 复用 [GameStateObserver](../../src/Automation/Unity/GameStateObserver.cs) 的遮罩、过渡、`IsButtonClickable` 检查，加上 `IsInteractable()` 和目标归属复查，再交给 [GameActionExecutor.TryClickAppButton](../../src/Automation/Unity/GameActionExecutor.cs)。日志中未激活按钮也会报告 `interactable=True`。一次状态转换只发送一次点击。
- 现有观察器把 `ConfirmNoteButtonTwoPopup` 归为通用 `ConfirmNoteButton2`。不要全局放行。建议记录 `OpenAppraisalConfirmPopupAsync` 对应的控制器、目标和新弹窗实例，确保在本次会话且数据未变。与日常任务、导航、自动关窗互斥。
- 无消耗验收先比较左右两件不同实例、普通不可洗装备、未鉴定装备、已鉴定装备。交叉核对槽按钮、判据、候选行数和票数。打开候选列表后返回再取消，确保目标和余额不变。
- 仍缺实机证据的环节包括第二轮镜片确认、最终二次确认、返回后词条刷新、无票分支和中断恢复。后续在用户正常手动洗练时用主键盘 `2` 采样，配合只读模型日志验证。未明确目标、次数上限、保留镜片数和最终确认策略前，不自动消耗或写入。

## 7. 首轮扣费后停在“等待本次鉴定结果”（2026-12-29）

本次日志有三组 `洗练.Open`、`洗练.Draw`，没有 `洗练.Retry`。在用户停止后只读检查最后一次会话，抽取前余额 412，最后稳定帧余额 411，游戏有待确认结果，历史为空。镜片弹窗和结果弹窗的控制器相同，结果弹窗实例 ID 已登记，但 `AppraisalHooks.Display` 和 `Epoch` 都是 0。

后续对照 `BepInEx/interop/Project.dll` 与 `GameAssembly.dll` 反汇编确认了真实根因：`EquipmentAppraisalPopup.AppraisedView(bool)` 是非虚小方法，在 `Project.dll` 中标记为 `[CallerCount(0)]`，全量扫描可执行段没有任何 `CALL`/`JMP` 指向它（`VA 0x1843A9020`）；其四条调用已按相同偏移和顺序被编译器内联进 `EquipmentAppraisalPopupController.<SetLotteryEnchantViewAsync>d__12.MoveNext`（`0x1843B82C5`–`0x1843B8330`）。IL2CPP 仍为反射保留了独立方法体，因此 Harmony 绑定不会报错，但运行时永远不会被调用。

改为在 `UserData.Apply(RecordEntity)`（`[CallerCount(3)]`，不易被内联）后读取 `t_appraisal_result_pools.up`，非空时仅通过 `Interlocked.Increment` 递增 `Epoch`；装备、槽位、组号、词条和品质合法性统一由 `EquipmentReader.Pending` 负责，移除了此前 `3e58e3c` 中对同源 8 个字段的重复提取和 `WashEffect`/`WashReceipt` 指纹比对。每次点击镜片确认前记下 `Epoch`，确认扣费后要求 `Epoch` 递增且仍通过顶层结果弹窗归属、可交互状态和稳定时间检查。连续相同结果也须分别收到更新。命中后由玩家手动确认。

用户已实机确认 `UserData.Apply` 方案生效（本次为移除冗余指纹校验后的简化版本）。后续回归时可观察 `洗练.Draw` 后历史是否增加，未命中且预算充足时是否出现 `洗练.Retry`。若超时，查看 `[洗练]` 日志中的原因、当前界面、镜片余额、`epoch` 和已记录次数。
