import { liveReviewTools } from "./fixtures/live-review"
import { repositoryOverviewTools } from "./fixtures/repository-overview"
import { fakeHost, malformed, parsed, type Tool } from "./fixtures/fake-host"
import { PostMessageTransport } from "@modelcontextprotocol/ext-apps/app-bridge"
import { hostedFlagSource } from "./flag-detail-fixtures"
import { evidence as emptyEvidence } from "./fixtures/review-data"
import settingsPages from "../../../../tests/Payloads/settings_pages_list/seeded.json"
import settingsValues from "../../../../tests/Payloads/settings_page_get/seeded.json"
import folderSettings from "../../../../tests/Payloads/settings_page_get/workspace-folder.json"
import savedFolderSettings from "../../../../tests/Payloads/settings_page_save/workspace-folder.json"
import unbornChanges from "../../../../tests/Payloads/repository_changes_list/unborn.json"
import workItemUnlinked from "../../../../tests/Payloads/designer_scenario_work_item_unlink/seeded.json"
import openedIssue from "../../../../tests/Payloads/reviews_finding_issue_open/opened.json"
import viewLaunch from "../../../../tests/Payloads/epic_open/workspace-readable.json"
import workspaceLaunch from "../../../../tests/Payloads/epic_open/workspace-entry.json"
import recoveredLaunch from "../../../../tests/Payloads/epic_open/recovered-stale-workspace.json"
import refusedLaunch from "../../../../tests/Payloads/epic_open/recovered-access-denied.json"
import reviewCatalog from "../../../../tests/Payloads/reviews_catalog/seeded.json"
import retainedReview from "../../../../tests/Payloads/reviews_pull_request_review/seeded.json"
import noViewLaunch from "../../../../tests/Payloads/epic_open/no-view.json"
import type { Scenario, ScenarioNarrative } from "@epic/web-features/designer/scenario-model"
import type { FindingDetail } from "../../src/features/reviews/review-contracts"
import { findingHref } from "../../src/features/reviews/finding-navigation"

const params = new URLSearchParams(location.search)
if (params.has("app")) {
  await import("../../src/main")
} else {
  const frame = document.createElement("iframe")
  frame.title = "Epic"
  frame.style.cssText = "width: 100%; height: 95vh; border: 0"
  document.body.append(frame)

  const launchView = params.get("view") ?? "index"
  const views = params.has("emptyViews") ? [] : (params.get("views")?.split(",") ?? [launchView])
  const staleReadonly = params.has("readOnly")
  const canLinkWorkspaces = !staleReadonly
  const standalone = params.has("dossier")
  const guideCatalog = params.has("guide")
  const uncertainUpload = params.has("uncertainUpload")
  const storedIndexSource = params.has("storedIndexSource")
  const uploadFixture = uncertainUpload || params.has("holdUploadRefresh") || params.has("omitUploadedDocument") || storedIndexSource
  const alpha = { id: uploadFixture ? "10000000-0000-0000-0000-000000000052" : "workspace-1", name: "Alpha", code: "ALP", repositories: [] }
  const zulu = { id: "workspace-2", name: "Zulu", code: "ZUL", repositories: params.has("unbornRepository") ? [{ id: "local-repo", name: "Local" }] : [] }
  const overviewTools = repositoryOverviewTools(params, zulu.id, id =>
    [alpha, zulu, savedSetupWorkspace].find(workspace => workspace.id === id)?.repositories ?? [])
  const workspaceRoute = params.has("reviews")
  const workspaceSetup = params.has("setup")
  const setupWorkspaceId = "10000000-0000-0000-0000-000000000051"
  const workItemView = params.has("workItems")
  const reorderView = params.has("reorder")
  let rejectReorder = params.has("rejectFirstOrder")
  const refreshView = params.has("refresh")
  let rejectCatalogRefresh = false
  let loseDesignerRead = false
  window.addEventListener("lose-designer-read", () => { loseDesignerRead = true })
  // The scenarios belong to Zulu's "pricing" context, so a case with `scenarios` also selects Zulu (`linked=zulu`).
  const designScenarios = params.has("scenarios")
  const designer = launchView === "designer" && !params.has("empty")
  const scoped = params.has("twoWorkspaces")
  const workspaces = scoped ? [alpha, zulu] : [
    { ...alpha, name: "Research", code: "RSH" },
    ...(guideCatalog ? [{ ...zulu, name: "Operations", code: "OPS" }] : []),
  ]
  const indexes: { workspaceId: string; shortKey: string; title: string; description: string }[] =
    params.has("researchIndex") ? [{ workspaceId: alpha.id, shortKey: "research", title: "Research index", description: "" }]
      : guideCatalog ? [{ workspaceId: alpha.id, shortKey: uploadFixture ? "guide" : "GUIDE", title: "Guide", description: "" }]
      : []
  if (params.has("collisionIndex")) indexes.push({ workspaceId: zulu.id, shortKey: "GUIDE", title: "Operations guide", description: "" })
  const discoveredSetup = params.get("discoverSaved")
  const savedSetupWorkspace = { ...alpha, id: setupWorkspaceId, name: "Saved workspace",
    repositories: discoveredSetup ? [{ id: "local-repo", name: "Saved checkout" }] : [] }
  const openZulu = { mode: "workspace", workspace: zulu, workspaces, reviewsAvailable: false, canLinkWorkspaces }
  const workspaceEntry = {
    mode: "setup", firstWorkspace: !scoped, draftId: workspaceSetup ? setupWorkspaceId : "fixture-draft", workspaces: scoped ? workspaces : [], reviewsAvailable: false,
    canLinkWorkspaces,
  }
  const workspaceContext = { authority: "test", threadId: "thread-1",
    ...(params.has("archiveFlag") || params.has("projectContext") ? { projectId: "project-1" } : {}) }
  const archivedRevision = { id: "archive-revision", repositoryKey: "repo", title: "Archived observation",
    description: "A reviewed observation.", severity: "Low", reporter: null }
  const archivedFlag = { id: "archived-flag", displayId: "FLG-0042", revision: archivedRevision,
    scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null }, status: "Dismissed",
    source: hostedFlagSource, raisedBy: { name: "Reporter", raisedAt: "2026-12-04T10:00:00Z", flagDisplayId: "FLG-0042" },
    decision: { flagId: "archived-flag", verdict: "Dismissed", findingId: null, decidedBy: "Reviewer", decidedAt: "2026-12-04T11:00:00Z" },
  }
  const findingId = "scoped-finding"
  const secondFindingId = "next-finding"
  const showFinding = params.has("findingScopeRace") || params.has("findingDraft")
  const lateFinding = params.has("findingScopeRace") ? new Promise<void>(resolve => {
    window.addEventListener("release-late-finding", () => resolve(), { once: true })
  }) : undefined
  function scopedFinding(workspaceId: unknown, id = findingId): FindingDetail {
    const workspace = workspaces.find(item => item.id === workspaceId)
    if (!workspace) throw new Error("Missing Finding workspace scope.")
    const revision = { ...archivedRevision, id: "evidence-" + workspace.id, title: workspace.name + " evidence", severity: "Low" as const }
    const summary = { id, displayId: id === findingId ? "FND-1" : "FND-2", scope: params.has("findingDraft") && !params.has("noPR") ? { ...archivedFlag.scope,
        pullRequest: { number: 42, url: "https://github.com/owner/repository/pull/42", branch: "orders" } } : archivedFlag.scope,
      revision: params.has("findingLocations") ? { ...revision, location: { path: "src/Orders/Queue.cs", sourceLines: "3-4" } } : revision,
      initialRevisionId: revision.id, sourceFlagId: archivedFlag.id, raisedBy: archivedFlag.raisedBy,
      createdAt: archivedFlag.raisedBy.raisedAt, updatedAt: archivedFlag.raisedBy.raisedAt, hasPostedComment: false }
    const evidence = { ...emptyEvidence, ...revision }
    return { summary, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [],
      ...(params.has("findingDraft") && !params.has("noGithubProvider") ? { hasLinkedGitHubRepository: true } : {}) }
  }
  const dossier = { id: "research", revisionId: "dossier-revision", title: "Research brief", description: "" }
  const dossierUploadRequests: Record<string, unknown>[] = []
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
    scenario.narrative.successfulOutcome = ["Order verified.\r\nKeep the review record.", "Temporary outcome.", "Receipt sent.\rTrack delivery."]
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
  const directWorkItems = params.has("noWorkItemProviders") && !params.has("keptWorkItems") ? [] : [
    boardItem("42", "Accept validated orders"),
    ...(params.has("orderedWorkItems") ? [boardItem("99", "Confirm the order source")] : []),
    ...(params.has("multipleWorkItemOrganizations") ? [boardItem("42", "Accept validated orders", "other")] : []),
  ]
  const workItemLinkRelease = params.has("holdWorkItemLink") ? new Promise<void>(resolve => {
    window.addEventListener("release-work-item-link", () => resolve(), { once: true })
  }) : undefined
  const requirementWorkItems = [boardItem("44", "Keep the delivery point"),
    params.has("keptWorkItems") ? { referenceId: "ref-lost", item: null } : boardItem("45", "Track incoming orders")]
  const gitSource = (repositoryName: string) => ({ provider: "github", providerOrganization: "https://github.com/example",
    repositoryLocator: "example/" + repositoryName, repositoryName })
  const implementation = {
    id: "order-evidence", source: gitSource("Order service"),
    baseline: { refName: "refs/heads/main", scannedHeadCommit: "2f7dc399" + "1".repeat(32), scannedAtUtc: "2026-11-28T11:00:00Z" },
    assessment: "Partial", summary: "The handler preserves the delivery point.",
    gaps: "Runtime verification is pending.", recordedAtUtc: "2026-11-28T11:05:00Z", recordedBy: "Reviewer", earlierRequirementWording: true, earlierStepWording: false,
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

  const folder = { id: "10000000-0000-0000-0000-000000000053", workspaceId: alpha.id, indexKey: "guide", name: "Evidence" }
  const uploaded = { id: "7k3m9q2d", folderId: folder.id, title: "Evidence", description: "", originalFileName: "Evidence.md", size: 17 }
  let uploadedSource = storedIndexSource
  let uploadedVisible = !params.has("omitUploadedDocument")
  window.addEventListener("include-uploaded-document", () => { uploadedVisible = true }, { once: true })
  const uploadRefresh = params.has("holdUploadRefresh")
    ? new Promise<void>(resolve => window.addEventListener("release-upload-catalog", () => resolve(), { once: true }))
    : undefined
  let failIndexCatalog = params.has("failFirstIndexCatalog")
  window.addEventListener("restore-index-catalog", () => { failIndexCatalog = false })
  window.addEventListener("fail-index-catalog", () => { failIndexCatalog = true })
  let dossierReads = 0
  let failedCatalog = false
  const workspaceLaunches: unknown[] = []
  const workspaceLinks: unknown[] = []
  const contextLinks: unknown[] = []
  let externalRegistration = false
  window.addEventListener("register-first-workspace", () => { externalRegistration = true })
  let designerRejected = false
  window.addEventListener("reject-designer-read", () => { designerRejected = true })
  window.addEventListener("restore-designer-read", () => { designerRejected = false })
  const workItemTool: Tool = async (args, name) => {
    if (workItemView && name.startsWith("designer_scenario_work_item_")) {
      // Every scenario can be asked for its links. Only External order has any.
      if (name === "designer_scenario_work_item_list" && args?.workspaceId === zulu.id && args.domainId === "pricing" && args.scenarioId === "Signing process")
        return { content: [], structuredContent: { references: [] } }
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
        return { content: [], structuredContent: workItemUnlinked }
      }
    }
  }
  const release = (event: string) => new Promise<void>(resolve => window.addEventListener(event, () => resolve(), { once: true }))
  // Like the host: the last selection is a fallback of an unlinked launch, and only when there is more than one workspace.
  const recentWorkspace = () => params.has("rememberWorkspace") && workspaces.length > 1
    ? workspaces.find(workspace => workspace.id === sessionStorage.getItem("fixture-recent-workspace")) : undefined
  // After hold-dossier-list every read of a dossier list waits for release-dossier-list.
  let heldDossierList: Promise<void> | undefined
  window.addEventListener("hold-dossier-list", () => { heldDossierList = release("release-dossier-list") })
  const heldLink = params.has("holdWorkspaceLink") ? release("release-workspace-link") : undefined
  const heldLaunch = params.has("holdWorkspaceLaunch") ? release("release-workspace-launch") : undefined
  const heldSettings = params.has("holdSettingsSave") ? release("release-settings-save") : undefined
  // allSettings: Settings has every page of the fixture. The values of the Azure DevOps page, as Epic saved them.
  const adoSettings = { azureDevOpsOrganizationUrl: "https://dev.azure.com/example", azureDevOpsCommentWritingStyle: "", azureDevOpsPatConfigured: true }
  window.addEventListener("change-ado-organization", () => { adoSettings.azureDevOpsOrganizationUrl = "https://dev.azure.com/updated" })
  // A page of the workspace scope keeps its values per workspace. Every workspace starts from the fixture: no folder.
  const workspaceFolders = new Map<string, { folder: string | null; state: string }>()
  const folderState = params.get("folderState")
  if (folderState === "Missing" || folderState === "Invalid") {
    workspaceFolders.set(zulu.id, { folder: folderState === "Missing" ? "/projects/zulu" : null, state: folderState })
  }
  const workspaceSettingsPage = (pageId: unknown) => settingsPages.pages.find(page => page.id === pageId)?.scope === "workspace"
  /**
   * What the workspace argument of a settings call is refused with. A page of a workspace needs it, as Epic says.
   * A page of the installation must come without it. Epic ignores it there, and the app's contract is to leave it out:
   * the fake refuses it, so every settings case proves that the app sends it for a workspace page only.
   */
  function refusedSettingsOwner(args: Record<string, unknown> | undefined) {
    const refusal = workspaceSettingsPage(args?.pageId)
      ? typeof args?.workspaceId === "string" ? undefined : "This settings page belongs to a workspace. Provide workspaceId."
      : args?.workspaceId === undefined ? undefined : "The app sent workspaceId for a settings page of the installation."
    return refusal === undefined ? undefined : { isError: true, content: [{ type: "text" as const, text: refusal }] }
  }
  // A page reads twice when it mounts or shows again in the development build, and only the second read counts.
  // So these switches hold for every read until the case ends them, not for one read.
  // Keep reads pending or failed until the fixture explicitly resumes them.
  let heldSettingsRead: Promise<void> | undefined
  window.addEventListener("hold-settings-read", () => { heldSettingsRead = release("release-settings-read") })
  let failSettingsRead = false
  window.addEventListener("fail-settings-read", () => { failSettingsRead = true })
  window.addEventListener("restore-settings-read", () => { failSettingsRead = false })
  // After fail-flow-read every read of process steps fails, until restore-flow-read.
  let failFlowRead = false
  let denyFlowRead = false
  window.addEventListener("deny-flow-read", () => { denyFlowRead = true })
  window.addEventListener("fail-flow-read", () => { failFlowRead = true })
  window.addEventListener("restore-flow-read", () => { failFlowRead = false })
  const heldReorder = params.has("holdScenarioOrder") ? release("release-scenario-order") : undefined
  const heldScenarioSave = params.has("holdScenarioSave") ? release("release-scenario-save") : undefined
  const heldFlowSave = params.has("holdFlowSave") ? release("release-flow-save") : undefined
  const decision = params.has("holdFlagDecision") ? release("release-flag-decision") : undefined
  const flag = decision !== undefined ? { ...archivedFlag, status: "Raised", decision: null } : archivedFlag
  let failWorkspaceRead = params.has("failWorkspaceRead")
  let activityReads = 0
  // repositoryRetry: catalog reads cannot load one repository. After hold-repository-catalog, the next read waits for
  // release-repository-catalog and then loads it.
  const repositoryRetry = params.has("repositoryRetry")
  let catalogRecovery: Promise<void> | undefined
  if (repositoryRetry) window.addEventListener("hold-repository-catalog", () => { catalogRecovery = release("release-repository-catalog") }, { once: true })
  async function retriedRepositories() {
    const recovered = catalogRecovery !== undefined
    if (recovered) {
      document.documentElement.dataset.heldRepositoryCatalog = "true"
      await catalogRecovery
    }
    return [{ workspaceName: zulu.name, repositoryName: "Repository", shortName: null, checkoutPath: null,
      repositoryId: "repository", loadError: recovered ? null : "The provider is unavailable.", pullRequests: [] }]
  }

  // noServerTools: a client that shows the app but runs none of its calls. The launch then answers the first reads of
  // the Index dashboard, as the server does for such a client.
  const runsToolCalls = !params.has("noServerTools")
  const bridge = fakeHost({ takesMessages: params.has("messages"), runsToolCalls, ownStyles: params.has("ownStyles"), tools: {
    settings_pages_list: () => ({ content: [], structuredContent: {
      pages: settingsPages.pages.filter(page => params.has("allSettings") || page.id === "workspace.context"),
    } }),
    settings_page_get: async (args) => {
      if (failSettingsRead) {
        document.documentElement.dataset.failedSettingsReads = String(Number(document.documentElement.dataset.failedSettingsReads ?? 0) + 1)
        return { isError: true, content: [{ type: "text", text: "The settings could not be read." }] }
      }
      if (heldSettingsRead !== undefined) {
        document.documentElement.dataset.heldSettingsRead = "true"
        await heldSettingsRead
        document.documentElement.dataset.heldSettingsRead = "false"
      }
      const refused = refusedSettingsOwner(args)
      if (refused) return refused
      if (workspaceSettingsPage(args?.pageId)) return { content: [], structuredContent: workspaceFolders.get(String(args?.workspaceId)) ?? folderSettings }
      return { content: [], structuredContent: args?.pageId === "connector.ado" ? adoSettings : settingsValues }
    },
    settings_page_save: async (args) => {
      if (heldSettings !== undefined) {
        document.documentElement.dataset.heldSettingsSave = "true"
        await heldSettings
      }
      const refused = refusedSettingsOwner(args)
      if (refused) return refused
      const values = args?.values as Record<string, unknown>
      if (workspaceSettingsPage(args?.pageId)) {
        const owner = String(args?.workspaceId)
        const folder = typeof values.folder === "string" ? values.folder : null
        // Epic refuses a folder that another workspace uses, and never names that workspace.
        if (folder !== null && [...workspaceFolders].some(([id, saved]) => id !== owner && saved.folder === folder)) return { isError: true, content: [{ type: "text",
          text: "This folder is the same as, inside or around the folder of another workspace. Choose a folder that no workspace uses." }] }
        // Epic returns the folder it saved with the state it found. No folder clears the setting.
        const saved = folder === null ? folderSettings : { ...savedFolderSettings, folder }
        workspaceFolders.set(owner, saved)
        return { content: [], structuredContent: saved }
      }
      // Epic returns what it saved: the organization URL without a trailing slash, with the values the page cannot edit.
      if (args?.pageId === "connector.ado") return { content: [], structuredContent: { ...adoSettings, ...values,
        azureDevOpsOrganizationUrl: String(values.azureDevOpsOrganizationUrl ?? "").replace(/\/+$/, "") } }
      return { content: [], structuredContent: values }
    },
    repository_changes_list: () => {
      if (params.has("unbornRepository") || discoveredSetup) return { content: [], structuredContent: unbornChanges }
    },
    workspace_launch: async (args) => {
      if (workspaceSetup) {
        if (heldLaunch !== undefined) {
          document.documentElement.dataset.heldWorkspaceLaunch = "true"
          await heldLaunch
        }
        if (!args || args.draftId !== setupWorkspaceId || args.name !== "Saved workspace" || !Array.isArray(args.repositories))
          throw new Error("Unexpected workspace launch destination.")
        workspaceLaunches.push(args)
        document.body.dataset.workspaceLaunches = JSON.stringify(workspaceLaunches)
        if (params.has("launchUnreadableResult") && workspaceLaunches.length === 1)
          return malformed({ content: [], structuredContent: { id: savedSetupWorkspace.id } })
        if (params.has("launchReadbackFailure") && workspaceLaunches.length === 1)
          return { isError: true, content: [{ type: "text", text: "Retry the same setup draft to recover it." }],
            _meta: { "epic/writeOutcome": "Unknown" } }
        return { content: [], structuredContent: savedSetupWorkspace }
      }
    },
    workspace_context_link_app: async (args) => {
      contextLinks.push(args)
      document.body.dataset.contextLinks = JSON.stringify(contextLinks)
      if (heldLink !== undefined) {
        document.documentElement.dataset.heldWorkspaceLink = "true"
        await heldLink
      }
      if (params.has("unavailableWorkspaceBinding")) {
        return { isError: true, content: [{ type: "text", text: "The existing workspace binding is not available to this Epic host." }] }
      }
      if (params.has("confirmLaunchLink") && args?.confirmed !== true) return { content: [], structuredContent: {
        workspaceId: null, source: null, context: workspaceContext, requiresConfirmation: true, requestedWorkspaceId: args?.workspaceId,
      } }
      const savedSetupLink = args?.workspaceId === setupWorkspaceId
      if (savedSetupLink) {
        if (args.scope !== "thread") throw new Error("Unexpected workspace link scope.")
        workspaceLinks.push(args)
        document.body.dataset.workspaceLinks = JSON.stringify(workspaceLinks)
      } else if (workspaceSetup && workspaces.length === 1 && !params.has("oneWorkspaceSetup")) {
        // With one registered workspace, this preset accepts only the new registration.
        throw new Error("Unexpected workspace link destination.")
      }
      if ((savedSetupLink || workspaceRoute) && params.has("linkFailure")) {
        return { isError: true, content: [{ type: "text", text: "Workspace link failed." }] }
      }
      if (savedSetupLink) {
        const confirmed = args.confirmed === true
        return { content: [], structuredContent: {
          workspaceId: confirmed ? setupWorkspaceId : null, source: confirmed ? "thread" : null, context: workspaceContext,
          requiresConfirmation: !confirmed, requestedWorkspaceId: confirmed ? null : setupWorkspaceId,
        } }
      }
      if (workspaceRoute) return { content: [], structuredContent: {
        workspaceId: args?.confirmed && !params.has("linkMismatch") ? alpha.id : zulu.id,
        source: "thread", context: workspaceContext, requiresConfirmation: args?.confirmed !== true,
      } }
      return { content: [], structuredContent: {
        workspaceId: args?.workspaceId, source: "thread", context: workspaceContext, requiresConfirmation: false,
      } }
    },
    workspace_remember: (args) => {
      const workspaceId = args?.workspaceId
      if (params.has("rememberWorkspace") && typeof workspaceId === "string")
        sessionStorage.setItem("fixture-recent-workspace", workspaceId)
      return { content: [], structuredContent: { workspaceId } }
    },
    workspace_context_unlink: () => {
      if (workspaceRoute) return { content: [], structuredContent: {
        workspaceId: alpha.id, source: "project", context: workspaceContext,
      } }
    },
    reviews_findings_list: (args) => {
      if (workspaceRoute) return { content: [], structuredContent: {
        findings: { items: showFinding ? [scopedFinding(args?.workspaceId).summary,
          ...(params.has("twoFindings") ? [scopedFinding(args?.workspaceId, secondFindingId).summary] : [])] : [], nextCursor: null }, flags: {
          items: (params.has("archiveFlag") || decision !== undefined) && args?.workspaceId === zulu.id ? [flag] : [], nextCursor: null,
        },
      } }
    },
    reviews_finding_detail: async (args) => {
      if (workspaceRoute && showFinding) {
        if (args?.findingId !== findingId && args?.findingId !== secondFindingId) throw new Error("Unexpected Finding ID.")
        const detail = scopedFinding(args.workspaceId, args.findingId)
        if (args.workspaceId === zulu.id && lateFinding !== undefined) {
          document.documentElement.dataset.pendingFinding = zulu.id
          await lateFinding
          document.documentElement.dataset.releasedFinding = zulu.id
        }
        return { content: [], structuredContent: detail }
      }
    },
    reviews_finding_comment_post: () => {
      if (params.has("lostComment")) throw new Error("The comment reply was lost.")
    },
    reviews_finding_issue_target: (args) => {
      if (params.has("findingDraft") && args?.findingId === findingId) {
        return { content: [], structuredContent: { repositoryName: "Repository",
          webUrl: "https://github.com/owner/repository", visibility: "Private", acceptsIssues: true, nativeRepositoryId: "1442702952" } }
      }
    },
    reviews_finding_issue_open: (args) => {
      if (params.has("publishIssue")) return { content: [], structuredContent: { ...openedIssue, ...args } }
    },
    reviews_flag_decide: async () => {
      if (decision !== undefined) {
        document.documentElement.dataset.heldFlagDecision = "true"
        await decision
        throw new Error("The decision reply was lost.")
      }
    },
    reviews_flag_detail: () => {
      if (workspaceRoute) return { content: [], structuredContent: { summary: flag, revision: { ...emptyEvidence, ...archivedRevision } } }
    },
    reviews_catalog: async () => {
      if (workspaceRoute) return { content: [], structuredContent: params.has("repositoryPull") ? reviewCatalog
        : { repositories: repositoryRetry ? await retriedRepositories() : [] } }
    },
    reviews_list: () => {
      if (workspaceRoute) return { content: [], structuredContent: { reviews: [] } }
    },
    reviews_pull_request_review: (args) => {
      if (params.has("repositoryPull")) {
        document.documentElement.dataset.reviewedPull = JSON.stringify(args?.identity)
        return { content: [], structuredContent: retainedReview }
      }
    },
    reviews_pull_request_detail: (args) => {
      if (workspaceRoute) return { content: [], structuredContent: {
        repositoryId: "repository", repositoryName: "Repository", canOpenWorktree: params.has("pullRequestWorktree"), details: {
          summary: { identity: args?.identity, title: "Retained pull request", number: 42, externalReference: null,
            createdBy: "Reporter", description: null, status: "Active", isDraft: false, webUrl: null,
            observedAtUtc: "2026-12-04T10:00:00Z", isLocal: true },
          createdBy: "Reporter", sourceBranch: "feature", targetBranch: "main", description: null, mergeStatus: "Unknown",
          requiredApprovals: null, activeThreads: 0, resolvedThreads: 0, commentCount: 0, commits: [], changes: [], reviewers: [], policies: [],
        },
      } }
    },
    designer_scenario_list: (args) => ({ content: [], structuredContent: {
      scenarios: designScenarios && args?.domainId === "pricing" ? scenarios : [],
    } }),
    designer_scenario_reorder: async (args) => {
      if (reorderView) {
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
        if (heldReorder !== undefined) {
          document.documentElement.dataset.heldScenarioOrder = "true"
          await heldReorder
        }
        return { content: [], structuredContent: { scenarios: ordered } }
      }
    },
    designer_scenario_save: async (args) => {
      if (designScenarios) {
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
        if (heldScenarioSave !== undefined) {
          document.documentElement.dataset.heldScenarioSave = "true"
          await heldScenarioSave
        }
        return { content: [], structuredContent: saved }
      }
    },
    designer_flow_read: (args) => {
      if (designScenarios && typeof args?.flowId === "string") {
        if (denyFlowRead) {
          document.documentElement.dataset.deniedFlowRead = "true"
          return { isError: true, content: [{ type: "text", text: "Designer access is not authorized." }] }
        }
        if (failFlowRead) return {
          isError: true,
          _meta: { "epic/failure": { code: "MOD101", failure: "Unavailable" } },
          content: [{ type: "text", text: "MOD101: The process steps could not be read." }],
        }
        return { content: [], structuredContent: flows.get(args.flowId)! }
      }
    },
    // Designer asks for the providers of every workspace it opens. Only the workspace of the scenarios has any.
    designer_work_item_provider_list: (args) => {
      if (workItemView && args?.workspaceId !== zulu.id) throw new Error("Incorrect provider scope.")
      document.body.dataset.workItemProviderReads = String(Number(document.body.dataset.workItemProviderReads ?? 0) + 1)
      return { content: [], structuredContent: { connections: params.has("noWorkItemProviders") || args?.workspaceId !== zulu.id ? []
        : [workItemConnection, ...(params.has("multipleWorkItemOrganizations") ? [otherConnection] : [])] } }
    },
    designer_scenario_trace: (args) => {
      if (designScenarios && typeof args?.scenarioId === "string") {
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
              { ...implementation, id: "verified-connection", source: gitSource("Connection service"),
                assessment: "Implemented", summary: "The service validates the connection.", gaps: null, earlierRequirementWording: false },
              { ...implementation, id: "unimplemented-connection", source: gitSource("Legacy service"),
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
    },
    designer_implementation_update_read: (args) => {
      if (designScenarios) {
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
    },
    designer_flow_save: async (args) => {
      if (designScenarios) {
        const request = args?.request as { id: string; expectedVersion: number; steps: Omit<TestStep, "retiredAtUtc">[] }
        const result = flows.get(request.id)!
        if (request.expectedVersion !== result.flow.structureVersion) throw new Error("Incorrect flow version.")
        const positions = [...result.directChildPositions, ...request.steps.map(step => step.position)]
        if (new Set(positions).size !== positions.length) throw new Error("Steps and child flows share one position order.")
        document.documentElement.dataset.flowSaves = String(Number(document.documentElement.dataset.flowSaves ?? 0) + 1)
        // A held save answers later with what it saved: a read in between still returns the steps from before.
        if (heldFlowSave !== undefined) await heldFlowSave
        result.steps = request.steps.map(step => ({ ...step, retiredAtUtc: null }))
        result.flow.structureVersion++
          document.documentElement.dataset.completedFlowSave = "true"
        return { content: [], structuredContent: result }
      }
    },
    index_catalog: async () => {
      if (params.has("invalidIndexCatalog")) {
        return malformed({ content: [], structuredContent: { indexes } })
      }
      if (failIndexCatalog) {
        failedCatalog = true
        return { isError: true, _meta: { "epic/failure": { code: "MOD101", failure: "Unavailable" } },
          content: [{ type: "text", text: "Index is temporarily unavailable." }] }
      }
      if (catalogRelease !== undefined) {
        document.documentElement.dataset.catalogRequested = "true"
        await catalogRelease
      }
      return { content: [], structuredContent: { workspaces, indexes } }
    },
    index_sources: async (args) => {
      if (!indexes.some(index => index.workspaceId === args?.workspaceId && index.shortKey === args?.shortKey))
        throw new Error("Missing Index source scope.")
      if (params.has("failedDossierSources") && document.body.dataset.allowDossierSources !== "true")
        return { isError: true, content: [{ type: "text", text: "Index sources are temporarily unavailable." }] }
      const uploadScope = args?.workspaceId === folder.workspaceId && args?.shortKey === folder.indexKey
      if (uploadScope && uploadedSource && uploadRefresh !== undefined) {
        document.documentElement.dataset.uploadCatalogPending = "true"
        await uploadRefresh
      }
      return { content: [], structuredContent: {
        folders: uploadScope && uploadFixture ? [folder] : [],
        documents: uploadScope && uploadedSource && uploadedVisible ? [uploaded] : [],
      } }
    },
    designer_workspace_list: () => {
      const { repositories: _repositories, ...saved } = savedSetupWorkspace
      const discovered = discoveredSetup && workspaceLaunches.length
        ? discoveredSetup === "single" ? [saved] : [saved, ...workspaces]
        : externalRegistration ? workspaces.slice(0, 1) : []
      return { content: [], structuredContent: { workspaces: discovered } }
    },
    designer_domain_list: (args) => {
      if (loseDesignerRead) {
        loseDesignerRead = false
        document.documentElement.dataset.lostDesignerRead = "true"
        throw new Error("The Designer host stopped responding.")
      }
      if (designerRejected) return { isError: true, content: [{ type: "text", text: "Designer access is not authorized." }] }
      if (rejectCatalogRefresh) {
        rejectCatalogRefresh = false
        return {
          isError: true,
          _meta: { "epic/failure": { code: "MOD101", failure: "Unavailable" } },
          content: [{ type: "text", text: "MOD101: Workspace catalog is unavailable." }],
        }
      }
      const domains = (!designer && !externalRegistration) || params.has("noDesignerContexts") ? []
        : args?.workspaceId === zulu.id ? [{ id: "pricing", name: "GES Pricing", purpose: "Model pricing." },
            ...(params.has("anotherContext") ? [{ id: "metering", name: "Metering", purpose: "Model metering." }] : [])]
        : [
            { id: "metering", name: "Metering", purpose: "Model metering." },
            { id: "settlement", name: "Settlement", purpose: "Model settlement." },
          ]
      return { content: [], structuredContent: { domains } }
    },
    index_document_read: () => {
      if (uploadFixture) return { content: [], structuredContent: { markdown: "Uploaded evidence" } }
    },
    index_upload: (args) => {
      if (uploadFixture) {
        const expected = {
          workspaceId: "10000000-0000-0000-0000-000000000052", shortKey: "guide", folderId: "10000000-0000-0000-0000-000000000053",
          fileName: "Evidence.md", contentBase64: "VXBsb2FkZWQgZXZpZGVuY2U=", title: null,
          description: "", uploadId: "6b4cadcc-21e0-894f-b92e-86861b279725",
          // A page of a connected installation names the storage in every write.
          ...(params.has("connected") ? { storage: "connected" } : {}),
        }
        if (!args || Object.keys(args).length !== Object.keys(expected).length
          || Object.entries(expected).some(([key, value]) => args[key] !== value))
          throw new Error("Unexpected Index upload request.")
        const replay = uploadedSource
        if (replay && !uncertainUpload) throw new Error("Index readback must reuse the confirmed receipt.")
        uploadedSource = true
        if (uncertainUpload && !replay) throw new Error("The upload reply was lost.")
        return { content: [], structuredContent: { created: !replay, receipt: {
          uploadId: "6b4cadcc-21e0-894f-b92e-86861b279725", destination: { workspaceId: "10000000-0000-0000-0000-000000000052", shortKey: "guide" },
          folderId: "10000000-0000-0000-0000-000000000053", documentId: "7k3m9q2d", originalFileName: "Evidence.md", size: 17,
        } } }
      }
    },
    index_document_summary_request: (args) => {
      if (uploadFixture && args?.documentId === uploaded.id)
        return { content: [], structuredContent: { requestId: "summary-1", suggestTitle: args.suggestTitle } }
    },
    index_document_summary_status: () => ({ content: [], structuredContent: { completed: true, title: uploaded.title, description: "Evidence in short." } }),
    index_create: (args) => {
      if (!staleReadonly && typeof args?.workspaceId === "string") {
        const saved = { workspaceId: args.workspaceId, shortKey: String(args.shortKey), title: String(args.title), description: String(args.description) }
        indexes.push(saved)
        document.documentElement.dataset.savedWorkspace = saved.workspaceId
        return { content: [], structuredContent: saved }
      }
    },
    index_dossier_upload: (args) => {
      if (standalone) {
        const firstForFile = dossierUploadRequests.find(request => request.fileName === args?.fileName)
        dossierUploadRequests.push({ ...args })
        document.documentElement.dataset.dossierUploadRequests = JSON.stringify(dossierUploadRequests)
        if (args?.fileName === "Duplicate.md" || firstForFile && (firstForFile.uploadRevisionId !== args?.uploadRevisionId
          || args?.fileName === "Lost.md" && params.has("conflictOnReplay"))) {
          return { isError: true, content: [{ type: "text", text: "A document with that filename already exists in this folder." }],
            _meta: { "epic/writeOutcome": "NotCommitted" } }
        }
        if (args?.fileName === "Lost.md" && !firstForFile) return malformed({ content: [], structuredContent: { ...dossier, revisionId: null } })
        return { content: [], structuredContent: { ...dossier, revisionId: args?.uploadRevisionId } }
      }
    },
    index_dossier_read: () => {
      if (standalone) return { content: [], structuredContent: {
        dossier, executiveSummary: "Summary", mainPage: { id: "main-page", revisionId: "page-revision",
          title: "Main page", markdown: params.has("readerTopLink") ? "Published paragraph.\n\n".repeat(80) + "[Back to top](#ToP)" : "Text",
          statements: [] }, subpages: [], sources: [],
      } }
    },
    index_dossier_activity: (args) => {
      if (params.has("pagedActivity")) {
        document.documentElement.dataset.activityReads = String(++activityReads)
        const older = args?.beforeSequence === 2
        return { content: [], structuredContent: {
          revisions: [{ revisionId: older ? "older" : "newer", sequence: older ? 1 : 2, createdAtUtc: null, changes: [] }],
          nextBeforeSequence: older ? null : 2,
        } }
      }
      if (standalone) {
        const reply = { content: [], structuredContent: {
          revisions: [{ revisionId: dossier.revisionId, sequence: 1, createdAtUtc: activityTime, changes: [{ kind: "dossierCreated", subject: null }] }],
          nextBeforeSequence: null,
        } }
        return activityTime === "malformed" ? malformed(reply) : reply
      }
    },
    index_dossier_draft_read: () => {
      if (params.has("foreignIndex")) return { content: [], structuredContent: { dossierId: dossier.id,
        revisionId: dossier.revisionId, expectedRevisionId: dossier.revisionId, title: dossier.title, description: "", executiveSummary: "Summary",
        mainPage: { id: "main-page", title: "Main page", markdown: "Text" }, subpages: [], sourceIds: [], statements: [] } }
    },
    index_dossier_list: async () => {
      document.documentElement.dataset.dossierReads = String(++dossierReads)
      if (failedCatalog) document.documentElement.dataset.dossiersAfterFailedCatalog = "true"
      await heldDossierList
      return { content: [], structuredContent: { dossiers: standalone ? [dossier] : [] } }
    },
    workspace_browse_folders: args => {
      if (!params.has("folderPicker")) return
      if (args?.path === "/projects/private") return { isError: true, content: [{ type: "text", text: "Cannot read this folder." }] }
      return { content: [], structuredContent: { path: "/projects", parent: "/", folders: [{ name: "private", path: "/projects/private" }] } }
    },
    workspace_open: (args) => {
      if (params.has("staleWorkspaceLaunch")) {
        const picked = workspaces.find(workspace => workspace.id === args?.workspaceId)
        if (!picked) return { isError: true, content: [{ type: "text", text: "Unexpected second attempt to open Workspace." }] }
        document.body.dataset.workspaceOpened = picked.id
        return { content: [], structuredContent: { mode: "workspace", workspace: picked, workspaces, reviewsAvailable: false,
          canLinkWorkspaces, context: args?.context, selectionSource: "explicit" } }
      }
      if (failWorkspaceRead) {
        failWorkspaceRead = false
        return { isError: true, content: [{ type: "text", text: "Workspace temporarily unavailable." }] }
      }
      if (params.has("externalRegistration") || params.has("explicitLazy")) {
        const available = externalRegistration || params.has("explicitLazy") ? workspaces.slice(0, 1) : []
        const picked = available.find(workspace => workspace.id === args?.workspaceId)
        if (typeof args?.workspaceId === "string") document.body.dataset.workspaceOpened = args.workspaceId
        return { content: [], structuredContent: { ...openZulu, workspaces: available, workspace: picked ?? available[0], context: args?.context,
          selectionSource: picked ? "explicit" : null } }
      }
      if ((args?.context as typeof workspaceContext)?.threadId === workspaceContext.threadId) {
        const requested = typeof args?.workspaceId === "string" ? args.workspaceId : undefined
        const linked = params.get("linked") === "zulu" ? zulu.id : params.get("linked") === "research" ? alpha.id : undefined
        const recent = requested || linked ? undefined : recentWorkspace()
        const picked = workspaces.find(workspace => workspace.id === (requested ?? linked)) ?? recent
          ?? (workspaces.length === 1 && !requested && !linked ? workspaces[0] : undefined)
        if (requested) document.body.dataset.workspaceOpened = requested
        if (params.has("implicitWorkspace") || params.has("workspaceDetails")) {
          return { content: [], structuredContent: { ...openZulu, workspace: picked, context: args?.context,
            selectionSource: requested ? "explicit" : linked ? "thread" : recent ? "recent" : null } }
        }
        return { content: [], structuredContent: workspaceEntry }
      }
    },
    designer_scenario_work_item_list: workItemTool,
    designer_scenario_work_item_link: workItemTool,
    designer_scenario_work_item_unlink: workItemTool,
    ...overviewTools,
    ...liveReviewTools(params.has("followReview"), params.has("failedReview"), params.has("separateFlags")),
  } })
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
  bridge.oninitialized = async () => {
    const initial = params.get("unlinked") !== null ? null : params.get("initial")
    const workspaceId = initial === "zulu" ? zulu.id : initial === "research" ? alpha.id
      : params.has("missingDesignerWorkspace") || params.has("staleWorkspaceLaunch") || initial === "missing" ? "missing-workspace" : undefined
    const linked = params.get("linked") === "zulu" ? zulu.id : params.get("linked") === "research" ? alpha.id : undefined
    const unlinkedLaunch = params.get("unlinkedLaunch")
    const recent = workspaceId || linked ? undefined : recentWorkspace()
    // Like the host, epic_open describes the Workspace entry only when it opens the Workspace view.
    const workspaceEntryOverride = launchView !== "workspace" ? undefined
      : params.has("workspaceEmpty") ? { ...openZulu, workspace: null, workspaces: [] }
      : params.has("chooseWorkspace") ? { ...openZulu, workspace: null }
      // The server names the only workspace without a link; "project" stands for an inherited project default.
      : unlinkedLaunch !== null ? { mode: "workspace", workspace: workspaces[0], workspaces: [workspaces[0]], reviewsAvailable: false,
        canLinkWorkspaces, context: workspaceContext, selectionSource: unlinkedLaunch === "project" ? "project" : null }
      : workspaceSetup ? { ...workspaceEntry, context: workspaceContext,
        // workspace_create with exactly one registered workspace names it in the setup entry.
        ...(params.has("oneWorkspaceSetup") ? { workspace: workspaces[0], workspaces: [workspaces[0]] } : {}) }
      : workspaceRoute ? { ...openZulu, reviewsAvailable: !params.has("noReviews"), context: workspaceContext, selectionSource: "thread" }
      : workspaceId === zulu.id ? { ...openZulu, context: workspaceContext, selectionSource: "explicit" }
      : recent ? { ...openZulu, workspace: recent, context: workspaceContext, selectionSource: "recent" } : undefined
    const base = { enabledModules: views, module: launchView, reviewsAvailable: workspaceRoute && !params.has("noReviews"), canLinkWorkspaces,
      // `connected` stands for an installation with a host: Index then has the indexes on the host and the local ones.
      indexConnected: params.has("connected"), indexSummariesAvailable: !params.has("noSummaries") }
    const workspacesForLaunch = params.has("noCatalog") ? null : params.has("empty") ? []
      : params.has("foreignIndex") ? workspaces.slice(0, params.has("projectContext") ? 1 : 0) : workspaces
    let launch: object
    if (!views.length) launch = noViewLaunch
    else if (params.has("deniedWorkspace")) launch = { ...refusedLaunch, ...base, workspaceError: "Workspace access is not authorized.", workspaceId: workspaceId ?? null }
    else if (params.has("staleWorkspaceLaunch")) launch = { ...recoveredLaunch, ...base, workspaceError: "The workspace is not registered in this installation.",
      workspaceContext: workspaceContext ?? null, workspaceId: workspaceId ?? null, selectionSource: workspaceId ? "explicit" : null, workspaces: workspacesForLaunch, catalogError: null }
    else if (workspaceEntryOverride) {
      const { reviewsAvailable: _reviews, canLinkWorkspaces: _link, ...entry } = workspaceEntryOverride
      launch = { ...workspaceLaunch, ...base, workspaceEntry: entry }
    } else launch = { ...viewLaunch, ...base, workspaceContext: workspaceContext ?? null, workspaces: workspacesForLaunch,
      workspaceId: workspaceId ?? linked ?? recent?.id ?? (workspacesForLaunch?.length === 1 ? workspacesForLaunch[0].id : null),
      selectionSource: workspaceId ? "explicit" : linked ? params.has("projectDefault") ? "project" : "thread" : recent ? "recent" : null,
      catalogError: params.has("failedCatalog") ? "The Workspace database is unavailable." : null }
    await bridge.sendToolInput({ arguments: {} })
    // launchAnswers: the launch carries the catalogs of both storages and the dossier lists of their indexes, as the
    // server attaches them for a connected installation. Only the answers list the index "Launch brief", so a page that
    // shows it read the answers and not the live catalog.
    const answeredIndexes = [...indexes, { workspaceId: workspaces[0].id, shortKey: "BRIEF", title: "Launch brief", description: "" }]
    const localIndexes = [{ workspaceId: workspaces[0].id, shortKey: "notes", title: "Own notes", description: "" }]
    const dossierAnswers = (list: typeof indexes, storage: string) => list.map(({ workspaceId, shortKey }) => ({
      tool: "index_dossier_list", arguments: { workspaceId, shortKey, storage }, result: { content: [], structuredContent: { dossiers: [] } } }))
    const launchAnswers = params.has("launchAnswers") ? { "epic/launchAnswers": { readAt: "2026-12-15T10:00:00+00:00", answers: [
      { tool: "index_catalog", arguments: { storage: "connected" }, result: { content: [], structuredContent: { workspaces, indexes: answeredIndexes } } },
      { tool: "index_catalog", arguments: { storage: "local" }, result: { content: [], structuredContent: {
        workspaces: workspaces.slice(0, 1), indexes: localIndexes } } },
      ...dossierAnswers(answeredIndexes, "connected"),
      ...dossierAnswers(localIndexes, "local"),
    ] } } : undefined
    // hostView: the launch lets the page read the connected indexes from the host itself, as the server does for a client
    // that runs no calls. A case stands in for the host at https://host.example; hostViewExpires sets when the ticket ends.
    const hostView = params.has("hostView") ? { "epic/hostView": { origin: "https://host.example", ticket: "browser_ticket_0123456789",
      expiresAt: params.get("hostViewExpires") ?? "2999-01-01T00:00:00Z" } } : undefined
    const meta = launchAnswers || hostView ? { _meta: { ...launchAnswers, ...hostView } } : {}
    await bridge.sendToolResult(parsed("epic_open", { content: [], structuredContent: launch, ...meta }))
  }
  const target = frame.contentWindow!
  await bridge.connect(new PostMessageTransport(target, target))
  const route = params.get("page") ?? (params.has("findingScopeRace") ? findingHref(findingId)
    : params.has("findingDraft") ? "#/workspace/review"
    : params.has("archiveFlag") ? "#/workspace/review/flags/archived-flag"
    : workspaceRoute ? "#/workspace/repositories/repository/pull-requests/github/owner/repository/number%3A42" : "")
  frame.src = "./epic-app.html?app" + route
}
