import assert from "node:assert/strict"
import { readdir, readFile } from "node:fs/promises"
import { createRequire } from "node:module"
import { test } from "node:test"

const read = async path => (await readFile(new URL("../../src/" + path, import.meta.url), "utf8")).replace(/\/\*[\s\S]*?\*\//g, "")
const declared = css => [...css.matchAll(/^\s*(--[\w-]+)\s*:/gm)].map(([, name]) => name)

const theme = await read("web-tokens/theme.css")
const sharedUi = await read("web-ui/theme.css")
const required = new Set([...(theme + sharedUi).matchAll(/var\((--[\w-]+)\)/g)].map(([, name]) => name))

// The names that a shell gives no value yet. A shared view may use one only after its shell has a value.
const missing = {
  widget: ["--chart-1", "--chart-2", "--chart-3", "--chart-4", "--chart-5", "--navigation-panel", "--status-backlog", "--status-done", "--status-done-bg",
    "--status-progress", "--status-progress-bg", "--status-todo", "--status-todo-bg", "--surface", "--surface-foreground", "--terminal", "--terminal-accent",
    "--terminal-foreground", "--terminal-muted", "--terminal-orange", "--terminal-success", "--top-navigation-border"],
  brand: ["--code-background", "--code-foreground", "--code-gutter", "--code-highlight", "--scenario-border", "--scenario-foreground", "--scenario-muted", "--scenario-panel", "--scenario-surface",
    "--syntax-keyword", "--syntax-name", "--syntax-string", "--syntax-value"],
}

test("the token mapping defines each utility once", () => {
  const names = declared(theme)
  assert.deepEqual(names.filter((name, index) => names.indexOf(name) !== index), [])
})

// The names whose light value also holds in the dark. Every other name of a layer needs a dark value of its own.
const sameInDark = {
  // Type and shape, the tint behind a page, the sky action colour and an alias that follows the border.
  widget: ["--action", "--action-foreground", "--font-family-brand", "--font-family-mono", "--font-family-sans", "--page-tint", "--radius", "--sidebar-border"],
  // Type, spacing, shape, motion and layers, and the surfaces that are dark in both themes: the top bar, the terminal, the overlay and the blue scale.
  brand: ["--card-gap", "--card-padding", "--chart-blue-1", "--chart-blue-2", "--chart-blue-3", "--chart-blue-4", "--chart-blue-5", "--font-family-brand",
    "--font-family-mono", "--font-family-sans", "--font-mono", "--font-sans", "--layer-header", "--layer-overlay", "--layer-toast", "--line-body",
    "--line-title", "--motion-fast", "--motion-normal", "--overlay", "--radius", "--radius-card", "--radius-pill", "--shadow-overlay", "--space-1",
    "--space-2", "--space-3", "--space-4", "--space-5", "--space-6", "--space-8", "--terminal", "--terminal-accent", "--terminal-foreground",
    "--terminal-muted", "--terminal-orange", "--terminal-success", "--text-body", "--text-small", "--text-title", "--top-navigation",
    "--top-navigation-accent", "--top-navigation-border", "--top-navigation-foreground", "--weight-body", "--weight-heading", "--weight-medium"],
}

/** The names of the light and of the dark block of a value layer. */
async function blocks(shell) {
  const found = [...(await read(`web-tokens/${shell}.css`)).matchAll(/([^{};]+)\{([^{}]*)\}/g)]
    .map(([, selector, body]) => ({ selector: selector.trim(), names: declared(body) }))
  assert.equal(found.length, 2, shell + " has one light and one dark block")
  const [light, dark] = found
  assert.match(light.selector, /^:root/)
  assert.match(dark.selector, /\.dark/)
  return { light: light.names, dark: dark.names }
}

for (const [shell, names] of Object.entries(missing)) {
  test(`the ${shell} layer gives every semantic name a value, apart from the recorded gaps`, async () => {
    const { light } = await blocks(shell)
    assert.deepEqual([...required].filter(name => !light.includes(name)).sort(), names)
  })

  test(`the ${shell} layer gives every name a dark value, apart from the ones that stay the same`, async () => {
    const { light, dark } = await blocks(shell)
    assert.deepEqual(light.filter(name => !dark.includes(name)).sort(), sameInDark[shell])
    assert.deepEqual(dark.filter(name => !light.includes(name)), [])
  })
}

test("the shared components read only names that both layers or Tailwind define", async () => {
  // The palette of the Tailwind version that the app installs.
  const tailwind = createRequire(new URL("../../src/web-app/package.json", import.meta.url)).resolve("tailwindcss/theme.css")
  const palette = new Set(declared((await readFile(tailwind, "utf8")) + theme))
  const layers = await Promise.all(Object.keys(missing).map(async shell => (await blocks(shell)).light))
  const sources = (await Promise.all(["web-ui", "web-features"].map(async name =>
    (await readdir(new URL(`../../src/${name}/`, import.meta.url), { recursive: true })).map(path => name + "/" + path.replaceAll("\\", "/")))))
    .flat().filter(path => /\.tsx$/.test(path) && !/^[^/]+\/(?:dist|node_modules)\//.test(path))
  const unknown = []
  for (const path of sources) {
    const source = await readFile(new URL("../../src/" + path, import.meta.url), "utf8")
    // A component may also set a name in a style or a class of its own and read it below.
    const own = new Set([...source.matchAll(/(--[\w-]+)["'\]]*\s*:/g)].map(([, name]) => name))
    for (const [, name] of source.matchAll(/\((--[\w-]+)/g)) {
      if (/^--(?:radix-|tw-|spacing$)/.test(name) || own.has(name) || palette.has(name)) continue
      if (!layers.every(names => names.includes(name))) unknown.push(path + " reads " + name)
    }
  }
  assert.ok(sources.length > 20, "the component sources were found")
  assert.deepEqual(unknown, [])
})

test("the shared UI defines no token of its own", () => {
  assert.deepEqual(declared(sharedUi), [])
})
