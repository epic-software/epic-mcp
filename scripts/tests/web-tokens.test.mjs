import assert from "node:assert/strict"
import { readdir, readFile } from "node:fs/promises"
import { createRequire } from "node:module"
import { test } from "node:test"

const src = new URL("../../src/", import.meta.url)
const withoutComments = css => css.replace(/\/\*[\s\S]*?\*\//g, "")
const read = async path => withoutComments(await readFile(new URL(path, src), "utf8"))
const values = css => [...css.matchAll(/(?<![\w-])(--[\w-]+)\s*:\s*([^;{}]+)/g)].map(([, name, value]) => ({ name, value: value.trim() }))
const declared = css => values(css).map(({ name }) => name)
const repeated = names => names.filter((name, index) => names.indexOf(name) !== index)
const reads = css => [...css.matchAll(/var\((--[\w-]+)/g)].map(([, name]) => name)

const theme = await read("web-tokens/theme.css")
const sharedUi = await read("web-ui/theme.css")

/** The files below src that a person writes. */
async function sources(pattern) {
  const found = await Promise.all(["web-app", "web-tokens", "web-ui", "web-features"].map(async name =>
    (await readdir(new URL(name + "/", src), { recursive: true })).map(path => name + "/" + path.replaceAll("\\", "/"))))
  return found.flat().filter(path => pattern.test(path) && !/^[^/]+\/(?:.*\/)?(?:dist|dist-mcp|node_modules|artifacts|tests)\//.test(path))
}

// The two themes of the value layer, and the accent scopes. A scope is the only place that may give a name a second value.
const light = ':root, .theme-light, [data-theme="light"], html:not(.theme-light):has([data-native-theme-switch]:checked)'
const dark = '.theme-dark, .dark, [data-theme="dark"], html:not(.theme-dark):has([data-native-theme-switch]:checked)'
const everyTheme = ':root, .theme-light, [data-theme="light"], .theme-dark, .dark, [data-theme="dark"]'
const inDark = scope => `:is(.theme-dark, .dark, [data-theme="dark"]) ${scope}, html:not(.theme-dark):has([data-native-theme-switch]:checked) ${scope}`
const accents = {
  organization: ["--border", "--card", "--org-tint", "--org-wash", "--primary", "--ring"],
  "sign-up": ["--choice", "--ring"],
}
const layer = Object.fromEntries([...(await read("web-tokens/brand.css")).matchAll(/([^{};]+)\{([^{}]*)\}/g)]
  .map(([, selector, body]) => [selector.trim(), values(body)]))
const names = selector => (layer[selector] ?? []).map(({ name }) => name)
const base = [...names(light), ...names(everyTheme), ...names(everyTheme + ", [data-accent]")]

test("the token mapping defines each utility once", () => {
  assert.deepEqual(repeated(declared(theme)), [])
})

test("the value layer has the two themes, the values that follow them and the accent scopes, and no other block", () => {
  const scopes = Object.keys(accents).flatMap(accent => [`[data-accent="${accent}"]`, inDark(`[data-accent="${accent}"]`)])
  assert.deepEqual(Object.keys(layer), [light, dark, everyTheme, everyTheme + ", [data-accent]", ...scopes])
  assert.deepEqual(repeated(base), [], "a name has one value in a theme")
  for (const block of Object.keys(layer)) assert.deepEqual(repeated(names(block)), [])
  for (const [accent, scoped] of Object.entries(accents))
    assert.deepEqual([...new Set([...names(`[data-accent="${accent}"]`), ...names(inDark(`[data-accent="${accent}"]`))])].sort(), scoped)
})

test("the value layer gives every semantic name a value", () => {
  assert.deepEqual([...new Set(reads(theme + sharedUi))].filter(name => !base.includes(name)), [])
  // A value may only point at a name with a value in the same place. A scope may also point at its own names.
  for (const [block, declarations] of Object.entries(layer))
    assert.deepEqual(declarations.flatMap(({ value }) => reads(value)).filter(name => !base.includes(name) && !names(block).includes(name)), [])
})

// The names whose light value also holds in the dark: type, spacing, shape, motion and layers, the white and the blue action colour,
// the terminal, the overlay and the blue scale. Every other name needs a dark value of its own.
const sameInDark = ["--action", "--action-foreground", "--action-primary", "--action-primary-hover", "--card-gap", "--card-padding", "--chart-blue-1", "--chart-blue-2", "--chart-blue-3", "--chart-blue-4",
  "--chart-blue-5", "--coverage-open", "--coverage-partial", "--coverage-verified", "--font-family-brand", "--font-family-mono", "--font-family-sans", "--font-mono", "--font-sans", "--layer-header", "--layer-overlay",
  "--layer-toast", "--line-body", "--line-title", "--motion-fast", "--motion-normal", "--overlay", "--radius", "--radius-card", "--radius-pill",
  "--shadow-overlay", "--space-1", "--space-2", "--space-3", "--space-4", "--space-5", "--space-6", "--space-8", "--terminal", "--terminal-accent",
  "--terminal-foreground", "--terminal-muted", "--terminal-orange", "--terminal-success", "--text-body", "--text-small", "--text-title",
  "--weight-body", "--weight-heading", "--weight-medium"]

test("every light value has a dark value, apart from the ones that stay the same", () => {
  assert.deepEqual(names(light).filter(name => !names(dark).includes(name)).sort(), sameInDark)
  assert.deepEqual(names(dark).filter(name => !names(light).includes(name)), [])
  // A value that both themes share follows other names. A colour of its own would be the light one in the dark.
  const fixed = Object.entries(layer).filter(([block]) => block.startsWith(everyTheme)).flatMap(([, declarations]) => declarations)
    .filter(({ value }) => /#[\da-f]{3,8}\b|\b(?:rgb|rgba|hsl|oklch)\(/i.test(value))
  assert.deepEqual(fixed, [])
})

test("the blue action colour holds in every scope and carries white text", () => {
  const blues = names(light).filter(name => name.startsWith("--action-primary"))
  assert.deepEqual(blues, ["--action-primary", "--action-primary-hover"])
  for (const block of Object.keys(layer)) if (block !== light) assert.deepEqual(names(block).filter(name => blues.includes(name)), [])
  const linear = channel => channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
  for (const { name, value } of layer[light].filter(({ name }) => blues.includes(name))) {
    const [red, green, blue] = value.match(/[\da-f]{2}/gi).map(part => linear(parseInt(part, 16) / 255))
    assert.ok(1.05 / (0.2126 * red + 0.7152 * green + 0.0722 * blue + 0.05) >= 4.5, name + " is readable under white")
  }
})

test("no stylesheet or component gives a token a second value", async () => {
  const known = new Map(base.map(name => [name, undefined]))
  for (const scoped of Object.values(accents)) for (const name of scoped) known.set(name, undefined)
  // Tailwind reads the font names from the mapping too. The mapping repeats the value of the layer there.
  const shared = new Map(Object.values(layer).flat().filter(({ name }) => /^--font-(?:sans|mono)$/.test(name)).map(({ name, value }) => [name, value]))
  const second = []
  for (const path of await sources(/\.(?:css|tsx?|html)$/)) {
    if (path === "web-tokens/brand.css") continue
    const text = path.endsWith(".css") ? await read(path) : await readFile(new URL(path, src), "utf8")
    // A component sets a name in a style object, in a class such as [--name:value] or through setProperty.
    const set = path.endsWith(".css") ? values(text)
      : [...text.matchAll(/(--[\w-]+)["'\]]*\s*[:,]\s*["'`]?([^\]"'`,;}]*)/g)].map(([, name, value]) => ({ name, value }))
    for (const { name, value } of set)
      if (known.has(name) && !(path === "web-tokens/theme.css" && shared.get(name) === value)) second.push(path + " sets " + name)
  }
  assert.deepEqual(second, [])
})

test("the components and stylesheets read only names that the layer or Tailwind defines", async () => {
  // The palette of the Tailwind version that the app installs.
  const tailwind = createRequire(new URL("web-app/package.json", src)).resolve("tailwindcss/theme.css")
  const known = new Set([...base, ...declared((await readFile(tailwind, "utf8")) + theme)])
  // The page sets the height of its header for the sticky content below it, which other files place.
  known.add("--page-header-height")
  const paths = await sources(/\.(?:css|tsx)$/)
  const unknown = []
  for (const path of paths) {
    const source = path.endsWith(".css") ? await read(path) : await readFile(new URL(path, src), "utf8")
    // A file may also set a name in a rule, a style or a class of its own and read it below.
    const own = new Set([...source.matchAll(/(--[\w-]+)["'\]]*\s*:/g)].map(([, name]) => name))
    for (const [, name] of source.matchAll(/\((--[\w-]+)/g))
      if (!/^--(?:radix-|tw-|spacing$)/.test(name) && !own.has(name) && !known.has(name)) unknown.push(path + " reads " + name)
  }
  assert.ok(paths.filter(path => path.endsWith(".tsx")).length > 20, "the component sources were found")
  assert.deepEqual(unknown, [])
})

test("the shared UI defines no token of its own", () => {
  assert.deepEqual(declared(sharedUi), [])
})

/** The selectors of a stylesheet, one by one, without the steps of a keyframe. */
function selectors(css) {
  return [...css.replace(/@keyframes[^{]*\{(?:[^{}]*\{[^{}]*\})*\s*\}/g, "").matchAll(/([^{};]+)\{/g)].map(([, rule]) => rule.trim())
    .filter(rule => !rule.startsWith("@")).flatMap(rule => rule.split(/,(?![^(]*\))/)).map(selector => selector.trim())
}

test("an exported stylesheet styles only the shared views and never the page of its consumer", async () => {
  const exported = (await Promise.all(["web-tokens", "web-ui", "web-features"].map(async name =>
    Object.values(JSON.parse(await readFile(new URL(name + "/package.json", src), "utf8")).exports)
      .filter(target => typeof target === "string" && target.endsWith(".css")).map(target => name + target.slice(1))))).flat()
  assert.deepEqual(exported.sort(), ["web-features/backlog/typography.css", "web-features/knowledge-index/index-styles.css", "web-features/reviews/reviews-styles.css", "web-tokens/brand.css", "web-tokens/fonts.css",
    "web-tokens/theme.css", "web-ui/theme.css"])
  // The value layer has to reach the root. It declares custom properties there and nothing that a page shows.
  const declarations = [...(await read("web-tokens/brand.css")).matchAll(/[{;]\s*([\w-]+)\s*:/g)].map(([, name]) => name)
  assert.deepEqual([...new Set(declarations.filter(name => !name.startsWith("--")))], ["color-scheme"])
  // A selector starts at a class that carries the name of Epic, or it holds inside data-epic-ui alone. A consumer may have any other name.
  const scoped = /^(?:\.epic-|:(?:where|is)\(\[data-epic-ui\]|\.[\w-]+:where\(\[data-epic-ui\], \[data-epic-ui\] \*\))/
  for (const path of exported.filter(path => path !== "web-tokens/brand.css"))
    assert.deepEqual(selectors(await read(path)).filter(selector => !scoped.test(selector)), [], path)
})
