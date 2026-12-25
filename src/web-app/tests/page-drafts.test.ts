import assert from "node:assert/strict"
import { test } from "node:test"
import { act } from "react"
import { usePageDrafts } from "@epic/web-ui/page-drafts"
import { createScope } from "@epic/web-ui/scope"
import { renderHook } from "./render-hook.ts"

test("a shell asks for the open drafts of a page without a render, and a discard starts a new page", async () => {
  const workspace = createScope()
  const hook = await renderHook(() => usePageDrafts(workspace))
  const { view, open, discard, revision } = hook.current
  assert.deepEqual(open(), [])

  const release = view.page.drafts.adopt("form", { label: "Backlog", dirty: () => true, clear() {} })
  assert.deepEqual(open().map(({ label }) => label), ["Backlog"])
  release()
  assert.deepEqual(open(), [])

  view.page.drafts.adopt("form", { label: "Backlog", dirty: () => true, clear() {} })
  await act(async () => discard())
  assert.deepEqual(open(), [])
  assert.equal(view.page.signal.aborted, true)
  assert.equal(workspace.signal.aborted, false)
  assert.equal(hook.current.revision, revision + 1)
  assert.equal(hook.current.view.page.signal.aborted, false)
  // The functions stay the same, so a listener that was registered once asks about the new page.
  assert.equal(hook.current.open, open)
  hook.current.view.page.drafts.adopt("form", { label: "Backlog", dirty: () => true, clear() {} })
  assert.equal(open().length, 1)
})

test("a draft that the workspace holds outlives the page and is no reason to ask", async () => {
  const workspace = createScope()
  const { current } = await renderHook(() => usePageDrafts(workspace))
  workspace.drafts.open("step", { label: "Designer", initial: "" }).set("typed")
  assert.deepEqual(current.open(), [])
  await act(async () => current.discard())
  assert.deepEqual(workspace.drafts.dirty().map(({ label }) => label), ["Designer"])
})

test("another workspace gets a page of its own", async () => {
  const [first, second] = [createScope(), createScope()]
  let workspace = first
  let render = () => {}
  const { useReducer } = await import("react")
  const hook = await renderHook(() => {
    render = useReducer((count: number) => count + 1, 0)[1]
    return usePageDrafts(workspace)
  })
  hook.current.view.page.drafts.adopt("form", { label: "Backlog", dirty: () => true, clear() {} })
  await act(async () => { workspace = second; render() })
  assert.equal(hook.current.view.workspace, second)
  assert.deepEqual(hook.current.open(), [])
  assert.equal(hook.current.revision, 1)
})
