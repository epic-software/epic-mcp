import assert from "node:assert/strict"
import { readdirSync, readFileSync } from "node:fs"
import { join, relative, resolve, sep } from "node:path"
import { fileURLToPath } from "node:url"
import { test } from "node:test"

const app = fileURLToPath(new URL("../src/", import.meta.url))
const features = join(app, "features")

function files(root: string): string[] {
  return readdirSync(root, { withFileTypes: true })
    .flatMap(item => item.isDirectory() ? files(join(root, item.name)) : [join(root, item.name)])
}

test("the shell registers each feature once and application code stays outside the MCP transport", () => {
  const registry = readFileSync(join(app, "shell", "registry.ts"), "utf8")
  for (const feature of readdirSync(features, { withFileTypes: true }).filter(item => item.isDirectory())) {
    assert.equal(registry.split("../features/" + feature.name + "/module").length - 1, 1, feature.name)
  }

  for (const file of files(app).filter(file => /\.[cm]?tsx?$/.test(file))) {
    const source = readFileSync(file, "utf8")
    const local = relative(app, file)
    assert.doesNotMatch(source, /\blocation\.hash\b|\.callServerTool\s*\(|\.readServerResource\s*\(/, local)
    if (!local.startsWith("features" + sep)) continue
    const owner = local.split(sep)[1]
    assert.doesNotMatch(source, /@modelcontextprotocol\/ext-apps/, local)
    for (const [, specifier] of source.matchAll(/from\s+["']([^"']+)["']/g)) {
      const current = specifier.startsWith(".") ? resolve(file, "..", specifier)
        : specifier.startsWith("@/") ? resolve(app, specifier.slice(2)) : undefined
      if (!current) continue
      assert.ok(!current.startsWith(join(app, "shell") + sep), local)
      if (current.startsWith(features + sep)) assert.equal(relative(features, current).split(sep)[0], owner, local)
    }
  }
})

test("feature CSS scopes selectors to its own DOM and never reaches into body", () => {
  for (const file of files(features).filter(file => file.endsWith(".css"))) {
    const source = readFileSync(file, "utf8")
    const owner = relative(features, file).split(sep)[0]
    assert.doesNotMatch(source, /\b(?:body|html):has\(/, file)
    for (const selector of source.matchAll(/^\s*(\.[^{}]+)\{/gm))
      assert.ok(selector[1].trim().startsWith("." + owner + "-"), selector[1])
  }
})
