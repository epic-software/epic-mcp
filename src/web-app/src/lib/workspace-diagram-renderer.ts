import { createContext } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import type mermaid from "mermaid"

type DiagramRenderer = Pick<typeof mermaid, "initialize" | "render">

export const WorkspaceDiagramRenderer = createContext<(() => Promise<DiagramRenderer>) | null>(null)

export function createDiagramRendererLoader(app: Pick<App, "readServerResource">) {
  let pending: Promise<DiagramRenderer> | undefined

  async function load() {
    const uri = "epic://workspace/mermaid.js"
    const result = await app.readServerResource({ uri })
    const resource = result.contents.find((item) => item.uri === uri && item.mimeType === "text/javascript")
    if (!resource || !("text" in resource)) throw new Error("Epic returned no diagram renderer.")

    // The pinned script comes from Epic over the same bridge as the model.
    // Inline insertion avoids a network origin or an eval CSP exception.
    const script = document.createElement("script")
    const nonce = document.querySelector<HTMLScriptElement>("script[nonce]")?.nonce
    if (nonce) script.nonce = nonce
    script.textContent = resource.text
    const target = globalThis as typeof globalThis & { mermaid?: DiagramRenderer }
    document.head.append(script)
    script.remove()
    const renderer = target.mermaid
    delete target.mermaid
    if (!renderer?.render || !renderer.initialize) throw new Error("The host could not load the diagram renderer.")
    return renderer
  }

  return () => pending ??= load().catch((error: unknown) => {
    pending = undefined
    throw error
  })
}