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
  const workspaceEntry = {
    mode: "setup", firstWorkspace: true, draftId: "fixture-draft", workspaces: [], reviewsAvailable: false,
  }
  const workspaceContext = { authority: "test", threadId: "thread-1" }
  bridge.oncalltool = async ({ name, arguments: args }) => {
    if (name === "index_catalog") {
      return { content: [], structuredContent: {
        workspaces: [{ id: "workspace-1", name: "Research", code: "RSH" }],
        indexes: [], folders: [], documents: [],
      } }
    }
    if (name === "workspace_open" && (args?.context as typeof workspaceContext)?.threadId === workspaceContext.threadId) {
      return { content: [], structuredContent: workspaceEntry }
    }
    throw new Error("Unexpected tool or arguments: " + name)
  }
  bridge.oninitialized = async () => {
    const profile = params.get("profile")
    const structuredContent = profile === "none" ? { enabledModules: [], module: null }
      : { enabledModules: profile === "multiple" ? ["workspace", "index"] : ["index"], module: "index", workspaceContext }
    await bridge.sendToolInput({ arguments: {} })
    await bridge.sendToolResult({ content: [], structuredContent })
  }
  const target = frame.contentWindow!
  await bridge.connect(new PostMessageTransport(target, target))
  frame.src = "./epic-app.html?view"
}
