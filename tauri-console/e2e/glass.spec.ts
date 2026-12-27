import { expect, test } from "@playwright/test";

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
