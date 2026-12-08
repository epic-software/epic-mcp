import assert from "node:assert/strict"
import { test } from "node:test"

import { showsWorkItems } from "../src/features/designer/scenario-model.ts"

const boards = { id: "connection", provider: "AzureDevOps", serviceUrl: "https://dev.azure.com/example" }

test("a scenario shows work items only when its workspace has a work-item provider", () => {
  assert.equal(showsWorkItems({ data: { connections: [boards] } }), true)
  assert.equal(showsWorkItems({ data: { connections: [] } }), false)
})

test("a scenario shows no work items while the providers of its workspace are still being read", () => {
  assert.equal(showsWorkItems(undefined), false)
})

test("a failed provider read keeps work items visible, so the failure is shown", () => {
  assert.equal(showsWorkItems({ error: "Workspace storage is temporarily unavailable." }), true)
})
