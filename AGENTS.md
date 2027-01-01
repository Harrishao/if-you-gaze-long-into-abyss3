# IfYouGazeLongIntoAbyss3 - AI 开发指南与项目记忆库

## 1. 项目概况与环境约定
- **项目定位**：面向 Unity IL2CPP 游戏 **像素深渊（ドットアビスX / DotAbyss X）** 的 **BepInEx 6 (IL2CPP CoreCLR, .NET 6.0)** 自动清日常辅助插件。
- **游戏目录**：下文以 `<game-dir>` 表示游戏安装目录，优先使用 `DOTABYSS_GAME_DIR` 环境变量，默认使用当前用户目录下的 `Apps/dotabyss_x_cl`（不复制游戏本体或资源文件到本仓库；直接以原游戏目录中的 `BepInEx\core\*.dll` 与 `BepInEx\interop\*.dll` 作为类型解析与编译引用源）。
- **核心互操作程序集差异**：本作 **没有** `Assembly-CSharp.dll`，游戏业务逻辑、UI 组件与框架类型主要位于：
  - `BepInEx\interop\Project.dll`（游戏主逻辑、页面、按钮 `Project.AppButton`、本地化文本 `Project.LocalizeText` 等）
  - `BepInEx\interop\Absf.dll`（游戏框架、`Engine`、`SceneManagerBase` 等）
  - `BepInEx\interop\Absl.UI.dll`（UI 射线接收器 `Absl.UI.RaycastReceiver` 等）
  - `BepInEx\interop\Unity.TextMeshPro.dll`
- **构建、测试与自动部署**：
  - PowerShell 中获取游戏目录：`$gameDir = if ($env:DOTABYSS_GAME_DIR) { $env:DOTABYSS_GAME_DIR } else { Join-Path $env:USERPROFILE "Apps/dotabyss_x_cl" }`。
  - 单元测试：`dotnet test IfYouGazeLongIntoAbyss3.sln -v normal`
  - 构建并部署到游戏插件目录：`dotnet build IfYouGazeLongIntoAbyss3.csproj -c Release`
  - 构建成功后，`PostBuild` 目标会自动将 `IfYouGazeLongIntoAbyss3.dll` 与 `IfYouGazeLongIntoAbyss3.pdb` 复制到 `<game-dir>/BepInEx/plugins/IfYouGazeLongIntoAbyss3/`。
  - 若游戏进程 `ドットアビスX.exe` 正在运行，目标 DLL 会被占用锁死，此时需提示用户先关闭游戏再重新构建部署。
- **个人笔记保留原则**：仓库根目录的 `随手的笔记.md` 属于用户个人笔记，**不要修改或删除**；后续整理的游戏逆向信息统一归档到 `docs/knowledge/`。

---

## 2. 逆向与探查工作流（Static + Dynamic）
1. **静态查阅互操作程序集（优先）**：
   - 使用 `ilspycmd` 查阅 `<game-dir>/BepInEx/interop/Project.dll`、`Absf.dll`、`Absl.UI.dll` 等获取真实类名、字段与方法签名，禁止凭记忆猜测游戏 API。
   - 常用命令：
     - 列举匹配类：`ilspycmd -l c (Join-Path $gameDir 'BepInEx/interop/Project.dll') | Select-String "<Keyword>"`
     - 查看类型定义：`ilspycmd -t <TypeName> (Join-Path $gameDir 'BepInEx/interop/Project.dll')`
2. **动态游戏内探查（UI Hover Dump）**：
   - 默认热键绑定在**主键盘数字 `2`（`KeyCode.Alpha2`）**。
   - 在游戏内将鼠标悬停于目标元素上按 `2`，插件会同时通过 `EventSystem.current.RaycastAll`（UGUI）与激活屏幕相机的世界空间射线（`HomeCharaTap` / `Physics` / `Physics2D`）采集命中列表，自动附加顶层激活弹窗摘要（`TopPopup` 可见文本与按钮状态），向上追溯祖先链、识别最近的交互容器（如 `Project.AppButton` 或业务 View）并按 BFS 收集子树（含未激活节点 `[inactive]`），同时输出到：
     - `<game-dir>/BepInEx/plugins/IfYouGazeLongIntoAbyss3/ui-dumps.log`
     - `<game-dir>/BepInEx/LogOutput.log`
     - 系统剪贴板（`GUIUtility.systemCopyBuffer`）

---

## 3. 架构分层与测试边界
- **纯 C# 核心层（强制 TDD）**：
  - 位于 `src/Diagnostics/UiDumpModels.cs`、`src/Diagnostics/UiDumpFormatter.cs` 及后续状态机/任务编排模块。
  - **严格禁止**在纯 C# 核心文件中引用 `UnityEngine`、`TMPro`、`BepInEx`、`Il2CppInterop`、`Project`、`Absf`、`Absl` 等命名空间或类型，确保可在 `tests/IfYouGazeLongIntoAbyss3.Tests` 中独立编译执行。
  - 遵循 `Red -> Green -> Refactor` TDD 流程。
- **IL2CPP / Unity 适配层（薄封装 + 实机日志验证）**：
  - 包括 `src/Plugin.cs`、`src/PluginConfig.cs`、`src/Behaviour.cs`、`src/Diagnostics/UiHoverDumper.cs` 等。
  - 保持逻辑极简，仅负责场景/组件读取、IMGUI 渲染与后续点击/操作派发。

---

## 4. Unity 6000.3.8f1 / IL2CPP 编码铁律
1. **Unity 6 `NullableAttribute` Polyfill**：
   - 本作 `BepInEx\interop\UnityEngine.CoreModule.dll` 导出了无构造函数的 `public sealed class System.Runtime.CompilerServices.NullableAttribute` 与 `NullableContextAttribute`，会导致启用 `<Nullable>enable</Nullable>` 时出现 `CS0656`。
   - 本项目通过 `src/Internal/NullableAttributesPolyfill.cs` 与 `<NoWarn>$(NoWarn);CS0436</NoWarn>` 提供内部编译期特性定义，从而保持全仓可空安全检查。
2. **自定义 `MonoBehaviour` 注册与 `[HideFromIl2Cpp]`**：
   - 在 `Plugin.Load()` 中通过 `ClassInjector.RegisterTypeInIl2Cpp<T>()` 注册。
   - 必须提供 `public T(IntPtr ptr) : base(ptr) { }` 构造函数。
   - 挂载到 `MonoBehaviour` 上的非 Unity 生命周期托管辅助方法（尤其是带非 IL2CPP 参数/返回值的私有方法）需标记 `[HideFromIl2Cpp]`，消除 `Il2CppInterop` 启动警告。
3. **获取真实 IL2CPP 组件类型名**：
   - 使用 `comp.GetIl2CppType()?.FullName`，禁止仅调用 `comp.GetType().FullName`。
   - 类型转换使用 `comp.TryCast<TargetType>()` 并判空。
4. **禁止对 `Il2CppSystem` 集合、`Il2CppArrayBase` 与 `Transform` 直接使用 `foreach`**：
   - 统一使用索引 `for (int i = 0; i < list.Count; i++)` 与 `for (int i = 0; i < parent.childCount; i++) { var child = parent.GetChild(i); ... }`。
5. **时间与原生资源生命周期**：
   - 其它插件（如 `IfYouGazeLongIntoAbyss2`）可能临时设置 `Time.timeScale = 0f`，因此 HUD/UI 计时器必须使用 `Time.unscaledDeltaTime`。
   - 运行时自建的 `Texture2D` 等原生资源须设置 `hideFlags = HideFlags.HideAndDontSave`。
6. **IMGUI 裁剪与重载兼容**：
   - 本作 `UnityEngine.IMGUIModule.dll` 中 `new GUIStyle(GUIStyle)` 拷贝构造已被裁剪，创建自定义样式须使用无参 `new GUIStyle()` 并显式设置 `normal.textColor` / `normal.background`；调用 `GUI.Box` / `GUI.Label` / `GUI.Button` 时显式传入 `GUIStyle` 参数。
