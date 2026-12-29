import { expect, test, type Page } from "@playwright/test";

async function connect(page: Page, width = 630, withEvents = false) {
  await page.setViewportSize({ width, height: 850 });
  await page.addInitScript(() => {
    Object.defineProperty(screen, "availWidth", { value: 1920 });
    localStorage.setItem("theme", "game");
  });
  const dailyTasks = [
    ["homeGifts", "主页小人礼物"],
    ["idleRewards", "挂机箱"],
    ["freeGems", "每日免费钻"],
    ["unionRequest", "自动势力塔"],
    ["encounterQuest", "自动探索"],
    ["disaster", "自动灾厄"],
  ].map(([key, label]) => ({ key, label }));
  const rewardTasks = [
    { key: "mission", label: "领取任务栏" },
    { key: "presentBox", label: "领取邮件" },
  ];
  const automation = {
    status: "Idle",
    currentFlow: "",
    lastFlow: "",
    currentTask: "",
    runSeq: 0,
    hasDailyCheckpoint: false,
    dailyCheckpoint: null as null | {
      flow: string;
      currentTask: string | null;
      returningHomeAtEnd: boolean;
      remainingTasks: string[];
      completedTasks: string[];
      summaryNotes: string[];
      interruptedStatus: string;
      reason: string;
      interruptedAtUtc: string;
    },
    tasks: Object.fromEntries([...dailyTasks, ...rewardTasks].map((t) => [t.key, true])),
    completedTasks: [] as string[],
    autoDismissPopupsEnabled: false,
    recentActivities: [] as { id: number; message: string; kind?: string; timestampUtc?: string }[],
  };
  const eventClearing = {
    status: "Idle", runSeq: 0, skipStory: false, targetEventId: null as number | null,
    blockedByGeneralSl: false, statusMessage: "就绪", stopReason: "",
  };
  const events = [
    { eventId: 300008, name: "过不完的除夕～前线基地的未了心愿～", phase: "opening", canStart: true },
    { eventId: 600004, name: "第4届幸运箱", phase: "receivingPeriod", canStart: false },
    { eventId: 300009, name: "复刻活动", phase: "opening", canStart: true },
    { eventId: 300010, name: "已通关活动", phase: "opening", canStart: false, unavailableReason: "所有关卡已首通" },
    { eventId: 300011, name: "未解锁活动", phase: "opening", canStart: false, unavailableReason: "功能尚未解锁" },
  ];
  const status = {
    eventClearing: withEvents ? eventClearing : undefined,
    abyssSl: { enabled: false, state: "Idle", defeatProtectionEnabled: true },
    generalSl: {
      enabled: false,
      state: "Idle",
      statusMessage: "空闲",
      isBattleActive: false,
      activeEngine: null as string | null,
      activeQuestType: null as number | null,
      activeQuestId: null as number | null,
      isCombatTimeFrozen: false,
      hasCondition: false,
      ruleCount: 0,
      enabledRuleCount: 0,
      totalEvaluatedCount: 0,
      totalKeepCount: 0,
      totalRerollCount: 0,
      totalPassThroughCount: 0,
      totalDefeatTriggeredCount: 0,
      totalRetryClickedCount: 0,
      lastEvaluation: null,
    },
    abyssNav: { enabled: false, state: "idle", enableSmartTripleTicket: true, tripleTicketStartFloor: 90 },
    loot: { captureEnabled: true, recentCount: 500 },
    automation,
  };
  let generalConditionRaw = '{"schemaVersion":1,"updatedAtUtc":"2026-12-27T00:00:00Z","condition":null}';
  const generalRuleRaws: Array<{ id: string; raw: string; enabled: boolean }> = [];
  let generalSeq = 1;
  const syncGeneralCounts = () => {
    status.generalSl.ruleCount = generalRuleRaws.length;
    status.generalSl.enabledRuleCount = generalRuleRaws.filter((r) => r.enabled).length;
    status.generalSl.hasCondition = status.generalSl.enabledRuleCount > 0;
  };
  const generalRulesDocRaw = () =>
    '{"schemaVersion":2,"updatedAtUtc":"2026-12-27T00:00:01Z","rules":[' +
    generalRuleRaws.map((r) => r.raw).join(",") +
    "]}";
  const stamp = "2026-12-23T09:20:11Z";
  const logs = ["每日免费钻", "未找到任务", "领取邮件失败"].map((message, i) => ({
    id: i + 1,
    timestampUtc: stamp,
    message,
    level: ["info", "warn", "error"][i],
  }));
  const writes: [string, unknown][] = [];
  const wash = {
    active: false, tickets: 12, cost: 1, plan: null, history: [], spent: 0, message: "",
    items: ["候选", "当前"].map((side, i) => ({
      key: "weapon-" + i, side, name: "深蚀步枪", rank: 5, stat: "攻击", value: 994, slot: 3,
      current: ["深蚀之权能 · 枪", "攻击提升 15%", "防御提升 12%"],
      choices: [
        { no: 111, name: "攻击提升", description: "攻击提升【14～15%】", qualities: [1,2,3] },
        { no: 161, name: "攻击提升", description: "暴击时，15秒内自身攻击提升【19～20%】", qualities: [1,2,3] },
      ],
    })),
  };
  await page.route("**/api/v1/**", (route) => {
    const req = route.request(),
      url = new URL(req.url());
    const key = url.pathname.slice(8);
    const body = req.postDataJSON();
    const rawBody = req.postData();
    if (req.method() !== "GET") {
      writes.push([
        key,
        (key === "general-sl/condition" || key.startsWith("general-sl/rules")) && rawBody ? rawBody : body,
      ]);
    }
    const reply = (json: unknown) => route.fulfill({ headers: { "Access-Control-Allow-Origin": "*" }, json });
    const replyRaw = (raw: string) =>
      route.fulfill({
        headers: { "Access-Control-Allow-Origin": "*" },
        contentType: "application/json",
        body: raw,
      });
    switch (key) {
      case "event-clearing/events":
        return reply({ ready: true, events });
      case "event-clearing/settings":
        return reply(Object.assign(eventClearing, body));
      case "event-clearing/start":
        eventClearing.runSeq++;
        return reply(Object.assign(eventClearing, {
          status: "Running", targetEventId: body.eventId, statusMessage: "自动战斗进行中", stopReason: "",
        }));
      case "event-clearing/stop":
        return reply(Object.assign(eventClearing, { status: "Stopped", stopReason: "手动停止" }));
      case "reappraisal/status":
        return reply(wash);
      case "reappraisal/start":
        wash.active = true;
        wash.plan = body;
        return reply(wash);
      case "reappraisal/stop":
        wash.active = false;
        return reply(wash);
      case "health":
        return reply({ ok: true, apiVersion: 1, pluginName: "IfYouGazeLongIntoAbyss3" });
      case "status":
        return reply(status);
      case "catalog":
        return reply({ dailyTasks, rewardTasks, presetItems: [] });
      case "catalog/resolve-item":
        return reply({ name: "炎之弓", contentType: 70 });
      case "abyss-sl/rules":
        return reply({ nether1: [], nether2: [] });
      case "abyss-sl/settings":
        return reply(Object.assign(status.abyssSl, body));
      case "general-sl/status":
        return reply(status.generalSl);
      case "general-sl/settings":
        return reply(Object.assign(status.generalSl, body));
      case "general-sl/abort":
        status.generalSl.state = "Idle";
        return reply(status.generalSl);
      case "general-sl/condition":
        if (req.method() === "GET") return replyRaw(generalConditionRaw);
        if (req.method() === "DELETE") {
          status.generalSl.hasCondition = false;
          generalConditionRaw = '{"schemaVersion":1,"updatedAtUtc":"2026-12-27T00:00:02Z","condition":null}';
          return replyRaw(generalConditionRaw);
        }
        status.generalSl.hasCondition = true;
        generalConditionRaw =
          '{"schemaVersion":1,"updatedAtUtc":"2026-12-27T00:00:01Z","condition":' +
          rawBody!.slice(rawBody!.indexOf('{"type"'), -1) +
          "}";
        return replyRaw(generalConditionRaw);
      case "general-sl/rules":
        if (req.method() === "GET") return replyRaw(generalRulesDocRaw());
        if (req.method() === "POST" && rawBody) {
          const id = "g" + generalSeq++;
          const raw = rawBody.replace('"id":""', `"id":"${id}"`);
          generalRuleRaws.push({ id, raw, enabled: Boolean(body?.enabled) });
          syncGeneralCounts();
          return route.fulfill({
            status: 201,
            headers: { "Access-Control-Allow-Origin": "*" },
            contentType: "application/json",
            body: raw,
          });
        }
        return reply({});
      case "automation/settings":
        if ("autoDismissPopups" in body) automation.autoDismissPopupsEnabled = body.autoDismissPopups;
        else Object.assign(automation.tasks, body);
        return reply(automation);
      case "automation/start":
        automation.status = "Running";
        automation.currentFlow = body.flow === "dailyRoutine" ? "DailyRoutine" : "RewardClaim";
        automation.lastFlow = automation.currentFlow;
        automation.recentActivities.push({ id: ++automation.runSeq, message: "执行 " + body.flow });
        return reply(automation);
      case "automation/stop":
        automation.status = "Stopped";
        automation.currentFlow = "";
        return reply(automation);
      case "automation/resume":
        automation.hasDailyCheckpoint = false;
        automation.dailyCheckpoint = null;
        automation.status = "Running";
        automation.currentFlow = "DailyRoutine";
        automation.lastFlow = "DailyRoutine";
        automation.recentActivities.push({ id: ++automation.runSeq, kind: "flow_resumed", message: "从断点继续执行" });
        return reply(automation);
      case "automation/discard":
        automation.hasDailyCheckpoint = false;
        automation.dailyCheckpoint = null;
        automation.status = "Idle";
        automation.currentFlow = "";
        return reply(automation);
      case "logs/clear":
        logs.length = 0;
        return reply({ items: [], totalBuffered: 0, latestId: 3 });
      case "logs": {
        const q = url.searchParams;
        const items = logs.filter(
          (l) =>
            l.id > Number(q.get("afterId")) &&
            (q.get("level") === "all" || q.get("level") === l.level) &&
            l.message.includes(q.get("search") || ""),
        );
        return reply({ totalBuffered: logs.length, latestId: logs.at(-1)?.id ?? 3, items });
      }
      case "abyss-nav/map":
        return reply({
          available: true,
          mode: "nether1",
          floorLevel: 91,
          currentNodeKey: "91:1",
          startFloorLevel: 91,
          maxTotalFloorSize: 2,
          visitedNodeKeys: [],
          telemetry: null,
          nodes: [
            {
              nodeKey: "91:1",
              mapFloorId: 1,
              extendId: 0,
              floorLevel: 91,
              floorIndex: 0,
              floorPosition: 0,
              rawFloorType: 1,
              nodeType: "battle",
              isUnlocked: true,
              isVisited: false,
              isCurrent: true,
              codeDropRatio: null,
              nextKeys: ["92:1"],
              detailSummary: "普通敌人",
              eventId: null,
              eventOptions: [],
              shopItems: [],
            },
            {
              nodeKey: "92:1",
              mapFloorId: 2,
              extendId: 0,
              floorLevel: 92,
              floorIndex: 0,
              floorPosition: 0,
              rawFloorType: 2,
              nodeType: "battleBoss",
              isUnlocked: false,
              isVisited: false,
              isCurrent: false,
              codeDropRatio: null,
              nextKeys: [],
              detailSummary: "首领",
              eventId: null,
              eventOptions: [],
              shopItems: [],
            },
          ],
          plan: null,
          error: null,
        });
      case "loot/recent":
        return reply({
          items: [
            {
              captureId: 10,
              source: "Nether2",
              capturedAtUtc: stamp,
              floorLevel: 45,
              drops: [{ name: "透镜", amount: 2, contentId: 110001, rarity: 3 }],
            },
          ],
        });
      default: {
        const gMatch = /^general-sl\/rules\/([^/]+)(\/enabled|\/copy)?$/.exec(key);
        if (gMatch) {
          const id = decodeURIComponent(gMatch[1]);
          const sub = gMatch[2];
          const idx = generalRuleRaws.findIndex((r) => r.id === id);
          if (idx < 0) return route.fulfill({ status: 404, headers: { "Access-Control-Allow-Origin": "*" }, json: { error: "Not found" } });
          if (sub === "/enabled" && req.method() === "PATCH") {
            const nextEnabled = Boolean(body?.enabled);
            generalRuleRaws[idx].enabled = nextEnabled;
            generalRuleRaws[idx].raw = generalRuleRaws[idx].raw.replace(
              /"enabled":(true|false)/,
              `"enabled":${nextEnabled}`,
            );
            syncGeneralCounts();
            return replyRaw(generalRuleRaws[idx].raw);
          }
          if (sub === "/copy" && req.method() === "POST") {
            const newId = "g" + generalSeq++;
            const orig = generalRuleRaws[idx];
            const copiedRaw = orig.raw
              .replace(`"id":"${orig.id}"`, `"id":"${newId}"`)
              .replace(/"name":"([^"]*)"/, `"name":"$1 (副本)"`);
            generalRuleRaws.push({ id: newId, raw: copiedRaw, enabled: orig.enabled });
            syncGeneralCounts();
            return route.fulfill({
              status: 201,
              headers: { "Access-Control-Allow-Origin": "*" },
              contentType: "application/json",
              body: copiedRaw,
            });
          }
          if (!sub && req.method() === "PUT" && rawBody) {
            generalRuleRaws[idx] = { id, raw: rawBody, enabled: Boolean(body?.enabled) };
            syncGeneralCounts();
            return replyRaw(rawBody);
          }
          if (!sub && req.method() === "DELETE") {
            generalRuleRaws.splice(idx, 1);
            syncGeneralCounts();
            return reply({ ok: true, deletedId: id });
          }
        }
        return reply({});
      }
    }
  });
  await page.goto("/");
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();
  return { writes, logs, automation, eventClearing, events, generalSl: status.generalSl };
}
const button = (page: Page, name: string) => page.getByRole("button", { name, exact: true });
const nav = (page: Page) => page.getByRole("navigation", { name: "主导航" });
const tab = (page: Page, name: string) => nav(page).getByRole("button", { name, exact: true });

test("misc selects a specific equipment side and starts once with remembered limits", async ({ page }) => {
  const { writes } = await connect(page, 960);
  await expect(tab(page, "杂项").locator("img")).toHaveAttribute("src", /Common_Footer_Gacha_Normal/);
  await tab(page, "杂项").click();
  await expect(page.getByRole("heading", { name: "杂项" })).toBeVisible();
  await expect(page.getByRole("region", { name: "通用 SL", exact: true })).toBeVisible();
  await expect(tab(page, "杂项").locator("img")).toHaveAttribute("src", /Common_Footer_Gacha_Selected/);
  await expect(button(page, "开始洗练")).toHaveCount(0);
  await button(page, "候选 · 深蚀步枪").click();
  await expect(button(page, "开始洗练")).toBeDisabled();
  await page.getByRole("button", { name: /#161/ }).click();
  await button(page, "当前 · 深蚀步枪").click();
  await expect(button(page, "开始洗练")).toBeDisabled();
  await page.getByRole("button", { name: /#161/ }).click();
  await page.getByRole("button", { name: /#111/ }).click();
  await page.getByLabel("最低品质").selectOption("2");
  await expect(page.getByLabel("命中后")).toHaveCount(0);
  await page.getByLabel("最多次数").fill("17");
  await page.getByLabel("保留镜片").fill("12");
  await expect(button(page, "开始洗练")).toBeDisabled();
  await page.getByLabel("保留镜片").fill("9");
  await page.setViewportSize({ width: 580, height: 560 });
  const card = page.getByRole("region", { name: "装备洗练" });
  expect(await card.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
  await button(page, "开始洗练").click();
  await expect(button(page, "确认消耗并开始")).toHaveCount(0);
  await button(page, "停止洗练").click();
  await expect(button(page, "开始洗练")).toBeVisible();
  expect(writes).toEqual([
    ["reappraisal/start", { key: "weapon-1", targets: [111,161], minQuality: 2, maxAttempts: 3, reserve: 9 }],
    ["reappraisal/stop", null],
  ]);
  await expect(page.getByLabel("最多次数")).toHaveValue("17");
  await page.getByLabel("最多次数").fill("0");
  await page.reload();
  await button(page, "候选 · 深蚀步枪").click();
  await expect(page.getByLabel("最多次数")).toHaveValue("17");
  await expect(page.getByLabel("保留镜片")).toHaveValue("9");
  await expect(button(page, "开始洗练")).toBeDisabled();
});

test("home keeps the transparent sprite and monitor to the left of both actions and switches", async ({
  page,
}) => {
  await connect(page);
  await expect(page.getByRole("heading", { name: "…深渊也在凝视着你" })).toBeVisible();
  const sprite = button(page, "切换像素小人");
  const monitor = page.getByRole("region", { name: "运行监控" });
  const daily = button(page, "一键做日常");
  const rewards = button(page, "一键领奖励");
  const switches = page.locator(".iy-home .ac-switches");
  await sprite.hover();
  await expect(sprite).toHaveCSS("background-image", "none");
  await expect(sprite).toHaveCSS("background-color", "rgba(0, 0, 0, 0)");
  await expect(daily).toHaveClass(/ac-outline/);
  await expect(rewards).toHaveClass(/ac-cta/);
  for (const [width, height] of [[580, 560], [630, 1050], [800, 850], [960, 850]]) {
    await page.setViewportSize({ width, height });
    await expect(monitor).toBeInViewport({ ratio: 1 });
    await expect(switches).toBeInViewport({ ratio: 1 });
    const [character, feed, first, second, toggles] = await Promise.all(
      [sprite, monitor, daily, rewards, switches].map(async (el) => (await el.boundingBox())!),
    );
    expect(character.y + character.height).toBeLessThanOrEqual(feed.y);
    expect(Math.max(character.x + character.width, feed.x + feed.width)).toBeLessThan(
      Math.min(first.x, second.x, toggles.x),
    );
    expect(first.y + first.height).toBeLessThan(second.y);
    expect(second.y + second.height).toBeLessThan(toggles.y);
  }
});

test("a long task history scrolls inside the monitor at the minimum window size", async ({ page }) => {
  const { automation } = await connect(page, 580);
  await page.setViewportSize({ width: 580, height: 560 });
  for (let id = 1; id <= 40; id++) automation.recentActivities.push({ id, message: "任务记录 " + id });
  automation.runSeq = 40;
  await button(page, "一键做日常").click();
  const monitor = page.getByRole("region", { name: "运行监控" });
  const latest = monitor.getByText("执行 dailyRoutine");
  await expect(monitor).toBeInViewport({ ratio: 1 });
  await expect(latest).toBeInViewport();
  await monitor.locator(".iy-stream").evaluate((el) => (el.scrollTop = 0));
  await expect(latest).not.toBeInViewport();
  await button(page, "回到最新").click();
  await expect(latest).toBeInViewport();
  await expect(page.locator(".iy-home .ac-switches")).toBeInViewport({ ratio: 1 });
});

test("navigation follows half-screen, stacked and bottom layouts without displacing the content", async ({
  page,
}) => {
  await connect(page, 960);
  const rail = page.locator(".iy-navigation");
  await expect(rail).toHaveAttribute("data-mode", "row");
  await expect(tab(page, "Abyss Copilot")).toBeVisible();
  await expect(nav(page).getByRole("button")).toHaveCount(5);
  await expect
    .poll(() =>
      nav(page)
        .locator("img")
        .evaluateAll((imgs) => imgs.map((n) => (n as HTMLImageElement).naturalWidth)),
    )
    .toEqual([58, 61, 52, 568]);
  await expect(page.locator(".iy-sprite img")).toBeVisible();
  await page.setViewportSize({ width: 800, height: 850 });
  await expect(rail).toHaveAttribute("data-mode", "stack");
  await tab(page, "Abyss Copilot").click();
  const node = page.getByRole("button", { name: /91 层.*第 1 个节点/ });
  await node.click();
  await page.setViewportSize({ width: 630, height: 850 });
  await expect(nav(page)).toBeHidden();
  const chart = page.getByRole("region", { name: "地图透视" });
  const before = await chart.boundingBox();
  const trigger = button(page, "展开底部导航");
  const arrow = trigger.locator(":scope > :first-child");
  const original = await arrow.boundingBox();
  // Work area ends at y=843, seven pixels above the client bottom.
  await rail.evaluate((el) => el.style.setProperty("--nav-inset", "8px"));
  const base = await trigger.evaluate((el) =>
    el.getBoundingClientRect().bottom - parseFloat(getComputedStyle(el, "::before").bottom),
  );
  expect(base).toBe(842);
  expect((await arrow.boundingBox())!.y).toBeLessThan(original!.y);
  await page.mouse.move(315, 849);
  await expect(nav(page)).toBeVisible();
  await nav(page).hover();
  const menu = (await nav(page).boundingBox())!;
  expect(menu.y + menu.height).toBeLessThanOrEqual(842);
  expect(await chart.boundingBox()).toEqual(before);
  await page.mouse.move(100, 100);
  await expect(nav(page)).toBeHidden();
  await rail.evaluate((el) => el.style.removeProperty("--nav-inset"));
  expect(await arrow.boundingBox()).toEqual(original);
  await trigger.focus();
  await page.keyboard.press("Enter");
  await expect(tab(page, "Abyss Copilot")).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(nav(page)).toBeHidden();
  await trigger.click();
  await tab(page, "Alicia").click();
  await expect(nav(page)).toBeHidden();
  await trigger.click();
  await tab(page, "Abyss Copilot").click();
  await expect(node).toHaveAttribute("aria-pressed", "true");
});

test("Alicia orders daily tasks down each column and keeps the event list scrollable", async ({ page }) => {
  await connect(page, 960, true);
  await tab(page, "Alicia").click();
  await page.setViewportSize({ width: 580, height: 850 });
  const daily = page.getByRole("region", { name: "日常任务" }).getByRole("checkbox");
  await expect(daily).toHaveCount(6);
  const boxes = await daily.evaluateAll(nodes => nodes.map(n => n.getBoundingClientRect().toJSON()));
  expect(boxes[0].x).toBe(boxes[2].x);
  expect(boxes[0].x).toBeLessThan(boxes[3].x);
  expect(boxes[0].y).toBeLessThan(boxes[1].y);
  expect(boxes[1].y).toBeLessThan(boxes[2].y);
  expect(boxes.slice(0, 3).map(b => b.y)).toEqual(boxes.slice(3).map(b => b.y));
  const card = page.getByRole("region", { name: "活动开荒" });
  const list = card.getByRole("group", { name: "活动列表" });
  await expect(list.getByRole("checkbox")).toHaveCount(5);
  await expect(list.getByLabel(/第4届幸运箱/)).toBeDisabled();
  await expect(list.getByLabel(/已通关活动/)).toBeDisabled();
  await expect(list.getByText("领奖期")).toBeVisible();
  expect(await list.evaluate(el => el.scrollHeight > el.clientHeight)).toBe(true);
  expect(await card.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
  expect((await list.boundingBox())!.width).toBeGreaterThan((await card.boundingBox())!.width * 0.6);
  await expect(button(page, "开始开荒")).toBeDisabled();
});

test("event clearing queues in catalog order across pages and stops manually", async ({ page }) => {
  const { writes, eventClearing, generalSl } = await connect(page, 960, true);
  await tab(page, "Alicia").click();
  await expect(page.locator("#event-hint")).toHaveCount(0);
  await expect(page.getByText(/与通用 SL 互斥|请等待通用 SL 结束后再启动/)).toHaveCount(0);
  await page.getByLabel(/复刻活动/).check();
  await page.getByLabel(/过不完的除夕/).check();
  await page.getByLabel("跳过剧情").click();
  await expect(page.getByLabel("跳过剧情")).toBeChecked();
  await button(page, "开始开荒").click();
  await expect(page.getByLabel("跳过剧情")).toBeDisabled();
  await expect(page.getByText("待执行", { exact: true })).toBeVisible();
  // Simulate battle state / legacy stale blockedByGeneralSl while general SL is off and idle.
  generalSl.isBattleActive = true;
  eventClearing.blockedByGeneralSl = true;
  await page.waitForResponse(r => r.url().endsWith("/api/v1/status"));
  await expect(page.locator("#event-hint")).toHaveCount(0);
  await expect(page.getByText(/请等待通用 SL 结束后再启动|与通用 SL 互斥/)).toHaveCount(0);
  await expect(button(page, "一键领奖励")).toBeDisabled();
  await tab(page, "主页").click();
  await expect(button(page, "一键做日常")).toBeDisabled();
  generalSl.isBattleActive = false;
  eventClearing.blockedByGeneralSl = false;
  eventClearing.status = "Completed";
  await expect.poll(() => eventClearing.targetEventId).toBe(300009);
  await tab(page, "Alicia").click();
  await button(page, "停止开荒").click();
  await expect(button(page, "开始开荒")).toBeVisible();
  await expect(page.locator("#event-hint")).toHaveCount(0);
  expect(writes).toEqual([
    ["event-clearing/settings", { skipStory: true }],
    ["event-clearing/start", { eventId: 300008, skipStory: true }],
    ["event-clearing/start", { eventId: 300009, skipStory: true }],
    ["event-clearing/stop", null],
  ]);
});

test("a completion from a different run never starts the remaining events", async ({ page }) => {
  const { writes, eventClearing } = await connect(page, 960, true);
  await tab(page, "Alicia").click();
  await page.getByLabel(/过不完的除夕/).check();
  await page.getByLabel(/复刻活动/).check();
  await button(page, "开始开荒").click();
  await expect(button(page, "停止开荒")).toBeVisible();
  eventClearing.runSeq++;
  eventClearing.status = "Completed";
  await expect(button(page, "开始开荒")).toBeEnabled();
  await page.waitForResponse(r => r.url().endsWith("/api/v1/status"));
  expect(writes).toEqual([["event-clearing/start", { eventId: 300008, skipStory: false }]]);
});

test("general SL prevents starting and a halted run cannot advance the queue", async ({ page }) => {
  const { writes, automation, eventClearing, generalSl } = await connect(page, 960, true);
  generalSl.enabled = true;
  await tab(page, "Alicia").click();
  await page.getByLabel(/过不完的除夕/).check();
  await page.getByLabel(/复刻活动/).check();
  await expect(page.locator("#event-hint")).toContainText("通用 SL 已开启");
  await expect(button(page, "开始开荒")).toBeDisabled();
  generalSl.enabled = false;
  await expect(page.locator("#event-hint")).toHaveCount(0);
  await button(page, "开始开荒").click();
  await expect(button(page, "停止开荒")).toBeVisible();
  Object.assign(eventClearing, { status: "Halted", stopReason: "开荒已中止", blockedByGeneralSl: true });
  await expect(page.getByText(/开荒已中止/)).toBeVisible();
  await expect(page.locator("#event-hint")).toContainText("请等待通用 SL 结束后再启动。");
  await expect(button(page, "开始开荒")).toBeDisabled();
  eventClearing.blockedByGeneralSl = false;
  generalSl.state = "WaitingForRetry";
  await expect(page.locator("#event-hint")).toContainText("请等待通用 SL 结束后再启动。");
  await expect(button(page, "开始开荒")).toBeDisabled();
  generalSl.state = "Idle";
  eventClearing.status = "Completed";
  await expect(page.locator("#event-hint")).toHaveCount(0);
  await expect(button(page, "开始开荒")).toBeEnabled();
  automation.status = "Running";
  await expect(page.locator("#event-hint")).toContainText("请先停止日常或领奖任务。");
  await expect(button(page, "开始开荒")).toBeDisabled();
  expect(writes).toEqual([["event-clearing/start", { eventId: 300008, skipStory: false }]]);
});

test("Alicia task patches, mutual exclusion, stop, monitor and abyss settings share live state", async ({
  page,
}) => {
  const { writes } = await connect(page, 960);
  await tab(page, "Alicia").click();
  await expect(page.getByRole("checkbox")).toHaveCount(8);
  await page.getByLabel("每日免费钻").click();
  await expect(page.getByLabel("每日免费钻")).not.toBeChecked();
  await page.getByRole("switch", { name: "自动关闭弹窗" }).click();
  await expect(page.getByRole("switch", { name: "自动关闭弹窗" })).toBeChecked();
  await tab(page, "主页").click();
  await button(page, "一键做日常").click();
  await expect(page.getByText("执行 dailyRoutine")).toBeVisible();
  await expect(button(page, "一键领奖励")).toBeDisabled();
  await tab(page, "Alicia").click();
  await expect(page.getByLabel("每日免费钻")).not.toBeChecked();
  await button(page, "停止日常").click();
  await button(page, "一键领奖励").click();
  await tab(page, "主页").click();
  await button(page, "停止领奖励").click();
  await page.getByRole("switch", { name: "深渊 SL" }).click();
  await expect(page.getByText("透镜 × 2")).toBeVisible();
  await tab(page, "Abyss Copilot").click();
  await expect(page.getByRole("switch", { name: "自动 SL" })).toBeChecked();
  expect(writes).toEqual([
    ["automation/settings", { freeGems: false }],
    ["automation/settings", { autoDismissPopups: true }],
    ["automation/start", { flow: "dailyRoutine" }],
    ["automation/stop", null],
    ["automation/start", { flow: "rewardClaim" }],
    ["automation/stop", null],
    ["abyss-sl/settings", { enabled: true }],
  ]);
});

test("log cursor, level and search remain separate from captures and local SL conditions", async ({
  page,
}) => {
  const { logs, writes } = await connect(page, 960);
  await tab(page, "日志").click();
  await expect(page.locator(".iy-logrow")).toHaveCount(3);
  logs.push({ ...logs[0], id: 4, message: "新增任务" });
  await button(page, "刷新").click();
  await expect(page.locator(".iy-logrow")).toHaveCount(4);
  await button(page, "WARN").click();
  await expect(page.locator(".iy-logrow")).toHaveCount(1);
  await button(page, "全部").click();
  await page.getByLabel("搜索日志").fill("邮件");
  await expect(page.locator(".iy-logrow")).toHaveText([/领取邮件失败/]);
  await button(page, "清空运行日志").click();
  expect(writes).toHaveLength(0);
  await button(page, "确认清空").click();
  await expect(page.locator(".iy-logrow")).toHaveCount(0);
  await button(page, "捕获记录").click();
  await expect(page.getByText("第二深渊 45 层")).toBeVisible();
  await page.getByLabel("搜索捕获记录").fill("110001");
  await expect(page.getByText("110001")).toBeVisible();
  await tab(page, "杂项").click();
  await expect(page.getByRole("switch", { name: "通用 SL" })).toBeEnabled();
  await page.getByRole("switch", { name: "通用 SL" }).click();
  await expect(page.getByRole("switch", { name: "通用 SL" })).toBeChecked();
  await expect(page.getByRole("button", { name: "保存", exact: true })).toHaveCount(0);
  await button(page, "新建规则").click();
  await button(page, "添加").click();
  await expect(button(page, "+ ID")).toHaveCount(0);
  await expect(button(page, "非")).toHaveCount(0);
  await expect(button(page, "排除物品")).toHaveCount(0);
  await expect(button(page, "装备袋")).toHaveCount(0);
  await expect(button(page, "物品")).toBeVisible();
  await expect(button(page, "条件组")).toBeVisible();
  await page.getByRole("button", { name: "取消添加" }).click();
  await page.getByLabel("规则名称").fill("炎之弓规则");
  await page.getByLabel("物品 ID").fill("9223372036854775807");
  await expect
    .poll(() => writes.some(([k, v]) => k === "general-sl/rules" && String(v).includes("9223372036854775807")))
    .toBe(true);
  await expect(page.getByText("已自动保存")).toBeVisible();
  await page.getByRole("switch", { name: "启用炎之弓规则" }).click();
  await expect(page.getByText("1 / 1 已启用")).toBeVisible();
  await page.getByRole("button", { name: "复制炎之弓规则" }).click();
  await expect(page.getByText("2 / 2 已启用")).toBeVisible();
  await tab(page, "主页").click();
  await expect(page.getByRole("switch", { name: "通用 SL" })).toBeChecked();
  await expect(page.getByText("透镜 × 2")).toBeVisible();
  await page.reload();
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();
  await tab(page, "杂项").click();
  await expect(page.getByText("2 / 2 已启用")).toBeVisible();
  await expect(page.getByLabel("物品 ID").first()).toHaveValue("9223372036854775807");
  await page.getByRole("button", { name: "删除规则" }).first().click();
  await button(page, "确认删除").click();
  await expect(page.getByText("1 / 1 已启用")).toBeVisible();
  expect(writes.map(([k]) => k)).toEqual([
    "logs/clear",
    "general-sl/settings",
    "general-sl/rules",
    "general-sl/rules/g1/enabled",
    "general-sl/rules/g1/copy",
    "general-sl/rules/g1",
  ]);
});

test("daily routine checkpoint renders resume and discard in home and Alicia and posts endpoints", async ({
  page,
}) => {
  const { writes, automation } = await connect(page, 580);
  await page.setViewportSize({ width: 580, height: 560 });

  const setCheckpoint = () => {
    automation.status = "Halted";
    automation.currentFlow = "";
    automation.lastFlow = "DailyRoutine";
    automation.currentTask = "";
    automation.hasDailyCheckpoint = true;
    automation.dailyCheckpoint = {
      flow: "DailyRoutine",
      currentTask: "UnionRequest",
      returningHomeAtEnd: false,
      remainingTasks: ["UnionRequest", "EncounterQuest", "Disaster"],
      completedTasks: ["HomeGifts", "IdleRewards", "FreeGems"],
      summaryNotes: ["主页礼物: 完成"],
      interruptedStatus: "Halted",
      reason: "检测到未识别弹窗",
      interruptedAtUtc: "2026-12-27T09:00:00Z",
    };
  };

  setCheckpoint();
  await page.reload();
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();

  // Both buttons fit side-by-side inside the 580x560 home viewport without clipping or displacing switches.
  const resumeBtn = button(page, "继续日常");
  const discardBtn = button(page, "放弃断点");
  const rewardsBtn = button(page, "一键领奖励");
  const switches = page.locator(".iy-home .ac-switches");
  await expect(resumeBtn).toBeInViewport({ ratio: 1 });
  await expect(discardBtn).toBeInViewport({ ratio: 1 });
  await expect(switches).toBeInViewport({ ratio: 1 });
  const [rb, db, rw] = await Promise.all([resumeBtn, discardBtn, rewardsBtn].map(async (el) => (await el.boundingBox())!));
  expect(Math.abs(rb.y - db.y)).toBeLessThanOrEqual(2);
  expect(rb.x + rb.width).toBeLessThanOrEqual(db.x);
  expect(Math.max(rb.y + rb.height, db.y + db.height)).toBeLessThan(rw.y);

  // Check Alicia shows the checkpoint banner and badge, then click resume.
  await page.setViewportSize({ width: 960, height: 850 });
  await tab(page, "Alicia").click();
  await expect(page.getByText("日常断点 · 停在「自动势力塔」")).toBeVisible();
  await expect(page.getByText("中断原因：检测到未识别弹窗")).toBeVisible();
  await expect(page.getByText("断点", { exact: true })).toBeVisible();
  await expect(page.getByText("待继续")).toHaveCount(2);

  await button(page, "继续日常").click();
  await expect(button(page, "停止日常")).toBeVisible();

  // Simulate halting again and discarding the checkpoint.
  setCheckpoint();
  await page.reload();
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();
  await tab(page, "Alicia").click();
  await button(page, "放弃断点").click();
  await expect(button(page, "一键做日常")).toBeVisible();
  await expect(page.getByText("日常断点 · 停在「自动势力塔」")).toHaveCount(0);

  expect(writes.map(([k]) => k)).toEqual(["automation/resume", "automation/discard"]);
});
