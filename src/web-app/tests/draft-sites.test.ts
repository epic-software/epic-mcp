import assert from "node:assert/strict"
import { readFileSync, readdirSync } from "node:fs"
import { test } from "node:test"
import { workspaceSetupDraft } from "../src/contracts/epic-module.ts"
import { stepDraftKey } from "../src/features/designer/step-draft.ts"
import { settingsDraftKey, workspaceSettingsDraftKey } from "../src/features/workspace/settings-draft.ts"

// The lifetime matrix (tests/browser/draft-lifetimes.spec.ts) has one driver per kind of draft that a scope holds.
// These tests tie the drivers to the source, so a site that moves onto the draft store cannot skip the matrix.

/** Every function that builds the key of a scope-held draft, with a key it builds. */
const keyBuilders: Record<string, string> = {
  workspaceSetupDraft: workspaceSetupDraft("id"),
  settingsDraftKey: settingsDraftKey("id"),
  workspaceSettingsDraftKey: workspaceSettingsDraftKey("workspace", "id"),
  stepDraftKey: stepDraftKey({ workspaceId: "workspace", domainId: "context" }, "id"),
}
/** The kind of a draft is its key up to the first colon. */
const kind = (key: string) => key.slice(0, key.indexOf(":"))

const roots = { "web-app/src": new URL("../src/", import.meta.url), "web-ui": new URL("../../web-ui/", import.meta.url),
  "web-features": new URL("../../web-features/", import.meta.url) }
/** The store itself, which opens the key that `useDraft` is given. */
const store = "web-ui/scope.ts"
/** The one site that adopts: it reports drafts that still live in component state. The scope cannot hold those, so no driver covers them. */
const reporter = "web-ui/chrome/leave-guard.tsx"

const sources = Object.entries(roots).flatMap(([name, root]) => readdirSync(root, { recursive: true, encoding: "utf8" })
  .map(path => path.replaceAll("\\", "/"))
  .filter(path => /\.tsx?$/.test(path) && !path.includes("node_modules/") && !path.startsWith("dist/"))
  .map(path => ({ path: `${name}/${path}`, text: readFileSync(new URL(path, root), "utf8") })))
  .filter(source => source.path !== store)

/** The calls that hold a value draft in a scope, with the function that builds the key where the call names one. */
function held(text: string) {
  return [...text.matchAll(/\buseDraft(?:<[^>]*>)?\(\s*[^,()]+(?:\(\))?,\s*(\w+)?|\.drafts\.open(?:<[^>]*>)?\(\s*(\w+)?/g)]
    .map(call => ({ call: call[0], builder: call[1] ?? call[2] }))
}

test("every draft that a scope holds gets its key from a known key builder", () => {
  const sites = sources.flatMap(source => held(source.text).map(site => ({ ...site, path: source.path })))
  assert.ok(sites.length >= 3, "the scan finds the sites that hold a draft")
  for (const site of sites) {
    assert.ok(site.builder !== undefined && Object.hasOwn(keyBuilders, site.builder),
      `${site.path} holds a draft with "${site.call}". Name its key builder in this test, and give its kind a driver in the lifetime matrix.`)
  }
})

test("only the reporter of component-state drafts adopts a draft", () => {
  const adopting = sources.filter(source => /\.drafts\.adopt\(/.test(source.text)).map(source => source.path)
  assert.deepEqual(adopting, [reporter], "a site that adopts a draft of its own needs a driver in the lifetime matrix, or a reason here")
})

test("every kind of draft that a scope holds has a driver in the lifetime matrix, and every driver has a kind", () => {
  const used = new Set(sources.flatMap(source => held(source.text)).map(site => keyBuilders[site.builder ?? ""]).filter(Boolean).map(kind))
  const matrix = readFileSync(new URL("./browser/draft-lifetimes.spec.ts", import.meta.url), "utf8")
  const drivers = [...matrix.matchAll(/^\s*draft: "([^"]+)",\r?$/gm)].map(driver => driver[1])

  assert.deepEqual([...used].sort(), Object.values(keyBuilders).map(kind).sort(), "a key builder that no site uses")
  assert.deepEqual(drivers.sort(), [...used].sort())
})
