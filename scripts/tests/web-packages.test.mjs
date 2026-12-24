import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { mkdir, mkdtemp, readdir, readFile, realpath, rm, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { test } from "node:test"
import { fileURLToPath } from "node:url"

const root = fileURLToPath(new URL("../../", import.meta.url))
const npm = process.env.npm_execpath

function run(cwd, ...args) {
  const result = spawnSync(process.execPath, args, { cwd, encoding: "utf8" })
  assert.ifError(result.error)
  assert.equal(result.status, 0, result.stdout + result.stderr)
  return result.stdout
}

const page = `import { createRoot } from "react-dom/client"
import { Button } from "@epic/web-ui/components/button"
import "./page.css"

// The declarations of the package are in use: an unknown variant is an error.
// @ts-expect-error
export const refused = <Button variant="unknown" />

createRoot(document.getElementById("root")!).render(<Button variant="destructive">Packed</Button>)
`
const styles = `@import "tailwindcss" source(none);
@import "@epic/web-tokens/fonts.css";
@import "@epic/web-tokens/brand.css";
@import "@epic/web-ui/theme.css";
@source "./node_modules/@epic/web-ui/dist";
`
const compilerOptions = {
  target: "ES2022", lib: ["ES2022", "DOM", "DOM.Iterable"], module: "ESNext", moduleResolution: "Bundler", jsx: "react-jsx",
  strict: true, skipLibCheck: true, noEmit: true, types: ["vite/client"],
}

test("the packed web packages type check and build in an application without the source tree", async (t) => {
  assert.ok(npm, "Run this check using npm run test:web:packages.")
  const fixture = await realpath(await mkdtemp(join(tmpdir(), "epic-web-packages-")))
  t.after(() => rm(fixture, { recursive: true, force: true, maxRetries: 5 }))

  run(root, npm, "run", "build", "--workspace", "@epic/web-ui")
  const packed = Object.values(JSON.parse(run(root, npm, "pack", "--json", "--pack-destination", fixture,
    "--workspace", "@epic/web-tokens", "--workspace", "@epic/web-ui")))
  const [tokens, ui] = ["@epic/web-tokens", "@epic/web-ui"].map(name => packed.find(item => item.name === name))
  const contents = item => item.files.map(file => file.path.replaceAll("\\", "/")).sort()

  assert.deepEqual(contents(tokens), ["brand.css", "fonts.css", "licenses/inter-OFL.txt", "licenses/silkscreen-OFL.txt", "package.json", "theme.css", "widget.css"])
  const sources = (await readdir(join(root, "src/web-ui"), { recursive: true })).map(path => path.replaceAll("\\", "/"))
    .filter(path => /\.tsx?$/.test(path) && !/^(?:dist|node_modules)\//.test(path)).map(path => "dist/" + path.replace(/\.tsx?$/, ""))
  assert.deepEqual(contents(ui), [...sources.flatMap(module => [module + ".js", module + ".d.ts"]),
    "dist/assets/silkscreen-OFL.txt", "dist/assets/silkscreen-latin-400.woff2", "package.json", "theme.css"].sort())

  const { packages } = JSON.parse(await readFile(join(root, "package-lock.json"), "utf8"))
  const { overrides } = JSON.parse(await readFile(join(root, "package.json"), "utf8"))
  const manifest = JSON.parse(await readFile(join(root, "src/web-ui/package.json"), "utf8"))
  const locked = names => Object.fromEntries(names.map(name => [name, packages["node_modules/" + name].version]))
  const write = (path, text) => writeFile(join(fixture, path), text.replace(/\r?\n/g, "\r\n"))
  await write("package.json", JSON.stringify({
    private: true, type: "module", overrides,
    dependencies: { "@epic/web-tokens": "file:" + tokens.filename, "@epic/web-ui": "file:" + ui.filename, ...locked(Object.keys(manifest.peerDependencies)) },
    devDependencies: locked(["@tailwindcss/vite", "@types/react", "@types/react-dom", "@vitejs/plugin-react", "tailwindcss", "typescript", "vite"]),
  }))
  await write("tsconfig.json", JSON.stringify({ compilerOptions, include: ["page.tsx"] }))
  await write("vite.config.js", 'import react from "@vitejs/plugin-react"\nimport tailwindcss from "@tailwindcss/vite"\nexport default { plugins: [react(), tailwindcss()] }\n')
  await write("index.html", '<!doctype html><div id="root"></div><script type="module" src="/page.tsx"></script>\n')
  await write("page.tsx", page)
  await write("page.css", styles)
  // The page of this test needs no font file, only the address that fonts.css names.
  await mkdir(join(fixture, "public/assets/fonts"), { recursive: true })
  for (const font of ["inter-latin-variable", "silkscreen-latin-400"]) await writeFile(join(fixture, `public/assets/fonts/${font}.woff2`), "")

  run(fixture, npm, "install", "--ignore-scripts", "--no-audit", "--no-fund", "--prefer-offline")
  run(fixture, "node_modules/typescript/bin/tsc", "--project", ".")
  run(fixture, "node_modules/vite/bin/vite.js", "build")

  // The compiled modules also resolve without a bundler. The bundled font is the exception: Vite inlines its bytes.
  const modules = sources.filter(module => module !== "dist/brand-font").map(module => `./node_modules/@epic/web-ui/${module}.js`)
  run(fixture, "--input-type=module", "--eval", `for (const module of ${JSON.stringify(modules)}) await import(module)`)

  const output = join(fixture, "dist/assets")
  const css = (await Promise.all((await readdir(output)).filter(name => name.endsWith(".css")).map(name => readFile(join(output, name), "utf8")))).join("")
  assert.match(css, /\.bg-destructive\{background-color:var\(--destructive\)\}/, "Tailwind scans the compiled package")
  assert.match(css, /--epic-landing-background:#080f17/, "the brand layer is in the page")
})
