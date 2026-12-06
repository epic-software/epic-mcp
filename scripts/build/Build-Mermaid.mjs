import assert from "node:assert/strict"
import { mkdir, readFile, writeFile } from "node:fs/promises"
import { createRequire } from "node:module"
import { join, resolve } from "node:path"
import { pathToFileURL } from "node:url"

const appRequire = createRequire(resolve("package.json"))
const { rolldown } = await import(pathToFileURL(appRequire.resolve("rolldown")).href)
const webUiPackage = new URL("../../src/web-ui/package.json", import.meta.url)
const webUiRequire = createRequire(webUiPackage)
const { dependencies } = JSON.parse(await readFile(webUiPackage, "utf8"))
const sanitizer = dependencies.dompurify

// The upstream standalone bundles already contain a sanitizer. The core entry leaves it for our lockfile to select.
const bundle = await rolldown({ input: webUiRequire.resolve("mermaid/dist/mermaid.core.mjs"), platform: "browser" })
try {
  const { output } = await bundle.generate({ format: "iife", name: "mermaid", codeSplitting: false, minify: true })
  assert.equal(output.length, 1, "The renderer must be one self-contained script")
  const [renderer] = output
  assert.equal(renderer.type, "chunk")
  const version = sanitizer.replaceAll(".", "\\.")
  const embeddedVersion = new RegExp(`\\.version\\s*=\\s*['"\\x60]${version}['"\\x60]`)
  assert.ok(embeddedVersion.test(renderer.code), "The built renderer must contain the locked DOMPurify")
  const sanitizerModules = Object.keys(renderer.modules).filter(path => /[/\\]dompurify[/\\]dist[/\\]purify\./.test(path))
  assert.equal(sanitizerModules.length, 1, "The renderer must share one DOMPurify module")
  const directory = resolve(process.argv[2])
  await mkdir(directory, { recursive: true })
  // The host removes the temporary global after reading it. A top-level var would make it permanent.
  const script = `(() => {\n${renderer.code}\nglobalThis.mermaid = mermaid;\n})();\n`
  await writeFile(join(directory, "mermaid.js"), script.replace(/\r\n|\r|\n/g, "\r\n"))
} finally {
  await bundle.close()
}
