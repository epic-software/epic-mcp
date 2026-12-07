import assert from "node:assert/strict"
import { test } from "node:test"
import { createScope } from "@epic/web-ui/scope"
import { draftedSettingsPage, settingsDraft, settingsDraftKey } from "../src/features/workspace/settings-draft.ts"
import type { SettingsPageDefinition } from "../src/features/workspace/workspace-contracts.ts"

const page: SettingsPageDefinition = { id: "connector.example", title: "Example", fields: [
  { id: "url", label: "Service URL", editor: "url", readOnly: false, maximumLength: null },
  { id: "ask", label: "Ask before linking", editor: "toggle", readOnly: false, maximumLength: null },
  { id: "configured", label: "Token", editor: "status", readOnly: true, maximumLength: null },
] }
const href = "#/workspace/settings"
const saved = { url: "https://example.test/team", ask: false, configured: true }

function open() {
  const launch = createScope()
  return { launch, draft: launch.drafts.open(settingsDraftKey(page.id), settingsDraft(page, href)) }
}

test("a settings page holds no draft before its values are read", () => {
  const { launch, draft } = open()

  assert.equal(draft.get(), undefined)
  assert.equal(draft.dirty(), false)
  assert.deepEqual(launch.drafts.dirty(), [])
})

test("only a difference in an editable value is a settings draft", () => {
  const { launch, draft } = open()
  draft.rebase(saved)
  assert.equal(draft.get(), saved)

  draft.set({ ...saved, url: " https://example.test/team " })
  assert.equal(draft.dirty(), false)
  draft.set({ ...saved, configured: false })
  assert.equal(draft.dirty(), false)

  draft.set({ ...saved, ask: true })
  assert.equal(draft.dirty(), true)
  assert.deepEqual(launch.drafts.dirty(), [{ key: "settings:connector.example", label: "Example", href }])
})

test("reloaded values move the baseline: an edit stays, an untouched page follows", () => {
  const { draft } = open()
  draft.rebase(saved)
  const reloaded = { ...saved, url: "https://example.test/other" }

  draft.rebase(reloaded)
  assert.equal(draft.get(), reloaded)

  const edited = { ...reloaded, ask: true }
  draft.set(edited)
  draft.rebase({ ...saved, configured: false })
  assert.deepEqual(draft.get(), { ...saved, ask: true, configured: false })
  assert.equal(draft.dirty(), true)
})

test("an edit that the reloaded values already contain is no draft any more", () => {
  const { draft } = open()
  draft.rebase(saved)
  draft.set({ ...saved, ask: true })
  const reloaded = { ...saved, ask: true, configured: false }

  draft.rebase(reloaded)

  assert.equal(draft.dirty(), false)
  assert.equal(draft.get(), reloaded)
})

test("a save makes the result the baseline and ends the draft", () => {
  const { launch, draft } = open()
  draft.rebase(saved)
  draft.set({ ...saved, ask: true })
  const result = { url: "https://example.test/normalised", ask: true, configured: true }

  draft.rebase(result)
  draft.clear()

  assert.equal(draft.get(), result)
  assert.deepEqual(launch.drafts.dirty(), [])
})

test("a return to Settings opens on the page that holds a draft", () => {
  const { launch, draft } = open()
  launch.drafts.open("workspace.setup:draft-1", { label: "Workspace setup", initial: "" }).set("typed")
  draft.rebase(saved)
  assert.equal(draftedSettingsPage(launch), undefined)

  draft.set({ ...saved, ask: true })
  assert.equal(draftedSettingsPage(launch), "connector.example")

  draft.clear()
  assert.equal(draftedSettingsPage(launch), undefined)
})
