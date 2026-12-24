import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { mkdir, mkdtemp, readdir, readFile, realpath, rm, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { test } from "node:test"
import { fileURLToPath } from "node:url"

const root = fileURLToPath(new URL("../../", import.meta.url))
const npm = process.env.npm_execpath

// A registry or a build that hangs fails the check instead of holding the job.
const minutes = 5

function run(cwd, ...args) {
  const result = spawnSync(process.execPath, args, { cwd, encoding: "utf8", timeout: minutes * 60_000, killSignal: "SIGKILL" })
  assert.notEqual(result.error?.code, "ETIMEDOUT", `No result after ${minutes} minutes: node ${args.join(" ").slice(0, 300)}\n${result.stdout}${result.stderr}`)
  assert.ifError(result.error)
  assert.equal(result.status, 0, result.stdout + result.stderr)
  return result.stdout
}

const page = `import { createRoot } from "react-dom/client"
import { Backlog, useBacklogCatalog } from "@epic/web-features/backlog"
import { createBacklogMemory } from "@epic/web-features/backlog/memory"
import { Designer } from "@epic/web-features/designer"
import { createDesignerMemory } from "@epic/web-features/designer/memory"
import { KnowledgeIndexes } from "@epic/web-features/knowledge-index"
import { createIndexMemory } from "@epic/web-features/knowledge-index/memory"
import { WorkspaceFindings } from "@epic/web-features/reviews"
import { createReviewMemory } from "@epic/web-features/reviews/memory"
import { createScope } from "@epic/web-ui/scope"
import { Button } from "@epic/web-ui/components/button"
import "./page.css"

// The declarations of the package are in use: an unknown variant is an error.
// @ts-expect-error
export const refused = <Button variant="unknown" />

const gateway = createBacklogMemory()
function Plan() {
  const catalog = useBacklogCatalog(gateway)
  return <Backlog gateway={gateway} catalog={catalog} location={{ workspaceId: catalog.data?.workspaces[0].id }}
    navigation={{ openBacklog() {}, openCreatedBacklog() {}, openRecord() {} }} />
}
const models = createDesignerMemory()
const workspace = createScope()
const model = <Designer gateway={models} location={{ workspaceId: "workspace" }} workspaceScope={workspace}
  navigation={{ openDomain() {}, openScenario() {}, showScenario() {} }} />
const texts = createIndexMemory()
const knowledge = <KnowledgeIndexes gateway={texts} location={{ view: "home" }} workspace={{ discoverWorkspace: true }} workspaceScope={workspace}
  navigation={{ open() {} }} />
const findings = <WorkspaceFindings gateway={createReviewMemory()} workspace={{ id: "workspace" }} />
createRoot(document.getElementById("root")!).render(<><Button variant="destructive">Packed</Button><Plan />{model}{knowledge}{findings}</>)
`
const styles = `@import "tailwindcss" source(none);
@import "@epic/web-tokens/fonts.css";
@import "@epic/web-tokens/brand.css";
@import "@epic/web-ui/theme.css";
@import "@epic/web-features/backlog/typography.css";
@import "@epic/web-features/knowledge-index/index-styles.css";
@import "@epic/web-features/reviews/reviews-styles.css";
@source "./node_modules/@epic/web-ui/dist";
@source "./node_modules/@epic/web-features/dist";
`
/** Every public specifier of a packed package, with the file that each condition names. A wildcard stands for the files it matches. */
function publicEntries(name, { exports }, files) {
  return Object.entries(exports).flatMap(([subpath, target]) => {
    // The source condition works in a checkout only. A packed package has no sources.
    const targets = typeof target === "string" ? { default: target }
      : Object.fromEntries(Object.entries(target).filter(([condition]) => condition !== "epic-source"))
    const [before, after] = targets.default.slice(2).split("*")
    const matches = after === undefined ? [""]
      : files.filter(file => file.startsWith(before) && file.endsWith(after)).map(file => file.slice(before.length, file.length - after.length))
    assert.ok(matches.length, `${name} ${subpath} matches no packed file`)
    return matches.map(match => ({
      specifier: name + subpath.slice(1).replace("*", match),
      targets: Object.values(targets).map(path => path.slice(2).replace("*", match)),
    }))
  })
}

const compilerOptions = {
  target: "ES2022", lib: ["ES2022", "DOM", "DOM.Iterable"], module: "ESNext", moduleResolution: "Bundler", jsx: "react-jsx",
  strict: true, skipLibCheck: true, noEmit: true, types: ["vite/client"],
}

test("the packed web packages type check and build in an application without the source tree", async (t) => {
  assert.ok(npm, "Run this check using npm run test:web:packages.")
  const fixture = await realpath(await mkdtemp(join(tmpdir(), "epic-web-packages-")))
  t.after(() => rm(fixture, { recursive: true, force: true, maxRetries: 5 }))

  run(root, npm, "run", "build", "--workspace", "@epic/web-ui", "--workspace", "@epic/web-features")
  const packed = Object.values(JSON.parse(run(root, npm, "pack", "--json", "--pack-destination", fixture,
    "--workspace", "@epic/web-tokens", "--workspace", "@epic/web-ui", "--workspace", "@epic/web-features")))
  const [tokens, ui, features] = ["@epic/web-tokens", "@epic/web-ui", "@epic/web-features"].map(name => packed.find(item => item.name === name))
  const contents = item => item.files.map(file => file.path.replaceAll("\\", "/")).sort()

  assert.deepEqual(contents(tokens), ["brand.css", "fonts.css", "licenses/silkscreen-OFL.txt", "package.json", "theme.css"])
  const modulesOf = async directory => (await readdir(join(root, directory), { recursive: true })).map(path => path.replaceAll("\\", "/"))
    .filter(path => /\.tsx?$/.test(path) && !/^(?:dist|node_modules)\//.test(path)).map(path => "dist/" + path.replace(/\.tsx?$/, ""))
  const compiled = names => names.flatMap(module => [module + ".js", module + ".d.ts"])
  const sources = await modulesOf("src/web-ui")
  const featureSources = await modulesOf("src/web-features")
  assert.deepEqual(contents(ui), [...compiled(sources),
    "dist/assets/silkscreen-OFL.txt", "dist/assets/silkscreen-latin-400.woff2", "package.json", "theme.css"].sort())
  const fixtures = [...["catalog", "change", "decide", "read", "requirement-save"].map(name => `backlog/fixtures/${name}.json`),
    ...["domains", "flow", "implementation", "implementation-recorded", "link-work-item", "reorder-scenarios", "save-flow", "save-scenario",
      "scenarios", "trace", "trace-recorded", "unlink-work-item", "work-item-providers", "work-items", "work-items-recorded", "workspaces"].map(name => `designer/fixtures/${name}.json`),
    ...["catalog", "create-folder", "create-index", "document", "dossier", "dossier-activity", "dossier-activity-last", "dossier-draft", "dossier-page",
      "dossier-source", "dossiers", "dossiers-empty", "request-summary", "save-dossier", "sources", "sources-empty", "summary-status", "text-whole",
      "text-window-1", "text-window-2", "text-window-3", "upload", "upload-source"].map(name => `knowledge-index/fixtures/${name}.json`),
    ...["excerpt", "finding", "finding-first", "findings", "findings-last"].map(name => `reviews/fixtures/${name}.json`)]
  assert.deepEqual(contents(features), [...compiled(featureSources), ...fixtures.map(path => "dist/" + path),
    "backlog/typography.css", "knowledge-index/index-styles.css", "reviews/reviews-styles.css", "package.json"].sort())

  const { packages } = JSON.parse(await readFile(join(root, "package-lock.json"), "utf8"))
  const manifests = await Promise.all(["web-tokens", "web-ui", "web-features"].map(async name => JSON.parse(await readFile(join(root, "src", name, "package.json"), "utf8"))))
  const peers = [...new Set(manifests.flatMap(manifest => Object.keys(manifest.peerDependencies ?? {})))]
  const entries = [tokens, ui, features].flatMap((item, index) => publicEntries(item.name, manifests[index], contents(item))
    .map(entry => ({ ...entry, missing: entry.targets.filter(target => !contents(item).includes(target)) })))
  // The compiler falls back to the declaration beside the module when a types target is gone, so the files are checked by name too.
  assert.deepEqual(entries.filter(entry => entry.missing.length).map(entry => entry.specifier + " names " + entry.missing), [])
  const specifiers = entries.map(entry => entry.specifier)
  const locked = names => Object.fromEntries(names.map(name => [name, packages["node_modules/" + name].version]))
  const write = (path, text) => writeFile(join(fixture, path), text.replace(/\r?\n/g, "\r\n"))
  await write("package.json", JSON.stringify({
    private: true, type: "module",
    dependencies: { "@epic/web-tokens": "file:" + tokens.filename, "@epic/web-ui": "file:" + ui.filename,
      "@epic/web-features": "file:" + features.filename, ...locked(peers) },
    devDependencies: locked(["@tailwindcss/vite", "@types/react", "@types/react-dom", "@vitejs/plugin-react", "tailwindcss", "typescript", "vite"]),
  }))
  await write("tsconfig.json", JSON.stringify({ compilerOptions, include: ["page.tsx"] }))
  await write("vite.config.js", 'import react from "@vitejs/plugin-react"\nimport tailwindcss from "@tailwindcss/vite"\nexport default { plugins: [react(), tailwindcss()] }\n')
  await write("index.html", '<!doctype html><div id="root"></div><script type="module" src="/page.tsx"></script>\n')
  const typed = specifiers.filter(specifier => !specifier.endsWith(".css"))
  await write("page.tsx", page + typed.map((specifier, index) => `import type * as entry${index} from "${specifier}"\n`).join("")
    + `export type Entries = [${typed.map((_, index) => "typeof entry" + index).join(", ")}]\n`)
  await write("page.css", styles)
  // The page of this test needs no font file, only the address that fonts.css names.
  await mkdir(join(fixture, "public/assets/fonts"), { recursive: true })
  await writeFile(join(fixture, "public/assets/fonts/silkscreen-latin-400.woff2"), "")

  run(fixture, npm, "install", "--ignore-scripts", "--no-audit", "--no-fund", "--prefer-offline")
  // A consumer needs no overrides of its own to get one highlighter.
  const { packages: installed } = JSON.parse(await readFile(join(fixture, "package-lock.json"), "utf8"))
  assert.deepEqual(Object.keys(installed).filter(path => path.endsWith("/highlight.js")), ["node_modules/highlight.js"])
  run(fixture, "node_modules/typescript/bin/tsc", "--project", ".")
  run(fixture, "node_modules/vite/bin/vite.js", "build")

  // Every public module also loads without a bundler, by its public name. The bundled font is the exception: Vite inlines its bytes.
  const bundled = ["@epic/web-ui/brand-font"]
  assert.deepEqual(bundled.filter(specifier => !specifiers.includes(specifier)), [])
  const modules = typed.filter(specifier => !specifier.endsWith(".json") && !bundled.includes(specifier))
  run(fixture, "--input-type=module", "--eval", `import { statSync } from "node:fs"
    for (const specifier of ${JSON.stringify(modules)}) await import(specifier)
    for (const specifier of ${JSON.stringify(specifiers)}) statSync(new URL(import.meta.resolve(specifier)))`)

  // Another repository checks its server against the bytes of the fixtures.
  run(fixture, "--input-type=module", "--eval", `import { readFileSync } from "node:fs"
    for (const [path, source] of ${JSON.stringify(fixtures.map(path => ["@epic/web-features/" + path, join(root, "src/web-features", path)]))})
      if (!readFileSync(new URL(import.meta.resolve(path))).equals(readFileSync(source))) throw new Error(path)`)

  const output = join(fixture, "dist/assets")
  const css = (await Promise.all((await readdir(output)).filter(name => name.endsWith(".css")).map(name => readFile(join(output, name), "utf8")))).join("")
  assert.match(css, /\.bg-destructive\{background-color:var\(--destructive\)\}/, "Tailwind scans the compiled package")
  assert.match(css, /\.max-w-\\\[1272px\\\]\{/, "Tailwind scans the compiled feature")
  assert.match(css, /\.data-current\\:data-\\\[state\\=closed\\\]\\:text-signal/, "Tailwind scans the compiled Designer")
  assert.match(css, /\.backlog-copy:where\(\[data-epic-ui\]/, "the styles of the feature are in the page, for the shared views alone")
  assert.match(css, /\.knowledge-index-dialog-content:where\(\[data-epic-ui\]/, "the styles of Index are in the page, for the shared views alone")
  assert.match(css, /\.reviews-drawer:where\(\[data-epic-ui\]/, "the styles of Reviews are in the page, for the shared views alone")
  assert.match(css, /--epic-landing-background:#080f17/, "the brand layer is in the page")
})
