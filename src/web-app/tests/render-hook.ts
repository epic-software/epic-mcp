import { act, createElement } from "react"
import { createRoot } from "react-dom/client"

// React DOM can render a component that returns null without a document. The container and window
// stubs hold only what createRoot and its commit read; React never inserts a node into them.
Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true })
if (typeof window === "undefined") Object.assign(globalThis, { window: { HTMLIFrameElement: class {} } })

type Rendered = { value?: unknown }

function Probe({ hook, rendered }: { hook: () => unknown; rendered: Rendered }) {
  rendered.value = hook()
  return null
}

/** Renders `hook` in a real React root and exposes the value of its latest render. Drive it inside `act`. */
export async function renderHook<T>(hook: () => T) {
  const rendered: Rendered = {}
  const container = {
    nodeType: 1, tagName: "DIV", namespaceURI: "http://www.w3.org/1999/xhtml", ownerDocument: null,
    addEventListener() {}, removeEventListener() {},
  }
  const root = createRoot(container as unknown as Element)
  await act(async () => root.render(createElement(Probe, { hook, rendered })))
  return {
    get current() {
      if (!("value" in rendered)) throw new Error("The hook has not rendered.")
      return rendered.value as T
    },
  }
}
