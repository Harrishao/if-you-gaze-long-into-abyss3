import { expect, test, type Locator, type Page } from "@playwright/test";
import { makeRule, type Rule } from "../src/model";

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem("console.section", "abyss");
    if (!localStorage.getItem("theme")) localStorage.setItem("theme", "game");
  });
});

async function bounds(locator: Locator) {
  await expect(locator).toBeVisible();
  return (await locator.boundingBox())!;
}

async function enter(page: Page, name: string) {
  await page.getByRole("button", { name }).click();
  const switches = page.getByRole("switch");
  const back = await bounds(page.getByRole("button", { name: "返回", exact: true }));
  const panel = await bounds(page.getByRole("region", { name: name === "SL 规则" ? "保留条件" : name }));
  for (let i = 0; i < 3; i++) {
    const sw = await bounds(switches.nth(i));
    expect(sw.y + sw.height).toBeLessThan(back.y);
  }
  expect(back.y + back.height).toBeLessThan(panel.y);
  expect(panel.width).toBeGreaterThan((await bounds(page.locator(".iy-workspace"))).width - 60);
  await expect(page.getByRole("region", { name: "地图透视" })).toHaveCount(0);
}

const fixtures: Record<string, unknown> = {
  health: { ok: true, pluginName: "IfYouGazeLongIntoAbyss3", apiVersion: 1 },
  status: {
    abyssSl: { enabled: true, defeatProtectionEnabled: true, state: "Idle" },
    loot: { captureEnabled: true, statsEnabled: true },
  },
  catalog: {
    rarities: [],
    equipmentTypes: [],
    presetItems: [],
    battleScopes: [
      { value: "any", label: "全部战斗" },
      { value: "normal", label: "仅普通战斗" },
      { value: "strong", label: "仅强敌（含Boss/事件）" },
    ],
  },
  "abyss-sl/rules": { nether1: [{ ...makeRule(), id: "r1", name: "透镜" }], nether2: [] },
  "abyss-nav/map": {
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
  },
  "loot/stats": {
    nether1: {
      totalBattles: 2,
      totalDropAmount: 3,
      highestBagRarityBattles: { none: 0, r: 0, sr: 0, ssr: 1, le: 1, unique: 0 },
      appraisalLensBattles: 1,
      items: [
        {
          key: "bag:1",
          kind: "bag",
          rarity: 4,
          contentId: 210301,
          equipmentType: 1010,
          displayName: "LE 单手剑袋",
          totalAmount: 1,
          updateSeq: 1,
          battleAppearCount: 1,
        },
        {
          key: "item:1",
          kind: "item",
          rarity: 3,
          contentId: 110001,
          equipmentType: null,
          displayName: "SSR 鉴定透镜",
          totalAmount: 2,
          updateSeq: 2,
          battleAppearCount: 1,
        },
      ],
    },
    nether2: {
      totalBattles: 0,
      totalDropAmount: 0,
      highestBagRarityBattles: { none: 0, r: 0, sr: 0, ssr: 0, le: 0, unique: 0 },
      appraisalLensBattles: 0,
      items: [],
    },
    combined: {
      totalBattles: 2,
      totalDropAmount: 3,
      highestBagRarityBattles: { none: 0, r: 0, sr: 0, ssr: 1, le: 1, unique: 0 },
      appraisalLensBattles: 1,
      items: [],
    },
  },
  "catalog/resolve-item": { name: "鉴定透镜" },
};

for (const width of [630, 960]) {
  test(
    "full width navigation keeps the selected node and autosaves rules at " + width + " px",
    async ({ page }) => {
      await page.setViewportSize({ width, height: 1050 });
      const db: Record<"nether1" | "nether2", Rule[]> = {
        nether1: [{ ...makeRule(), id: "r1", name: "透镜" }],
        nether2: [],
      };
      let seq = 2;
      const writes: Array<{ method: string; path: string; body: Partial<Rule> | null }> = [];
      await page.route("**/api/v1/**", (route) => {
        const req = route.request();
        const method = req.method();
        const path = new URL(req.url()).pathname.slice("/api/v1/".length);
        const body = req.postData() ? (JSON.parse(req.postData()!) as Partial<Rule>) : null;
        if (method !== "GET") writes.push({ method, path, body });
        const headers = { "Access-Control-Allow-Origin": "*" };
        if (path === "abyss-sl/rules" && method === "GET") {
          return route.fulfill({ headers, json: { nether1: db.nether1, nether2: db.nether2 } });
        }
        const modeMatch = /^abyss-sl\/rules\/(nether1|nether2)(?:\/([^/]+))?$/.exec(path);
        if (modeMatch) {
          const mode = modeMatch[1] as "nether1" | "nether2";
          const ruleId = modeMatch[2];
          if (method === "POST" && !ruleId && body) {
            const created: Rule = { ...(body as Rule), id: "r" + seq++ };
            db[mode] = [...db[mode], created];
            return route.fulfill({ status: 201, headers, json: created });
          }
          if (method === "PUT" && ruleId && body) {
            const updated: Rule = { ...(body as Rule), id: ruleId };
            db[mode] = db[mode].map((item) => (item.id === ruleId ? updated : item));
            return route.fulfill({ status: 200, headers, json: updated });
          }
        }
        return route.fulfill({
          headers,
          json: fixtures[path] ?? {},
        });
      });
      await page.goto("/");
      await expect(page.getByText("已连接", { exact: true })).toBeVisible();
      const first = page.getByRole("button", { name: /91 层.*第 1 个节点/ });
      await first.click();
      await enter(page, "代码抓取规则");
      await page.getByRole("button", { name: "返回", exact: true }).click();
      await expect(first).toHaveAttribute("aria-pressed", "true");
      await enter(page, "SL 规则");
      await page.getByRole("button", { name: "新建规则" }).click();
      await expect(page.getByRole("button", { name: "保存规则" })).toHaveCount(0);
      await expect(page.getByRole("button", { name: "已保存" })).toHaveCount(0);
      await expect.poll(() => writes.some((w) => w.method === "POST" && w.path === "abyss-sl/rules/nether1")).toBe(true);
      await expect(page.getByLabel("规则名称")).toHaveValue("新建规则");
      await expect(page.getByText("规则集试算")).toHaveCount(0);
      await page.getByLabel("仅强敌").check();
      await expect
        .poll(() =>
          writes.some(
            (w) =>
              w.method === "PUT" &&
              w.path === "abyss-sl/rules/nether1/r2" &&
              w.body?.scope?.battleScope === "strong",
          ),
        )
        .toBe(true);
      await page.getByLabel("规则名称").fill("自动保存规则");
      await page.getByRole("button", { name: "第二深渊" }).click();
      await expect(page.getByText("此深渊还没有保留条件")).toBeVisible();
      await expect
        .poll(() =>
          writes.some(
            (w) =>
              w.method === "PUT" &&
              w.path === "abyss-sl/rules/nether1/r2" &&
              w.body?.name === "自动保存规则" &&
              w.body?.scope?.battleScope === "strong",
          ),
        )
        .toBe(true);
      await page.getByRole("button", { name: "第一深渊" }).click();
      await page.keyboard.press("Escape");
      await expect(first).toHaveAttribute("aria-pressed", "true");
      await enter(page, "SL 规则");
      await expect(page.getByLabel("规则名称")).toHaveValue("自动保存规则");
      await expect(page.getByLabel("仅强敌")).toBeChecked();
    },
  );
}

test("game controls drag once, keep the editor open on picker Escape and follow theme changes", async ({ page }) => {
  await page.setViewportSize({ width: 630, height: 1050 });
  const status = structuredClone(fixtures.status) as { abyssSl: { enabled: boolean } };
  const patches: unknown[] = [];
  await page.route("**/api/v1/**", (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname.slice("/api/v1/".length);
    const headers = { "Access-Control-Allow-Origin": "*" };
    if (path === "abyss-sl/settings") {
      const patch = request.postDataJSON();
      patches.push(patch);
      return route.fulfill({ headers, json: Object.assign(status.abyssSl, patch) });
    }
    return route.fulfill({ headers, json: path === "status" ? status : fixtures[path] ?? {} });
  });
  await page.goto("/");
  const sl = page.getByRole("switch", { name: "自动 SL" });
  await expect(sl).toBeChecked();
  const drag = async (dx: number) => {
    const { x, y, width, height } = await bounds(sl);
    await page.mouse.move(x + width - 12, y + height / 2);
    await page.mouse.down();
    await page.mouse.move(x + width - 12 + dx, y + height / 2, { steps: 5 });
    await expect(sl).toHaveAttribute("data-dragging", "true");
    expect(patches).toEqual([]);
    await page.mouse.up();
  };
  await drag(-7);
  await expect(sl).toBeChecked();
  expect(patches).toEqual([]);
  await drag(-42);
  await expect(sl).not.toBeChecked();
  await sl.press("Space");
  await expect(sl).toBeChecked();
  expect(patches).toEqual([{ enabled: false }, { enabled: true }]);
  await page.getByRole("button", { name: "掉落物列表" }).click();
  await expect(page.locator(".ac-itemrow")).toHaveCount(2);
  await page.getByLabel("仅装备").check();
  await expect(page.locator(".ac-itemrow")).toHaveCount(1);
  await expect(page.locator(".ac-itemrow")).toContainText("单手剑袋");
  await page.getByLabel("仅装备").uncheck();
  await expect(page.locator(".ac-itemrow")).toHaveCount(2);
  await enter(page, "SL 规则");
  await page.getByRole("button", { name: "展开", exact: true }).click();
  const back = page.getByRole("button", { name: "返回", exact: true });
  const op = page.getByLabel("条件组关系");
  await expect(back).toHaveText("");
  await expect(op).toHaveCSS("appearance", "base-select");
  await op.click();
  const selected = page.getByRole("option", { name: "满足任一", selected: true });
  await expect(selected).toBeVisible();
  await expect(selected).toHaveCSS("background-image", /linear-gradient/);
  await page.keyboard.press("Escape");
  await expect(op).toBeVisible();
  await expect(page.locator("select:open")).toHaveCount(0);
  await page.getByRole("button", { name: "添加" }).click();
  await expect(page.getByRole("button", { name: "+ ID", exact: true })).toHaveCount(0);
  await expect(page.getByRole("button", { name: "非", exact: true })).toHaveCount(0);
  await expect(page.getByRole("button", { name: "排除物品", exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "设置" }).click();
  for (const theme of ["亮色", "暗色", "跟随系统", "游戏 UI"]) {
    await page.getByRole("button", { name: theme, exact: true }).click();
    await expect(back).toHaveText(theme === "游戏 UI" ? "" : "返回");
    await expect(op).toHaveCSS("appearance", theme === "游戏 UI" ? "base-select" : "auto");
    await expect(page.getByText("规则集试算")).toHaveCount(0);
    if (theme === "亮色" || theme === "暗色") {
      for (const label of ["装备袋", "物品", "条件组"]) {
        await expect(page.locator(".ac-addline").getByRole("button", { name: label, exact: true })).toHaveCSS(
          "border-top-width",
          "1px",
        );
      }
    }
  }
});

test("settings panel consolidates branding, theme, width ratios, corner snaps and removes map preview", async ({
  page,
}) => {
  await page.setViewportSize({ width: 580, height: 560 });
  await page.route("**/api/v1/**", (route) => route.abort());
  await page.goto("/");
  await expect(page.locator(".ac-brand")).toHaveText("当你凝视深渊时…");
  await expect(page.getByRole("button", { name: "查看示例地图" })).toHaveCount(0);
  const logo = page.locator(".ac-brand-logo");
  const settingsIcon = page.locator(".ac-settings-icon");
  const trigger = page.getByRole("button", { name: "设置" });
  await trigger.click();
  const panel = page.getByRole("dialog", { name: "设置" });
  await expect(panel.getByRole("button", { name: "紧凑 33%" })).toBeVisible();
  await expect(panel.getByRole("button", { name: "宽屏 50%" })).toBeVisible();
  for (const label of ["对齐屏幕左上角", "对齐屏幕右上角", "对齐屏幕左下角", "对齐屏幕右下角"]) {
    await expect(panel.getByRole("button", { name: label })).toBeVisible();
  }
  const slider = (name: string) => panel.getByRole("slider", { name });
  await expect(slider("窗口模糊")).toHaveCount(0);
  await expect(slider("窗口不透明度")).toHaveCount(0);
  await expect(logo).toHaveCSS("filter", "none");
  await expect(settingsIcon).toHaveCSS("filter", "none");
  await slider("地图模糊").fill("30");
  await slider("地图不透明度").fill("23");
  for (const theme of ["亮色", "暗色", "跟随系统"]) {
    await panel.getByRole("button", { name: theme }).click();
    if (theme === "亮色") {
      await expect(logo).toHaveCSS("filter", "invert(1)");
      await expect(settingsIcon).toHaveCSS("filter", "invert(1)");
    } else if (theme === "暗色") {
      await expect(logo).toHaveCSS("filter", "none");
      await expect(settingsIcon).toHaveCSS("filter", "none");
    }
    await slider("窗口模糊").fill("55");
    await slider("窗口不透明度").fill("72");
    await slider("地图模糊").fill("80");
    await slider("地图不透明度").fill("38");
  }
  await page.keyboard.press("Escape");
  await expect(panel).toBeHidden();
  await page.reload();
  await trigger.click();
  await expect(slider("窗口模糊")).toHaveValue("55");
  await expect(slider("窗口不透明度")).toHaveValue("72");
  await panel.getByRole("button", { name: "游戏 UI" }).click();
  await expect(slider("地图模糊")).toHaveValue("30");
  await expect(slider("地图不透明度")).toHaveValue("23");
  await expect(slider("窗口模糊")).toHaveCount(0);
  await expect(page.locator(".ac-window")).toHaveCSS("backdrop-filter", "none");
  await expect(page.locator(".ac-window")).toHaveCSS("background-color", "rgba(0, 0, 0, 0.8)");
  await expect(page.locator(".ac-chart")).toHaveCSS("backdrop-filter", "blur(7.2px)");
  await panel.getByRole("button", { name: "恢复默认" }).click();
  await expect(slider("地图模糊")).toHaveValue("60");
  await expect(slider("地图不透明度")).toHaveValue("10");
  await panel.getByRole("button", { name: "暗色" }).click();
  await expect(slider("地图模糊")).toHaveValue("80");
  await expect(slider("地图不透明度")).toHaveValue("38");
  await expect(page.locator(".ac-stats")).toHaveCSS("box-shadow", "rgba(0, 0, 0, 0.25) 0px 25px 25px 0px");
  await expect(page.locator(".ac-stats")).toHaveCSS("border-top", "1px solid rgba(255, 255, 255, 0.1)");
  await page.mouse.click(20, 120);
  await expect(panel).toBeHidden();
  await expect(page.getByRole("button", { name: "查看示例地图" })).toHaveCount(0);
});

test("map header omits mode switcher and nav config card uses compact game-styled controls at 630 px", async ({
  page,
}) => {
  await page.setViewportSize({ width: 630, height: 1050 });
  const nav = {
    enabled: false,
    state: "idle",
    statusMessage: "",
    activeMode: "nether1",
    tripleTicketStartFloor: 90,
    enableSmartTripleTicket: true,
    targetFloorLimit: null,
    floorLevel: 58,
    erosionPoint: 50,
    maxErosionPoint: 100,
    isErosionAnomalous: false,
    aliveCount: 10,
    partyMemberCount: 10,
    minAliveHpPercent: 90,
    maxAliveHpPercent: 100,
    usedTicket: 1,
    effectiveMultiplier: 1,
    canNetherBoost: true,
    ticketCount: 5,
    availablePlayCount: 5,
    netherGold: 315,
    treasureKey: 0,
    hasFeasiblePlan: false,
    planSummary: null,
  };
  const mapSnapshot = {
    available: true,
    mode: "nether1",
    floorLevel: 58,
    currentNodeKey: "50:1",
    startFloorLevel: 50,
    maxTotalFloorSize: 11,
    visitedNodeKeys: [],
    telemetry: {
      floorLevel: 58,
      floorIndex: 0,
      erosionPoint: 50,
      maxErosionPoint: 100,
      isErosionAnomalous: false,
      erosionSource: "NetherModel",
      partyMembers: Array.from({ length: 10 }, (_, i) => ({
        partyIndex: i,
        characterId: 1000 + i,
        partyPosition: i,
        isAlive: true,
        hpPercent: i === 0 ? 90 : 100,
        power: 10000,
      })),
      aliveCount: 10,
      minAliveHpPercent: 90,
      maxAliveHpPercent: 100,
      avgAliveHpPercent: 99,
      netherGold: 315,
      treasureKey: 0,
      ticketCount: 5,
      freeStack: 0,
      availablePlayCount: 5,
      usedTicket: 1,
      effectiveMultiplier: 1,
      canNetherBoost: true,
      hasErosionReduceCode30024: false,
      hasErosionEnhanceCode40024: false,
      hasResolvedErosionModifiers: true,
      blueNetCount: -7,
      hasBlue5ErosionSkill: false,
      erosionRiseDelta: 0,
      erosionFallDelta: 0,
      diagnostics: [],
    },
    nodes: [
      {
        nodeKey: "50:1",
        mapFloorId: 1,
        extendId: 0,
        floorLevel: 50,
        floorIndex: 0,
        floorPosition: 0,
        rawFloorType: 1,
        nodeType: "battle",
        isUnlocked: true,
        isVisited: false,
        isCurrent: true,
        codeDropRatio: null,
        nextKeys: ["60:1"],
        detailSummary: "",
        eventId: null,
        eventOptions: [],
        shopItems: [],
      },
      {
        nodeKey: "60:1",
        mapFloorId: 1,
        extendId: 0,
        floorLevel: 60,
        floorIndex: 0,
        floorPosition: 0,
        rawFloorType: 2,
        nodeType: "battleBoss",
        isUnlocked: false,
        isVisited: false,
        isCurrent: false,
        codeDropRatio: null,
        nextKeys: [],
        detailSummary: "",
        eventId: null,
        eventOptions: [],
        shopItems: [],
      },
    ],
    plan: null,
    error: null,
  };
  const mapUrls: string[] = [];
  const navPatches: unknown[] = [];
  await page.route("**/api/v1/**", (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const path = url.pathname.slice("/api/v1/".length);
    const headers = { "Access-Control-Allow-Origin": "*" };
    if (path === "status") {
      return route.fulfill({
        headers,
        json: { ...(fixtures.status as Record<string, unknown>), abyssNav: nav },
      });
    }
    if (path === "abyss-nav/map") {
      mapUrls.push(url.pathname + url.search);
      return route.fulfill({ headers, json: mapSnapshot });
    }
    if (path === "abyss-nav/settings") {
      const patch = req.postDataJSON() as Record<string, unknown>;
      navPatches.push(patch);
      Object.assign(nav, patch);
      return route.fulfill({ headers, json: nav });
    }
    return route.fulfill({ headers, json: fixtures[path] ?? {} });
  });

  await page.goto("/");
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();
  await expect(page.locator('.ac-window[data-theme="game"]')).toBeVisible();

  const mapRegion = page.getByRole("region", { name: "地图透视" });
  const telemetry = mapRegion.getByLabel("深渊遥测");
  const telRows = telemetry.locator(".ac-tel-row");
  await expect(telRows).toHaveCount(3);
  await expect(telRows.nth(0)).toContainText("存活 10/10");
  await expect(telRows.nth(0)).toContainText("血量区间 90%–100%");
  await expect(telRows.nth(1)).toContainText("侵蚀 50/100");
  await expect(telRows.nth(1)).toContainText("侵蚀变化补正");
  await expect(telRows.nth(1)).toContainText("上升量+0");
  await expect(telRows.nth(1)).toContainText("下降量+0");
  await expect(telemetry).not.toContainText("蓝净值");
  await expect(telRows.nth(2)).toContainText("倍率 1x");
  await expect(telRows.nth(2)).toContainText("多倍 可用");
  await expect(telRows.nth(2)).toContainText("金币 315");
  await expect(telRows.nth(2)).toContainText("钥匙 0");
  const firstColXs = await Promise.all(
    [0, 1, 2].map(async (i) => (await bounds(telRows.nth(i).locator(".ac-tel-cell").first())).x),
  );
  expect(Math.abs(firstColXs[0] - firstColXs[1])).toBeLessThanOrEqual(1);
  expect(Math.abs(firstColXs[0] - firstColXs[2])).toBeLessThanOrEqual(1);
  await expect(mapRegion.getByRole("group", { name: "深渊模式" })).toHaveCount(0);
  await expect(mapRegion.getByRole("button", { name: "第一深渊" })).toHaveCount(0);
  await expect(mapRegion.getByRole("button", { name: "第二深渊" })).toHaveCount(0);
  await expect.poll(() => mapUrls.length).toBeGreaterThan(0);
  expect(mapUrls.every((u) => u === "/api/v1/abyss-nav/map")).toBe(true);

  const mapTitle = await bounds(mapRegion.getByRole("heading", { name: "地图透视" }));
  const floorRange = await bounds(mapRegion.getByText("50–60 层"));
  const reverseBtn = await bounds(mapRegion.getByRole("button", { name: "反转楼层方向" }));
  const expandBtn = await bounds(mapRegion.getByRole("button", { name: "展开地图" }));
  const headerItems = [mapTitle, floorRange, reverseBtn, expandBtn];
  const titleCenterY = mapTitle.y + mapTitle.height / 2;
  for (const item of headerItems) {
    expect(Math.abs(item.y + item.height / 2 - titleCenterY)).toBeLessThan(8);
  }
  for (let i = 0; i < headerItems.length - 1; i++) {
    expect(headerItems[i].x + headerItems[i].width).toBeLessThanOrEqual(headerItems[i + 1].x + 1);
  }

  const navCard = page.getByLabel("寻路参数");
  await expect(navCard.locator("input")).toHaveCount(0);
  await expect(navCard).not.toContainText("58 层");
  await expect(navCard).not.toContainText("1x");

  const rows = navCard.locator(".ac-navconfig-row");
  await expect(rows).toHaveCount(2);
  const row1Box = await bounds(rows.nth(0));
  const row2Box = await bounds(rows.nth(1));
  expect(row1Box.y + row1Box.height).toBeLessThanOrEqual(row2Box.y + 1);

  const smartToggle = navCard.getByRole("switch", { name: "智能三倍票" });
  await expect(rows.nth(0)).toContainText("智能三倍票");
  await expect(smartToggle).toBeChecked();
  await smartToggle.click();
  await expect(smartToggle).not.toBeChecked();

  await expect(rows.nth(1)).toContainText("第一深渊起点");
  const floorGroup = navCard.getByRole("group", { name: "第一深渊起点" });
  const btn90 = floorGroup.getByRole("button", { name: "90", exact: true });
  const btn100 = floorGroup.getByRole("button", { name: "100", exact: true });

  await expect(btn90).toHaveAttribute("aria-pressed", "true");
  await expect(btn90).toHaveCSS("color", "rgb(22, 42, 63)");
  await expect(btn90).toHaveCSS("transform", "matrix(0.95, 0, 0, 0.95, 0, 0)");
  expect(await btn90.evaluate((el) => getComputedStyle(el).getPropertyValue("--face").trim())).toBe("#fcc800");
  await expect(btn100).toHaveAttribute("aria-pressed", "false");
  await expect(btn100).toHaveCSS("transform", "none");

  await btn100.click();
  await expect(btn100).toHaveAttribute("aria-pressed", "true");
  await expect(btn100).toHaveCSS("color", "rgb(22, 42, 63)");
  await expect(btn100).toHaveCSS("transform", "matrix(0.95, 0, 0, 0.95, 0, 0)");
  expect(await btn100.evaluate((el) => getComputedStyle(el).getPropertyValue("--face").trim())).toBe("#fcc800");
  await expect(btn90).toHaveAttribute("aria-pressed", "false");
  await expect(btn90).toHaveCSS("transform", "none");

  const b90 = await bounds(btn90);
  const b100 = await bounds(btn100);
  expect(b90.x + b90.width).toBeLessThanOrEqual(b100.x);
  expect(navPatches).toEqual([{ enableSmartTripleTicket: false }, { tripleTicketStartFloor: 100 }]);
});
