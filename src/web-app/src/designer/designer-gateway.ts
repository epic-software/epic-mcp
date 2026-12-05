import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type SetStateAction } from "react"
import { parseToolResult } from "@epic/web-ui/payload"
import type { App } from "@modelcontextprotocol/ext-apps"
import { openProviderLink } from "../lib/mcp-link.ts"
import type { ScenarioNarrative, ScenarioScope } from "./scenario-model.ts"
import { designerParsers, type DesignerResults, type ProcessStep } from "./designer-payloads.ts"

type DesignerTool = keyof DesignerResults

type ScenarioTarget = ScenarioScope & { scenarioId: string }
export type DesignerRequests = {
  designer_workspace_list: Record<string, never>
  designer_domain_list: { workspaceId: string }
  designer_scenario_list: ScenarioScope
  designer_scenario_reorder: { request: ScenarioScope & { section: string; order: { id: string; expectedVersion: number }[] } }
  designer_scenario_save: { request: ScenarioScope & { id: string; title: string; narrative: ScenarioNarrative; expectedVersion?: number; newProcessFlowId?: string } }
  designer_flow_read: ScenarioScope & { flowId: string }
  designer_flow_save: { request: ScenarioScope & { id: string; name: string; parentFlowId: string | null; position: number | null; expectedVersion: number; steps: ProcessStep[] } }
  designer_scenario_trace: ScenarioTarget
  designer_implementation_update_read: { workspaceId: string; updateId: string }
  designer_work_item_provider_list: { workspaceId: string }
  designer_scenario_work_item_list: ScenarioTarget
  designer_scenario_work_item_link: ScenarioTarget & { providerConnectionId: string; locator: string }
  designer_scenario_work_item_unlink: ScenarioTarget & { referenceId: string }
}


// The parser of the tool is the only way server data gets its type. A result of another shape is an ordinary
// error, not a DesignerToolError: the tool did not reject the request.
export async function callDesigner<K extends DesignerTool>(app: Pick<App, "callServerTool">, name: K, args: DesignerRequests[NoInfer<K>],
  signal?: AbortSignal): Promise<DesignerResults[K]> {
  const response = await app.callServerTool({ name, arguments: args }, { signal })
  if (response.isError) {
    throw new DesignerToolError(response.content.find(block => block.type === "text")?.text ?? "Designer could not complete the request.")
  }
  if (!response.structuredContent) throw new Error("Designer could not complete the request.")
  return parseToolResult(name, designerParsers[name], response.structuredContent)
}

const operations = {
  workspaces: "designer_workspace_list",
  domains: "designer_domain_list",
  scenarios: "designer_scenario_list",
  reorderScenarios: "designer_scenario_reorder",
  saveScenario: "designer_scenario_save",
  flow: "designer_flow_read",
  saveFlow: "designer_flow_save",
  scenarioTrace: "designer_scenario_trace",
  implementation: "designer_implementation_update_read",
  workItemProviders: "designer_work_item_provider_list",
  scenarioWorkItems: "designer_scenario_work_item_list",
  linkScenarioWorkItem: "designer_scenario_work_item_link",
  unlinkScenarioWorkItem: "designer_scenario_work_item_unlink",
} as const satisfies Record<string, DesignerTool>

type DesignerOperation = keyof typeof operations
type Request<K extends DesignerOperation> = DesignerRequests[(typeof operations)[K]]
type Result<K extends DesignerOperation> = DesignerResults[(typeof operations)[K]]

export function createDesignerGateway(app: Pick<App, "callServerTool" | "openLink">) {
  return {
    call: <K extends DesignerOperation>(operation: K, args: Request<NoInfer<K>>, signal?: AbortSignal): Promise<Result<K>> =>
      callDesigner(app, operations[operation], args, signal),
    openLink: (url: string) => openProviderLink(app, url),
  }
}

export type DesignerGateway = ReturnType<typeof createDesignerGateway>

class DesignerToolError extends Error {}

type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

export function useDesignerData<K extends DesignerOperation>(gateway: DesignerGateway, name: K, args: Request<NoInfer<K>> | undefined,
  { enabled = true, retainOnUnavailable = false } = {}) {
  const request = JSON.stringify(args)
  const scope = useMemo(() => ({ gateway, name, request }), [gateway, name, request])
  const [snapshot, setSnapshot] = useState<{ scope: typeof scope; result?: Load<Result<K>>; refreshError?: string }>()
  const refresh = useContext(DesignerRefreshContext)
  const currentRead = useRef<{ scope: typeof scope; controller: AbortController }>(null)

  // biome-ignore lint/correctness/useExhaustiveDependencies(refresh): An explicit Designer refresh reloads the current scope.
  useEffect(() => {
    if (!enabled || scope.request === undefined) return
    const controller = new AbortController()
    currentRead.current = { scope, controller }
    void scope.gateway.call(scope.name, JSON.parse(scope.request) as Request<K>, controller.signal).then(data => {
      if (!controller.signal.aborted) setSnapshot({ scope, result: { data } })
    }).catch((failure: unknown) => {
      if (controller.signal.aborted) return
      const error = failure instanceof Error ? failure.message : "Designer could not load data."
      // A transport or storage outage can leave the scope intact. A tool rejection can revoke it.
      const unavailable = !(failure instanceof DesignerToolError) || error.startsWith("MOD101:")
      setSnapshot(current => {
        const previous = current?.scope === scope ? current.result : undefined
        if (retainOnUnavailable && unavailable && previous?.data !== undefined) {
          return { scope, result: previous, refreshError: error }
        }
        return { scope, result: { error } }
      })
    })
    return () => {
      controller.abort()
      if (currentRead.current?.controller === controller) currentRead.current = null
    }
  }, [scope, enabled, retainOnUnavailable, refresh])

  const updateResult = useCallback((value: SetStateAction<Load<Result<K>> | undefined>) => {
    const read = currentRead.current
    if (read?.scope !== scope) return
    read.controller.abort()
    setSnapshot(current => ({ scope, result: typeof value === "function" ? value(current?.scope === scope ? current.result : undefined) : value }))
  }, [scope])

  const visible = enabled && snapshot?.scope === scope ? snapshot : undefined
  return [visible?.result, updateResult, visible?.refreshError] as const
}
