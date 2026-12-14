import assert from "node:assert/strict"
import { test } from "node:test"
import { createScope } from "@epic/web-ui/scope"
import { draftedSettingsPage, settingsDraft, settingsDraftKey, workspaceSettingsDraftKey } from "../src/features/workspace/settings-draft.ts"
import type { SettingsPageDefinition } from "../src/features/workspace/workspace-contracts.ts"

const page: SettingsPageDefinition = { id: "connector.example", title: "Example", scope: "installation", fields: [
  { id: "url", label: "Service URL", editor: "url", readOnly: false, maximumLength: null },
  { id: "ask", label: "Ask before linking", editor: "toggle", readOnly: false, maximumLength: null },
  { id: "configured", label: "Token", editor: "status", readOnly: true, maximumLength: null },
] }
const href = "#/workspace/settings"
const saved = { url: "https://example.test/team", ask: false, configured: true }

const folderPage: SettingsPageDefinition = { id: "workspace.folder", title: "Workspace folder", scope: "workspace", fields: [
  { id: "folder", label: "Folder", editor: "folder", readOnly: false, maximumLength: 150 },
  { id: "state", label: "Folder state", editor: "status", readOnly: true, maximumLength: null },
] }
const noFolder = { folder: null, state: "Not set" }

/** The scopes as the shell keeps them: the workspace scope is a child of the launch scope. */
function open() {
  const launch = createScope()
  const workspace = createScope(launch)
  return { launch, workspace, scopes: { launch, workspace }, draft: launch.drafts.open(settingsDraftKey(page.id), settingsDraft(page, href)) }
}

const openFolder = (workspace: ReturnType<typeof createScope>, workspaceId: string) =>
  workspace.drafts.open(workspaceSettingsDraftKey(workspaceId, folderPage.id), settingsDraft(folderPage, href))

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
  const { launch, scopes, draft } = open()
  launch.drafts.open("workspace.setup:draft-1", { label: "Workspace setup", initial: "" }).set("typed")
  draft.rebase(saved)
  assert.equal(draftedSettingsPage(scopes), undefined)

  draft.set({ ...saved, ask: true })
  assert.equal(draftedSettingsPage(scopes), "connector.example")
  assert.equal(draftedSettingsPage(scopes, "workspace-2"), "connector.example")

  draft.clear()
  assert.equal(draftedSettingsPage(scopes), undefined)
})

test("the draft of a workspace page lives in the workspace scope, under the workspace it belongs to", () => {
  const { launch, workspace } = open()
  const draft = openFolder(workspace, "workspace-2")
  draft.rebase(noFolder)

  draft.set({ ...noFolder, folder: "  " })
  assert.equal(draft.dirty(), false)
  draft.set({ ...noFolder, state: "Ready" })
  assert.equal(draft.dirty(), false)

  draft.set({ ...noFolder, folder: "C:\\Epic\\second" })
  assert.deepEqual(workspace.drafts.dirty(), [{ key: "settings.workspace:workspace-2:workspace.folder", label: "Workspace folder", href }])
  assert.deepEqual(launch.drafts.dirty(), [])
})

test("the end of the workspace scope ends the draft of a workspace page and keeps the draft of an installation page", () => {
  const { launch, workspace, draft } = open()
  draft.rebase(saved)
  draft.set({ ...saved, ask: true })
  const folder = openFolder(workspace, "workspace-2")
  folder.rebase(noFolder)
  folder.set({ ...noFolder, folder: "C:\\Epic\\second" })

  workspace.end()

  assert.deepEqual(workspace.drafts.dirty(), [])
  assert.deepEqual(launch.drafts.dirty(), [{ key: "settings:connector.example", label: "Example", href }])
})

test("a return to Settings opens on the workspace page that holds a draft for the selected workspace", () => {
  const { scopes, workspace, draft } = open()
  const folder = openFolder(workspace, "workspace-2")
  folder.rebase(noFolder)
  assert.equal(draftedSettingsPage(scopes, "workspace-2"), undefined)

  folder.set({ ...noFolder, folder: "C:\\Epic\\second" })
  assert.equal(draftedSettingsPage(scopes, "workspace-2"), "workspace.folder")
  // The draft belongs to one workspace: another selection, or none, does not open on it.
  assert.equal(draftedSettingsPage(scopes, "workspace-1"), undefined)
  assert.equal(draftedSettingsPage(scopes), undefined)

  // The draft of the selected workspace comes before a draft of the installation.
  draft.rebase(saved)
  draft.set({ ...saved, ask: true })
  assert.equal(draftedSettingsPage(scopes, "workspace-2"), "workspace.folder")
  assert.equal(draftedSettingsPage(scopes, "workspace-1"), "connector.example")
})
