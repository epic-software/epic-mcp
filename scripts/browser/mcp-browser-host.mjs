import { parseJSONRPCMessage } from "@modelcontextprotocol/client"
import { AppBridge } from "@modelcontextprotocol/ext-apps/app-bridge"

function appViewTransport(view, origin) {
  const transport = {
    async start() { window.addEventListener("message", receive) },
    async send(message) { view.postMessage(message, origin) },
    async close() {
      window.removeEventListener("message", receive)
      transport.onclose?.()
    },
  }

  function receive(event) {
    if (event.source !== view || event.origin !== origin || event.data?.jsonrpc !== "2.0") return
    let message
    try {
      message = parseJSONRPCMessage(event.data)
    } catch (error) {
      transport.onerror?.(error)
      return
    }
    transport.onmessage?.(message)
  }

  return transport
}

const frame = document.querySelector("iframe")
const status = document.querySelector("#status")
const { bridgeToken, viewUrl } = document.documentElement.dataset
// The installed launcher puts its session key in the fragment so it never reaches HTTP logs.
const addressKey = () => new URLSearchParams(location.hash.slice(1)).get("key")
function installedKey() {
  // Navigation replaces the fragment. Keep the key in this tab on the shell origin only.
  const key = addressKey()
  if (key) sessionStorage.setItem("epic.dashboard.key", key)
  return key ?? sessionStorage.getItem("epic.dashboard.key")
}
const token = bridgeToken ?? installedKey()
const dark = matchMedia("(prefers-color-scheme: dark)")
const hostInfo = { name: document.title + " browser host", version: "1.0.0" }
const bridge = new AppBridge(null, hostInfo, { serverTools: {}, serverResources: {}, openLinks: {} }, {
  hostContext: { theme: dark.matches ? "dark" : "light", displayMode: "inline", availableDisplayModes: ["inline"] },
})

async function forward(path, params) {
  const response = await fetch(path, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Epic-Bridge": token },
    body: JSON.stringify(params),
  })
  if (!response.ok) throw new Error("Epic could not complete this request.")
  return response.json()
}

bridge.oncalltool = (params) => forward("/tool", params)
bridge.onreadresource = (params) => forward("/resource", params)
bridge.onopenlink = async ({ url }) => {
  const target = new URL(url)
  if (target.protocol !== "https:" || target.username || target.password) return { isError: true }
  const tab = window.open("about:blank", "_blank")
  if (!tab) return { isError: true }
  tab.opener = null
  tab.location.replace(target.href)
  return {}
}
// The app reports its open page (pageChangedNotification in src/web-app/src/shell/launch.ts). This page keeps it
// in its own address, whose fragment never reaches the server, so a reload loads the frame on that page.
const appPage = page => typeof page === "string" && page.length <= 2048 && /^#\/\S*$/.test(page)
let openPage
bridge.fallbackNotificationHandler = async ({ method, params }) => {
  if (method !== "epic/notifications/page-changed" || !appPage(params?.page)) return
  openPage = params.page
  history.replaceState(null, "", openPage)
}
const timeout = setTimeout(() => { status.textContent = "The app could not connect. Reload to try again." }, 15000)
bridge.oninitialized = async () => {
  clearTimeout(timeout)
  try {
    await bridge.sendToolInput({ arguments: {} })
    await bridge.sendToolResult(await forward("/launch", {}))
    status.hidden = true
  } catch {
    status.textContent = "The app could not start. Reload to try again."
  }
}
dark.addEventListener("change", () => bridge.sendHostContextChange({ theme: dark.matches ? "dark" : "light" }))
// Pasting the printed link into a failed launch changes only the fragment in this tab.
if (!bridgeToken) {
  addEventListener("hashchange", () => {
    if (!status.hidden && addressKey()) location.reload()
  })
}
if (token) {
  const viewOrigin = new URL(viewUrl, location.href).origin
  await bridge.connect(appViewTransport(frame.contentWindow, viewOrigin))
  frame.src = viewUrl + (appPage(location.hash) ? location.hash : "")
  // The app opens a page typed into the address, because it asks before that discards a draft. The address keeps the
  // open page until the app reports another one. Before its first report the app holds no draft, so the frame moves at once.
  addEventListener("hashchange", ({ newURL }) => {
    const page = new URL(newURL).hash
    if (openPage) history.replaceState(null, "", openPage)
    if (!appPage(page)) return
    if (openPage) void bridge.notification({ method: "epic/notifications/open-page", params: { page } })
    else frame.src = viewUrl + page
  })
} else {
  clearTimeout(timeout)
  status.textContent = "Open the dashboard link printed by Epic."
}
