import assert from "node:assert/strict"
import { test } from "node:test"
import { createDestinations } from "../src/features/index/local-copy/destinations.ts"

const handbook = { workspaceId: "host-1", shortKey: "handbook" }

test("an index that the person opened in its other place keeps its workspace for its page and the pages below it", () => {
  const destinations = createDestinations()
  destinations.open(handbook, "local")

  assert.equal(destinations.workspaceOf("#/index/local/host-1/handbook"), "host-1")
  assert.equal(destinations.workspaceOf("#/index/local/host-1/handbook/sources/7k3m9q2d"), "host-1")
  // The same index on the host was not opened, and neither was the start page of the local indexes.
  for (const address of ["#/index/host-1/handbook", "#/index/local", "#/index", "#/index/local/host-1/handbook-2", "#/index/local/host-1"])
    assert.equal(destinations.workspaceOf(address), undefined, address)

  destinations.open(handbook)
  assert.equal(destinations.workspaceOf("#/index/host-1/handbook"), "host-1")
})

test("a choice of another workspace forgets the pages from before it", () => {
  const destinations = createDestinations()
  destinations.open(handbook)
  destinations.open(handbook, "local")
  destinations.forget()
  assert.deepEqual(["#/index/host-1/handbook", "#/index/local/host-1/handbook"].map(destinations.workspaceOf), [undefined, undefined])
})
