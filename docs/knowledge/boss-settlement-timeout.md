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
