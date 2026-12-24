import assert from "node:assert/strict"
import { test } from "node:test"
import { act } from "react"
import type { WorkspaceContextSelection, WorkspaceIdentity } from "../src/contracts/epic-module.ts"
import { ToolError } from "../src/tools/tool-client.ts"
import { initialWorkspace, selectionReducer, type SelectionState, useWorkspaceSelection } from "../src/shell/workspace-selection.ts"
import { renderHook } from "./render-hook.ts"

const first = { id: "first", code: "one", name: "First" }
const second = { id: "second", code: "two", name: "Second" }
const context = { authority: "codex", threadId: "thread-1", projectId: "project-1" }
const openSecond = { kind: "open", workspace: second, scope: "thread" } as const
const linked = (workspaceId: string): WorkspaceContextSelection => ({ workspaceId, source: "thread", context })
const confirmationRequired: WorkspaceContextSelection = { ...linked(first.id), requiresConfirmation: true, requestedWorkspaceId: second.id }
// confirm, discard and linkLaunchSelection do not return their link, so a test lets the reply and its commit settle.
const settle = () => new Promise(resolve => setImmediate(resolve))

/** Renders the hook on First for a thread. Each link takes the next reply in order; `drafts` are the labels every guard check returns. */
async function selection({ replies = [], drafts = [], opened = false, source = "thread", inherited }: {
  replies?: (WorkspaceContextSelection | Error)[]
  drafts?: readonly string[]
  opened?: boolean
  source?: SelectionState["source"]
  inherited?: WorkspaceContextSelection
} = {}) {
  const links: { workspaceId: string; scope: string; confirmed?: boolean }[] = []
  const commits: { changed: boolean; workspace?: WorkspaceIdentity; discardDrafts?: true }[] = []
  let guardChecks = 0
  const gateway = {
    linkWorkspaceContext: async (workspaceId: string, _context: unknown, scope: string, _signal?: AbortSignal, confirmed?: boolean) => {
      links.push({ workspaceId, scope, confirmed })
      const reply = replies.shift()
      if (!reply || reply instanceof Error) throw reply ?? new Error("Unexpected link.")
      return reply
    },
    unlinkWorkspaceContext: async (): Promise<WorkspaceContextSelection> => {
      if (!inherited) throw new Error("Unexpected unlink.")
      return inherited
    },
  }
  const guards = () => {
    guardChecks++
    return drafts
  }
  const onCommit = (changed: boolean, workspace: WorkspaceIdentity | undefined, discardDrafts: boolean) => {
    commits.push({ changed, workspace, ...(discardDrafts && { discardDrafts: true }) })
  }
  const hook = await renderHook(() => useWorkspaceSelection({
    initial: { workspace: first, source, opened, transition: { phase: "idle" } },
    context, workspaces: [first, second], gateway, guards, onCommit,
  }))
  return { hook, links, commits, guardChecks: () => guardChecks }
}

test("launch selects an explicit workspace or a catalog with exactly one workspace", () => {
  assert.equal(initialWorkspace([first, second], "second"), second)
  assert.equal(initialWorkspace([first]), first)
  assert.equal(initialWorkspace([first, second]), undefined)
  assert.equal(initialWorkspace([first], "missing"), undefined)
  assert.equal(initialWorkspace(undefined), undefined)
})

test("the selection reducer changes only the transition until a commit replaces the workspace and returns to idle", () => {
  let state: SelectionState = { workspace: first, source: "thread", opened: false, transition: { phase: "idle" } }
  for (const transition of [
    { phase: "guarding", intent: openSecond, labels: ["Designer"] },
    { phase: "linking", intent: openSecond },
    { phase: "confirming", intent: openSecond, discardDrafts: false },
    { phase: "idle" },
    { phase: "linking", intent: openSecond },
    { phase: "failed", message: "Link unavailable." },
  ] as const) {
    state = selectionReducer(state, { type: "transition", transition })
    assert.equal(state.workspace, first)
    assert.equal(state.transition.phase, transition.phase)
  }
  state = selectionReducer(state, { type: "committed", workspace: second, source: "explicit" })
  assert.equal(state.workspace, second)
  assert.equal(state.source, "explicit")
  assert.equal(state.opened, true)
  assert.equal(state.transition.phase, "idle")
})

test("a switch that needs confirmation commits only after the confirmed link", async () => {
  const { hook, links, commits } = await selection({ replies: [confirmationRequired, linked(second.id)] })
  await act(() => hook.current.select(second))
  assert.deepEqual(hook.current.transition, { phase: "confirming", intent: openSecond, discardDrafts: false })
  assert.equal(hook.current.workspace, first)
  assert.deepEqual(commits, [])
  await act(async () => {
    hook.current.confirm()
    await settle()
  })
  assert.deepEqual(links, [
    { workspaceId: second.id, scope: "thread", confirmed: false },
    { workspaceId: second.id, scope: "thread", confirmed: true },
  ])
  assert.deepEqual(commits, [{ changed: true, workspace: second }])
  assert.equal(hook.current.workspace, second)
  assert.equal(hook.current.opened, true)
  assert.equal(hook.current.transition.phase, "idle")
})

test("cancelling a confirmation or keeping a draft leaves the current workspace open", async () => {
  const confirming = await selection({ replies: [confirmationRequired] })
  await act(() => confirming.hook.current.select(second))
  assert.equal(confirming.hook.current.transition.phase, "confirming")
  await act(async () => confirming.hook.current.cancel())
  assert.equal(confirming.hook.current.transition.phase, "idle")
  assert.equal(confirming.hook.current.workspace, first)
  assert.equal(confirming.links.length, 1)
  assert.deepEqual(confirming.commits, [])

  const guarded = await selection({ drafts: ["Designer"] })
  await act(() => guarded.hook.current.select(second))
  assert.deepEqual(guarded.hook.current.transition, { phase: "guarding", intent: openSecond, labels: ["Designer"] })
  await act(async () => guarded.hook.current.cancel())
  assert.equal(guarded.hook.current.transition.phase, "idle")
  assert.equal(guarded.hook.current.workspace, first)
  assert.deepEqual(guarded.links, [])
  assert.deepEqual(guarded.commits, [])
})

test("drafts are checked only for a workspace change, and discarding them lets the switch link and commit", async () => {
  const projectDefault: WorkspaceContextSelection = { workspaceId: second.id, source: "project", context }
  const { hook, links, commits, guardChecks } = await selection({
    replies: [linked(first.id), projectDefault, linked(second.id)], drafts: ["Designer"], opened: true,
  })
  await act(() => hook.current.select(first))
  await act(() => hook.current.setDefault(second))
  assert.equal(guardChecks(), 0)
  assert.deepEqual(links.map(link => [link.workspaceId, link.scope]), [[first.id, "thread"], [second.id, "project"]])
  assert.deepEqual(commits, [{ changed: false, workspace: first }])
  assert.deepEqual(hook.current.transition, { phase: "idle", message: "Project default updated." })

  await act(() => hook.current.select(second))
  assert.equal(guardChecks(), 1)
  assert.equal(hook.current.transition.phase, "guarding")
  assert.equal(links.length, 2)
  await act(async () => {
    hook.current.discard()
    await settle()
  })
  assert.deepEqual(links.at(-1), { workspaceId: second.id, scope: "thread", confirmed: false })
  assert.deepEqual(commits.at(-1), { changed: true, workspace: second, discardDrafts: true })
  assert.equal(hook.current.workspace, second)
})

test("confirming a draft discard clears it even when the project default is the open workspace", async () => {
  const { hook, commits } = await selection({
    drafts: ["Designer"], opened: true, inherited: { workspaceId: first.id, source: "project", context },
  })
  await act(() => hook.current.restoreDefault())
  assert.equal(hook.current.transition.phase, "guarding")
  await act(async () => { hook.current.discard(); await settle() })
  assert.deepEqual(commits, [{ changed: false, workspace: first, discardDrafts: true }])
  assert.equal(hook.current.source, "project")
})

test("a refused or failed link keeps the current workspace and a later attempt can still link", async () => {
  const refused = new ToolError("rejected", "workspace_context_link_app", "MOD101: The workspace is not available.", { code: "MOD101" })
  const { hook, links, commits } = await selection({
    replies: [refused, confirmationRequired, new Error("Link unavailable."), linked(second.id)],
  })
  await act(() => hook.current.select(second))
  assert.deepEqual(hook.current.transition, { phase: "failed", message: refused.message })
  assert.equal(hook.current.workspace, first)

  await act(() => hook.current.select(second))
  await act(async () => {
    hook.current.confirm()
    await settle()
  })
  assert.deepEqual(hook.current.transition, { phase: "confirming", intent: openSecond, discardDrafts: false, message: "Link unavailable." })
  assert.equal(hook.current.workspace, first)
  assert.deepEqual(commits, [])

  await act(async () => {
    hook.current.confirm()
    await settle()
  })
  assert.equal(links.length, 4)
  assert.deepEqual(commits, [{ changed: true, workspace: second }])
})

test("a link receipt for another workspace or one that still asks for confirmation does not commit", async () => {
  const contradictory: WorkspaceContextSelection = { ...linked(second.id), requiresConfirmation: true }
  const { hook, commits } = await selection({ replies: [linked(first.id), confirmationRequired, contradictory] })
  const mismatch = "Epic confirmed a different workspace. The current workspace is still open."
  await act(() => hook.current.select(second))
  assert.deepEqual(hook.current.transition, { phase: "failed", message: mismatch })
  assert.equal(hook.current.workspace, first)

  await act(() => hook.current.select(second))
  await act(async () => {
    hook.current.confirm()
    await settle()
  })
  assert.deepEqual(hook.current.transition, { phase: "confirming", intent: openSecond, discardDrafts: false, message: mismatch })
  assert.equal(hook.current.workspace, first)
  assert.deepEqual(commits, [])
})

test("a launch on the last selected workspace is not linked until the person chooses it in this chat", async () => {
  const { hook, links, commits } = await selection({ source: "recent", replies: [linked(first.id)] })
  let started = true

  await act(async () => {
    started = hook.current.linkLaunchSelection(first)
    await settle()
  })

  assert.equal(started, false)
  assert.deepEqual(links, [])
  assert.equal(hook.current.source, "recent")

  await act(() => hook.current.select(first))

  assert.deepEqual(links, [{ workspaceId: first.id, scope: "thread", confirmed: false }])
  assert.deepEqual(commits, [{ changed: false, workspace: first }])
  assert.equal(hook.current.source, "thread")
})

test("a pending workspace launch refuses switches and the launch link until it settles", async () => {
  const { hook, links, commits, guardChecks } = await selection({ source: null, replies: [linked(first.id), linked(second.id)] })
  let finish = () => {}
  let launch = Promise.resolve()
  await act(async () => { launch = hook.current.hold(new Promise<void>(resolve => { finish = resolve })) })
  assert.equal(hook.current.holding, true)
  await act(() => hook.current.select(second))
  await act(() => hook.current.restoreDefault())
  await act(async () => {
    hook.current.linkLaunchSelection(first)
    await settle()
  })
  assert.equal(guardChecks(), 0)
  assert.equal(links.length, 0)
  assert.equal(commits.length, 0)
  assert.deepEqual(hook.current.transition, { phase: "idle" })

  await act(async () => {
    finish()
    await launch
  })
  assert.equal(hook.current.holding, false)
  await act(async () => {
    hook.current.linkLaunchSelection(first)
    await settle()
  })
  await act(() => hook.current.select(second))
  assert.deepEqual(links.map(link => link.workspaceId), [first.id, second.id])
  assert.deepEqual(commits, [{ changed: false, workspace: first }, { changed: true, workspace: second }])
})
