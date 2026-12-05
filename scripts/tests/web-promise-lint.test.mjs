import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { randomUUID } from "node:crypto"
import { realpath, unlink, writeFile } from "node:fs/promises"
import { createRequire } from "node:module"
import { test } from "node:test"

const root = new URL("../../", import.meta.url)

test("installed Epic UI imports resolve to checkout source", async () => {
  const workspace = createRequire(new URL("src/web-app/package.json", root))
  const index = createRequire(new URL("src/index-app/package.json", root))
  for (const [entry, file] of [
    ["connected-index", "connected-index.tsx"],
    ["index-styles.css", "index-styles.css"],
    ["standalone", "main.tsx"],
  ]) {
    assert.equal(await realpath(workspace.resolve("@epic/index-ui/" + entry)),
      await realpath(new URL("src/index-app/src/" + file, root)))
  }
  assert.throws(() => workspace.resolve("@epic/index-ui/gateway.ts"), { code: "ERR_PACKAGE_PATH_NOT_EXPORTED" })
  const sharedRenderer = await realpath(new URL("src/web-ui/diagram-renderer.ts", root))
  assert.equal(await realpath(workspace.resolve("@epic/web-ui/diagram-renderer")), sharedRenderer)
  assert.equal(await realpath(index.resolve("@epic/web-ui/diagram-renderer")), sharedRenderer)
})

test("web lint rejects discarded Promises in both apps and the shared UI", async (t) => {
  const npm = process.env.npm_execpath
  assert.ok(npm, "Run this check using npm run test:web:lint.")

  const probes = [
    { directory: "src/index-app/src", line: 3, lines: [
      'import { encodeFile } from "./gateway.ts"',
      "",
      'encodeFile(new File([], "probe"))',
      'await encodeFile(new File([], "handled"))',
    ] },
    { directory: "src/web-app/src", line: 6, lines: [
      'import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"',
      "",
      "declare const app: Parameters<typeof createMermaidRenderer>[0]",
      'const render = createMermaidRenderer(app, "epic://test")',
      "const signal = new AbortController().signal",
      'render("graph TD", "dark", signal)',
      'await render("graph TD", "dark", signal)',
    ] },
    { directory: "src/web-ui", line: 3, lines: [
      'import type { DiagramRenderer } from "./diagram-renderer.ts"',
      "declare const renderer: DiagramRenderer",
      'renderer.render("missing-await", "graph TD")',
      'await renderer.render("handled", "graph TD")',
    ] },
  ]
  const expected = new Map()
  for (const { directory, lines, line } of probes) {
    const name = `promise-lint-probe-${randomUUID()}.ts`
    const probe = new URL(`${directory}/${name}`, root)
    await writeFile(probe, [...lines, ""].join("\r\n"), { flag: "wx" })
    t.after(() => unlink(probe))
    expected.set(name, { code: "typescript(no-floating-promises)", severity: "error", line })
  }

  const result = spawnSync(process.execPath, [npm, "run", "--silent", "lint:web:promises", "--", "--format=json"], {
    cwd: root,
    encoding: "utf8",
  })
  assert.ifError(result.error)
  assert.equal(result.status, 1, result.stderr || result.stdout)

  const { diagnostics } = JSON.parse(result.stdout)
  for (const [name, diagnostic] of expected) {
    const actual = diagnostics.filter(({ filename }) => filename?.endsWith(name))
    assert.deepEqual(actual.map(({ code, labels, severity }) => ({ code, severity, line: labels[0].span.line })), [diagnostic])
  }
})
