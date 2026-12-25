import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { test } from "node:test"
import { fileURLToPath } from "node:url"

// The address of the widget holds the hash of its built content, so a host that cached the widget of other packages reads the new one.

test("the widget is built again when any shared package that it holds changes", async () => {
  const { dependencies } = JSON.parse(await readFile(new URL("../../src/web-app/package.json", import.meta.url), "utf8"))
  const targets = await readFile(new URL("../build/WebFrontend.targets", import.meta.url), "utf8")
  const inputs = /<EpicWebBuildInputs Include="([^"]*)"/.exec(targets)?.[1].split(";")
  const shared = Object.keys(dependencies).filter(name => name.startsWith("@epic/"))
  assert.ok(shared.length >= 3, shared.join())
  for (const name of shared) assert.ok(inputs?.includes("$(EpicWebRoot)src/" + name.slice("@epic/".length) + "/**/*"), name)
})

test("the development launcher replaces the widget at the address of any build, and no host keeps it", async (t) => {
  const directory = await mkdtemp(join(tmpdir(), "epic-widget-"))
  t.after(() => rm(directory, { recursive: true, force: true }))
  const [server, view] = [join(directory, "server.mjs"), join(directory, "epic.html")]
  const contents = [
    { uri: "ui://epic/workspace/0123456789abcdef/app.html", mimeType: "text/html;profile=mcp-app", text: "published" },
    { uri: "epic://workspace/mermaid.js", mimeType: "text/javascript", text: "renderer" },
  ]
  await writeFile(view, "developed")
  await writeFile(server, contents.map((content, id) =>
    `console.log(${JSON.stringify(JSON.stringify({ jsonrpc: "2.0", id, result: { contents: [content], ttlMs: 604800000 } }))})`).join("\r\n"))
  const launcher = fileURLToPath(new URL("../dev/Trace-WorkspaceMcp.mjs", import.meta.url))
  const { stdout, stderr } = spawnSync(process.execPath, [launcher, process.execPath, server],
    { encoding: "utf8", input: "", timeout: 30_000, env: { ...process.env, EPIC_WORKSPACE_UI: view } })
  const answers = stdout.trim().split(/\r?\n/).map(line => JSON.parse(line).result)
  assert.deepEqual(answers.map(({ contents: [{ text }], ttlMs }) => ({ text, ttlMs })),
    [{ text: "developed", ttlMs: 0 }, { text: "renderer", ttlMs: 604800000 }], stderr)
})
