import assert from "node:assert/strict"
import { test } from "node:test"
import { indexWorkspace } from "@epic/web-features/knowledge-index/navigation"

// The host lists its workspaces in its own order, and the workspace selected on this PC may be any of them or none.
const first = { id: "first", code: "FST", name: "First" }
const second = { id: "second", code: "SND", name: "Second" }
const workspaces = [first, second]

test("a requested workspace is shown or is missing, and neither discovery nor a preference replaces it", () => {
  assert.equal(indexWorkspace(workspaces, "second"), second)
  assert.equal(indexWorkspace(workspaces, "second", true, "first"), second)
  assert.equal(indexWorkspace(workspaces, "gone"), undefined)
  assert.equal(indexWorkspace(workspaces, "gone", true, "first"), undefined)
})

test("a storage that discovers its workspace starts at the preferred one when its catalog has it", () => {
  assert.equal(indexWorkspace(workspaces, undefined, true, "second"), second)
  assert.equal(indexWorkspace(workspaces, undefined, true, "first"), first)
})

test("discovery shows the first workspace when the catalog lacks the preferred one or none is preferred", () => {
  assert.equal(indexWorkspace(workspaces, undefined, true, "gone"), first)
  assert.equal(indexWorkspace(workspaces, undefined, true), first)
  assert.equal(indexWorkspace([], undefined, true, "second"), undefined)
})

test("a storage that does not discover shows no workspace without a request, preferred or not", () => {
  assert.equal(indexWorkspace(workspaces), undefined)
  assert.equal(indexWorkspace(workspaces, undefined, false, "second"), undefined)
})
