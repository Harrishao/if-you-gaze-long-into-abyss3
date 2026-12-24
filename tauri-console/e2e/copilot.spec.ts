import { expect, test, type Locator, type Page } from "@playwright/test";
import { makeRule } from "../src/model";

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
    battleScopes: [{ value: "any", label: "全部战斗" }],
  },
  "abyss-sl/rules": { nether1: [{ ...makeRule(), id: "r1", name: "透镜" }], nether2: [] },
  "loot/stats": {},
  "catalog/resolve-item": { name: "鉴定透镜" },
};

for (const width of [630, 960]) {
  test(
    "full width navigation keeps the selected node and unsaved edits at " + width + " px",
    async ({ page }) => {
      await page.setViewportSize({ width, height: 1050 });
      const writes: string[] = [];
      await page.route("**/api/v1/**", (route) => {
        const req = route.request();
        const path = new URL(req.url()).pathname.slice("/api/v1/".length);
        if (req.method() !== "GET") writes.push(req.method() + " " + path);
        return route.fulfill({
          headers: { "Access-Control-Allow-Origin": "*" },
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
      await page.getByLabel("规则名称").fill("尚未保存");
      await page.getByRole("button", { name: "第二深渊" }).click();
      await expect(page.getByText("此深渊还没有保留条件")).toBeVisible();
      await page.getByRole("button", { name: "第一深渊" }).click();
      await page.keyboard.press("Escape");
      await expect(first).toHaveAttribute("aria-pressed", "true");
      await enter(page, "SL 规则");
      await expect(page.getByLabel("规则名称")).toHaveValue("尚未保存");
      expect(writes).toEqual([]);
    },
  );
}
