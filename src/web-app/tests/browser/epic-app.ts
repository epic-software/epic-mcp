import { AppBridge, PostMessageTransport } from "@modelcontextprotocol/ext-apps/app-bridge"
import { hostedFlagSource } from "./flag-detail-fixtures"
import type { Scenario, ScenarioNarrative } from "../../src/designer/scenario-model"
import type { FindingDetail } from "../../src/lib/review-contracts"
import { findingHref } from "../../src/lib/finding-navigation"

const params = new URLSearchParams(location.search)
if (params.has("view")) {
  if (params.get("view") === "index_app") await import("@epic/index-ui/standalone")
  else await import("../../src/main")
} else {
  const frame = document.createElement("iframe")
  frame.title = "Epic"
  frame.style.cssText = "width: 100%; height: 95vh; border: 0"
  document.body.append(frame)

  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {}, serverResources: {} }, { hostContext: { theme: "light" } })
  const profile = params.get("profile")
  const staleReadonly = profile === "stale-readonly"
  const standalone = profile === "standalone-index"
  const dashboardReads = profile === "dashboard-reads"
  const guideCatalog = profile === "narrow" || staleReadonly || standalone || dashboardReads
  const alpha = { id: "workspace-1", name: "Alpha", code: "ALP", repositories: [] }
  const zulu = { id: "workspace-2", name: "Zulu", code: "ZUL", repositories: [] }
  const workspaceRoute = profile === "workspace-route"
  const retainedVisitRace = workspaceRoute && params.has("retainedVisitRace")
  const retentionFixture = workspaceRoute && (params.has("retentionRetry") || retainedVisitRace)
  const retainedIdentity = { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "123" }, reference: "number:42" }
  const retainedSummary = { identity: retainedIdentity, title: "Retained pull request", number: 42, externalReference: null,
    createdBy: "Reporter", description: null, status: "Active", isDraft: false, webUrl: null,
    observedAtUtc: "2026-12-04T10:00:00Z", isLocal: true }
  let retentionCalls = 0
  let detailAvailable = false
  if (retentionFixture) window.addEventListener("restore-pr-detail", () => { detailAvailable = true }, { once: true })
  const workItemView = profile === "designer-work-items"
  const reorderView = profile === "designer-reorder"
  let rejectReorder = params.has("rejectFirstOrder")
  const refreshView = profile === "designer-refresh"
  let rejectCatalogRefresh = false
  let domainRefresh: Promise<void> | undefined
  window.addEventListener("hold-designer-contexts", () => {
    domainRefresh = new Promise(resolve => window.addEventListener("release-designer-contexts", () => resolve(), { once: true }))
  })
  const designScenarios = profile === "designer-scenarios" || workItemView || reorderView || refreshView
  const designer = profile === "designer" || designScenarios
  const scoped = workspaceRoute || profile === "linked-index" || profile === "scoped-index" || profile === "scoped-workspace" || profile === "draft-scope" || designer
  const workspaces = scoped ? [alpha, zulu] : [
    { ...alpha, name: "Research", code: "RSH" },
    ...(guideCatalog ? [{ ...zulu, name: "Operations", code: "OPS" }] : []),
  ]
  const indexes: { workspaceId: string; shortKey: string; title: string; description: string }[] =
    profile === "drafts" || profile === "draft-scope" ? [{ workspaceId: alpha.id, shortKey: "research", title: "Research index", description: "" }]
      : guideCatalog ? [{ workspaceId: alpha.id, shortKey: "GUIDE", title: "Guide", description: "" }]
      : []
  if (dashboardReads) indexes.push(
    { workspaceId: alpha.id, shortKey: "SLOW", title: "Slow index", description: "" },
    { workspaceId: alpha.id, shortKey: "RETRY", title: "Retry index", description: "" },
    { workspaceId: zulu.id, shortKey: "GUIDE", title: "Other workspace", description: "" },
  )
  const openZulu = { mode: "workspace", workspace: zulu, workspaces, reviewsAvailable: false }
  const workspaceEntry = {
    mode: "setup", firstWorkspace: true, draftId: "fixture-draft", workspaces: [], reviewsAvailable: false,
  }
  const workspaceContext = { authority: "test", threadId: "thread-1", ...(params.has("archiveFlag") ? { projectId: "project-1" } : {}) }
  const archivedRevision = { id: "archive-revision", repositoryKey: "repo", title: "Archived observation",
    description: "A reviewed observation.", severity: "Low", reporter: null }
  const archivedFlag = { id: "archived-flag", displayId: "FLG-0042", revision: archivedRevision,
    scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null }, status: "Dismissed",
    source: hostedFlagSource, raisedBy: { name: "Reporter", raisedAt: "2026-12-04T10:00:00Z", flagDisplayId: "FLG-0042" },
    decision: { flagId: "archived-flag", verdict: "Dismissed", findingId: null, decidedBy: "Reviewer", decidedAt: "2026-12-04T11:00:00Z" },
  }
  const findingId = "scoped-finding"
  const lateFinding = params.has("findingScopeRace") ? new Promise<void>(resolve => {
    window.addEventListener("release-late-finding", () => resolve(), { once: true })
  }) : undefined
  function scopedFinding(workspaceId: unknown): FindingDetail {
    const workspace = workspaces.find(item => item.id === workspaceId)
    if (!workspace) throw new Error("Missing Finding workspace scope.")
    const revision = { ...archivedRevision, id: "evidence-" + workspace.id, title: workspace.name + " evidence", severity: "Low" as const }
    const summary = { id: findingId, displayId: "FND-1", scope: archivedFlag.scope, revision,
      initialRevisionId: revision.id, sourceFlagId: archivedFlag.id, raisedBy: archivedFlag.raisedBy,
      createdAt: archivedFlag.raisedBy.raisedAt, updatedAt: archivedFlag.raisedBy.raisedAt, hasPostedComment: false }
    const evidence = { ...revision, evidence: { reporter: null, claimAssessment: null, codeExcerpts: null,
      chainOfEvents: null, reproduction: null, citations: null },
      presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null } }
    return { summary, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }
  }
  const dossier = { id: "research", revisionId: "dossier-revision", title: "Research brief", description: "" }
  const dossierUploadRequests: Record<string, unknown>[] = []
  const dossierListRequests: string[] = []
  const sourceRequests: Record<string, unknown>[] = []
  let dossierRetryAvailable = false
  if (dashboardReads) window.addEventListener("restore-dossier-list", () => { dossierRetryAvailable = true }, { once: true })
  const releaseDossiers = dashboardReads ? new Promise<void>(resolve => {
    window.addEventListener("release-slow-dossiers", () => resolve(), { once: true })
  }) : undefined
  let activityTime = "malformed"
  window.addEventListener("restore-activity-time", () => { activityTime = "2026-12-04T10:00:00+00:00" }, { once: true })
  const catalogRelease = params.has("holdCatalog") ? new Promise<void>((resolve) => {
    window.addEventListener("release-index-catalog", () => resolve(), { once: true })
  }) : undefined
  // Tool results are complete, as the server sends them: an empty member is null, never left out.
  type TestStep = { id: string; label: string; description: string; position: number; retiredAtUtc: null }
  const rootFlow = (id: string, name: string) => ({ id, name, parentFlowId: null, position: null, structureVersion: 0 })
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
      alternativeOutcomes: diagram ? [{ title: "Invalid connection", outcome: "Create a CRM task.", unresolved: null }] : [],
      openQuestions: diagram ? [{ question: "When is the order ready?", blocks: "The handoff." }] : [],
      sourceSections: "Opportunity & Quote process",
      placement: { section, group: group ?? null, sectionOrder, position, isGroupOverview: isGroupOverview ?? false },
      processDiagram: diagram ?? null,
    },
  }))
  const catalogKey = "epic-designer-reorder-fixture"
  const storedScenarios = reorderView ? sessionStorage.getItem(catalogKey) : null
  const scenarios: Scenario[] = storedScenarios ? JSON.parse(storedScenarios) : scenarioFixture
  const flows = new Map(scenarios.map(scenario => [scenario.id, {
    flow: rootFlow(scenario.id, scenario.title),
    steps: [{ id: scenario.id, label: "Verify current state", description: "Read the saved record.", position: 0, retiredAtUtc: null }] as TestStep[],
    directChildPositions: [] as number[],
  }]))
  const externalOrder = flows.get("External order")!
  externalOrder.steps.push({ id: "validate-connection", label: "Validate the connection", description: "Check the connection data.", position: 1, retiredAtUtc: null })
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
      scenario.narrative.processDiagram = null
      externalOrder.flow.structureVersion++
      externalOrder.steps[0].label = "Verify refreshed order"
    }, { once: true })
  }
  const requirement = { id: "ORDER-01", description: "Keep the delivery point on the order when validation succeeds." }
  const unlinkedRequirement = { id: "ORDER-02", description: "Keep the original order reference." }
  const workItemConnection = { id: "boards-provider", provider: "AzureDevOps", serviceUrl: "https://dev.azure.com/example" }
  const otherConnection = { id: "other-boards-provider", provider: "AzureDevOps", serviceUrl: "https://dev.azure.com/other" }
  const referenceIds: Record<string, string> = { "42": "ref-a", "17": "ref-b", "99": "ref-c", "43": "ref-d" }
  const boardItem = (id: string, title: string, organization = "example") => ({
    referenceId: organization === "example" ? referenceIds[id] ?? "ref-" + id : "other-ref-" + id,
    item: { displayKey: id, title, organization, url: "https://dev.azure.com/" + organization + "/Orders/_workitems/edit/" + id },
  })
  const directWorkItems = params.has("noWorkItemProviders") ? [] : [
    boardItem("42", "Accept validated orders"),
    ...(params.has("orderedWorkItems") ? [boardItem("99", "Confirm the order source")] : []),
    ...(params.has("multipleWorkItemOrganizations") ? [boardItem("42", "Accept validated orders", "other")] : []),
  ]
  const workItemLinkRelease = params.has("holdWorkItemLink") ? new Promise<void>(resolve => {
    window.addEventListener("release-work-item-link", () => resolve(), { once: true })
  }) : undefined
  const requirementWorkItems = [boardItem("44", "Keep the delivery point"), boardItem("45", "Track incoming orders")]
  const implementation = {
    id: "order-evidence", source: { repositoryName: "Order service" },
    baseline: { refName: "refs/heads/main", scannedHeadCommit: "2f7dc399" + "1".repeat(32), scannedAtUtc: "2026-11-28T11:00:00Z" },
    assessment: "Partial", summary: "The handler preserves the delivery point.",
    gaps: "Runtime verification is pending.", earlierRequirementWording: true, earlierStepWording: false,
  }
  const excerpt = params.has("largeExcerpt")
    ? "var first = true;\r\n" + "var record = \"example\";\n".repeat(500) + "return last;\r"
    : [
    'var preservedDeliveryPoint = sourceOrder.DeliveryPoint.WithValidatedConnection(connectionDetails, "contract");',
    "",
    "return preservedDeliveryPoint;",
    ].join("\r\n")

  const implementationReads: string[] = []
  document.body.dataset.implementationReads = JSON.stringify(implementationReads)
  let workItemListReads = 0

  bridge.onopenlink = async ({ url }) => {
    if (params.has("blockWorkItemOpen")) throw new Error("Link blocked by host.")
    document.body.dataset.openedLink = url
    return {}
  }
  bridge.onreadresource = async ({ uri }) => {
    if (uri !== "epic://workspace/mermaid.js") throw new Error("Unexpected resource: " + uri)
    document.body.dataset.diagramRendererReads = String(Number(document.body.dataset.diagramRendererReads ?? 0) + 1)
    const renderer = await import("../../dist-mcp/mermaid.js?raw")
    return { contents: [{ uri, mimeType: "text/javascript", text: renderer.default }] }
  }
  let failIndexCatalog = params.has("failFirstIndexCatalog")
  if (failIndexCatalog) window.addEventListener("restore-index-catalog", () => { failIndexCatalog = false }, { once: true })
  bridge.oncalltool = async ({ name, arguments: args }) => {
    if (workspaceRoute && name === "workspace_context_link_app") {
      if (params.has("linkFailure")) return { isError: true, content: [{ type: "text", text: "Workspace link failed." }] }
      return { content: [], structuredContent: {
        workspaceId: args?.confirmed && !params.has("linkMismatch") ? alpha.id : zulu.id,
        source: "thread", context: workspaceContext, requiresConfirmation: args?.confirmed !== true,
      } }
    }
    if (workspaceRoute && name === "workspace_context_unlink") return { content: [], structuredContent: {
      workspaceId: alpha.id, source: "project", context: workspaceContext,
    } }
    if (workspaceRoute && name === "reviews_findings_list") return { content: [], structuredContent: {
      findings: { items: lateFinding === undefined ? [] : [scopedFinding(args?.workspaceId).summary], nextCursor: null }, flags: {
        items: params.has("archiveFlag") && args?.workspaceId === zulu.id ? [archivedFlag] : [], nextCursor: null,
      },
    } }
    if (workspaceRoute && lateFinding !== undefined && name === "reviews_finding_detail") {
      if (args?.findingId !== findingId) throw new Error("Unexpected Finding ID.")
      const detail = scopedFinding(args.workspaceId)
      if (args.workspaceId === zulu.id) {
        document.documentElement.dataset.pendingFinding = zulu.id
        await lateFinding
        document.documentElement.dataset.releasedFinding = zulu.id
      }
      return { content: [], structuredContent: detail }
    }
    if (workspaceRoute && name === "reviews_flag_detail") return { content: [], structuredContent: {
      summary: archivedFlag, revision: { ...archivedRevision,
        evidence: { reporter: null, codeExcerpts: null, chainOfEvents: null, reproduction: null, citations: null },
        presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null },
      },
    } }
    if (workspaceRoute && name === "reviews_catalog") return { content: [], structuredContent: {
      repositories: retentionFixture ? [{ workspaceName: zulu.name, repositoryName: "Repository",
        shortName: null, checkoutPath: null, repositoryId: "repository", loadError: null,
        pullRequests: [{ ...retainedSummary, identity: { ...retainedIdentity, reference: "external:requested" }, isLocal: false }],
      }] : [],
    } }
    if (retentionFixture && name === "reviews_pull_request_review") {
      document.documentElement.dataset.retentionCalls = String(++retentionCalls)
      if (retainedVisitRace) await new Promise<void>(resolve => window.addEventListener("release-retention", () => resolve(), { once: true }))
      return { content: [], structuredContent: retainedSummary }
    }
    if (retentionFixture && name === "reviews_pull_request_detail") {
      if ((args?.identity as typeof retainedIdentity | undefined)?.reference !== retainedIdentity.reference) throw new Error("Expected retained identity")
      if (!detailAvailable) return { isError: true, content: [{ type: "text", text: "Detail is temporarily unavailable." }] }
    }
    if (workspaceRoute && name === "reviews_list") return { content: [], structuredContent: { reviews: [] } }
    if (workspaceRoute && name === "reviews_pull_request_detail") return { content: [], structuredContent: {
      repositoryId: "repository", repositoryName: "Repository", details: {
        summary: { identity: args?.identity, title: "Retained pull request", number: 42, externalReference: null,
          createdBy: "Reporter", description: null, status: "Active", isDraft: false, webUrl: null,
          observedAtUtc: "2026-12-04T10:00:00Z", isLocal: true },
        createdBy: "Reporter", sourceBranch: "feature", targetBranch: "main", description: null, mergeStatus: "Unknown",
        requiredApprovals: null, activeThreads: 0, resolvedThreads: 0, commentCount: 0, commits: [], changes: [], reviewers: [], policies: [],
      },
    } }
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
      const { placement, processDiagram } = request.narrative
      const saved = { id: request.id, title: request.title,
        narrative: { ...request.narrative, processDiagram: processDiagram ?? null,
          placement: placement ? { ...placement, group: placement.group ?? null, isGroupOverview: placement.isGroupOverview ?? false } : null },
        processFlowId: previous?.processFlowId ?? request.newProcessFlowId ?? null, version: (previous?.version ?? -1) + 1 }
      if (saved.processFlowId && !previous) {
        flows.set(saved.processFlowId, { flow: rootFlow(saved.processFlowId, saved.title), steps: [], directChildPositions: [] })
      }
      if (previous) scenarios[scenarios.indexOf(previous)] = saved
      else scenarios.push(saved)
      if (params.has("multilineNarrative")) document.documentElement.dataset.savedNarrative = JSON.stringify(saved.narrative)
      return { content: [], structuredContent: saved }
    }
    if (designScenarios && name === "designer_flow_read" && typeof args?.flowId === "string") {
      return { content: [], structuredContent: flows.get(args.flowId)! }
    }
    if (workItemView && name === "designer_work_item_provider_list") {
      if (args?.workspaceId !== zulu.id) throw new Error("Incorrect provider scope.")
      return { content: [], structuredContent: { connections: params.has("noWorkItemProviders") ? []
        : [workItemConnection, ...(params.has("multipleWorkItemOrganizations") ? [otherConnection] : [])] } }
    }
    if (workItemView && name.startsWith("designer_scenario_work_item_")) {
      if (args?.workspaceId !== zulu.id || args.domainId !== "pricing" || args.scenarioId !== "External order") {
        throw new Error("Incorrect work-item scope.")
      }
      if (name === "designer_scenario_work_item_list") {
        document.body.dataset.workItemListReads = String(++workItemListReads)
        return { content: [], structuredContent: { references: [...directWorkItems].sort((a, b) => a.referenceId.localeCompare(b.referenceId)) } }
      }
      if (name === "designer_scenario_work_item_link" && args.providerConnectionId === workItemConnection.id) {
        const titles = { "17": "Link an earlier work item", "42": "Accept updated orders", "43": "Record the order source" }
        const id = args.locator as keyof typeof titles
        if (!Object.hasOwn(titles, id)) throw new Error("Unexpected work-item locator.")
        if (workItemLinkRelease !== undefined) {
          document.body.dataset.pendingWorkItemLink = id
          await workItemLinkRelease
          if (params.has("rejectWorkItemLink")) {
            return { isError: true, content: [{ type: "text", text: "The work item could not be linked." }] }
          }
        }
        const reference = boardItem(id, titles[id])
        const retained = directWorkItems.findIndex(item => item.referenceId === reference.referenceId)
        if (retained === -1) directWorkItems.push(reference)
        else directWorkItems[retained] = reference
        return { content: [], structuredContent: reference }
      }
      if (name === "designer_scenario_work_item_unlink") {
        const index = directWorkItems.findIndex(item => item.referenceId === args.referenceId)
        if (index === -1) throw new Error("Unexpected work-item reference to unlink.")
        document.body.dataset.removedWorkItemReference = directWorkItems[index].referenceId
        directWorkItems.splice(index, 1)
        return { content: [], structuredContent: { removed: true } }
      }
    }
    if (designScenarios && name === "designer_scenario_trace" && typeof args?.scenarioId === "string") {
      if (args.workspaceId !== zulu.id || args.domainId !== "pricing") throw new Error("Incorrect trace scope.")
      const scenario = scenarios.find(item => item.id === args.scenarioId)
      if (!scenario) throw new Error("Scenario missing from trace.")
      const isExternalOrder = scenario.id === "External order"
      const showAssessments = !params.has("noVisibleAssessments")
      const flow = flows.get(scenario.processFlowId ?? "")
      return { content: [], structuredContent: {
        flows: flow ? [flow.flow, ...(isExternalOrder && params.has("nestedTrace")
          ? [{ id: "nested-flow", name: "Nested validation", parentFlowId: flow.flow.id, position: 1 }] : [])] : [],
        steps: flow ? [
          ...flow.steps.map(step => ({ ...step, processFlowId: flow.flow.id,
            position: isExternalOrder && params.has("nestedTrace") && step.position === 1 ? 2 : step.position })),
          ...(isExternalOrder && params.has("nestedTrace")
            ? [{ id: "verify-nested", processFlowId: "nested-flow", label: "Verify nested account", position: 0 }] : []),
        ] : [],
        requirements: isExternalOrder ? [
          { stepId: "validate-connection", requirement, latestUpdates: showAssessments ? [
            { ...implementation, id: "verified-connection", source: { repositoryName: "Connection service" },
              assessment: "Implemented", summary: "The service validates the connection.", gaps: null, earlierRequirementWording: false },
            { ...implementation, id: "unimplemented-connection", source: { repositoryName: "Legacy service" },
              assessment: "NoImplementationFound", summary: "The legacy service has no connection check.", gaps: null, earlierRequirementWording: false },
          ] : [] },
          { stepId: "External order", requirement, latestUpdates: showAssessments ? [implementation] : [] },
          ...(params.has("nestedTrace") ? [{ stepId: "verify-nested", requirement, latestUpdates: [] }] : []),
          ...(workItemView ? [{ stepId: "External order", requirement: unlinkedRequirement, latestUpdates: [] }] : []),
        ] : [],
        evidenceUnavailable: isExternalOrder && showAssessments,
        requirementWorkItems: workItemView && isExternalOrder ? { [requirement.id]: requirementWorkItems } : {},
      } }
    }
    if (designScenarios && name === "designer_implementation_update_read") {
      implementationReads.push(String(args?.updateId))
      document.body.dataset.implementationReads = JSON.stringify(implementationReads)
      if (args?.workspaceId !== zulu.id || args.updateId !== implementation.id) throw new Error("Incorrect implementation update scope.")
      return { content: [], structuredContent: { locations: [{
        relativePath: "src/Orders/ExternalOrderHandler.cs", archiveEntryPath: null, startLine: 24, endLine: 26,
        lastChangedCommit: "1ea92a64" + "2".repeat(32), explanation: "The handler copies the validated delivery point.", excerpt,
      }, ...(workItemView ? [{
        relativePath: "canvas/SignQuote.msapp", archiveEntryPath: "Src/SignQuote.pa.yaml", startLine: 42, endLine: 42,
        lastChangedCommit: "3ea92a64" + "2".repeat(32), explanation: "Validates the field.",
        excerpt: "ValidationState: =IsMatch(IBAN)",
      }] : [])] } }
    }
    if (designScenarios && name === "designer_flow_save") {
      const request = args?.request as { id: string; expectedVersion: number; steps: Omit<TestStep, "retiredAtUtc">[] }
      const result = flows.get(request.id)!
      if (request.expectedVersion !== result.flow.structureVersion) throw new Error("Incorrect flow version.")
      const positions = [...result.directChildPositions, ...request.steps.map(step => step.position)]
      if (new Set(positions).size !== positions.length) throw new Error("Steps and child flows share one position order.")
      result.steps = request.steps.map(step => ({ ...step, retiredAtUtc: null }))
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
    if (name === "index_catalog" && params.has("invalidIndexCatalog")) {
      return { content: [], structuredContent: { indexes } }
    }
    if (name === "designer_domain_list") {
      if (domainRefresh !== undefined) {
        const pending = domainRefresh
        document.documentElement.dataset.contextRefresh = "pending"
        await pending
        domainRefresh = undefined
        return { isError: true, content: [{ type: "text", text: "MOD101: Context definitions are temporarily unavailable." }] }
      }
      const domains = !designer || params.has("noDesignerContexts") ? []
        : args?.workspaceId === zulu.id ? [{ id: "pricing", name: "GES Pricing", purpose: "Model pricing." }]
        : [
            { id: "metering", name: "Metering", purpose: "Model metering." },
            { id: "settlement", name: "Settlement", purpose: "Model settlement." },
          ]
      return { content: [], structuredContent: { domains } }
    }
    if (name === "index_catalog") {
      if (failIndexCatalog) {
        return { isError: true, content: [{ type: "text", text: "Index is temporarily unavailable." }] }
      }
      if (catalogRelease !== undefined) {
        document.documentElement.dataset.catalogRequested = "true"
        await catalogRelease
      }
      return { content: [], structuredContent: {
        workspaces, indexes,
      } }
    }
    if (name === "index_sources") {
      if (!indexes.some(index => index.workspaceId === args?.workspaceId && index.shortKey === args?.shortKey)) {
        throw new Error("Missing Index source scope")
      }
      sourceRequests.push({ workspaceId: args?.workspaceId, shortKey: args?.shortKey })
      document.documentElement.dataset.indexSourceReads = JSON.stringify(sourceRequests)
      if (params.has("dossierSourceRecovery")) {
        const read = sourceRequests.length
        if (read === 1) return { isError: true, content: [{ type: "text", text: "Sources unavailable." }] }
        if (read === 3) await new Promise<void>(resolve => window.addEventListener("release-dossier-sources", () => resolve(), { once: true }))
        const folder = { id: "sources", workspaceId: String(args?.workspaceId), indexKey: String(args?.shortKey), name: "Sources" }
        const documents = ["Cached", ...(read >= 3 ? ["New"] : [])].map(title =>
          ({ id: title, folderId: folder.id, title, description: "", originalFileName: title + ".md" }))
        return { content: [], structuredContent: { folders: [folder], documents } }
      }
      return { content: [], structuredContent: { folders: [], documents: [] } }
    }
    if (!staleReadonly && name === "index_create" && typeof args?.workspaceId === "string") {
      const saved = { workspaceId: args.workspaceId, shortKey: String(args.shortKey), title: String(args.title), description: String(args.description) }
      indexes.push(saved)
      document.documentElement.dataset.savedWorkspace = saved.workspaceId
      return { content: [], structuredContent: saved }
    }
    if (standalone && name === "index_dossier_upload") {
      const firstForFile = dossierUploadRequests.find(request => request.fileName === args?.fileName)
      dossierUploadRequests.push({ ...args })
      document.documentElement.dataset.dossierUploadRequests = JSON.stringify(dossierUploadRequests)
      if (args?.fileName === "Duplicate.md" || firstForFile && (firstForFile.uploadRevisionId !== args?.uploadRevisionId
        || args?.fileName === "Lost.md" && params.has("conflictOnReplay"))) {
        return { isError: true, content: [{ type: "text", text: "A document with that filename already exists in this folder." }],
          _meta: { "epic/writeOutcome": "NotCommitted" } }
      }
      if (args?.fileName === "Lost.md" && !firstForFile) return { content: [], structuredContent: { ...dossier, revisionId: null } }
      return { content: [], structuredContent: { ...dossier, revisionId: args?.uploadRevisionId } }
    }
    if (standalone && name === "index_dossier_read") return { content: [], structuredContent: {
      dataNotice: "This result contains text from a dossier in Epic Index.", dossier, executiveSummary: "Summary",
      mainPage: { id: "main-page", revisionId: "page-revision", title: "Main page", markdown: "Text",
        window: { offset: 0, length: 4, totalLength: 4, nextOffset: null, truncation: null }, statements: [] }, subpages: [], sources: [],
    } }
    if (standalone && name === "index_dossier_draft_read") return { content: [], structuredContent: {
      dossierId: dossier.id, revisionId: dossier.revisionId, expectedRevisionId: dossier.revisionId, title: dossier.title,
      description: dossier.description, executiveSummary: "Summary",
      mainPage: { id: "main-page", title: "Main page", markdown: "Text", embeds: [] }, subpages: [], sourceIds: [], statements: [],
    } }
    if (standalone && name === "index_dossier_activity") return { content: [], structuredContent: {
      revisions: [{ revisionId: dossier.revisionId, sequence: 1, createdAtUtc: activityTime, changes: [{ kind: "dossierCreated", subject: null }] }],
      nextBeforeSequence: null,
    } }
    if (name === "index_dossier_list") {
      if (dashboardReads) {
        const key = String(args?.shortKey)
        if (args?.workspaceId !== alpha.id) throw new Error("Unexpected dossier workspace")
        dossierListRequests.push(key)
        document.documentElement.dataset.dossierListReads = JSON.stringify(dossierListRequests)
        if (key === "SLOW") await releaseDossiers
        if (key === "RETRY" && !dossierRetryAvailable) {
          return { isError: true, content: [{ type: "text", text: "Dossier list unavailable." }] }
        }
        const title = key === "RETRY" ? "Recovered dossier" : key === "SLOW" ? "Delayed dossier" : dossier.title
        return { content: [], structuredContent: { dossiers: [{ ...dossier, title }] } }
      }
      return { content: [], structuredContent: { dossiers: standalone ? [dossier] : [] } }
    }
    if (profile === "scoped-workspace" && name === "settings_pages_list") return { content: [], structuredContent: {
      pages: [{ id: "fixture", title: "Test settings", fields: [
        { id: "notes", label: "Notes", editor: "multiline", maximumLength: null, readOnly: false },
        { id: "url", label: "Service URL", editor: "url", maximumLength: null, readOnly: false },
      ] }],
    } }
    if (profile === "scoped-workspace" && name === "settings_page_get") {
      const host = document.documentElement.dataset
      const read = Number(host.settingsReads ?? 0) + 1
      host.settingsReads = String(read)
      if (host.settingsRefresh === "held") {
        await new Promise<void>(resolve => window.addEventListener("release-settings-refresh", () => resolve(), { once: true }))
      }
      const values = host.savedSettings ? JSON.parse(host.savedSettings) : { notes: "Saved settings", url: host.settingsRefresh ? "https://fresh.example.test/" : null }
      return { content: [], structuredContent: values }
    }
    if (profile === "scoped-workspace" && name === "settings_page_save") {
      const host = document.documentElement.dataset
      host.settingsWrites = String(Number(host.settingsWrites ?? 0) + 1)
      if (params.has("settingsWriteRace")) {
        await new Promise<void>(resolve => window.addEventListener("release-settings-save", () => resolve(), { once: true }))
      }
      const values = args?.values as Record<string, unknown> | undefined
      if (!values) throw new Error("Missing settings values")
      host.savedSettings = JSON.stringify(values)
      return { content: [], structuredContent: values }
    }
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
      : profile === "recovery-invalid" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceEntry: { mode: "workspace" } }
      : profile === "workspace-unavailable" ? { enabledModules: ["workspace", "index"], module: "workspace",
        workspaceEntry: { ...openZulu, workspace: null, workspaces: [] } }
      : profile === "recovery" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceError: "Workspace capability denied." }
      : workspaceRoute ? { enabledModules: ["workspace"], module: "workspace",
        workspaceEntry: { ...openZulu, reviewsAvailable: true, context: workspaceContext, selectionSource: "thread" } }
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
  const route = lateFinding !== undefined ? findingHref(findingId)
    : params.has("archiveFlag") ? "#review/flags/archived-flag"
    : workspaceRoute ? "#repositories/repository/pull-requests/github/owner/repository/number%3A42" : ""
  frame.src = "./epic-app.html?view=" + (standalone ? "index_app" : "epic_open") + route
}
