import assert from "node:assert/strict"
import { test } from "node:test"
import { initialWorkspace, selectionReducer, type SelectionState } from "../src/shell/workspace-selection.ts"

const first = { id: "first", code: "one", name: "First" }
const second = { id: "second", code: "two", name: "Second" }

test("launch selects an explicit workspace or a catalog with exactly one workspace", () => {
  assert.equal(initialWorkspace([first, second], "second"), second)
  assert.equal(initialWorkspace([first]), first)
  assert.equal(initialWorkspace([first, second]), undefined)
  assert.equal(initialWorkspace([first], "missing"), undefined)
  assert.equal(initialWorkspace(undefined), undefined)
})

test("a guard, cancelled confirmation or failed link keeps the current workspace through commit", () => {
  const intent = { kind: "open", scope: "thread", workspace: second } as const
  let state: SelectionState = { workspace: first, source: "thread", opened: false, transition: { phase: "idle" } }
  for (const transition of [
    { phase: "guarding", intent, labels: ["Designer"] },
    { phase: "linking", intent },
    { phase: "confirming", intent },
    { phase: "idle" },
    { phase: "linking", intent },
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
})
