import { defineConfig } from "@playwright/test";

const baseURL = "http://127.0.0.1:1431";

export default defineConfig({
  testDir: "e2e",
  webServer: { command: "npm run dev -- --port 1431", url: baseURL },
  use: { baseURL, channel: "msedge", serviceWorkers: "block" },
});
