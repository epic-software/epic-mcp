import type mermaid from "mermaid"

export type DiagramRenderer = Pick<typeof mermaid, "initialize" | "render">

type ResourceReader = {
  readServerResource(request: { uri: string }): Promise<{
    contents: { uri: string; mimeType?: string; text?: string }[]
  }>
}

export function createDiagramRendererLoader(app: ResourceReader, uri: string) {
  let pending: Promise<DiagramRenderer> | undefined

  async function load() {
    const result = await app.readServerResource({ uri })
    const resource = result.contents.find((item) => item.uri === uri && item.mimeType === "text/javascript")
    if (typeof resource?.text !== "string") throw new Error("Epic returned no diagram renderer.")

    // Load the pinned Epic resource through the app bridge and the host's existing CSP.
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
