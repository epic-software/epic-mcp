import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { randomUUID } from "node:crypto"
import { realpath, unlink, writeFile } from "node:fs/promises"
import { createRequire } from "node:module"
import { test } from "node:test"

const root = new URL("../../", import.meta.url)

test("installed Epic UI imports resolve to checkout source", async () => {
  const workspace = createRequire(new URL("src/web-app/package.json", root))
  const sharedRenderer = await realpath(new URL("src/web-ui/diagram-renderer.ts", root))

  assert.equal(await realpath(workspace.resolve("@epic/web-ui/diagram-renderer")), sharedRenderer)
})

test("web lint rejects discarded Promises from the app and shared UI", async (t) => {
  const npm = process.env.npm_execpath
  assert.ok(npm, "Run this check using npm run test:web:lint.")

  const probes = [
    {
      directory: "src/web-app/src",
      lines: [
        'import { openExternalLink } from "./tools/tool-client.ts"',
        'import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"',
        "declare const app: Parameters<typeof createMermaidRenderer>[0] & Parameters<typeof openExternalLink>[0]",
        "const render = createMermaidRenderer(app)",
        'openExternalLink(app, "https://example.com/probe")',
        'render("graph TD", "dark")',
        'await openExternalLink(app, "https://example.com/handled")',
        'await render("graph TD", "dark")',
      ],
      discarded: [5, 6],
    },
    {
      directory: "src/web-ui",
      lines: [
        'import type { DiagramRenderer } from "./diagram-renderer.ts"',
        "declare const renderer: DiagramRenderer",
        'renderer.render("missing-await", "graph TD")',
        'await renderer.render("handled", "graph TD")',
      ],
      discarded: [3],
    },
  ]
  const expected = new Map()
  for (const { directory, lines, discarded } of probes) {
    const name = "promise-lint-probe-" + randomUUID() + ".ts"
    const probe = new URL(directory + "/" + name, root)
    await writeFile(probe, [...lines, ""].join("\r\n"), { flag: "wx" })
    t.after(() => unlink(probe))
    expected.set(name, discarded.map(line => ({ code: "typescript(no-floating-promises)", severity: "error", line })))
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
    assert.deepEqual(actual.map(({ code, labels, severity }) => ({ code, severity, line: labels[0].span.line })), diagnostic)
  }
})
