import assert from "node:assert/strict"
import { readFile } from "node:fs/promises"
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
  brand: ["--action", "--action-foreground", "--code-background", "--code-foreground", "--code-gutter", "--code-highlight", "--popover", "--popover-foreground",
    "--scenario-border", "--scenario-foreground", "--scenario-muted", "--scenario-panel", "--scenario-surface", "--syntax-keyword", "--syntax-name", "--syntax-string", "--syntax-value"],
}

test("the token mapping defines each utility once", () => {
  const names = declared(theme)
  assert.deepEqual(names.filter((name, index) => names.indexOf(name) !== index), [])
})

for (const [shell, names] of Object.entries(missing)) {
  test(`the ${shell} layer gives every semantic name a value, apart from the recorded gaps`, async () => {
    const values = new Set(declared(await read(`web-tokens/${shell}.css`)))
    assert.deepEqual([...required].filter(name => !values.has(name)).sort(), names)
  })
}

test("the shared UI defines no token of its own", () => {
  assert.deepEqual(declared(sharedUi), [])
})
