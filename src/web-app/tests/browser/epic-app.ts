import { AppBridge, PostMessageTransport } from "@modelcontextprotocol/ext-apps/app-bridge"

const params = new URLSearchParams(location.search)
if (params.has("view")) {
  await import("../../src/main")
} else {
  const frame = document.createElement("iframe")
  frame.title = "Epic"
  frame.style.cssText = "width: 100%; height: 95vh; border: 0"
  document.body.append(frame)

  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {} }, { hostContext: { theme: "light" } })
  const profile = params.get("profile")
  const staleReadonly = profile === "stale-readonly"
  const guideCatalog = profile === "narrow" || staleReadonly
  const alpha = { id: "workspace-1", name: "Alpha", code: "ALP", repositories: [] }
  const zulu = { id: "workspace-2", name: "Zulu", code: "ZUL", repositories: [] }
  const scoped = profile === "linked-index" || profile === "scoped-index" || profile === "scoped-workspace" || profile === "draft-scope"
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
  bridge.oncalltool = async ({ name, arguments: args }) => {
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
      return { content: [], structuredContent: profile === "draft-scope" ? openZulu : workspaceEntry }
    }
    throw new Error("Unexpected tool or arguments: " + name)
  }
  bridge.oninitialized = async () => {
    const structuredContent = profile === "none" ? { enabledModules: [], module: null }
      : profile === "recovery" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceError: "Workspace capability denied." }
      : profile === "scoped-workspace" ? { enabledModules: ["workspace", "index"], module: "workspace", workspaceEntry: openZulu }
      : {
        enabledModules: scoped || profile === "multiple" || profile === "drafts" || guideCatalog ? ["workspace", "index"] : ["index"],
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
