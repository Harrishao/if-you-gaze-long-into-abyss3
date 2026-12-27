import { expect, test, type Page } from "@playwright/test";
import rules from "../../packaging/default-rules.json" with { type: "json" };
import { defaultCodeProfile } from "../src/codePresets";
import type { CodePolicyDocument } from "../src/codeModel";

async function setup(page: Page, width: number, initial?: CodePolicyDocument) {
  await page.addInitScript(() => {
    localStorage.setItem("console.section", "abyss");
    localStorage.setItem("theme", "game");
  });
  let doc: CodePolicyDocument = initial ?? {
    schemaVersion: 1,
    updatedAtUtc: "2026-12-26T01:00:00Z",
    activePresetIds: {},
    profiles: { nether1: defaultCodeProfile("nether1"), nether2: defaultCodeProfile("nether2") },
    presets: [
      {
        id: "initial",
        name: "通用",
        description: "",
        sourceMode: null,
        profile: defaultCodeProfile("nether1"),
      },
    ],
  };
  const writes: CodePolicyDocument[] = [];
  const partyMembers = [
    { partyIndex: 1, characterId: 2, partyPosition: 2, elementType: 6, isAlive: false },
    { partyIndex: 0, characterId: 3, partyPosition: 1, elementType: 2, isAlive: true },
    { partyIndex: 2, characterId: 4, partyPosition: 3, elementType: 1, isAlive: true },
  ];
  const fixtures: Record<string, unknown> = {
    health: { ok: true, pluginName: "IfYouGazeLongIntoAbyss3", apiVersion: 1 },
    status: {
      loot: { captureEnabled: true, statsEnabled: true },
      abyssSl: { enabled: true, defeatProtectionEnabled: true, state: "Idle" },
      abyssNav: { enabled: false, codePickerObserveOnly: true, state: "Idle", lastCodePickSummary: "old" },
    },
    "abyss-sl/rules": { nether1: [], nether2: [] },
    "abyss-nav/map": {
      available: true,
      mode: "nether1",
      telemetry: { partyMembers },
      nodes: [],
      visitedNodeKeys: [],
    },
    "abyss-nav/codes/catalog": {
      available: true,
      codes: [40024, 20000, 20001, 20002, 20003, 120018, 30024].map((id, i) => ({
        id,
        name: "代码" + id,
        modeKey: id > 100000 ? "nether2" : "nether1",
        category: (i % 4) + 1,
        description: "技能伤害提升",
      })),
    },
  };
  await page.setViewportSize({ width, height: 880 });
  await page.route("**/api/v1/**", (route) => {
    const req = route.request();
    const key = new URL(req.url()).pathname.slice("/api/v1/".length);
    const headers = { "Access-Control-Allow-Origin": "*" };
    if (key === "abyss-nav/codes/policy") {
      if (req.method() === "PUT") {
        doc = req.postDataJSON();
        doc.updatedAtUtc = new Date().toISOString();
        writes.push(doc);
        return route.fulfill({ headers, json: { document: doc, warnings: [] } });
      }
      return route.fulfill({ headers, json: doc });
    }
    return route.fulfill({ headers, json: fixtures[key] ?? {} });
  });
  await page.goto("/");
  await expect(page.getByText("已连接", { exact: true })).toBeVisible();
  await expect(page.getByText(/观察模式|自动抓码|独立抓码/)).toHaveCount(0);
  await page.getByRole("button", { name: "代码抓取规则", exact: true }).click();
  await expect(page.getByRole("radio")).toHaveCount(2);
  return writes;
}

test("the packaged library opens with research first in both modes without writing changes", async ({ page }) => {
  const writes = await setup(page, 659, rules.codePolicy as CodePolicyDocument);
  for (const mode of ["第一深渊", "第二深渊"]) {
    await page.getByRole("button", { name: mode, exact: true }).click();
    await expect(page.getByRole("radio", { name: "选用优先研究点，随后战力优先" })).toBeChecked();
    await expect(page.getByText("原有策略")).toHaveCount(0);
  }
  expect(writes).toHaveLength(0);
});

test("editing and selecting presets are independent across modes and reload", async ({ page }) => {
  const writes = await setup(page, 630);
  const button = (name: string) => page.getByRole("button", { name, exact: true });
  await expect(page.getByRole("radio", { name: "选用原有策略" })).toBeChecked();
  await expect(page.locator(".member")).toHaveText(["[前排/情热]", "[后排/冲击]"]);
  await expect(page.locator(".member .front")).toHaveCSS("color", "rgb(245, 79, 126)");
  await expect(page.locator(".member .impact")).toHaveCSS("color", "rgb(97, 184, 255)");
  await button("编辑通用").click();
  await expect(button("第一深渊")).toHaveCount(0);
  await expect(page.getByText(/试算器|编队模拟/)).toHaveCount(0);
  await page.getByLabel("预设名称").fill("冲击队");
  await expect(page.locator(".color-choice")).toHaveText(["红", "黄", "蓝", "紫"]);
  await page.getByRole("checkbox", { name: "红", exact: true }).uncheck();
  await page.getByRole("group", { name: "冲击模式" }).getByText("手动").click();
  await page.getByLabel("冲击权重").fill("1.8");
  await page.getByRole("group", { name: "情热模式" }).getByText("自适应").click();
  await expect(page.getByLabel("情热权重")).toHaveValue("0.50");
  await button("添加 Pin").click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("搜索代码").fill("2000");
  await expect(dialog.locator(".result")).toHaveCount(4);
  await dialog.getByText(/代码20000/).click();
  await dialog.getByText(/代码20001/).click();
  await dialog.getByText("确定").click();
  await button("上移 20001").click();
  await button("添加 Ban").click();
  await dialog.getByText(/代码20000/).click();
  await dialog.getByText("确定").click();
  expect(writes).toHaveLength(0);
  await button("保存预设").click();
  await expect(button("编辑冲击队")).toBeVisible();
  expect(writes).toHaveLength(1);
  expect(writes[0].profiles.nether1.pinIds).toEqual([30024]);
  const preset = writes[0].presets.find((p) => p.name === "冲击队")!;
  expect(preset.profile.allowedCategories).toEqual([2, 3, 4]);
  expect(preset.profile.pinIds).toEqual([20001]);
  expect(preset.profile.banIds).toEqual([20000]);
  await page.getByRole("radio", { name: "选用冲击队" }).check();
  await expect.poll(() => writes.length).toBe(2);
  expect(writes[1].profiles.nether1.system.impact.value).toBe(1.8);
  await button("复制冲击队").click();
  await page.locator(".copy-to").getByText("第二深渊").click();
  await expect.poll(() => writes.length).toBe(3);
  expect(writes[2].activePresetIds?.nether2).toBe(writes[0].activePresetIds?.nether2);
  await button("第二深渊").click();
  await expect(page.getByText("未在第二深渊")).toBeVisible();
  await button("编辑冲击队 · 副本").click();
  await expect(page.locator(".entry")).toHaveCount(0);
  await expect(page.getByLabel("情热权重")).toHaveValue("1.0");
  await page.locator(".advanced summary").click();
  await page.getByLabel("Lv2").fill("0.5");
  await expect(button("保存预设")).toBeDisabled();
  await page.keyboard.press("Escape");
  await dialog.getByText("放弃修改").click();
  await button("删除冲击队 · 副本").click();
  await dialog.getByText("确认删除").click();
  await expect(page.getByRole("radio")).toHaveCount(2);
  await page.reload();
  await button("代码抓取规则").click();
  await expect(page.getByRole("radio", { name: "选用冲击队" })).toBeChecked();
  expect(writes).toHaveLength(4);
});

test("compact editor keeps both lists and protects unsaved changes through Escape", async ({ page }) => {
  const writes = await setup(page, 580);
  await page.getByText("新建预设", { exact: true }).click();
  await expect(page.getByLabel("研究点获取提升底分")).toHaveValue("100");
  await expect(page.getByLabel("造成伤害提升底分")).toHaveValue("50");
  await expect(page.locator("#effects label")).toHaveCount(14);
  await expect(page.locator("#effects small")).toHaveCount(0);
  await page.getByLabel("预设名称").fill("独立草稿");
  await page.getByLabel("添加 Pin").click();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.getByRole("button", { name: "展开底部导航" }).click();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.getByRole("button", { name: "展开底部导航" }).click();
  await page.getByRole("navigation").getByText("主页").click();
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "展开底部导航" }).click();
  await page.getByRole("navigation").getByText("Abyss Copilot").click();
  await expect(page.getByLabel("预设名称")).toHaveValue("独立草稿");
  for (const width of [420, 580, 960]) {
    await page.setViewportSize({ width, height: 800 });
    const lists = await page
      .locator(".lists .list")
      .evaluateAll((nodes) => nodes.map((n) => n.getBoundingClientRect()));
    expect(lists[0].y).toBe(lists[1].y);
    expect(lists[1].x).toBeGreaterThan(lists[0].right);
    expect(await page.locator(".ac-code").evaluate((n) => n.scrollWidth <= n.clientWidth)).toBe(true);
  }
  await page.keyboard.press("Escape");
  await page.getByRole("dialog").getByText("取消").click();
  await expect(page.getByLabel("预设名称")).toHaveValue("独立草稿");
  await page.keyboard.press("Escape");
  await page.getByRole("dialog").getByText("保存并返回").click();
  await expect(page.getByRole("button", { name: "编辑独立草稿" })).toBeVisible();
  expect(writes).toHaveLength(1);
  await page.getByRole("button", { name: "复制独立草稿" }).click();
  await page.keyboard.press("Escape");
  await expect(page.locator(".copy-to")).toHaveCount(0);
  await expect(page.getByRole("radio")).toHaveCount(3);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("button", { name: "代码抓取规则" })).toBeVisible();
});

test("failed selection rolls back without changing the saved profile", async ({ page }) => {
  const writes = await setup(page, 630);
  await page.route("**/api/v1/abyss-nav/codes/policy", (route) => {
    if (route.request().method() !== "PUT") return route.fallback();
    return route.fulfill({
      status: 400,
      headers: { "Access-Control-Allow-Origin": "*" },
      json: { error: "Validation failed.", details: ["代码预设已在其他位置更新"] },
    });
  });
  await page.getByRole("radio", { name: "选用通用" }).click();
  await expect(page.getByRole("alert")).toContainText("代码预设已在其他位置更新");
  await expect(page.getByRole("radio", { name: "选用原有策略" })).toBeChecked();
  await expect(page.getByRole("radio", { name: "选用通用" })).not.toBeChecked();
  expect(writes).toHaveLength(0);
});
