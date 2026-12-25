import assert from "node:assert/strict"
import { test } from "node:test"

import { showsWorkItems } from "@epic/web-features/designer/scenario-model"

const boards = { id: "connection", provider: "AzureDevOps", serviceUrl: "https://dev.azure.com/example" }

test("a scenario shows work items only when its workspace has a work-item provider", () => {
  assert.equal(showsWorkItems({ data: { connections: [boards] } }), true)
  assert.equal(showsWorkItems({ data: { connections: [] } }), false)
})

test("a scenario without a provider shows work items when it has links, or when they could not be read", () => {
  const providers = { data: { connections: [] } }
  assert.equal(showsWorkItems(providers, { data: { references: [{ referenceId: "reference", item: null }] } }), true)
  assert.equal(showsWorkItems(providers, { error: "Workspace storage is temporarily unavailable." }), true)
  assert.equal(showsWorkItems(providers, { data: { references: [] } }), false)
  assert.equal(showsWorkItems(providers, undefined), false)
})

test("a scenario shows no work items while the providers of its workspace are still being read", () => {
  assert.equal(showsWorkItems(undefined), false)
})

test("a failed provider read keeps work items visible, so the failure is shown", () => {
  assert.equal(showsWorkItems({ error: "Workspace storage is temporarily unavailable." }), true)
})
