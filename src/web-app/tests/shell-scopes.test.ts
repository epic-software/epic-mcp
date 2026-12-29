import assert from "node:assert/strict"
import { test } from "node:test"
import { workspaceSetupDraft } from "../src/contracts/epic-module.ts"
import type { ViewId } from "@epic/web-ui/router"
import { createScope } from "@epic/web-ui/scope"
import { settingsDraftKey, workspaceSettingsDraftKey } from "../src/features/workspace/settings-draft.ts"
import { createShellScopes } from "../src/shell/scopes.ts"

const views = ["workspace", "index", "designer"] as const
const settingsPage = "#/workspace/settings"

function shell(shown: ViewId = "workspace") {
  const launch = createScope()
  const scopes = createShellScopes(launch, views)
  scopes.show(shown)
  return { launch, scopes }
}

/** A committed selection of another workspace, outside Workspace setup. */
const otherWorkspace = { changed: true, discardDrafts: false, leftSetup: undefined }

/** Reports a draft the way a site does that still holds it in component state. */
function report(scopes: ReturnType<typeof createShellScopes>, view: ViewId, label: string, boundary: "page" | "workspace" = "page") {
  return scopes.view(view)?.[boundary].drafts.adopt(`reported:${view}:${label}`, { label, dirty: () => true, clear() {} })
}

test("a workspace change discards the drafts of the workspace and of every page, and keeps the launch", () => {
  const { launch, scopes } = shell()
  const settings = launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage })
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  settings.set("typed")
  steps.set(["typed"])
  report(scopes, "index", "Index")
  report(scopes, "workspace", "Reviews comment", "workspace")
  const before = { workspace: scopes.workspace, index: scopes.view("index") }

  assert.equal(scopes.commit(otherWorkspace), true)

  assert.equal(before.workspace.signal.aborted, true)
  assert.equal(before.index?.page.signal.aborted, true)
  assert.equal(scopes.workspace.signal.aborted, false)
  assert.equal(scopes.view("index")?.page.signal.aborted, false)
  assert.equal(scopes.view("index")?.workspace, scopes.workspace)
  assert.equal(steps.get(), null)
  assert.deepEqual(scopes.workspaceDrafts(), [])
  assert.equal(launch.signal.aborted, false)
  assert.equal(settings.get(), "typed")
})

test("a workspace change asks about workspace drafts and reported drafts of every view, and never about a launch draft", () => {
  const { launch, scopes } = shell()
  launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage }).set("typed")
  assert.deepEqual(scopes.workspaceDrafts(), [])

  scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null }).set([])
  report(scopes, "designer", "Designer")
  report(scopes, "index", "Index")
  report(scopes, "workspace", "Reviews comment", "workspace")

  assert.deepEqual(scopes.workspaceDrafts(), ["Designer", "Reviews comment", "Index"])
})

/** Holds a setup draft the way Workspace setup does: blank input is no draft. */
function setup(launch: ReturnType<typeof createScope>, draftId: string) {
  return launch.drafts.open(workspaceSetupDraft(draftId), { label: "Workspace setup", initial: "", dirty: (name: string) => name.trim() !== "" })
}

test("a workspace change asks about the draft of the Workspace setup it leaves, and about no other launch draft", () => {
  const { launch, scopes } = shell()
  launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage }).set("typed")
  const draft = setup(launch, "draft-1")
  assert.deepEqual(scopes.workspaceDrafts("draft-1"), [])

  draft.set("Unfinished workspace")
  report(scopes, "index", "Index")

  assert.deepEqual(scopes.workspaceDrafts("draft-1"), ["Workspace setup", "Index"])
  assert.deepEqual(scopes.workspaceDrafts("draft-2"), ["Index"])
  assert.deepEqual(scopes.workspaceDrafts(), ["Index"])
})

test("a setup draft that is cleared when its workspace is saved is not asked about in the same tick", () => {
  const { launch, scopes } = shell()
  const draft = setup(launch, "draft-1")
  draft.set("Saved workspace")

  draft.clear()

  assert.deepEqual(scopes.workspaceDrafts("draft-1"), [])
})

test("a commit that leaves Workspace setup discards its draft, with or without a workspace change, and nothing else", () => {
  const { launch, scopes } = shell()
  const settings = launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage })
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  const draft = setup(launch, "draft-1")
  settings.set("typed")
  steps.set(["typed"])
  draft.set("Unfinished workspace")

  assert.equal(scopes.commit({ changed: false, discardDrafts: false, leftSetup: "draft-1" }), false)

  assert.equal(draft.get(), "")
  assert.deepEqual(launch.drafts.dirty().map(held => held.key), ["settings:reviews"])
  assert.equal(settings.get(), "typed")
  assert.deepEqual(steps.get(), ["typed"])
  assert.equal(scopes.workspace.signal.aborted, false)

  draft.set("Typed again")
  assert.equal(scopes.commit({ ...otherWorkspace, leftSetup: "draft-1" }), true)
  assert.equal(draft.get(), "")
  assert.deepEqual(launch.drafts.dirty().map(held => held.key), ["settings:reviews"])
  assert.equal(steps.get(), null)
})

test("a commit outside Workspace setup keeps the setup draft, and one without a change or a discard keeps every scope", () => {
  const { launch, scopes } = shell()
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  const draft = setup(launch, "draft-1")
  steps.set(["typed"])
  draft.set("Unfinished workspace")
  const before = scopes.workspace

  assert.equal(scopes.commit({ changed: false, discardDrafts: false, leftSetup: undefined }), false)

  assert.equal(scopes.workspace, before)
  assert.deepEqual(steps.get(), ["typed"])
  assert.equal(draft.get(), "Unfinished workspace")

  assert.equal(scopes.commit(otherWorkspace), true)
  assert.equal(draft.get(), "Unfinished workspace")
})

test("a confirmed discard ends the workspace scope and its pages, also when the same workspace stays selected", () => {
  const { scopes } = shell()
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  steps.set(["typed"])
  report(scopes, "index", "Index")
  const before = { workspace: scopes.workspace, index: scopes.view("index") }

  assert.equal(scopes.commit({ changed: false, discardDrafts: true, leftSetup: undefined }), true)

  assert.equal(before.workspace.signal.aborted, true)
  assert.equal(before.index?.page.signal.aborted, true)
  assert.equal(steps.get(), null)
  assert.deepEqual(scopes.workspaceDrafts(), [])
})

test("a page link asks about the reported drafts of its own view and the held drafts of the page it leaves", () => {
  const { launch, scopes } = shell()
  launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage }).set("typed")
  scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null }).set([])
  report(scopes, "workspace", "Reviews issue")
  report(scopes, "workspace", "Reviews comment", "workspace")
  report(scopes, "index", "Index")

  assert.deepEqual(scopes.pageDrafts("workspace", settingsPage), ["Reviews issue", "Settings"])
  assert.deepEqual(scopes.pageDrafts("workspace", "#/workspace/changes"), ["Reviews issue"])
  assert.deepEqual(scopes.pageDrafts("index", "#/index"), ["Index"])
  assert.deepEqual(scopes.pageDrafts("designer", "#/designer"), [])
})

test("the draft of a workspace settings page is named by a page link out of Settings and by a workspace change, and each ends it", () => {
  const { launch, scopes } = shell()
  const installation = launch.drafts.open(settingsDraftKey("connector.ado"), { label: "Azure DevOps", initial: "", href: settingsPage })
  const folder = scopes.workspace.drafts.open(workspaceSettingsDraftKey("workspace-2", "workspace.folder"), { label: "Workspace folder", initial: "", href: settingsPage })
  installation.set("typed")
  folder.set("/projects/zulu")

  // A page link out of Settings names both drafts. A workspace change names the one it ends.
  assert.deepEqual(scopes.pageDrafts("workspace", settingsPage), ["Azure DevOps", "Workspace folder"])
  assert.deepEqual(scopes.workspaceDrafts(), ["Workspace folder"])

  assert.equal(scopes.commit(otherWorkspace), true)

  assert.equal(folder.get(), "")
  assert.equal(installation.get(), "typed")
  assert.deepEqual(scopes.pageDrafts("workspace", settingsPage), ["Azure DevOps"])
  assert.deepEqual(scopes.workspaceDrafts(), [])

  // The next workspace holds a draft of its own, and a confirmed page link discards it with the installation draft.
  const next = scopes.workspace.drafts.open(workspaceSettingsDraftKey("workspace-1", "workspace.folder"), { label: "Workspace folder", initial: "", href: settingsPage })
  next.set("/projects/alpha")
  scopes.discardPage("workspace", settingsPage)

  assert.equal(next.get(), "")
  assert.equal(installation.get(), "")
  assert.deepEqual(scopes.workspaceDrafts(), [])
})

test("a page discard ends the page of one view and discards the held drafts of that page only", () => {
  const { launch, scopes } = shell()
  const settings = launch.drafts.open("settings:reviews", { label: "Settings", initial: "", href: settingsPage })
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  settings.set("typed")
  steps.set(["typed"])
  report(scopes, "workspace", "Reviews issue")
  report(scopes, "workspace", "Reviews comment", "workspace")
  report(scopes, "index", "Index")
  const before = { workspace: scopes.view("workspace"), index: scopes.view("index") }

  scopes.discardPage("workspace", settingsPage)

  assert.equal(before.workspace?.page.signal.aborted, true)
  assert.equal(scopes.view("workspace")?.page.signal.aborted, false)
  assert.equal(scopes.view("index"), before.index)
  assert.equal(before.index?.page.signal.aborted, false)
  assert.equal(scopes.workspace.signal.aborted, false)
  assert.equal(settings.get(), "")
  assert.deepEqual(steps.get(), ["typed"])
  assert.deepEqual(scopes.pageDrafts("workspace", settingsPage), [])
  assert.deepEqual(scopes.workspaceDrafts(), ["Designer", "Reviews comment", "Index"])
})

test("a report made to an ended page is ignored, and the new page starts clean", () => {
  const { scopes } = shell()
  const before = scopes.view("index")

  scopes.discardPage("index", "#/index")
  before?.page.drafts.adopt("reported:late", { label: "Index", dirty: () => true, clear() {} })

  assert.deepEqual(scopes.pageDrafts("index", "#/index"), [])
  assert.deepEqual(scopes.workspaceDrafts(), [])
})

test("a view is visible when the shell shows it, also after the workspace changed", () => {
  const scopes = createShellScopes(createScope(), views)
  assert.equal(scopes.view("workspace")?.visible(), false, "no view is visible before the shell shows one")

  scopes.show("workspace")
  assert.equal(scopes.view("workspace")?.visible(), true)
  assert.equal(scopes.view("index")?.visible(), false)

  scopes.show("index")
  assert.equal(scopes.view("workspace")?.visible(), false)
  assert.equal(scopes.view("index")?.visible(), true)

  scopes.commit(otherWorkspace)
  assert.equal(scopes.view("workspace")?.visible(), false)
  assert.equal(scopes.view("index")?.visible(), true)
})

test("a new launch ends the workspace and every page with the launch scope", () => {
  const { launch, scopes } = shell()
  const steps = scopes.workspace.drafts.open<string[] | null>("designer.steps:flow", { label: "Designer", initial: null })
  steps.set(["typed"])
  report(scopes, "index", "Index")

  launch.end()

  assert.equal(scopes.workspace.signal.aborted, true)
  assert.equal(scopes.view("index")?.page.signal.aborted, true)
  assert.equal(steps.get(), null)
  assert.deepEqual(scopes.workspaceDrafts(), [])
})
