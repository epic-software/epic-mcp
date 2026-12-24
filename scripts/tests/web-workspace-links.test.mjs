import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { mkdir, mkdtemp, rm, symlink, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import { basename, dirname, join } from "node:path"
import { test } from "node:test"
import { fileURLToPath } from "node:url"

const checker = fileURLToPath(new URL("../build/Verify-WebWorkspaceLinks.mjs", import.meta.url))

test("app-local copies from a per-app install invalidate an otherwise linked workspace layout", async (t) => {
  const checkout = await mkdtemp(join(tmpdir(), "epic-link-check-"))
  t.after(() => rm(checkout, { recursive: true, force: true }))
  async function createPackage(directory, name, entry, target, ...files) {
    for (const file of files) {
      await mkdir(dirname(join(directory, file)), { recursive: true })
      await writeFile(join(directory, file), "\r\n")
    }
    await writeFile(join(directory, "package.json"), JSON.stringify({ name, exports: { [entry]: target } }) + "\r\n")
  }

  const tokens = ["@epic/web-tokens", "./theme.css", "./theme.css", "theme.css"]
  const shared = ["@epic/web-ui", "./diagram-renderer",
    { "epic-source": "./diagram-renderer.ts", default: "./dist/diagram-renderer.js" }, "diagram-renderer.ts", "dist/diagram-renderer.js"]
  const features = ["@epic/web-features", "./errors", { "epic-source": "./errors.ts", default: "./dist/errors.js" }, "errors.ts", "dist/errors.js"]
  for (const [name, ...contents] of [tokens, shared, features]) {
    const directory = join(checkout, "src", basename(name))
    await createPackage(directory, name, ...contents)
    const link = join(checkout, "node_modules", name)
    await mkdir(dirname(link), { recursive: true })
    await symlink(directory, link, "junction")
  }

  const invoke = (...conditions) => spawnSync(process.execPath, [...conditions, checker], { cwd: checkout, encoding: "utf8" })
  const healthy = invoke("--conditions=epic-source")
  assert.equal(healthy.status, 0, healthy.stderr)
  const compiled = invoke()
  assert.equal(compiled.status, 1, "compiled output is not checkout source")
  await createPackage(join(checkout, "src/web-app/node_modules/@epic/web-ui"), ...shared)
  const shadowed = invoke("--conditions=epic-source")
  assert.equal(shadowed.status, 1)
  assert.match(shadowed.stderr, /src\/web-app\/src\/main\.tsx cannot use checkout source for @epic\/web-ui/)
})
