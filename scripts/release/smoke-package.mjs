import assert from "node:assert/strict"
import { execFileSync } from "node:child_process"
import { mkdtempSync, rmSync } from "node:fs"
import { tmpdir } from "node:os"
import { basename, dirname, join, resolve } from "node:path"
import { verifyMcp } from "../dev/Test-EpicMcp.mjs"

if (!process.argv[2]) throw new Error("Pass the published package directory.")
const root = resolve(process.argv[2])
const scratch = mkdtempSync(join(tmpdir(), "epic-package-"))
const extension = process.platform === "win32" ? ".exe" : ""
try {
  const database = join(scratch, "epic.db")
  execFileSync(join(root, "Epic.Database.Migrations" + extension), ["prepare", database], {
    stdio: "inherit", timeout: 120_000, windowsHide: true,
  })
  const env = { ...process.env, MCP_MODULES: "reviews,index,workspace-catalog", EPIC_DATABASE: database }
  delete env.MCP_UI_URL
  delete env.MCP_MODULE_ROOT
  delete env.EPIC_WORKSPACE_UI
  await verifyMcp({ command: join(root, "Epic.Mcp.Host" + extension), args: [], env, verifyPackagedAssets: true })
} finally {
  assert.equal(dirname(resolve(scratch)), resolve(tmpdir()))
  assert(basename(scratch).startsWith("epic-package-"))
  rmSync(scratch, { recursive: true, force: true })
}
