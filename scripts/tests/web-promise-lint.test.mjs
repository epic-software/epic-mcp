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
  const indexGateway = await realpath(new URL("src/index-app/src/gateway.ts", root))
  const sharedRenderer = await realpath(new URL("src/web-ui/diagram-renderer.ts", root))

  assert.equal(await realpath(workspace.resolve("@epic/index-ui/gateway.ts")), indexGateway)
  assert.equal(await realpath(workspace.resolve("@epic/web-ui/diagram-renderer")), sharedRenderer)
  assert.equal(await realpath(index.resolve("@epic/web-ui/diagram-renderer")), sharedRenderer)
})

test("web lint rejects discarded Promises from both installed Epic UI packages", async (t) => {
  const npm = process.env.npm_execpath
  assert.ok(npm, "Run this check using npm run test:web:lint.")

  const probeName = `promise-lint-probe-${randomUUID()}.ts`
  const probe = new URL(`src/web-app/src/${probeName}`, root)
  const sharedProbeName = `shared-${probeName}`
  const sharedProbe = new URL(`src/web-ui/${sharedProbeName}`, root)
  const lines = [
    'import { encodeFile } from "@epic/index-ui/gateway.ts"',
    'import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"',
    "",
    "declare const app: Parameters<typeof createMermaidRenderer>[0]",
    'const render = createMermaidRenderer(app, "epic://test")',
    "const signal = new AbortController().signal",
    "",
    "encodeFile(new File([], 'probe'))",
    'render("graph TD", "dark", signal)',
    "",
    "await encodeFile(new File([], 'handled'))",
    'await render("graph TD", "dark", signal)',
    "",
  ]
  await writeFile(probe, lines.join("\r\n"), { flag: "wx" })
  t.after(() => unlink(probe))
  await writeFile(sharedProbe, [
    'import type { DiagramRenderer } from "./diagram-renderer.ts"',
    'declare const renderer: DiagramRenderer',
    'renderer.render("missing-await", "graph TD")',
    'await renderer.render("handled", "graph TD")',
    '',
  ].join("\r\n"), { flag: "wx" })
  t.after(() => unlink(sharedProbe))

  const result = spawnSync(process.execPath, [npm, "run", "--silent", "lint:web:promises", "--", "--format=json"], {
    cwd: root,
    encoding: "utf8",
  })
  assert.ifError(result.error)
  assert.equal(result.status, 1, result.stderr || result.stdout)

  const { diagnostics } = JSON.parse(result.stdout)
  const probeDiagnostics = diagnostics.filter(({ filename }) => filename?.endsWith("/" + probeName) || filename?.endsWith("\\" + probeName))
  assert.deepEqual(probeDiagnostics.map(({ code, labels, severity }) => ({
    code,
    severity,
    line: labels[0].span.line,
  })).sort((a, b) => a.line - b.line), [
    { code: "typescript(no-floating-promises)", severity: "error", line: 8 },
    { code: "typescript(no-floating-promises)", severity: "error", line: 9 },
  ])
  const sharedDiagnostics = diagnostics.filter(({ filename }) => filename?.endsWith(sharedProbeName))
  assert.deepEqual(sharedDiagnostics.map(({ code, labels, severity }) => ({ code, severity, line: labels[0].span.line })), [
    { code: "typescript(no-floating-promises)", severity: "error", line: 3 },
  ])
})
