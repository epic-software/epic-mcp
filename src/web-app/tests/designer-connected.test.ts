import assert from "node:assert/strict"
import { test } from "node:test"
import { connectedWorkspaces, shownWorkspace } from "../src/features/designer/connected-workspaces.ts"
import { connectedDesignerPages, designerHref, designerPages } from "../src/features/designer/routes.ts"
import { pageNavigation, resolvePage, type EpicView } from "../src/shell/routes.ts"

// The Designer view as the registry composes it: what a connected installation adds comes first, so its addresses resolve first.
function composedDesignerView(connected: boolean): EpicView {
  return { id: "designer", title: "Designer", home: "#/designer", features: [
    { view: "designer", requires: "connected", enabled: connected, pages: connectedDesignerPages(place => JSON.stringify({ connected: place })) },
    { view: "designer", title: "Designer", home: "#/designer", enabled: true, pages: designerPages(place => JSON.stringify({ local: place })) },
  ] }
}

const context = {} as Parameters<NonNullable<ReturnType<typeof resolvePage>>["render"]>[0]
function shown(view: EpicView, hash: string) {
  const resolved = resolvePage(view, hash)
  return resolved && JSON.parse(resolved.render(context) as string)
}

test("a Designer address names its storage: the host under connected, this PC otherwise", () => {
  assert.equal(designerHref({}), "#/designer")
  assert.equal(designerHref({ contextId: "DOM-1" }), "#/designer/DOM-1")
  assert.equal(designerHref({ contextId: "DOM-1", scenarioId: "order" }), "#/designer/DOM-1/order")
  assert.equal(designerHref({}, "connected"), "#/designer/connected")
  assert.equal(designerHref({ contextId: "DOM-1" }, "connected"), "#/designer/connected/DOM-1")
  assert.equal(designerHref({ contextId: "DOM-1", scenarioId: "order" }, "connected"), "#/designer/connected/DOM-1/order")
})

test("the addresses under connected open the models of the host, and every other address the models on this PC", () => {
  const view = composedDesignerView(true)
  assert.deepEqual(shown(view, "#/designer"), { local: {} })
  assert.deepEqual(shown(view, "#/designer/DOM-1"), { local: { contextId: "DOM-1" } })
  assert.deepEqual(shown(view, "#/designer/DOM-1/order"), { local: { contextId: "DOM-1", scenarioId: "order" } })
  assert.deepEqual(shown(view, "#/designer/connected"), { connected: {} })
  assert.deepEqual(shown(view, "#/designer/connected/DOM-1"), { connected: { contextId: "DOM-1" } })
  assert.deepEqual(shown(view, "#/designer/connected/DOM-1/order"), { connected: { contextId: "DOM-1", scenarioId: "order" } })
})

test("the pages of the host need no workspace on this PC, and the pages of this PC keep their workspace rule", () => {
  const view = composedDesignerView(true)
  const missing = () => null
  const local = designerPages(() => null, { missingWorkspace: missing })
  assert.deepEqual(local.map(page => page.missingWorkspace), [missing, missing, missing])
  for (const hash of ["#/designer/connected", "#/designer/connected/DOM-1", "#/designer/connected/DOM-1/order"]) {
    const page = resolvePage(view, hash)!.page
    assert.equal(page.missingWorkspace, undefined, hash)
    assert.equal(page.needsWorkspace, undefined, hash)
    // Another workspace on this PC is no choice among the workspaces of the host.
    assert.equal(page.workspaceDestination, "#/designer/connected", hash)
  }
})

test("a connected installation shows both sets of models in the navigation, and marks the one that holds the page", () => {
  const view = composedDesignerView(true)
  const entries = (hash: string) => pageNavigation(view, hash).map(({ label, href, active }) => ({ label, href, active }))
  const local = { label: "Local models", href: "#/designer" }
  const connected = { label: "Connected models", href: "#/designer/connected" }
  for (const hash of ["#/designer", "#/designer/DOM-1", "#/designer/DOM-1/order"])
    assert.deepEqual(entries(hash), [{ ...local, active: true }, { ...connected, active: false }], hash)
  for (const hash of ["#/designer/connected", "#/designer/connected/DOM-1", "#/designer/connected/DOM-1/order"])
    assert.deepEqual(entries(hash), [{ ...local, active: false }, { ...connected, active: true }], hash)
})

test("an installation without a host has neither entry", () => {
  assert.deepEqual(pageNavigation(composedDesignerView(false), "#/designer"), [])
})

const epic = { id: "epic", name: "Epic" }
const naga = { id: "naga", name: "Naga" }

test("the workspaces of the host are the ones it lists", () => {
  assert.deepEqual(connectedWorkspaces([epic, naga], [epic], "other"), [epic, naga])
  assert.deepEqual(connectedWorkspaces([], [epic], "naga"), [])
})

test("a host that lists none leaves the workspaces of this PC, and the one the launch asked for under its ID", () => {
  assert.deepEqual(connectedWorkspaces(undefined, [epic], undefined), [epic])
  assert.deepEqual(connectedWorkspaces(undefined, [epic], "epic"), [epic])
  assert.deepEqual(connectedWorkspaces(undefined, [epic], "naga"), [epic, { id: "naga", name: "naga" }])
  assert.deepEqual(connectedWorkspaces(undefined, undefined, "naga"), [{ id: "naga", name: "naga" }])
  assert.deepEqual(connectedWorkspaces(undefined, undefined, undefined), [])
})

test("the pages show the picked workspace until this PC selects another, and the first of the list without either", () => {
  const choices = [epic, naga]
  assert.equal(shownWorkspace(choices, undefined, undefined), epic)
  assert.equal(shownWorkspace(choices, undefined, "naga"), naga)
  assert.equal(shownWorkspace(choices, { id: "naga", preferred: "epic" }, "epic"), naga)
  // Selecting another workspace on this PC is the later choice.
  assert.equal(shownWorkspace(choices, { id: "naga", preferred: undefined }, "epic"), epic)
  // A workspace that the list lacks cannot be shown.
  assert.equal(shownWorkspace(choices, { id: "gone", preferred: "epic" }, "epic"), epic)
  assert.equal(shownWorkspace(choices, undefined, "local-only"), epic)
  assert.equal(shownWorkspace([], undefined, "epic"), undefined)
})
