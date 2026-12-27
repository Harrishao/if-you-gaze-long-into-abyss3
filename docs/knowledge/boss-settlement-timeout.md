# 深渊 Boss 结算超时排查

## 现场与判断

基线为 `cf47fc0`。110 层首战 #240 命中 KEEP。该进程的三次返图都在 104 层，且 104、106、107 层随后结算成功。因此当前 Boss 的重复返图并非必要条件。自动 SL 关闭后 100 层通过是重要对照，但两次运行的掉落和进程状态也不同。

- 01:12:29 游戏把 `api/nether/clear-battle` 的 ConnectionError 归入 -101。进战到报错约 53 秒，其中包含战斗时间，不能当作请求时长。
- 同秒记录到仅重试弹窗及其正文。后续抽样时弹窗已关闭且失去原生链接，PopupService 不再持有它。没有插件重试点击记录。没有当时的关闭调用栈，无法判定关闭方。
- 结算场景下 SL 已 Idle，冻结标记为 false，加载条目和遮罩调用计数为 0，转场仍有 ID 3，对应本次运行的 `_largeParticleTransition`。这是卡住后的状态，无法反推网络失败原因。
- KEEP 分支即使关闭自动 SL 仍会执行 Abort 和 RestoreCombatTime。后者遇到 timeScale 为 0 即会写回 1，包含并非本插件冻结的情况。需要看实际写入时间。本次没有改动放行、重试和时间控制逻辑。

## 构建与复现

在本 worktree 执行以下命令可生成诊断包，默认插件部署目标会被跳过。

```powershell
dotnet build IfYouGazeLongIntoAbyss3.csproj -c Release -p:SettlementDiagnostics=true -p:SkipDeploy=true -o artifacts/settlement-trace
```

诊断版随插件启动安装 10 个额外的只读前缀。普通构建不调用诊断代码。实机对照应使用同一版插件和相同代理、导航、战败保护、弹窗设置。新开进程后直接挑战同一个 Boss，记录开关状态、之前有无返图、是否首战直接 KEEP。避免反复提交已经成功结算的战斗。切换自动 SL 仍会保留常驻 Hook。若需要验证这些 Hook 的影响，需另做不加载本插件的对照。

每轮重启前保存 Player.log 和 BepInEx/LogOutput.log。搜索 `[Settlement]`，按掉落编号、时间和下列事件对照。

| 信号 | 解读 |
| --- | --- |
| diagnostics enabled hooks=10/10 | 少于 10 时查看 unavailable，不依据缺失的事件下结论。 |
| timeScale write | 插件准备写入前的值、目标值与来源。 |
| clear-battle Send / Response | Send 是协程入口，elapsedMs 仅表示所观测的配对间隔。-1 表示没有配对，unconfirmed 表示当前任务类型未确认。 |
| idleAbort / AbortInFlightApiRequest / ResetTasks | 检查客户端空闲超时标记和取消路径。单独出现管理器事件不能证明取消了本次请求。 |
| timeout retry-only / SetText / Open / Close / ImmediatelyClose / CloseAllPopups | 排查先后次序。关闭入口会尝试记录 Unity 调用栈，IL2CPP 可能缺少栈帧，或未经过这些入口。 |
| plugin dispatch / Clicked ErrorPopup.Retry | 前者是插件尝试派发，后者是已有点击执行日志，都不能证明服务器收到重试。 |
| Changed / Stalled | 使用未缩放帧时间。超时后无活动错误窗、运行中加载条目为 0、同一转场持续至少 15 秒时报告一次。仅作记录，不点击、不重发请求、不强制退场。 |

不输出请求体、响应体、会话头或账号数据。普通构建与诊断构建需分别验证，额外前缀也可能改变执行时序。

## 110 层再现 #256

- 01:44:40 启动，01:45:19 导航因中断恢复确认暂停，#241 至 #255 共 15 次返图。规则于 01:46:44 更新，稀有度条件降到 2。01:46:45 以 #256 命中 KEEP。01:47:30 再次出现 clear-battle 的 ConnectionError 和 -101。与 #240 首战 KEEP、稀有度 3 的场景对照，导航持续运行、当前 Boss 返图及稀有度 3 均不是复现所必需。
- 现场 DLL 与该 worktree 当时的普通 Debug 完全一致，SHA256 为 A82DFE2DACA50DC25911AA5B160D3302FB60D12E26435D95D0BCB3DA6CA84384。反编译确认没有安装额外诊断前缀，缺少请求中止标记和关闭调用栈。这个样本说明此前的挂起不依赖额外 10 个诊断 Hook。
- 01:48:35 非暂停采样中，16 份托管堆留存的 ErrorPopup 快照均有 IsInputBlocked=true、IsClosing=true、ConfirmButtonClickable=true。另有 16 份导航输入为 IsGlobalGuardHandling=true。样本不等于完整逐帧历史，不能断定弹窗从未可用。存活的 PopupService 未持有错误弹窗，已观察到关闭完成。唯一剩余转场仍为 ID 3。
- 回放测试 BossSettlement_ClosingRetryPopupBlocksWithoutClicking 在仅重试来源下验证，关闭中的窗会让其他自动操作让行，插件不派发重试。相同条件改成 IsClosing=false 时，插件会派发重试。不能通过忽略 IsClosing 来修复未知关闭来源。

在本地排查 worktree 设置了不入库的 IfYouGazeLongIntoAbyss3.csproj.user，使默认的 Debug 和 Release 都保留诊断调用。显式传入 -p:SettlementDiagnostics=false 可在该 worktree 关闭。其他工作区、全新检出仍需显式开启。新增 guard 日志只在状态改变时记录，需对比 SetText、Open、Close、guard 和 dispatch 的先后。

## 110 层 #257 诊断与对照

该轮 DLL 的 SHA256 为 AAE52C6ED2437F0252B63F645272BEE7E83912325BDC3E20FAFB95C49E4DACFA。10 个观测点和原有 9 个弹窗 Hook 均已安装。新进程只评估一次，首战 KEEP，未返图，战败拦截为 0，导航此前因中断确认处于暂停。没有观察到 SL 写入 timeScale。

| 时间 | 事件 |
| --- | --- |
| 01:55:41.051 | 110 层 Boss KEEP |
| 01:56:33.861 | clear-battle Send，管理器超时上限 30 秒 |
| 01:56:33.875 | Response，单调计时 13 ms，ConnectionError、HTTP 0、无错误文本、idleAbort=False |
| 01:56:33.877 | ApiManager.Result 入口 code=0，类型 ClientTimeoutError。游戏随后输出 -101 |
| 01:56:33.888 至 .894 | 请求仅重试弹窗，SetText 时未关闭，Open |
| 01:56:33.896 至 .897 | PopupService.CloseFrontMostPopup，ErrorPopup.Close |
| 01:56:33.902 | 首次守卫观察时 closing=True、clickable=True、action=None |
| 01:56:34.161 | 错误窗已销毁 |
| 01:56:48.917 | 转场 3 仍存在，加载与遮罩均为 0，timeScale=1 |

本次无需同一进程的既往 SL 即可复现。30 秒请求超时未到，idleAbort 也未置位。失败前没有取到 HTTP 状态，不能据此断言请求是否到达服务器。现场的 3 条本机代理 CLOSE_WAIT 连接都在 01:55:16 至 17 建立。无法把其中某条与本次请求对应。

CloseFrontMostPopup 发生在守卫观察前，未见 Retry 派发。StackTraceUtility 没有返回可用的上游栈。静态交叉引用显示异步 RequestErrorPopup 的状态机调用了 AttachExternalCancellation。游戏互操作程序集把 CancellationToken 包装为仅含一个实例引用的值类型。本机 Il2CppInterop.HarmonySupport 1.5.3 的 GenerateNativeToManagedTrampoline 会转换原方法的全部参数，64 位值类型参数路径使用 Ldarg 和 il2cpp_value_box。即使 Prefix 不接收任何参数也不能排除转换影响。尚未证明实际 token 损坏或取消。

### 对照版 B

在本排查分支定义 SETTLEMENT_DIAGNOSTICS 时，不安装 ExceptionService.ShowApiClientTimeoutRetryOnlyPopupAsync 和 Project_IExceptionService_RequestErrorPopupAsync 两个前缀，保留其他错误处理与战斗逻辑，使用 ApiManager.Result 标记超时诊断计时。失去仅重试来源标记时仍走现有安全检查，不允许未知按钮直接重试。不改时间、不改请求、不绕过关闭状态。额外尝试在栈为空时经 Unity 日志标记关闭入口。

启动核对 comparison=without-async-error-popup-hooks、PopupExceptionHooks 7/7、Settlement 10/10。SHA256 为 B7A4A4E907C4ECF0B4EF82B58BD77C8A2E5D42274D548D4BDB138A9548B3243F。对照期间保持网络和 SL 设置不变。若首次请求成功，则没有触发弹窗路径，不能以此判断关闭问题已解决。若出现相同连接失败后弹窗能等待输入或正常重试，则支持两个前缀之一影响弹窗生命周期，仍不能据此解释初始连接失败。

### 对照结果 #258

两轮均为第一深渊 110 层 Boss，新进程首战 KEEP，自动 SL 开启、返图 0 次、导航暂停，管理器上限 30 秒。两轮首次 clear-battle 均在 13 ms 后报告 ConnectionError、HTTP 0、idleAbort=False。

| 证据 | #257 原弹窗 Hook 9/9 | #258 对照版 7/7 |
| --- | --- | --- |
| 错误窗打开 | 01:56:33.894 | 02:03:51.842 |
| 首次观察 | .902，已经关闭中，action=None | .849，尚未关闭，action=ClickErrorPopupRetry |
| CloseFrontMostPopup | .896，在守卫检查前 | .859，在重试派发后 |
| 游戏重新发起结算 | 未见 | 02:03:52.123 |
| 结果 | 转场 3 挂起 | 02:03:54.011 返回 HTTP 200，耗时 1888 ms，随后转场清零 |

支持停用两个 ExceptionService 异步前缀可以恢复重试，未分别验证哪个前缀导致问题，也没有直接证实 CancellationToken 被错误转换。初次连接错误仍存在。该调整只在排查分支诊断构建生效，主分支及显式关闭诊断的原始构建未变。
