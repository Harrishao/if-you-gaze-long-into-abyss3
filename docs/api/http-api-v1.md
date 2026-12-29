# IfYouGazeLongIntoAbyss3 本地 HTTP API v1

本协议供 [Abyss Copilot 桌面端](../../tauri-console/README.md) 连接游戏内插件使用。

## 1. 服务发现与跨域
- **默认监听地址**：`http://127.0.0.1:4396/api/v1/`（可在 BepInEx 配置 `[WebApi] PreferredPort` 修改；端口冲突时自动退回系统分配端口，`AllowLan=true` 时监听 `0.0.0.0`）。
- **端口发现文件**（纯文本端口号）：
  1. `<GameDir>\BepInEx\plugins\IfYouGazeLongIntoAbyss3\api-port.txt`
  2. `%APPDATA%\IfYouGazeLongIntoAbyss3\api-port.txt`
- **CORS**：所有响应均携带 `Access-Control-Allow-Origin: *`、`Access-Control-Allow-Methods: GET, POST, PUT, PATCH, DELETE, OPTIONS`、`Access-Control-Allow-Headers: Content-Type`。所有 `OPTIONS` 预检请求返回 `204 No Content`。
- **序列化规范**：UTF-8（无 BOM），JSON 字段采用 `camelCase`，枚举序列化为小写驼峰字符串（反序列化同时兼容整数值）。
- **线程安全**：所有 API 请求均经队列派发至 Unity 主线程执行，主线程超时（5 秒）返回 `504`。

## 2. 通用错误格式
```json
{
  "error": "Validation failed.",
  "details": ["..."]
}
```
状态码：`200 OK` / `201 Created` / `204 No Content` / `400 Bad Request` / `404 Not Found` / `405 Method Not Allowed` / `409 Conflict` / `500 Internal Server Error` / `503 Service Unavailable` / `504 Gateway Timeout`。

## 3. 保留条件与规则模型

两个深渊（`nether1` / `nether2`）各自维护**独立规则集**，持久化于插件数据目录 `data/abyss-sl-rules.json`。

### 3.1 `AbyssSlRulesDocument`
```json
{
  "schemaVersion": 1,
  "updatedAtUtc": "2026-12-24T00:00:00Z",
  "nether1": [ /* SlRule[] */ ],
  "nether2": [ /* SlRule[] */ ]
}
```

### 3.2 `SlRule`
```json
{
  "id": "a1b2c3d4e5f6",
  "name": "91+ 强敌刷弓或双物",
  "enabled": true,
  "scope": {
    "floorMin": 91,
    "floorMax": null,
    "battleScope": "strong"
  },
  "condition": {
    "type": "or",
    "children": [
      {
        "type": "equipment_bag",
        "rarity": 3,
        "equipmentTypes": [1040],
        "minCount": 1
      },
      {
        "type": "and",
        "children": [
          { "type": "item", "contentIds": [110001], "label": "鉴定透镜", "minCount": 1 },
          { "type": "item", "contentIds": [110002], "minCount": 1 }
        ]
      }
    ]
  }
}
```
- `enabled` 与 `condition`/`scope` **完全解耦**，关闭开关不会丢失任何条件数据。
- `scope.battleScope` 前端可选值：`"any"` / `"normal"` / `"strong"`（匹配 `MiniBoss | Boss | Event`）。
- 判定语义：
  - 同一深渊下，所有适用（启用且满足 `scope`）的规则按 **OR** 关系求值；
  - 若无任何适用规则，或所需楼层/战斗类型未知导致受限规则被保守跳过，决策为 `passThrough`（放行，防止死循环）；
  - 规则内 `and` 使用 **语义 A（不重复消耗掉落件数）**，按每条掉落的 `amount` 作为供应量执行精确最大流匹配；
  - **仅后端保留、暂不向前端暴露的字段**（前端表单与 `catalog` 均不包含）：
    - `SlConditionNode.rarityOp`（默认 `"atLeast"` 向上包含；后端保留 `"exact"` 能力）
    - `SlConditionNode.minBagRank` / `maxBagRank`（默认 `null` 不限）
    - BepInEx 配置 `[AbyssSL] ReturnReadyBufferSeconds`（默认 `0.35`，实测允许时可改为 `0`）

### 3.3 `SlConditionNode` 类型
| `type` | 关键字段 | 说明 |
| :--- | :--- | :--- |
| `"and"` | `children: SlConditionNode[]` | 子节点全部满足（语义 A 互斥消耗） |
| `"or"` | `children: SlConditionNode[]` | 任意子节点满足 |
| `"not"` | `child: SlConditionNode` | 子节点不满足 |
| `"equipment_bag"` | `rarity: 1..5`, `equipmentTypes?: int[]`（空/null=任意）, `minCount >= 1` | 装备袋条件（默认向上包含品质） |
| `"item"` | `contentIds: long[]`, `contentType?: int`, `label?: string`, `minCount >= 1` | 物品 ID 条件 |

## 4. 端点清单

### 4.1 基础与字典
- `GET /api/v1/health`
  - 返回 `{ ok, pluginName, version, apiVersion: 1, serverTimeUtc }`。
- `GET /api/v1/status`
  - 返回 `{ activeScene, abyssSl, generalSl, abyssNav, loot, automation, eventClearing }`，其中：
    - `abyssSl` 含开关、状态机状态、是否冻结时间、累计保/重/放行/拦截次数及 `lastEvaluation`；
    - `generalSl` 为 `GeneralSlStatusDto`（见第 4.10 节）；
    - `abyssNav` 为 `AbyssNavStatusSnapshot`（见第 4.6 节）；
    - `automation` 为扩展后的 `AutomationStatusDto`（见第 4.8 节）；
    - `eventClearing` 为 `EventClearingStatusDto`（见第 4.12 节）。
- `GET /api/v1/catalog`
  - 返回 `{ modes, rarities, equipmentTypes, battleScopes, presetItems, dailyTasks, rewardTasks }`。
  - `dailyTasks` 按日常固定执行顺序返回 6 项：`homeGifts` / `idleRewards` / `freeGems` / `unionRequest` / `encounterQuest` / `disaster`；`rewardTasks` 返回 2 项：`mission` / `presentBox`。
  - **刻意不含** `rarityOp`、`minBagRank`、`maxBagRank`。
- `GET /api/v1/catalog/resolve-item?contentId=<id>&contentType=<type可选>`
  - 调用游戏内物品元数据解析器返回 `{ contentType, contentId, name, rarity, rarityLabel, isEquipmentBag, equipmentType, bagRank, isAppraisalLens }`。
  - 省略 `contentType` 时按 `NetherItem(31) -> Weapon(70) -> Armor(80) -> Accessory(90) -> Item(30) -> LimitedItem(33)` 顺序自动探测，并返回实际命中的 `contentType`；全部未命中时回退 `31`。显式传入 `contentType` 时仅查询指定类型。

### 4.2 深渊 SL 控制
- `PUT /api/v1/abyss-sl/settings`
  - 请求体：`{ "enabled"?: bool, "defeatProtectionEnabled"?: bool }`
  - 自动 SL 与战败保护分别由 `enabled` 和 `defeatProtectionEnabled` 控制。两个开关都对第一、第二深渊生效，SL 规则按当前深渊读取。
  - 关闭 `enabled` 时立即中止挂起的返图流程并确保恢复 `Time.timeScale = 1`。
  - 返回更新后的 `AbyssSlStatusDto`。
- `POST /api/v1/abyss-sl/abort`
  - 手动中止当前挂起的返图流程并恢复战斗时间。

### 4.3 深渊 SL 规则管理（`{mode}` 为 `nether1` 或 `nether2`）
- `GET /api/v1/abyss-sl/rules`
  - 返回完整 `AbyssSlRulesDocument`。
- `PUT /api/v1/abyss-sl/rules/{mode}`
  - 整体替换某深渊规则集。请求体为 `{ "rules": [ ... ] }` 或直接传 JSON 数组 `[ ... ]`。
  - 校验失败返回 `400` + `details`。
- `POST /api/v1/abyss-sl/rules/{mode}`
  - 新增单条规则，返回 `201` + 创建后的 `SlRule`（含生成的 `id`）。
- `PUT /api/v1/abyss-sl/rules/{mode}/{ruleId}`
  - 更新指定规则，返回 `200` + 保存后的 `SlRule`（不存在返回 `404`）。
- `PATCH /api/v1/abyss-sl/rules/{mode}/{ruleId}/enabled`
  - 请求体：`{ "enabled": true | false }`
  - 仅切换开关，绝不改动规则条件或作用域。
- `DELETE /api/v1/abyss-sl/rules/{mode}/{ruleId}`
  - 删除指定规则，返回 `{ ok: true, deletedId, mode }`。
- `POST /api/v1/abyss-sl/rules/{mode}/{ruleId}/copy`
  - 请求体（可选）：`{ "targetMode"?: "nether1" | "nether2", "newName"?: string }`
  - 省略 `targetMode` 时在同规则集内复制（默认追加 ` (副本)`）；指定另一深渊时执行跨规则集深拷贝（分配新 `id`，与原规则完全独立）。
  - 返回 `201` + 新规则 `SlRule`。

### 4.4 规则试算预览
- `POST /api/v1/abyss-sl/evaluate-preview`
  - 支持两种输入方式：
    1. 针对最近捕获记录试算：`{ "captureId": 42, "rules"?: [...] }`
    2. 针对虚拟掉落试算：`{ "mode": "nether1", "floorLevel": 95, "battleCategory": "Boss", "drops": [...], "rules"?: [...] }`
  - 若提供 `rules`，仅用于本次试算覆盖，不写盘；返回 `SlEvaluationResult`（含 `decision`、`reason`、`applicableRuleIds`、`matchedRuleIds`、`matchedRuleNames`、`matchedDropIndices`、`warnings`）。

### 4.5 掉落记录与统计
- `GET /api/v1/loot/recent?limit=<1..500，默认100>&source=<可选，如Nether1>`
  - 返回最新在前（倒序）的捕获记录：`{ count, items: LootCaptureRecord[] }`。
- `GET /api/v1/loot/stats`
  - 返回 `{ updatedAtUtc, nether1, nether2, combined }`（前端可依据条目字段 `updateSeq` / `displayName` / `contentId` / `rarity` / `totalAmount` 自行切换排序）。
- `POST /api/v1/loot/stats/clear`
  - 请求体（可选）：`{ "bucket"?: "all" | "nether1" | "nether2" }`
  - 清空指定统计桶并立即原子落盘，返回清空后的 `LootStatsResponse`。

### 4.6 深渊自动寻路与控制（AbyssNav）
- `GET /api/v1/abyss-nav/status`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 返回 `AbyssNavStatusSnapshot`：
    - `enabled` (`bool`), `state` (`idle` | `running` | `yieldingToSl` | `pausedNoRoute` | `pausedNeedCodePicker` | `pausedWaitingBoost` | `pausedOutOfTickets` | `pausedTargetFloorReached` | `pausedUnsupportedMode` | `pausedError`), `statusMessage` (`string`), `activeMode` (`"nether1" | "nether2" | null`)
    - `tripleTicketStartFloor` (`int`, 默认 `90`), `enableSmartTripleTicket` (`bool`, 默认 `true`), `targetFloorLimit` (`int | null`)
    - `floorLevel` (`int | null`), `erosionPoint` (`int | null`), `maxErosionPoint` (`int | null`, `nether1` 固定为 `100`、`nether2` 为 `null`), `isErosionAnomalous` (`bool`)；地图遥测 `telemetry` 另含 `peakErosionPoint` (`int | null`，对应游戏 `max_erosion_point` 本轮历史峰值，非上限)
    - `aliveCount` (`int`), `partyMemberCount` (`int`), `minAliveHpPercent` (`double | null`), `maxAliveHpPercent` (`double | null`)
    - `usedTicket` (`int | null`), `effectiveMultiplier` (`int`), `canNetherBoost` (`bool | null`), `ticketCount` (`int | null`), `availablePlayCount` (`int | null`), `netherGold` (`int | null`), `treasureKey` (`int | null`)
    - `hasFeasiblePlan` (`bool`), `planSummary` (`string | null`)
    - `codePickerEnabled` (`bool`，与自动寻路的 `enabled` 一致), `codePickerObserveOnly` (`bool`, 观察模式：仅记录决策日志不实际点击), `codeTransactionState` (`string`, 当前代码事务子状态名称，如 `"Idle"`)
    - `blueNetCount` (`int | null`), `hasBlue5ErosionSkill` (`bool | null`), `erosionRiseDelta` (`int | null`), `erosionFallDelta` (`int | null`), `hasResolvedErosionModifiers` (`bool`)
    - `lastCodePickSummary` (`string | null`, 最近一次抓码/升级/重随/放弃/替换决策摘要)
- `PUT /api/v1/abyss-nav/settings`
  - 仅支持 `PUT`（其他方法返回 `405`）。
  - 请求体（JSON 对象，字段均可选；设置由运行时持久化至插件数据目录 `data/abyss-nav-settings.json`）：
    ```json
    {
      "enabled": true,
      "tripleTicketStartFloor": 90,
      "enableSmartTripleTicket": true,
      "targetFloorLimit": 120,
      "codePickerObserveOnly": false
    }
    ```
  - 校验与语义：
    - `tripleTicketStartFloor` 仅影响第一深渊。若提供且非 `null`，必须为 `1..500` 的整数，否则返回 `400`。
    - 两个深渊共用 `enableSmartTripleTicket`。关闭时均使用 1 张票。开启时第一深渊从起始层（含）起使用 3 张票，此前使用 1 张。第二深渊从首次用票起就使用 3 张。需要三倍票时，次数不足或多倍票不可用会暂停，保留当前弹窗。
    - `targetFloorLimit` 对两个深渊都生效。达到目标楼层后暂停续关。
    - `targetFloorLimit` **严格区分省略与显式 `null`**：
      - 省略该字段（如 `{ "enabled": true }`）：保留原有 `targetFloorLimit`；
      - 显式传入 `null`（`{ "targetFloorLimit": null }`）：清空 `targetFloorLimit`；
      - 传入整数：必须为 `1..500`，否则返回 `400`。
    - `enabled` / `enableSmartTripleTicket` / `codePickerObserveOnly` 若提供且非 `null`，必须为布尔值，否则返回 `400`。
    - `enabled` 同时控制两个深渊的地图行进、节点弹窗处理和自动抓码。关闭或手动暂停会取消未完成的抓码事务。切换深渊后会重新规划路线和用票。
    - 在第二深渊地图中会关闭侵蚀度通知。只有插件刚在同一节点自动选择事件或宝箱选项时，才会确认其后的侵蚀度警告。
    - `codePickerObserveOnly` 仅保留作接口诊断。传入 `enabled: true` 时默认退出观察模式，同一请求显式指定观察模式时按指定值处理。启动时若保存的配置为观察模式，自动寻路保持关闭，避免自动转为实际点击。
  - 返回更新后的 `AbyssNavStatusSnapshot`。
- `POST /api/v1/abyss-nav/pause`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；省略或为空白时使用默认原因 `"通过 API 暂停自动寻路"`。
  - 立即暂停自动寻路并返回更新后的 `AbyssNavStatusSnapshot`。
- `GET /api/v1/abyss-nav/map?mode=nether1|nether2`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 查询参数 `mode` 可选；若提供则按 `nether1` / `nether2` 校验（也兼容 `1` / `2`），非法值返回 `400`。
  - 返回 `AbyssMapSnapshot`（含 `available`、`mode`、`floorLevel`、`currentNodeKey`、`startFloorLevel`、`maxTotalFloorSize`、`visitedNodeKeys`、`telemetry`、`nodes`、`plan`、`error`）。
  - 第一深渊在当前或预测侵蚀度达到 100 时剪枝。第二深渊允许达到或超过 100，风险分仅计算血量，仍检查存活人数和资源。路线得分和风险相同时优先选择终点侵蚀度较低的路线。

### 4.7 深渊代码目录、抓码策略与试算（AbyssNav Codes）

> 所有 `/api/v1/abyss-nav/codes/*` 端点对未允许的 HTTP 方法统一返回 `405`；非法 JSON、非法 `mode` 或校验失败统一返回 `400`（校验错误携带 `details: string[]`）；指定 `presetId` 不存在返回 `404`。
> `nether1` 与 `nether2` 代码 ID 彼此独立，跨模式复制与跨模式预设应用绝不会把源模式的 `pinIds`/`banIds` 复制进目标模式，且始终保留目标模式原有的 `enabled` 状态。

#### 代码目录（已实现）
- `GET /api/v1/abyss-nav/codes/catalog?export=true|1`
  - 方法：`GET`（其他返回 `405`）。
  - 查询参数：`export` 可选；传 `true` 或 `1` 时将目录导出为 JSON 与 Markdown 文件（`exportedJsonPath` / `exportedMarkdownPath`）。
  - 响应：`200` `AbyssCodeCatalogSnapshot`（含 `available`、`error`、`capturedAtUtc`、`abilityStoreReady`、`totalCodes`、`abilityResolvedCount`、`exportedJsonPath`、`exportedMarkdownPath`、`nethers`、`codes`、`categorySkills`）。

#### 策略文档与单模式 Profile
- `GET /api/v1/abyss-nav/codes/policy`
  - 方法：`GET`（其他返回 `405`）。
  - 响应：`200` `AbyssCodePolicyDocument`（`{ schemaVersion, updatedAtUtc, profiles: { nether1, nether2 }, activePresetIds, presets }`）。
  - `activePresetIds` 按深渊记录选中的预设 ID。每个 ID 必须引用同一 `sourceMode` 的条目。缺少键时沿用旧 `profiles`，显式 `null` 仅用于该深渊列表为空时，此时使用内置默认策略。
  - 控制台将旧策略和通用模板转成可独立编辑的条目，首次改动时保存。原通用模板保留给旧接口。跨深渊新建副本时两份名单均为空，目标深渊已有选择保持不变。
- `PUT /api/v1/abyss-nav/codes/policy`
  - 方法：`PUT`（其他返回 `405`）。
  - 提交非空 `activePresetIds` 时，须原样回传最近一次读取的 `updatedAtUtc`。版本过期会返回 `400`，请重新读取后再编辑。选中的预设和运行时 `profiles` 在同一次写入中同步，`profiles.{mode}.enabled` 仅为兼容保留。旧接口直接更改运行时策略会解除该模式的预设绑定，保留更改后的策略。
  - 请求体：`AbyssCodePolicyDocument`（必填；非空、合法 JSON、通过 `AbyssCodePolicyValidator` 校验：非 `NaN`/`Infinity`、范围合法、`levelMultipliers` 长度 4 且非递减、`pinIds` 与 `banIds` 无交集且若目录可用须归属对应模式、预设 ID 唯一）。
  - 响应：
    - `200` `CodePolicyWriteResponse`: `{ document: AbyssCodePolicyDocument, warnings: string[] }`
    - `400` 缺少请求体、非法 JSON 或校验失败（含 `details`）。
- `GET /api/v1/abyss-nav/codes/policy/{mode}`
  - 方法：`GET`（其他返回 `405`）。
  - 路径参数：`{mode}` 为 `nether1` 或 `nether2`（兼容 `1` / `2`），非法返回 `400`。
  - 响应：`200` `AbyssCodePolicyProfile`。
- `PUT /api/v1/abyss-nav/codes/policy/{mode}`
  - 方法：`PUT`（其他返回 `405`）。
  - 路径参数：`{mode}` 为 `nether1` 或 `nether2`，非法返回 `400`。
  - 请求体：`AbyssCodePolicyProfile`（必填）。
  - 响应：
    - `200` `CodePolicyProfileWriteResponse`: `{ mode: "nether1" | "nether2", profile: AbyssCodePolicyProfile, warnings: string[] }`
    - `400` 非法模式、缺少请求体、非法 JSON 或校验失败（含 `details`）。
- `POST /api/v1/abyss-nav/codes/policy/{mode}/copy`
  - 方法：`POST`（其他返回 `405`）。
  - 路径参数：`{mode}` 为源模式（`nether1` 或 `nether2`），非法返回 `400`。
  - 请求体：`CopyCodePolicyRequest`
    ```json
    {
      "targetMode": "nether2",
      "clearLists": false
    }
    ```
    - `targetMode` 必填，且必须与源 `{mode}` 不同（缺失、非法或相同均返回 `400`）。
    - `clearLists` 可选，默认 `false`（保留目标模式原有 `pinIds` / `banIds`）；为 `true` 时清空目标 `pinIds` / `banIds`。始终保留目标原有 `enabled`。
  - 响应：
    - `200` `CodePolicyCopyResponse`: `{ sourceMode, targetMode, profile: AbyssCodePolicyProfile, document: AbyssCodePolicyDocument, warnings: string[] }`
    - `400` 非法模式/同模式/校验失败。

#### 预设管理
- `GET /api/v1/abyss-nav/codes/presets`
  - 方法：`GET`（其他返回 `405`）。
  - 响应：`200` `CodePresetsListResponse`: `{ count: int, items: AbyssCodePolicyPreset[] }`。
- `POST /api/v1/abyss-nav/codes/presets`
  - 方法：`POST`（其他返回 `405`）。
  - 请求体：`AbyssCodePolicyPreset`（`{ id, name, description, sourceMode: "nether1" | "nether2" | null, profile }`；`id` 必须唯一）。
  - 响应：
    - `201` `CodePresetWriteResponse`: `{ preset: AbyssCodePolicyPreset, warnings: string[] }`
    - `400` 缺少请求体、ID 重复或校验失败（含 `details`）。
- `PUT /api/v1/abyss-nav/codes/presets/{presetId}`
  - 方法：`PUT`（其他返回 `405`）。
  - 请求体：`AbyssCodePolicyPreset`（路径 `presetId` 覆盖体中 `id`）。
  - 响应：
    - `200` `CodePresetWriteResponse`: `{ preset: AbyssCodePolicyPreset, warnings: string[] }`
    - `404` 预设不存在。
    - `400` 缺少请求体或校验失败（含 `details`）。
- `DELETE /api/v1/abyss-nav/codes/presets/{presetId}`
  - 方法：`DELETE`（其他返回 `405`）。
  - 响应：
    - `200` `{ ok: true, deletedId: string }`
    - `404` 预设不存在。
- `POST /api/v1/abyss-nav/codes/presets/{presetId}/apply`
  - 方法：`POST`（其他返回 `405`）。
  - 请求体：`ApplyCodePresetRequest`
    ```json
    {
      "targetMode": "nether2",
      "clearLists": false
    }
    ```
    - `targetMode` 必填（`nether1` 或 `nether2`），缺失或非法返回 `400`。
    - 始终保留目标原有 `enabled`；跨模式或无模式预设不会注入不兼容 ID（并按目录过滤并给出 `warnings`），`clearLists: true` 时清空目标 `pinIds`/`banIds`。
  - 响应：
    - `200` `CodePresetApplyResponse`: `{ presetId, targetMode, profile: AbyssCodePolicyProfile, warnings: string[] }`
    - `404` 预设不存在。
    - `400` 非法 `targetMode`、缺少请求体或校验失败（含 `details`）。

#### 抓码恢复与沙盒试算
- `POST /api/v1/abyss-nav/codes/resume`
  - 方法：`POST`（其他返回 `405`）。
  - 请求体：无（忽略空体）。
  - 自动寻路开启时解除 `pausedNeedCodePicker` 暂停锁并重置暂停的代码事务。自动寻路关闭时保持关闭。返回 `AbyssNavStatusSnapshot`。
  - 响应：`200` `AbyssNavStatusSnapshot`。
- `POST /api/v1/abyss-nav/codes/evaluate-preview`
  - 方法：`POST`（其他返回 `405`）。
  - 请求体：`CodeEvaluatePreviewRequest`（基于缓存的不可变纯 C# 目录快照试算，不写盘、不重解析 IL2CPP 主表）：
    ```json
    {
      "mode": "nether1",
      "profile": null,
      "codeIds": [10001, 10002, 40024],
      "candidates": null,
      "ownedCodes": [
        { "codeId": 10001, "level": 1, "maxLevel": 1, "category": 1, "isHappening": false, "canRemoveOnReplace": true, "tabIndex": 0, "modelIndex": 0 }
      ],
      "maxCodeCount": 20,
      "partyMembers": null,
      "canReroll": false,
      "remainingReroll": 0,
      "canDecline": true,
      "isForcedGrant": false,
      "allowHappeningAsReplaceSource": false
    }
    ```
    - `mode` 可选，省略或空白时默认 `"nether1"`；非法值返回 `400`。
    - `profile` 可选；提供时仅用于本次试算覆盖（仍执行校验，非法返回 `400` + `details`），省略时使用当前持久化对应模式 Profile。
    - `codeIds` 与 `candidates` 至少一项非空，均为空或缺失返回 `400`。
    - `partyMembers` 可选；省略时运行时回退至当前实时队伍遥测。
    - 权限开关：`canReroll`（默认 `false`）、`remainingReroll`（默认 `0`）、`canDecline`（默认 `true`）、`isForcedGrant`（默认 `false`）、`allowHappeningAsReplaceSource`（默认 `false`）。
  - 响应：
    - `200` `AbyssCodeEvaluationResult`（含 `decision`、`partyCoverage`、`candidates`、`eligibleRemoveTargets`、`fallbackTierUsed`、`usedForcedFallback`、`diagnostics`）。
    - `400` 缺少请求体、非法 `mode`、候选为空、覆盖 `profile` 校验失败或目录不可用（含 `details`）。

### 4.8 日常自动化控制（Automation / Alicia）

日常任务流（`dailyRoutine`）固定执行顺序为：
1. `homeGifts`（主页小人礼物）
2. `idleRewards`（挂机箱）
3. `freeGems`（每日免费钻）
4. `unionRequest`（自动势力塔）
5. `encounterQuest`（自动探索）
6. `disaster`（自动灾厄）

领奖励任务流（`rewardClaim`）固定执行顺序为：
1. `mission`（领取任务栏）
2. `presentBox`（领取邮件）

- `GET /api/v1/automation/status`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 返回 `AutomationStatusDto`：
    - `status` (`string`, `"Idle" | "Running" | "Completed" | "Halted" | "Stopped"`)
    - `currentFlow` (`string | null`, 当前运行中的流程名)
    - `lastFlow` (`string | null`, 最近一次启动的流程名)
    - `currentTask` (`string | null`, 当前任务名)
    - `statusMessage` (`string`)
    - `runSeq` (`long`, 每次接受启动或从断点恢复请求后单调递增)
    - `hasDailyCheckpoint` (`bool`, 是否存在可继续/放弃的内存日常断点；仅 `dailyRoutine` 生成，不受 `rewardClaim` 影响)
    - `dailyCheckpoint` (`AutomationCheckpointDto | null`, 含 `{ flow, currentTask, returningHomeAtEnd, remainingTasks, completedTasks, summaryNotes, interruptedStatus, reason, interruptedAtUtc }`)
    - `autoDismissPopupsEnabled` (`bool`, 常驻自动关弹窗开关)
    - `autoDismissStatusMessage` (`string`)
    - `autoDismissCount` (`int`)
    - `tasks` (`{ homeGifts, idleRewards, freeGems, unionRequest, encounterQuest, disaster, mission, presentBox }`)
    - `completedTasks` (`string[]`)
    - `summaryNotes` (`string[]`)
    - `recentActivities` (`AutomationActivityEntry[]`, 最近 50 条动态消息，按时间正序 `oldest -> newest`；每项含 `{ id, timestampUtc, kind, flow, task, message }`，`kind` 取值：`flow_start` / `flow_resumed` / `checkpoint_discarded` / `status` / `note` / `flow_done` / `flow_halted` / `flow_stopped` / `popup_dismiss`)
- `PUT /api/v1/automation/settings`
  - 仅支持 `PUT`（其他方法返回 `405`）。
  - 请求体（JSON 对象，字段均可选；空体视为空补丁；省略或传 `null` 保留原值；非布尔或非对象返回 `400`）：
    ```json
    {
      "homeGifts": true,
      "idleRewards": true,
      "freeGems": true,
      "unionRequest": true,
      "encounterQuest": true,
      "disaster": true,
      "mission": true,
      "presentBox": true,
      "autoDismissPopups": true
    }
    ```
  - 返回更新后的 `AutomationStatusDto`。
- `POST /api/v1/automation/start`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体：`{ "flow": "dailyRoutine" | "rewardClaim" }`（大小写不敏感，拒绝数字串及非法值并返回 `400`）。
  - 响应：
    - `200` 成功启动（或未勾选任何任务时立即完成），返回 `AutomationStatusDto`（`runSeq` 已递增）；重新启动 `dailyRoutine` 会清空旧的日常断点，启动 `rewardClaim` 不会影响日常断点；
    - `409 Conflict` 当前已有其他任务流运行中；
    - `503 Service Unavailable` 插件运行时尚未就绪。
- `POST /api/v1/automation/stop`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；省略或空白时默认 `"通过 API 手动停止"`。
  - 若当前处于运行中则安全停止（若运行的是 `dailyRoutine` 且仍有未完成任务，保留内存断点）；否则幂等返回当前 `AutomationStatusDto`。
- `POST /api/v1/automation/resume`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体可选；若提供须为合法 JSON 对象（否则返回 `400`）。
  - 从当前内存日常断点继续执行剩余任务（尊重当前勾选状态，已取消勾选的剩余任务会记录跳过摘要）。
  - 响应：
    - `200` 成功恢复（或剩余任务均已取消勾选而直接完成），返回 `AutomationStatusDto`（`runSeq` 已递增）；
    - `404 Not Found` 当前没有可继续的日常断点；
    - `409 Conflict` 当前已有其他任务流运行中；
    - `503 Service Unavailable` 插件运行时尚未就绪。
- `POST /api/v1/automation/discard`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；省略或空白时默认 `"通过 API 放弃日常断点"`。
  - 清除当前内存日常断点；若无断点则幂等返回 `200 OK`。
  - 响应：
    - `200` 已放弃（或本无断点），返回 `AutomationStatusDto`；
    - `409 Conflict` 当前有任务流运行中；
    - `503 Service Unavailable` 插件运行时尚未就绪。

### 4.9 插件运行日志（Logs）

仅收集本插件自身的运行行为日志（`info` / `warn` / `error`），不包含其他插件输出，掉落物明细不入日志。内存环形缓冲默认容量 `1000` 条，`id` 单调递增且 `clear` 后不回退。

- `GET /api/v1/logs?level=<可选>&limit=<可选>&afterId=<可选>&search=<可选>`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 查询参数：
    - `level`：可选；留空或 `all` 返回全部级别，否则为逗号分隔的 `info` / `warn`（兼容 `warning`）/ `error`，含非法项或空项返回 `400`。
    - `limit`：可选；默认 `200`，必须为正整数（否则返回 `400`），上限钳制为 `1000`。
    - `afterId`：可选；非负整数（否则返回 `400`）；指定时按 `id` 升序返回 `id > afterId` 的最早 `limit` 条，省略时返回最新 `limit` 条（仍按 `id` 升序排列）。
    - `search`：可选；按忽略大小写子串匹配 `message`。
  - 响应：`200` `{ count, totalBuffered, capacity, latestId, items: [{ id, timestampUtc, level, message }] }`。
- `POST /api/v1/logs/clear`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 清空内存缓冲但保持 `latestId` 单调递增，返回清空后的 `PluginLogQueryResult`。

### 4.10 通用 SL 控制与放行规则（General SL）

适用于除深渊（`Nether1 = 110` / `Nether2 = 111` / `stage_type = 4`）及教学/试玩关卡（`0` / `None = 1` / `TutorialQuest = 7` / `CoachingQuest = 9` / `TryoutQuest = 11`）以外的所有战斗关卡（同时兼容 Exploration 与 Disaster 两套战斗体系）。未命中条件时自动触发战败，并在战败结算确认无弹窗、体力/消耗充足且再挑战按钮稳定后自动点击一次再挑战。

多条命名规则持久化于插件数据目录 `data/general-sl-rules.json`（`schemaVersion: 2`），可同时启用多条（OR 语义：命中任一启用规则即保留，无启用规则时默认放行）；若 `general-sl-rules.json` 不存在而旧版 `data/general-sl-condition.json` 存在，启动时会自动迁移为一条名为 `"默认放行条件"` 的启用规则。每条规则直接复用 `SlConditionNode`（`and` / `or` / `not` / `item` / `equipment_bag`）。`item` 节点省略 `contentType`（或传 `<= 0`）时会规范化为 `null`，表示跨类型匹配任意 `contentType`。

- `GET /api/v1/general-sl/status`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 返回 `GeneralSlStatusDto`：`{ enabled, state, statusMessage, isBattleActive, activeEngine, activeQuestType, activeQuestId, isCombatTimeFrozen, hasCondition, ruleCount, enabledRuleCount, totalEvaluatedCount, totalKeepCount, totalRerollCount, totalPassThroughCount, totalDefeatTriggeredCount, totalRetryClickedCount, lastEvaluation }`（`hasCondition` 等价于 `enabledRuleCount > 0`）。
- `PUT /api/v1/general-sl/settings`
  - 仅支持 `PUT`（其他方法返回 `405`）。
  - 请求体：`{ "enabled"?: bool }`（空体视为空补丁；非对象或非布尔返回 `400`）。
  - 关闭 `enabled` 时立即中止挂起的战败/再挑战流程并恢复自身冻结的时间。
  - 返回更新后的 `GeneralSlStatusDto`。
- `POST /api/v1/general-sl/abort`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；省略或为空白时默认 `"通过 API 手动中止通用 SL"`。
  - 返回更新后的 `GeneralSlStatusDto`。
- `GET /api/v1/general-sl/rules`
  - 返回 `GeneralSlRulesDocument`：`{ schemaVersion: 2, updatedAtUtc, rules: GeneralSlRule[] }`（`GeneralSlRule` 含 `{ id, name, enabled, condition }`）。
- `PUT /api/v1/general-sl/rules`
  - 整表替换规则集，请求体支持 `{ "rules": GeneralSlRule[] }` 或裸数组 `GeneralSlRule[]`；校验失败返回 `400` + `details`。
- `POST /api/v1/general-sl/rules`
  - 新增单条 `GeneralSlRule`，成功返回 `201 Created` 与创建后的规则；校验失败返回 `400` + `details`。
- `PUT /api/v1/general-sl/rules/{ruleId}`
  - 更新指定规则，返回 `200` / `404` / `400`。
- `DELETE /api/v1/general-sl/rules/{ruleId}`
  - 删除指定规则，返回 `200 { ok: true, deletedId }` / `404`。
- `PATCH /api/v1/general-sl/rules/{ruleId}/enabled`
  - 切换指定规则启用状态，请求体 `{ "enabled": bool }`，返回 `200` / `404` / `400`。
- `POST /api/v1/general-sl/rules/{ruleId}/copy`
  - 复制指定规则（可选 `{ "newName"?: string }`，默认追加 `" (副本)"`），成功返回 `201 Created` / `404`。
- 旧版兼容接口（单数据源投影到 `general-sl-rules.json`）：
  - `GET /api/v1/general-sl/condition`：将所有已启用规则以 OR 投影为 `GeneralSlConditionDocument`（0 条为 `null`，1 条为该条件，多条为 `or`）。
  - `PUT /api/v1/general-sl/condition`：兼容 `{ "condition": SlConditionNode | null }` 与裸节点形态；`null` 清空规则，非空替换为单条 `"默认放行条件"` 启用规则。
  - `DELETE /api/v1/general-sl/condition`：清空规则并返回 `condition: null`。
- `POST /api/v1/general-sl/evaluate-preview`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 支持针对最近捕获记录试算（`captureId`）或虚拟掉落试算（`source` / `questType` / `questId` / `drops`），可选传 `rules: GeneralSlRule[]` 或 `condition: SlConditionNode` 进行仅本次生效的覆盖试算（校验失败返回 `400` + `details`）。
  - 返回 `GeneralSlEvaluationResult`（含 `decision`、`captureId`、`source`、`questType`、`questId`、`reason`、`applicableRuleIds`、`matchedRuleIds`、`matchedRuleNames`、`matchedDropIndices`、`warnings`）。

### 4.11 装备洗练（杂项）

- `GET /api/v1/reappraisal/status` 返回 `active`、`message`、`blocked`、`tickets`、`cost`、`items`、`plan`、`lastItem`、`history` 和累计消耗 `spent`。换装两侧分别提供 `key`、`side`、`current`、可洗槽位 `slot`（从 1 开始，0 表示不可洗）和 `choices`（词条号 `no`、名称、最高品质描述与可选品质）。`key` 是当前视图的临时标识，须原样回传。
- `POST /api/v1/reappraisal/start` 请求示例为 `{"key":"从状态中取得的装备标识","targets":[111,161],"minQuality":3,"maxAttempts":10,"reserve":0}`。按任一词条号和最低品质 1–3 匹配。最多 1–999 次，保留镜片数非负。启动会消耗游戏内镜片，命中后始终停下，由玩家在游戏内手动确定。无效目标、已有待确认结果、余额不足或任务冲突时拒绝启动。
- `POST /api/v1/reappraisal/stop` 停止后续点击，不取消已发出的抽取。开始、停止成功均返回同一状态结构。记录仅保存在内存中，下一次成功启动时重置。
- 本组端点限制浏览器来源为 Tauri 本地窗口和控制台本地开发地址。可从本地工具直接访问。游戏调用和校验见[再鉴定接口](../knowledge/equipment-reappraisal.md)。

### 4.12 活动自动开荒（Event Clearing）

控制台在 Alicia 中展示活动目录和开荒状态。每次启动只传一个活动，多个活动由控制台按列表顺序调用。仅当同一连接上已确认的 `runSeq` 与 `targetEventId` 均匹配且状态变为 `Completed` 时才继续下一项。该状态表示本轮结束，具体原因见 `stopReason`。

首期完整适配 `StoryEvent`（`EventType.Story = 3`），仅执行**首通开荒**（不做扫荡、不做活动任务领奖、不自动换队、不花钻、不自动喝体力药）。与 `dailyRoutine` / `rewardClaim` / `abyssNav` / `reappraisal` 及通用 SL 互斥。

- `GET /api/v1/event-clearing/status`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 返回 `EventClearingStatusDto`：`{ status, runSeq, statusMessage, skipStory, targetEventId, targetEventName, targetEventType, currentStageName, clearedBattlesThisRun, clearedStoriesThisRun, blockedByGeneralSl, stopReason, recentActivities }`。
- `GET /api/v1/event-clearing/events`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 基于登录预加载的主表（`MEvents` / `MEventBanners` / `MEventStoryStages`）与 `UserData.StoryEventDataStore.GetStatus` 实时计算当前展示期活动及首通进度（任意登录场景可读，未登录就绪时 `ready: false`）。
  - 返回 `EventClearingCatalogResponse`：`{ ready, serverTimeText, events: [{ eventId, type, typeName, name, phase, openAt, endAt, closeAt, supported, isFeatureUnlocked, isJoined, canStart, unavailableReason, progress }] }`。
    - `phase` 取值：`"opening" | "receivingPeriod" | "closed"`。
    - `progress` 含 `{ total, cleared, unCleared, unseen, unreleased, storyTotal, storyCleared, battleTotal, battleCleared, pendingUnlockedBattles, pendingUnlockedStories }`。
- `PUT /api/v1/event-clearing/settings`
  - 仅支持 `PUT`（其他方法返回 `405`）。
  - 请求体：`{ "skipStory"?: bool }`（空体视为空补丁；非对象或非布尔返回 `400`）。`skipStory` 默认为 `false`（仅接管战斗关卡，遇剧情安全暂停/结束）。
  - 返回更新后的 `EventClearingStatusDto`。
- `POST /api/v1/event-clearing/start`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体：`{ "eventId": 300008, "skipStory"?: bool }`（`eventId` 必须为正整数，否则返回 `400`；`skipStory` 可选，提供时持久化写入配置）。
  - 响应：
    - `200` 成功启动，返回 `EventClearingStatusDto`（`runSeq` 递增）；
    - `400` 活动不存在、模板暂不支持、处于报酬领取期间、功能未解锁或已全部首通；
    - `409 Conflict` 通用 SL 已启用（提示手动关闭通用 SL）或已有其他自动化流程运行中；
    - `503 Service Unavailable` 游戏主表/用户数据尚未就绪。
- `POST /api/v1/event-clearing/stop`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；幂等停止并返回 `EventClearingStatusDto`。
