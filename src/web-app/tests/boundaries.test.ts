import assert from "node:assert/strict"
import { readdirSync, readFileSync } from "node:fs"
import { join, relative, resolve, sep } from "node:path"
import { fileURLToPath } from "node:url"
import { test } from "node:test"

const app = fileURLToPath(new URL("../src/", import.meta.url))
const features = join(app, "features")
const shell = join(app, "shell")
const toolClient = join(app, "tools", "tool-client.ts")

function files(root: string): string[] {
  return readdirSync(root, { withFileTypes: true })
    .flatMap(item => item.isDirectory() ? files(join(root, item.name)) : [join(root, item.name)])
}

const inside = (path: string, folder: string) => path === folder || path.startsWith(folder + sep)

// Static, type-only, re-exported, side-effect and dynamic imports all name the module they load.
function importedModules(source: string) {
  return Array.from(source.matchAll(/\b(?:from|import)\s*\(?\s*["'`]([^"'`]+)["'`]/g), ([, specifier]) => specifier)
}

// Every selector of every rule, also inside @media and other condition groups. Keyframe steps select
// no element, and a nested rule is scoped by the rule around it.
function cssSelectors(source: string) {
  const selectors: string[] = []
  const blocks: string[] = []
  let prelude = ""
  for (const character of source.replace(/\/\*[\s\S]*?\*\//g, "")) {
    if (character === "{") {
      const head = prelude.trim()
      const parent = blocks.at(-1)
      const selects = parent === undefined || parent.startsWith("@") && !/^@(?:-\w+-)?keyframes\b/.test(parent)
      if (!head.startsWith("@") && selects) selectors.push(...selectorList(head))
      blocks.push(head)
      prelude = ""
    } else if (character === "}") {
      blocks.pop()
      prelude = ""
    } else if (character === ";") prelude = ""
    else prelude += character
  }
  return selectors
}

function selectorList(prelude: string) {
  const selectors = [""]
  let depth = 0
  for (const character of prelude) {
    if (character === "(" || character === "[") depth++
    else if (character === ")" || character === "]") depth--
    if (character === "," && depth === 0) selectors.push("")
    else selectors[selectors.length - 1] += character
  }
  return selectors.map(selector => selector.trim())
}

test("the shell registers each feature once and application code stays outside the MCP transport", () => {
  const registry = readFileSync(join(shell, "registry.ts"), "utf8")
  for (const feature of readdirSync(features, { withFileTypes: true }).filter(item => item.isDirectory())) {
    assert.equal(registry.split("../features/" + feature.name + "/module").length - 1, 1, feature.name)
  }

  for (const file of files(app).filter(file => /\.[cm]?tsx?$/.test(file))) {
    const source = readFileSync(file, "utf8")
    const local = relative(app, file)
    assert.doesNotMatch(source, /\blocation\.hash\b|\.readServerResource\s*\(/, local)
    // The tool client is the transport. Nothing else calls a tool through the bridge.
    if (file !== toolClient) assert.doesNotMatch(source, /\.callServerTool\s*\(/, local)
    if (local.startsWith("features" + sep)) assert.doesNotMatch(source, /@modelcontextprotocol\/ext-apps/, local)
  }
})

test("only the shell composes features, and shared code imports neither a feature nor the shell", () => {
  for (const file of files(app).filter(file => /\.[cm]?tsx?$/.test(file))) {
    const local = relative(app, file)
    const [area, owner] = local.split(sep)
    if (area === "shell") continue
    for (const specifier of importedModules(readFileSync(file, "utf8"))) {
      if (!specifier.startsWith(".")) continue
      const target = resolve(file, "..", specifier)
      // The entry point starts the shell; nothing else reaches back into it.
      if (local !== "main.tsx") assert.ok(!inside(target, shell), `${local} imports ${specifier}`)
      if (!inside(target, features)) continue
      assert.equal(area, "features", `${local} imports ${specifier}`)
      assert.equal(relative(features, target).split(sep)[0], owner, `${local} imports ${specifier}`)
    }
  }
})

test("feature CSS scopes selectors to its own DOM and never reaches into body", () => {
  for (const file of files(features).filter(file => file.endsWith(".css"))) {
    const source = readFileSync(file, "utf8")
    const owner = relative(features, file).split(sep)[0]
    assert.doesNotMatch(source, /\b(?:body|html):has\(/, file)
    for (const selector of cssSelectors(source))
      assert.ok(selector.startsWith(`.${owner}-`), `${file}: ${selector}`)
  }
})
