import { createContext } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import { createDiagramRendererLoader as loadRenderer, type DiagramRenderer } from "@epic/web-ui/diagram-renderer"

export const WorkspaceDiagramRenderer = createContext<(() => Promise<DiagramRenderer>) | null>(null)

export function createDiagramRendererLoader(app: Pick<App, "readServerResource">) {
  return loadRenderer(app, "epic://workspace/mermaid.js")
}
