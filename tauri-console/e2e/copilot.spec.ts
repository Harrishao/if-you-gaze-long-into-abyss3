import { expect, test, type Locator, type Page } from "@playwright/test";
import { makeRule, type Rule } from "../src/model";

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
  expect(panel.width).toBeGreaterThan(page.viewportSize()!.width - 60);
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
  "loot/stats": {},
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
      await page.getByRole("button", { name: "查看示例地图" }).click();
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
      await page.getByLabel("战斗范围").selectOption("strong");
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
      await expect(page.getByLabel("战斗范围")).toHaveValue("strong");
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
  await enter(page, "SL 规则");
  await page.getByRole("button", { name: "展开", exact: true }).click();
  const back = page.getByRole("button", { name: "返回", exact: true });
  const scope = page.getByLabel("战斗范围");
  await expect(back).toHaveText("");
  await expect(scope).toHaveCSS("appearance", "base-select");
  await scope.click();
  const selected = page.getByRole("option", { name: "全部战斗", selected: true });
  await expect(selected).toBeVisible();
  await expect(selected).toHaveCSS("background-image", /linear-gradient/);
  await page.keyboard.press("Escape");
  await expect(scope).toBeVisible();
  await expect(page.locator("select:open")).toHaveCount(0);
  await page.getByRole("button", { name: "窗口主题" }).click();
  for (const theme of ["亮色", "暗色", "跟随系统", "游戏 UI"]) {
    await page.getByRole("button", { name: theme, exact: true }).click();
    await expect(back).toHaveText(theme === "游戏 UI" ? "" : "返回");
    await expect(scope).toHaveCSS("appearance", theme === "游戏 UI" ? "base-select" : "auto");
    await expect(page.getByText("规则集试算")).toHaveCount(0);
  }
});

test("theme panel keeps independent window and map glass settings", async ({ page }) => {
  await page.setViewportSize({ width: 580, height: 560 });
  await page.goto("/");
  const trigger = page.getByRole("button", { name: "窗口主题" });
  await trigger.click();
  const panel = page.getByRole("dialog", { name: "外观" });
  const slider = (name: string) => panel.getByRole("slider", { name });
  await expect(slider("窗口模糊")).toHaveCount(0);
  await expect(slider("窗口不透明度")).toHaveCount(0);
  await slider("地图模糊").fill("30");
  await slider("地图不透明度").fill("23");
  for (const theme of ["亮色", "暗色", "跟随系统"]) {
    await panel.getByRole("button", { name: theme }).click();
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
  await expect(slider("地图模糊")).toHaveValue("80");
  await panel.getByRole("button", { name: "暗色" }).click();
  await expect(slider("地图模糊")).toHaveValue("80");
  await expect(slider("地图不透明度")).toHaveValue("38");
  await expect(page.locator(".ac-stats")).toHaveCSS("box-shadow", "rgba(0, 0, 0, 0.25) 0px 25px 25px 0px");
  await expect(page.locator(".ac-stats")).toHaveCSS("border-top", "1px solid rgba(255, 255, 255, 0.1)");
  await page.mouse.click(20, 120);
  await expect(panel).toBeHidden();
  await page.getByRole("button", { name: "查看示例地图" }).click();
  await expect(page.locator(".ac-net")).toHaveCSS("background-color", "rgba(0, 0, 0, 0)");
});
