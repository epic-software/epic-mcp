import { fileURLToPath } from "node:url"
import { defineConfig } from "@playwright/test"

export default defineConfig({
  testDir: "./tests/browser",
  testMatch: "*.spec.ts",
  workers: 1,
  outputDir: fileURLToPath(new URL("../../artifacts/browser-regressions", import.meta.url)),
  use: { baseURL: "http://127.0.0.1:4217", browserName: "chromium", trace: "retain-on-failure" },
  webServer: {
    command: "vite --config tests/browser/vite.config.ts --host 127.0.0.1 --port 4217 --strictPort",
    url: "http://127.0.0.1:4217",
    reuseExistingServer: false,
  },
})
