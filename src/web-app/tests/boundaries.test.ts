import assert from "node:assert/strict"
import { readdirSync, readFileSync } from "node:fs"
import { join, relative, resolve, sep } from "node:path"
import { fileURLToPath } from "node:url"
import { test } from "node:test"

const app = fileURLToPath(new URL("../src/", import.meta.url))
const features = join(app, "features")
const shell = join(app, "shell")
const toolClient = join(app, "tools", "tool-client.ts")

const shared = ["web-ui", "web-features"].map(name => ({ name, root: fileURLToPath(new URL(`../../${name}/`, import.meta.url)) }))
const packages = shared.map(({ root }) => root)

function files(root: string): string[] {
  return readdirSync(root, { withFileTypes: true })
    .filter(item => !packages.includes(root) || (item.name !== "dist" && item.name !== "node_modules"))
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

// What a shared package may load, apart from its own files. A new package is a decision about every shell, so it is added here on purpose.
const libraries: Record<string, RegExp> = {
  "web-ui": /^(?:react|react-dom|react\/jsx-runtime|radix-ui|lucide-react|class-variance-authority|clsx|tailwind-merge|highlight\.js|lowlight|marked|mermaid|dompurify)(?:\/|$)/,
  "web-features": /^(?:react|lucide-react|@epic\/web-ui)(?:\/|$)/,
}

/** The imports that a shared package may not have, with the reason. */
function forbiddenImports(name: string, root: string, file: string, source: string) {
  return importedModules(source).flatMap(specifier => {
    if (/^@modelcontextprotocol\//.test(specifier)) return [specifier + " is an MCP package"]
    if (/(?:^|[/-])router(?:[/.-]|$)/.test(specifier)) return [specifier + " is a router"]
    if (/^(?:axios|ky|got|ofetch|undici|node-fetch|cross-fetch|superagent|node:https?|https?|@tanstack\/.*query.*|swr)(?:\/|$)/.test(specifier))
      return [specifier + " is an HTTP client"]
    if (/^(?:epic-app|.*web-app)(?:\/|$)/.test(specifier)) return [specifier + " is the widget"]
    if (specifier.startsWith(".")) return inside(resolve(file, "..", specifier), resolve(root)) ? [] : [specifier + " is outside the package"]
    return libraries[name].test(specifier) ? [] : [specifier + " is not a library of this package"]
  })
}

test("the shared packages know no MCP package, router, widget shell or HTTP client", () => {
  for (const { name, root } of shared) {
    for (const file of files(root).filter(file => /\.[cm]?tsx?$/.test(file))) {
      const source = readFileSync(file, "utf8")
      assert.deepEqual(forbiddenImports(name, root, file, source), [], relative(root, file))
      assert.doesNotMatch(source, /\bfetch\s*\(|\bXMLHttpRequest\b|\bEventSource\b|\bWebSocket\b/, relative(root, file))
      if (name === "web-features") assert.doesNotMatch(source, /\bwindow\.(?:location|history)\b|\bhistory\.(?:push|replace)State\b/, relative(root, file))
    }
    const manifest = JSON.parse(readFileSync(join(root, "package.json"), "utf8")) as Record<string, Record<string, string> | undefined>
    for (const kind of ["dependencies", "peerDependencies", "optionalDependencies", "devDependencies"])
      assert.deepEqual(Object.keys(manifest[kind] ?? {}).filter(dependency => /modelcontextprotocol|router|epic-app/.test(dependency)), [], `${name} ${kind}`)
  }
})

test("the import rule of the shared packages refuses each forbidden kind and accepts the ones in use", () => {
  const { name, root } = shared[1]
  const file = join(root, "backlog", "probe.ts")
  const check = (specifier: string) => forbiddenImports(name, root, file, `import x from "${specifier}"`)
  for (const specifier of ["@modelcontextprotocol/client", "react-router", "@tanstack/react-router", "@epic/web-ui/router", "../../web-app/src/shell/routes.ts",
    "../../web-ui/utils.ts", "axios", "@tanstack/react-query", "node:http", "left-pad"]) assert.equal(check(specifier).length, 1, specifier)
  for (const specifier of ["react", "lucide-react", "@epic/web-ui/payload", "../errors.ts", "./rows.ts"]) assert.deepEqual(check(specifier), [], specifier)
})

test("only the adapter names the Backlog tools", () => {
  const adapter = join(features, "backlog", "gateway.ts")
  const sources = [app, ...packages].flatMap(files).filter(file => /\.[cm]?tsx?$/.test(file))
  const callers = sources.filter(file => /["'`]backlog_\w+["'`]|\bbacklog_\w+\s*:/.test(readFileSync(file, "utf8")))
  assert.deepEqual(callers, [adapter])
})

test("only the adapter names the Designer tools it calls", () => {
  const adapter = join(features, "designer", "gateway.ts")
  const sources = [app, ...packages].flatMap(files).filter(file => /\.[cm]?tsx?$/.test(file))
  const callers = sources.filter(file => /["'`]designer_\w+["'`]|\bdesigner_\w+\s*:/.test(readFileSync(file, "utf8")))
  assert.deepEqual(callers, [adapter])
})

test("only the adapter, the reads of a host view and the parts of a local copy name the Index tools", () => {
  const index = join(features, "index")
  const sources = [app, ...packages].flatMap(files).filter(file => /\.[cm]?tsx?$/.test(file))
  const callers = sources.filter(file => /["'`]index_\w+["'`]|\bindex_\w+\s*:/.test(readFileSync(file, "utf8")))
  assert.ok(callers.includes(join(index, "gateway.ts")))
  assert.deepEqual(callers.filter(file => ![join(index, "gateway.ts"), join(index, "host-reads.ts")].includes(file) && !inside(file, join(index, "local-copy"))), [])
})

test("no text of a shared package names a tool, because another shell has none", () => {
  for (const { name, root } of shared) for (const file of files(root).filter(file => /\.[cm]?tsx?$/.test(file)))
    assert.doesNotMatch(readFileSync(file, "utf8"), /\b(?:backlog|designer|index|reviews|workspace|platform)_[a-z]\w*/, name + " " + relative(root, file))
})

test("each shared feature is under the rules of the shared packages", () => {
  const covered = new Set(files(shared[1].root).filter(file => /\.tsx?$/.test(file)).map(file => relative(shared[1].root, file).split(sep)[0]))
  for (const feature of ["backlog", "designer", "knowledge-index", "reviews"]) assert.ok(covered.has(feature), feature)
})

test("feature CSS scopes selectors to its own DOM and never reaches into body", () => {
  const roots = [features, shared[1].root]
  for (const [root, file] of roots.flatMap(root => files(root).filter(file => file.endsWith(".css")).map(file => [root, file]))) {
    const source = readFileSync(file, "utf8")
    const owner = relative(root, file).split(sep)[0]
    assert.doesNotMatch(source, /\b(?:body|html):has\(/, file)
    for (const selector of cssSelectors(source))
      assert.ok(selector.startsWith(`.${owner}-`), `${file}: ${selector}`)
  }
})
