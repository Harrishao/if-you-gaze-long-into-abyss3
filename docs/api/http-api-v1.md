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
状态码：`200 OK` / `201 Created` / `204 No Content` / `400 Bad Request` / `404 Not Found` / `405 Method Not Allowed` / `500 Internal Server Error` / `504 Gateway Timeout`。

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
  - 返回 `{ activeScene, abyssSl, abyssNav, loot, automation }`，其中：
    - `abyssSl` 含开关、状态机状态、是否冻结时间、累计保/重/放行/拦截次数及 `lastEvaluation`；
    - `abyssNav` 为 `AbyssNavStatusSnapshot`（见第 4.6 节）。
- `GET /api/v1/catalog`
  - 返回 `{ modes, rarities, equipmentTypes, battleScopes, presetItems }`。
  - **刻意不含** `rarityOp`、`minBagRank`、`maxBagRank`。
- `GET /api/v1/catalog/resolve-item?contentId=<id>&contentType=<type可选，默认31>`
  - 调用游戏内物品元数据解析器返回 `{ contentType, contentId, name, rarity, rarityLabel, isEquipmentBag, equipmentType, bagRank, isAppraisalLens }`。

### 4.2 深渊 SL 控制
- `PUT /api/v1/abyss-sl/settings`
  - 请求体：`{ "enabled"?: bool, "defeatProtectionEnabled"?: bool }`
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
- `PUT /api/v1/abyss-nav/settings`
  - 仅支持 `PUT`（其他方法返回 `405`）。
  - 请求体（JSON 对象，字段均可选；设置由运行时持久化至插件数据目录 `data/abyss-nav-settings.json`）：
    ```json
    {
      "enabled": true,
      "tripleTicketStartFloor": 90,
      "enableSmartTripleTicket": true,
      "targetFloorLimit": 120
    }
    ```
  - 校验与语义：
    - `tripleTicketStartFloor` 若提供且非 `null`，必须为 `1..500` 的整数，否则返回 `400`。
    - `targetFloorLimit` **严格区分省略与显式 `null`**：
      - 省略该字段（如 `{ "enabled": true }`）：保留原有 `targetFloorLimit`；
      - 显式传入 `null`（`{ "targetFloorLimit": null }`）：清空 `targetFloorLimit`；
      - 传入整数：必须为 `1..500`，否则返回 `400`。
    - `enabled` / `enableSmartTripleTicket` 若提供且非 `null`，必须为布尔值，否则返回 `400`。
  - 返回更新后的 `AbyssNavStatusSnapshot`。
- `POST /api/v1/abyss-nav/pause`
  - 仅支持 `POST`（其他方法返回 `405`）。
  - 请求体（可选）：`{ "reason"?: string }`；省略或为空白时使用默认原因 `"通过 API 暂停自动寻路"`。
  - 立即暂停自动寻路并返回更新后的 `AbyssNavStatusSnapshot`。
- `GET /api/v1/abyss-nav/map?mode=nether1|nether2`
  - 仅支持 `GET`（其他方法返回 `405`）。
  - 查询参数 `mode` 可选；若提供则按 `nether1` / `nether2` 校验（也兼容 `1` / `2`），非法值返回 `400`。
  - 返回 `AbyssMapSnapshot`（含 `available`、`mode`、`floorLevel`、`currentNodeKey`、`startFloorLevel`、`maxTotalFloorSize`、`visitedNodeKeys`、`telemetry`、`nodes`、`plan`、`error`）。
