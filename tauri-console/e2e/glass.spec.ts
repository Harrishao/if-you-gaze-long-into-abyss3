import { expect, test } from "@playwright/test";

test.beforeEach(async ({ page }) => {
  await page.route("**/api/v1/**", (route) => route.abort());
});

test("first launch opens Home and uses the saved reference values for each theme", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "…深渊也在凝视着你" })).toBeVisible();
  await expect(page.locator(".ac-window")).toHaveAttribute("data-theme", "system");
  await page.getByRole("button", { name: "设置" }).click();
  const panel = page.getByRole("dialog", { name: "设置" });
  const slider = (name: string) => panel.getByRole("slider", { name });
  for (const theme of ["跟随系统", "亮色", "暗色"]) {
    await panel.getByRole("button", { name: theme, exact: true }).click();
    await expect(slider("窗口模糊")).toHaveValue("80");
    await expect(slider("窗口不透明度")).toHaveValue("60");
    await expect(slider("地图模糊")).toHaveValue("50");
    await expect(slider("地图不透明度")).toHaveValue("0");
  }
  await panel.getByRole("button", { name: "游戏 UI" }).click();
  await expect(slider("地图模糊")).toHaveValue("60");
  await expect(slider("地图不透明度")).toHaveValue("10");
});

test("reload restores a saved page and falls back to Home for an unknown page", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("navigation").getByRole("button", { name: "Abyss Copilot" }).click();
  await page.reload();
  await expect(page.getByRole("heading", { name: "Abyss Copilot" })).toBeVisible();
  await page.evaluate(() => localStorage.setItem("console.section", "unknown"));
  await page.reload();
  await expect(page.getByRole("heading", { name: "…深渊也在凝视着你" })).toBeVisible();
});

test("glass tint follows the theme even at low opacity", async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem("console.section", "abyss");
    localStorage.setItem("theme", "dark");
    for (const mode of ["light", "dark"]) {
      localStorage.setItem("glass." + mode, JSON.stringify({ opacity: 15, mapOpacity: 15 }));
    }
  });
  await page.goto("/");
  await page.getByRole("button", { name: "设置" }).click();
  for (const [theme, scheme] of [
    ["暗色", "light"],
    ["亮色", "dark"],
    ["跟随系统", "dark"],
    ["跟随系统", "light"],
  ] as const) {
    await page.emulateMedia({ colorScheme: scheme });
    await page.getByRole("button", { name: theme, exact: true }).click();
    const dark = theme === "暗色" || (theme === "跟随系统" && scheme === "dark");
    await expect(page.locator(".ac-brand-logo")).toHaveCSS("filter", dark ? "none" : "invert(1)");
    for (const selector of [".ac-window", ".ac-stats", ".ac-chart"]) {
      await expect(page.locator(selector)).toHaveCSS(
        "background-image",
        dark ? /rgba\(8, 11, 20,/ : /rgba\(255, 255, 255,/,
      );
    }
  }
});
