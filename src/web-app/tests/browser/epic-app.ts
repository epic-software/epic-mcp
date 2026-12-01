import { AppBridge, PostMessageTransport } from "@modelcontextprotocol/ext-apps/app-bridge"
import type { Scenario, ScenarioNarrative } from "../../src/designer/scenario-model"

const params = new URLSearchParams(location.search)
if (params.has("view")) {
  await import("../../src/main")
} else {
  const frame = document.createElement("iframe")
  frame.title = "Epic"
  frame.style.cssText = "width: 100%; height: 95vh; border: 0"
  document.body.append(frame)

  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {}, serverResources: {} }, { hostContext: { theme: "light" } })
  const profile = params.get("profile")
  const staleReadonly = profile === "stale-readonly"
  const guideCatalog = profile === "narrow" || staleReadonly
  const alpha = { id: "workspace-1", name: "Alpha", code: "ALP", repositories: [] }
  const zulu = { id: "workspace-2", name: "Zulu", code: "ZUL", repositories: [] }
  const reorderView = profile === "designer-reorder"
  let rejectReorder = params.has("rejectFirstOrder")
  const refreshView = profile === "designer-refresh"
  let rejectCatalogRefresh = false
  const designScenarios = profile === "designer-scenarios" || reorderView || refreshView
  const designer = profile === "designer" || designScenarios
  const scoped = profile === "linked-index" || profile === "scoped-index" || profile === "scoped-workspace" || profile === "draft-scope" || designer
  const workspaces = scoped ? [alpha, zulu] : [
    { ...alpha, name: "Research", code: "RSH" },
    ...(guideCatalog ? [{ ...zulu, name: "Operations", code: "OPS" }] : []),
  ]
  const indexes: { workspaceId: string; shortKey: string; title: string; description: string }[] =
    profile === "drafts" || profile === "draft-scope" ? [{ workspaceId: alpha.id, shortKey: "research", title: "Research index", description: "" }]
      : guideCatalog ? [{ workspaceId: alpha.id, shortKey: "GUIDE", title: "Guide", description: "" }]
      : []
  const openZulu = { mode: "workspace", workspace: zulu, workspaces, reviewsAvailable: false }
  const workspaceEntry = {
    mode: "setup", firstWorkspace: true, draftId: "fixture-draft", workspaces: [], reviewsAvailable: false,
  }
  const workspaceContext = { authority: "test", threadId: "thread-1" }
  const catalogRelease = params.has("holdCatalog") ? new Promise<void>((resolve) => {
    window.addEventListener("release-index-catalog", () => resolve(), { once: true })
  }) : undefined
  type TestStep = { id: string; label: string; description: string; position: number }
  const scenarioFixture: Scenario[] = [
    { title: "CRM", section: "Opportunity creation", group: "Intake", sectionOrder: 0 },
    { title: "MEZ", section: "Opportunity creation", group: "Intake", sectionOrder: 0 },
    { title: "Recontracting", section: "Opportunity creation", group: "Intake", sectionOrder: 0 },
    { title: "External order", section: "Opportunity creation", group: "Intake", sectionOrder: 0,
      diagram: `flowchart TD
    accTitle: External order
    accDescr: Valid delivery points continue to validation. A failed check stops processing and creates a CRM task.
    START(["Order ready to process"]) --> S5["5. Add delivery points"]
    S5 --> D{"Connection and volumes valid?"}
    D -->|Yes| S6["6. Wait for validation"]
    D -->|No| F["Stop and create a CRM task (FunctionalError)"]
    S6 --> S7["7. Validate product bundle"]
    S7 --> S8["8. Generate quotes"]
    S8 --> S13["13. Activate quote and create order"]
    S13 --> COMPLETE(["Order completed"])` },
    ...(reorderView ? [
      { title: "Select and send quotes to MEZ", section: "Customer decision & signing", sectionOrder: 1 },
      { title: "Publish quote to MEZ", section: "Customer decision & signing", group: "Quote normalization", sectionOrder: 1, isGroupOverview: true },
      { title: "Prepare the winning quote", section: "Customer decision & signing", group: "Quote normalization", sectionOrder: 1 },
      { title: "Normalize prices", section: "Customer decision & signing", group: "Quote normalization", sectionOrder: 1 },
    ] : []),
    { title: "Show quotes in MEZ", section: "Customer decision & signing", sectionOrder: 1 },
    { title: "Decline quote / ask for later offer", section: "Customer decision & signing", sectionOrder: 1 },
    { title: "Signing process", section: "Customer decision & signing", sectionOrder: 1 },
    { title: "Validate a foreign IBAN", section: "Customer decision & signing", sectionOrder: 1 },
  ].map(({ title, section, group, sectionOrder, diagram, isGroupOverview }, position) => ({
    id: title, title, processFlowId: title, version: 0,
    narrative: {
      businessPurpose: "Follow the documented process.",
      startingFacts: { preconditions: diagram ? ["Order data is available."] : [], assumptions: [] },
      interaction: { participant: "Sales", trigger: "A request arrives", informationUsed: [], actions: [] },
      successfulOutcome: diagram ? ["The order is recorded."] : [],
      alternativeOutcomes: diagram ? [{ title: "Invalid connection", outcome: "Create a CRM task." }] : [],
      openQuestions: diagram ? [{ question: "When is the order ready?", blocks: "The handoff." }] : [],
      sourceSections: "Opportunity & Quote process",
      placement: { section, group, sectionOrder, position, isGroupOverview }, processDiagram: diagram,
    },
  }))
  const catalogKey = "epic-designer-reorder-fixture"
  const storedScenarios = reorderView ? sessionStorage.getItem(catalogKey) : null
  const scenarios: Scenario[] = storedScenarios ? JSON.parse(storedScenarios) : scenarioFixture
  const flows = new Map(scenarios.map(scenario => [scenario.id, {
    flow: { id: scenario.id, name: scenario.title, structureVersion: 0 },
    steps: [{ id: scenario.id, label: "Verify current state", description: "Read the saved record.", position: 0 }] as TestStep[],
    directChildPositions: [] as number[],
  }]))
  const externalOrder = flows.get("External order")!
  externalOrder.steps.push({ id: "validate-connection", label: "Validate the connection", description: "Check the connection data.", position: 1 })
  if (params.has("childOnly")) {
    externalOrder.steps = []
    externalOrder.directChildPositions.push(0)
    externalOrder.flow.structureVersion++
  }
  if (params.has("multilineNarrative")) {
    const scenario = scenarios.find(item => item.id === "External order")!
    scenario.narrative.businessPurpose = "Acquire an order.\r\nKeep the original.\rCheck the terms."
    scenario.narrative.interaction.participant = "External\r\ncustomer"
    scenario.narrative.interaction.trigger = "Order\rreceived"
    scenario.narrative.startingFacts.preconditions = ["Keep the header\r\n\r\nand footer together.", "Order data is available."]
  }
  if (refreshView) {
    window.addEventListener("fail-designer-refresh", () => { rejectCatalogRefresh = true }, { once: true })
    window.addEventListener("change-designer-fixture", () => {
      const scenario = scenarios.find(item => item.id === "External order")!
      scenario.title = "External order refreshed"
      scenario.version++
      delete scenario.narrative.processDiagram
      externalOrder.flow.structureVersion++
      externalOrder.steps[0].label = "Verify refreshed order"
    }, { once: true })
  }
  bridge.onreadresource = async ({ uri }) => {
    if (uri !== "epic://workspace/mermaid.js") throw new Error("Unexpected resource: " + uri)
    document.body.dataset.diagramRendererReads = String(Number(document.body.dataset.diagramRendererReads ?? 0) + 1)
    const renderer = await import("../../node_modules/mermaid/dist/mermaid.min.js?raw")
    return { contents: [{ uri, mimeType: "text/javascript", text: renderer.default }] }
  }
  bridge.oncalltool = async ({ name, arguments: args }) => {
    if (name === "designer_scenario_list") {
      return { content: [], structuredContent: { scenarios: designScenarios && args?.domainId === "pricing" ? scenarios : [] } }
    }
    if (reorderView && name === "designer_scenario_reorder") {
      if (rejectReorder) {
        rejectReorder = false
        return { isError: true, content: [{ type: "text", text: "The section's scenarios changed." }] }
      }
      const request = args?.request as { workspaceId: string; domainId: string; section: string; order: { id: string; expectedVersion: number }[] }
      if (request.workspaceId !== zulu.id || request.domainId !== "pricing") throw new Error("Incorrect reorder scope.")
      const existing = scenarios.filter(scenario => scenario.narrative.placement?.section === request.section)
      if (existing.length !== request.order.length || new Set(request.order.map(item => item.id)).size !== existing.length) {
        throw new Error("Incomplete order.")
      }
      const ordered = request.order.map(({ id, expectedVersion }, position) => {
        const current = existing.find(scenario => scenario.id === id)
        if (!current?.narrative.placement || current.version !== expectedVersion) throw new Error("Incorrect scenario version.")
        return current.narrative.placement.position === position ? current : {
          ...current,
          version: current.version + 1,
          narrative: { ...current.narrative, placement: { ...current.narrative.placement, position } },
        }
      })
      for (const scenario of ordered) scenarios[scenarios.findIndex(current => current.id === scenario.id)] = scenario
      sessionStorage.setItem(catalogKey, JSON.stringify(scenarios))
      return { content: [], structuredContent: { scenarios: ordered } }
    }
    if (designScenarios && name === "designer_scenario_save") {
      const request = args?.request as {
        workspaceId: string; domainId: string; id: string; title: string; narrative: ScenarioNarrative;
        expectedVersion?: number; newProcessFlowId?: string;
      }
      if (request.workspaceId !== zulu.id || request.domainId !== "pricing") throw new Error("Incorrect scenario scope.")
      const previous = scenarios.find(item => item.id === request.id)
      if (request.expectedVersion !== previous?.version) throw new Error("Incorrect scenario version.")
      const saved = { id: request.id, title: request.title, narrative: request.narrative,
        processFlowId: previous?.processFlowId ?? request.newProcessFlowId, version: (previous?.version ?? -1) + 1 }
      if (saved.processFlowId && !previous) {
        flows.set(saved.processFlowId, { flow: { id: saved.processFlowId, name: saved.title, structureVersion: 0 }, steps: [], directChildPositions: [] })
      }
      if (previous) scenarios[scenarios.indexOf(previous)] = saved
      else scenarios.push(saved)
      if (params.has("multilineNarrative")) document.documentElement.dataset.savedNarrative = JSON.stringify(saved.narrative)
      return { content: [], structuredContent: saved }
    }
    if (designScenarios && name === "designer_flow_read" && typeof args?.flowId === "string") {
      return { content: [], structuredContent: flows.get(args.flowId)! }
    }
    if (designScenarios && name === "designer_flow_save") {
      const request = args?.request as { id: string; expectedVersion: number; steps: TestStep[] }
      const result = flows.get(request.id)!
      if (request.expectedVersion !== result.flow.structureVersion) throw new Error("Incorrect flow version.")
      const positions = [...result.directChildPositions, ...request.steps.map(step => step.position)]
      if (new Set(positions).size !== positions.length) throw new Error("Steps and child flows share one position order.")
      result.steps = request.steps
      result.flow.structureVersion++
      return { content: [], structuredContent: result }
    }
    if (name === "designer_workspace_list") {
      if (rejectCatalogRefresh) {
        rejectCatalogRefresh = false
        return { isError: true, content: [{ type: "text", text: "MOD101: Workspace catalog is unavailable." }] }
      }
      return { content: [], structuredContent: { workspaces: profile === "designer-only" ? [] : workspaces } }
    }
    if (name === "designer_domain_list") {
      const domains = !designer || params.has("noDesignerContexts") ? []
        : args?.workspaceId === zulu.id ? [{ id: "pricing", name: "GES Pricing", purpose: "Model pricing." }]
        : [
            { id: "metering", name: "Metering", purpose: "Model metering." },
            { id: "settlement", name: "Settlement", purpose: "Model settlement." },
          ]
      return { content: [], structuredContent: { domains } }
    }
    if (name === "index_catalog") {
      if (catalogRelease) {
        document.documentElement.dataset.catalogRequested = "true"
        await catalogRelease
      }
      return { content: [], structuredContent: {
        workspaces,
        indexes, folders: [], documents: [],
      } }
    }
    if (!staleReadonly && name === "index_create" && typeof args?.workspaceId === "string") {
      const saved = { workspaceId: args.workspaceId, shortKey: String(args.shortKey), title: String(args.title), description: String(args.description) }
      indexes.push(saved)
      document.documentElement.dataset.savedWorkspace = saved.workspaceId
      return { content: [], structuredContent: saved }
    }
    if (name === "index_dossier_list") return { content: [], structuredContent: { dossiers: [] } }
    if (name === "workspace_open" && profile === "recovery") {
      return { isError: true, content: [{ type: "text", text: "Unexpected second attempt to open Workspace." }] }
    }
    if (name === "workspace_open" && (args?.context as typeof workspaceContext)?.threadId === workspaceContext.threadId) {
      return { content: [], structuredContent: profile === "draft-scope" || profile === "designer" ? openZulu : workspaceEntry }
    }
    throw new Error("Unexpected tool or arguments: " + name)
  }
  bridge.oninitialized = async () => {
    const structuredContent = profile === "none" ? { enabledModules: [], module: null }
      : profile === "recovery" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceError: "Workspace capability denied." }
      : profile === "scoped-workspace" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceEntry: openZulu }
      : designer ? {
        enabledModules: ["workspace", "index", "designer"], module: "designer", workspaceContext,
        ...(params.has("missingDesignerWorkspace") ? { workspaceId: "missing-workspace" } : { linkedWorkspaceId: zulu.id }),
      }
      : profile === "designer-only" ? { enabledModules: ["designer"], module: "designer" }
      : {
        enabledModules: profile === "drafts" ? ["workspace", "index", "designer"]
          : scoped || profile === "multiple" || guideCatalog ? ["workspace", "index"] : ["index"],
        module: "index", workspaceContext, ...(profile === "scoped-index" && { workspaceId: zulu.id }),
        ...(staleReadonly && { workspaceId: "missing-workspace" }),
        ...(profile === "linked-index" && { indexWorkspaceId: zulu.id }),
      }
    await bridge.sendToolInput({ arguments: {} })
    await bridge.sendToolResult({ content: [], structuredContent })
  }
  const target = frame.contentWindow!
  await bridge.connect(new PostMessageTransport(target, target))
  frame.src = "./epic-app.html?view"
}
