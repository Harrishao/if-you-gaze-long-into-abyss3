# 深渊 Boss 结算超时卡死排查与修复

## 现象与实机对照

2026-12-28 排查第一深渊 100/110 层 Boss 结算卡死时，发现 `api/nether/clear-battle` 在 13 ms 内报告 `ConnectionError`（HTTP 0、`uwr.error=`、`idleAbort=False`，被游戏归入 `ClientTimeoutError` / `-101`）后，界面永久停留在 `ExplorarionNetherResult`，转场 ID `3`（`_largeParticleTransition`）不结束，错误弹窗不再存在。

- `#240` 与 `#256` 排除了“必须连续 SL 当前 Boss”“必须导航持续运行”“必须稀有度 3”“必须安装额外诊断 Hook”等假设。
- 对照诊断 `#257`（原弹窗 Hook `9/9`）与 `#258`（仅停用两个异步弹窗 Hook，`7/7`），均为第一深渊 110 层 Boss 新进程首战 `KEEP`、自动 SL 开启、返图 0 次、导航暂停、管理器超时上限 30 秒，且首次 `clear-battle` 均在 13 ms 后报告同样的 `ConnectionError`：

| 证据 | `#257` 原弹窗 Hook `9/9` | `#258` 对照版 `7/7` |
| --- | --- | --- |
| 错误窗打开 | 01:56:33.894 | 02:03:51.842 |
| 首次守卫观察 | `.902`，`closing=True`，`action=None` | `.849`，`closing=False`，`action=ClickErrorPopupRetry` |
| `CloseFrontMostPopup` | `.896`（守卫检查前） | `.859`（重试派发后） |
| 游戏重新发起结算 | 未见 | 02:03:52.123 |
| 最终结果 | 转场 3 永久挂起 | 02:03:54.011 返回 HTTP 200（1888 ms），转场清零并正常返回地图 |

## 根因证实：`Il2CppInterop.HarmonySupport 1.5.3` Windows x64 值类型参数缺陷

反编译游戏目录中的 `BepInEx\core\Il2CppInterop.HarmonySupport.dll`（1.5.3）确认：

- `Il2CppDetourMethodPatcher.GenerateNativeToManagedTrampoline` 会**无条件**转换原方法的**全部参数**，与 Harmony Prefix 是否声明参数无关。
- `TrampolineHelpers.NativeType` 在 64 位进程下把 `Il2CppSystem.ValueType` 参数映射为 `IntPtr`，但 `EmitConvertArgumentToManaged` 对非 `Nullable<T>` 值类型发射的是 `Environment.Is64BitProcess ? OpCodes.Ldarg : OpCodes.Ldarga_S`，随后传给 `IL2CPP.il2cpp_value_box(klass, data)`。
- `Il2CppSystem.Threading.CancellationToken` 只有单个 `_source` 指针字段（8 字节），在 Microsoft x64 ABI 下**按值**传递而非按指针传递，因此 `Ldarg` 会把 `_source` 直接当作 `void* data` 交给 `il2cpp_value_box` 解引用，破坏传回原方法的 `CancellationToken`。
- `Project.ErrorParam` 有 9 个字段（大于 8 字节），Microsoft x64 ABI 按引用传递栈地址指针，因此 `ExceptionService.Project_IExceptionService_RequestErrorPopup(ErrorParam)` 不受该缺陷影响。
- 原先注释中“无参前缀 / 省略 `CancellationToken` 参数即可避免 marshal 值类型”的假设不成立。

> **Harmony Hook 铁律**：在 `Il2CppInterop.HarmonySupport 1.5.3`（Windows x64）环境下，严禁对含 1/2/4/8 字节非 `Nullable<T>` `Il2CppSystem.ValueType` 参数（特别是 `CancellationToken`）的 IL2CPP 方法安装 Harmony Patch。

## 全仓 Hook 审计与主分支修复

审计了全部 5 个 Harmony 实例（`AbyssNavHooks`、`BattleLootCaptureHooks`、`AppraisalHooks`、`PopupExceptionHooks`、`AbyssDefeatProtectionHooks`），共定位并移除全部 5 个带 `CancellationToken` 参数的 Hook：

1. `PopupExceptionHooks.cs`：
   - 移除 `ExceptionService.ShowApiClientTimeoutRetryOnlyPopupAsync`
   - 移除 `ExceptionService.Project_IExceptionService_RequestErrorPopupAsync`
   - 移除 `AppSceneManager.OnSceneFatalExceptionAsync`
   - **替代增强**：新增 `ApiManager.Result(HttpResult)` 前缀（`HttpResult` 为 `Il2CppSystem.Object` 引用类型），通过纯 C# `ErrorPopupOriginTracker` 跟踪来源：
     - `ClientTimeoutError` 且非致命错误码时标记 `ClientTimeoutRetryOnly`（`code == 0` 时补为 `EngineErrorCode.Api_ClientTimeout = -101`），TTL 为 5 秒，避免汉化插件改写重试按钮文案后误暂停。
     - 后续成功响应或非超时非致命错误会清理来自 API 的陈旧标记；致命错误码（如维护/登录失效/异地登录等）直接标记 `FatalExceptionNoRetry`。
     - 保留 `ExceptionService.Project_IExceptionService_RequestErrorPopup(ErrorParam)` 标记 `VoidRebootRequest`（TTL 15 秒），且不会被后续成功响应或 2 秒内的 `ClientTimeoutError` 覆盖。
     - `ExceptionPopupClassifier.IsErrorConfirmSafeToRetry` 仍优先检查 `VoidRebootRequest`、`FatalNonRetryable`、致命按钮文案与致命关键词。
2. `AbyssDefeatProtectionHooks.cs`：
   - 移除可选防线 `ResultDefeatState.SequenceAsync` 与 `ResultBehaviourBase.TransitionAsync`（均含 `CancellationToken`）。
   - 保留 3 个无 `CancellationToken` 参数的主防线：`ResultDefeatState.OnStateBeginInternal`、`ExplorationAreaManager.ResultDefeat`、`ExplorationAreaManager.ResultTimeOver`。

其余 Hook 参数均为引用类型（含 `ExplorationService.NetherParam`）、`int`/`long` 或枚举，未发现其他受影响方法。

## 未追查的独立问题

- `#257` 与 `#258` 首包 `api/nether/clear-battle` 均在 13 ms 报 `ConnectionError`（HTTP 0、`uwr.error=`、无 `Curl error`、`idleAbort=False`）。当前已确认可通过正常重试恢复，暂未继续追查其底层网络/代理原因（后续如需排查可从本机代理 `127.0.0.1:7890` 连接复用与 `CLOSE_WAIT` 切入）。
