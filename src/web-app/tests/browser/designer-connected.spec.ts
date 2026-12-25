import { expect, type FrameLocator, type Page } from "@playwright/test"
import { test } from "./fixtures/test"

// This PC has the workspaces Alpha and Zulu, with Zulu selected, and its own models for Zulu. The host of these cases
// has Zulu without models and Naga, which this PC does not know, with one context definition and one scenario.
const launch = "/epic-app.html?view=designer&views=designer,index&connected&twoWorkspaces&linked=zulu&scenarios"
const requirement = { tag: "@requirement:designer-browser-connected-models" }

type HostCall = { tool: string; workspaceId?: string }
const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const picker = (app: FrameLocator) => app.getByRole("combobox", { name: "Switch workspace" })
const pages = (app: FrameLocator) => app.getByRole("navigation", { name: "Epic pages" }).getByRole("link")
const hostCalls = (page: Page) => page.evaluate(() => (window as unknown as { designerHostCalls: HostCall[] }).designerHostCalls)

/**
 * Answers every Designer call that names the connected storage, as the server of a connected PC does for its host.
 * A call that names no storage goes on to the harness, which answers it for this PC. `listsWorkspaces` is false for
 * a host of an earlier release, which has no list of its workspaces.
 */
async function answerHost(page: Page, listsWorkspaces: boolean) {
  await page.addInitScript(lists => {
    if (window !== window.top) return
    const calls: { tool: string; workspaceId?: string }[] = []
    Object.assign(window, { designerHostCalls: calls })
    const narrative = { businessPurpose: "Give a tenant its own secure foundation.", startingFacts: { preconditions: [], assumptions: [] },
      interaction: { participant: "Platform team", trigger: "A tenant signs", informationUsed: [], actions: [] },
      successfulOutcome: ["The tenant can sign in."], alternativeOutcomes: [], openQuestions: [], sourceSections: "",
      placement: { section: "Tenants", group: null, sectionOrder: 0, position: 0, isGroupOverview: false }, processDiagram: null }
    const domain = { id: "DOM-naga", workspaceId: "naga", name: "NAGA secure foundation", purpose: "Model the foundation.", scope: "",
      exclusions: "", notes: "", reviewStatus: "Draft", version: 1 }
    const scenario = { workspaceId: "naga", domainId: domain.id, id: "onboard-tenant", title: "Onboard a tenant", narrative, processFlowId: null, version: 1 }
    window.addEventListener("message", event => {
      const { method, params, id } = event.data ?? {}
      if (method !== "tools/call" || !params?.name?.startsWith("designer_") || params.arguments?.storage !== "connected") return
      event.stopImmediatePropagation()
      const { name, arguments: args } = params
      calls.push({ tool: name, workspaceId: args.workspaceId })
      const send = (result: unknown) => (event.source as Window).postMessage({ jsonrpc: "2.0", id, result }, { targetOrigin: location.origin })
      const answer = (record: object) => send({ content: [], structuredContent: { ...record, storage: "connected" } })
      const ofNaga = args.workspaceId === "naga"
      if (name === "designer_workspace_list") {
        if (lists) answer({ workspaces: [{ id: "workspace-2", code: "ZUL", name: "Zulu" }, { id: "naga", code: "NAGA", name: "Naga" }] })
        else send({ isError: true, content: [{ type: "text", text: "The host does not list its Designer workspaces." }] })
      } else if (name === "designer_domain_list") answer({ domains: ofNaga ? [domain] : [] })
      else if (name === "designer_scenario_list") answer({ scenarios: ofNaga && args.domainId === domain.id ? [scenario] : [] })
      else if (name === "designer_scenario_trace") answer({ scenario, flows: [], steps: [], requirements: [], evidenceUnavailable: false, requirementWorkItems: {} })
      else if (name === "designer_scenario_work_item_list") answer({ references: [] })
      else send({ isError: true, content: [{ type: "text", text: "Unexpected call for the host: " + name }] })
    }, true)
  }, listsWorkspaces)
}

test("Designer shows the models of the host under Connected models, for a workspace this PC does not know, and offers no edit there", requirement, async ({ page }) => {
  await answerHost(page, true)
  await page.goto(launch)
  const app = page.frameLocator("iframe[title=Epic]")

  // The view opens on the models of this PC, as before, and asks the host nothing.
  await expect(pages(app)).toHaveText(["Local models", "Connected models"])
  await expect(pages(app).first()).toHaveAttribute("aria-current", "page")
  await expect(picker(app)).toHaveText("Zulu")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toBeVisible()
  expect(await hostCalls(page)).toEqual([])

  // The host has the selected workspace too, so its pages open on it. It has no models there.
  await pages(app).filter({ hasText: "Connected models" }).click()
  await expect.poll(() => hash(app)).toBe("#/designer/connected")
  await expect(pages(app).last()).toHaveAttribute("aria-current", "page")
  await expect(picker(app)).toHaveText("Zulu")
  await expect(app.getByText("Choose another workspace, or open Local models for the models on this PC.")).toBeVisible()

  // Naga exists on the host alone. Its only context definition and its scenario open by themselves.
  await picker(app).click()
  await expect(app.getByRole("option")).toHaveText(["Zulu", "Naga"])
  await app.getByRole("option", { name: "Naga" }).click()
  await expect(picker(app)).toHaveText("Naga")
  await expect(app.getByRole("heading", { name: "Onboard a tenant", level: 1 })).toBeVisible()
  await expect(app.getByRole("combobox", { name: "Context definition" })).toHaveText("NAGA secure foundation")
  // A scenario of the host opens under the address of the host.
  await app.locator("[data-epic-module=designer] [data-scenario=onboard-tenant]").click()
  await expect.poll(() => hash(app)).toBe("#/designer/connected/DOM-naga/onboard-tenant")
  await expect(app.getByRole("heading", { name: "Onboard a tenant", level: 1 })).toBeVisible()
  await expect(app.getByRole("button", { name: "Edit scenario" })).toHaveCount(0)
  await expect(app.getByRole("button", { name: /New process/ })).toHaveCount(0)
  // The requirements of the scenario come from the host too.
  await app.getByRole("tab", { name: "Requirements" }).click()
  await expect.poll(async () => (await hostCalls(page)).map(call => call.tool)).toContain("designer_scenario_trace")
  const calls = await hostCalls(page)
  expect(calls.filter(call => call.tool.endsWith("_save") || call.tool.endsWith("_reorder") || call.tool.endsWith("_link") || call.tool.endsWith("_unlink"))).toEqual([])

  // The choice among the workspaces of the host leaves the selection of this PC alone, and its models can be edited.
  await pages(app).filter({ hasText: "Local models" }).click()
  await expect(picker(app)).toHaveText("Zulu")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toBeVisible()
  await pages(app).filter({ hasText: "Connected models" }).click()
  await expect(picker(app)).toHaveText("Naga")
})

test("Designer offers the workspaces of this PC for the models of a host that does not list its own", requirement, async ({ page }) => {
  await answerHost(page, false)
  await page.goto(launch + "&page=" + encodeURIComponent("#/designer/connected"))
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(picker(app)).toHaveText("Zulu")
  await expect(app.getByText("The host does not list its Designer workspaces. Only the workspaces of this PC can be chosen here.")).toBeVisible()
  await picker(app).click()
  await expect(app.getByRole("option")).toHaveText(["Alpha", "Zulu"])
  await app.getByRole("option", { name: "Alpha" }).click()
  await expect(picker(app)).toHaveText("Alpha")
  await expect(app.getByText("The host does not list its Designer workspaces. Only the workspaces of this PC can be chosen here.")).toBeVisible()
  const asked = (await hostCalls(page)).filter(call => call.tool === "designer_domain_list").map(call => call.workspaceId)
  expect([...new Set(asked)]).toEqual(["workspace-2", "workspace-1"])
})
