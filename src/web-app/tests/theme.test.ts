import assert from "node:assert/strict"
import { test } from "node:test"

import { isTheme, readThemePreference, resolveTheme, themeStorageKey, writeThemePreference } from "../src/lib/theme.ts"

function storage(value: string | null) {
  const values = new Map(value === null ? [] : [[themeStorageKey, value]])
  return {
    getItem: (key: string) => values.get(key) ?? null,
    setItem: (key: string, item: string) => { values.set(key, item) },
  }
}

test("explicit light and dark choices override host and operating system changes", () => {
  for (const choice of ["light", "dark"] as const) {
    for (const host of ["light", "dark", undefined] as const) {
      for (const systemDark of [true, false]) assert.equal(resolveTheme(choice, host, systemDark), choice)
    }
  }
})

test("an unselected theme follows the MCP host and falls back to the operating system", () => {
  assert.equal(resolveTheme("system", "dark", false), "dark")
  assert.equal(resolveTheme("system", "light", true), "light")
  assert.equal(resolveTheme("system", undefined, true), "dark")
  assert.equal(resolveTheme("system", undefined, false), "light")
})

test("saved theme choices survive a reload while missing or invalid preferences follow the host or system", () => {
  const saved = storage(null)
  assert.equal(readThemePreference(() => saved), "system")
  for (const choice of ["dark", "light"] as const) {
    writeThemePreference(choice, () => saved)
    assert.equal(readThemePreference(() => saved), choice)
  }
  for (const invalid of ["", "Dark", "sepia", "null", "system"]) {
    assert.equal(readThemePreference(() => storage(invalid)), "system")
  }
})

test("sandboxed or unavailable browser storage never blocks theme selection", () => {
  const denied = () => { throw new Error("SecurityError") }
  const broken = () => ({ getItem() { throw new Error("SecurityError") }, setItem() { throw new Error("QuotaExceededError") } })
  assert.equal(readThemePreference(denied), "system")
  assert.equal(readThemePreference(broken), "system")
  assert.doesNotThrow(() => writeThemePreference("dark", denied))
  assert.doesNotThrow(() => writeThemePreference("light", broken))
})

test("embedded view theme messages accept only light and dark values", () => {
  assert.equal(isTheme("light"), true)
  assert.equal(isTheme("dark"), true)
  for (const value of ["Dark", "system", "", null, undefined, true, { theme: "dark" }]) assert.equal(isTheme(value), false)
})
