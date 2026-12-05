import { fileURLToPath } from "node:url"
import { defineConfig } from "@playwright/test"

export default defineConfig({
  testDir: "./tests/browser",
  testMatch: "published-index.smoke.ts",
  outputDir: fileURLToPath(new URL("../../artifacts/published-browser", import.meta.url)),
  timeout: 90_000,
  use: { browserName: "chromium", trace: "retain-on-failure" },
})
