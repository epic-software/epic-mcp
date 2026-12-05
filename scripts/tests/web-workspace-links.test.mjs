import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { mkdir, mkdtemp, rm, symlink, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import { dirname, join } from "node:path"
import { test } from "node:test"
import { fileURLToPath } from "node:url"

const checker = fileURLToPath(new URL("../build/Verify-WebWorkspaceLinks.mjs", import.meta.url))

test("app-local copies from a per-app install invalidate an otherwise linked workspace layout", async (t) => {
  const checkout = await mkdtemp(join(tmpdir(), "epic-link-check-"))
  t.after(() => rm(checkout, { recursive: true, force: true }))
  async function createPackage(directory, name, entry, file) {
    await mkdir(directory, { recursive: true })
    await writeFile(join(directory, "package.json"),
      JSON.stringify({ name, exports: { [entry]: "./" + file } }) + "\r\n")
    await writeFile(join(directory, file), "export {}\r\n")
  }

  const shared = ["@epic/web-ui", "./diagram-renderer", "diagram-renderer.ts"]
  const index = ["@epic/index-ui", "./connected-index", "connected-index.tsx"]
  for (const [source, definition] of [["src/web-ui", shared], ["src/index-app/src", index]]) {
    const directory = join(checkout, source)
    await createPackage(directory, ...definition)
    const link = join(checkout, "node_modules", definition[0])
    await mkdir(dirname(link), { recursive: true })
    await symlink(directory, link, "junction")
  }

  const invoke = () => spawnSync(process.execPath, [checker], { cwd: checkout, encoding: "utf8" })
  const healthy = invoke()
  assert.equal(healthy.status, 0, healthy.stderr)
  await createPackage(join(checkout, "src/web-app/node_modules/@epic/index-ui"), ...index)
  await createPackage(join(checkout, "src/index-app/node_modules/@epic/web-ui"), ...shared)
  const shadowed = invoke()
  assert.equal(shadowed.status, 1)
  assert.match(shadowed.stderr, /src\/web-app\/src\/main\.tsx cannot use checkout source for @epic\/index-ui/)
  assert.match(shadowed.stderr, /src\/index-app\/src\/main\.tsx cannot use checkout source for @epic\/web-ui/)
})
