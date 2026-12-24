# Abyss Copilot

独立的 Windows 桌面端，使用 Tauri 2、React 和 TypeScript，通过 [HTTP API v1](../docs/api/http-api-v1.md) 连接本机 IYGLIA 3 插件。桌面端和插件可以按任意顺序启动。

## 使用

运行 `src-tauri\target\release\iyglia3-console.exe`。游戏启动且插件的 `[WebApi] EnableLocalApi` 为 `true` 时，标题栏会显示“已连接”。断开后会自动重试，也可以点击连接状态立即重试。

- 默认窗口为 630 × 1050，标题栏可切到 960 像素宽。首次使用游戏 UI 主题。可选亮色、暗色，或跟随系统在亮暗之间切换。
- 总览左侧有自动 SL、自动寻路、战败保护、掉落统计及两个规则入口。统计可切换第一深渊、第二深渊及合计。装备袋按每局最高品质统计，鉴定透镜单独计数，分母都是捕获局数。
- 地图透视常驻右侧。游戏地图、自动寻路、代码抓取规则仍待后端提供接口。点击“查看示例地图”可以预览布局、反转楼层方向、选择节点和放大地图。示例数据只用于展示。
- 两个配置页均全宽展开。开关下方是返回栏，配置内容可独立滚动。点击“返回”或按 Esc 可回到总览，保留当前地图选择和统计视图。

## SL 规则

1. 切换到目标深渊，选择已有规则或点击“新建规则”。新规则默认停用。
2. 设置适用楼层、战斗范围及保留条件。楼层留空表示不限。装备袋按最低品质匹配，类型可多选。多个物品 ID 以“或”连接。条件组可嵌套、切换“满足任一”与“全部满足”，也可取反。
3. 通过“规则集试算”选取本深渊最近捕获的对局。客户端把当前条目的草稿与其他已保存条目一起交给插件判定。停用的规则不参与判定。试算不会保存规则或执行返图。
4. 点击“保存规则”写入插件。现有规则的启停开关立即生效，只改变已保存条目的启用状态。点击“复制”可以把已保存内容复制到当前或另一深渊，副本可独立修改。

返回总览及切换深渊时保留草稿。关闭窗口或刷新页面会丢弃未保存的修改。关闭自动 SL 会中止挂起的返图流程。也可在流程运行时单独中止本次返图。

## 开发与验证

Windows 构建环境需要 Node.js、npm、Rust MSVC 工具链、Visual Studio C++ 构建工具和 WebView2。以下命令在 `tauri-console` 目录执行。

```powershell
npm ci
npm run desktop
```

| 命令 | 用途 |
| --- | --- |
| `npm run dev` | 仅运行网页端，访问 `http://127.0.0.1:1430` |
| `npm test` | 检查请求、条件校验、排序和地图布局 |
| `npm run test:ui` | 使用本机 Edge 和隔离的接口数据验证两种宽度的导航及草稿保留，使用 1431 端口 |
| `npm run build` | 执行 TypeScript 检查并生成网页资源 |
| `cargo test --release --manifest-path src-tauri/Cargo.toml` | 在生成网页资源后验证端口文件解析 |
| `npm run release` | 构建包含网页资源的独立 exe，输出到 `src-tauri\target\release\` |

桌面端依次读取 `%APPDATA%\IfYouGazeLongIntoAbyss3\api-port.txt` 和游戏目录下的 `BepInEx\plugins\IfYouGazeLongIntoAbyss3\api-port.txt`。游戏目录默认取 `%USERPROFILE%\Apps\dotabyss_x_cl`，可用环境变量 `DOTABYSS_GAME_DIR` 指定。网页开发模式可在启动前设置 `VITE_API_PORT`。客户端也会检查默认端口 4396（致敬 Clearlove7），只有健康检查确认插件名及 API 版本后才会读取状态并开放操作。
