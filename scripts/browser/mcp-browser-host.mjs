import { AppBridge, PostMessageTransport } from "@modelcontextprotocol/ext-apps/app-bridge"

const frame = document.querySelector("iframe")
const status = document.querySelector("#status")
const { bridgeToken: token, viewUrl } = document.documentElement.dataset
const dark = matchMedia("(prefers-color-scheme: dark)")
const hostInfo = { name: document.title + " browser host", version: "1.0.0" }
const bridge = new AppBridge(null, hostInfo, { serverTools: {}, serverResources: {}, openLinks: {} }, {
  hostContext: { theme: dark.matches ? "dark" : "light", displayMode: "inline", availableDisplayModes: ["inline"] },
})

const reads = new Set(JSON.parse(decodeURIComponent(document.documentElement.dataset.reads)))

async function forward(path, params, signal) {
  const response = await fetch(path, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Epic-Bridge": token },
    body: JSON.stringify(params),
    signal,
  })
  if (!response.ok) throw new Error("Epic could not complete this request.")
  return response.json()
}

bridge.oncalltool = (params, extra) => forward("/tool", params, reads.has(params.name) ? extra.mcpReq.signal : undefined)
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
await bridge.connect(new PostMessageTransport(frame.contentWindow, frame.contentWindow))
frame.src = viewUrl
