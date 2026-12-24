import type { DesignerGateway, DesignerWorkItems } from "@epic/web-features/designer/gateway"
import { confirmedFlow, confirmedOrder, confirmedScenario, designerParsers as parsers } from "@epic/web-features/designer/payloads"
import type { Parser } from "@epic/web-ui/payload"
import { createToolClient, type ToolBridge } from "../../tools/tool-client.ts"

/** The tool that serves each operation, with the shared parser of its answer. */
export const designerParsers = {
  designer_workspace_list: parsers.workspaces,
  designer_domain_list: parsers.domains,
  designer_scenario_list: parsers.scenarios,
  designer_scenario_reorder: parsers.reorderScenarios,
  designer_scenario_save: parsers.saveScenario,
  designer_flow_read: parsers.flow,
  designer_flow_save: parsers.saveFlow,
  designer_scenario_trace: parsers.trace,
  designer_implementation_update_read: parsers.implementation,
  designer_work_item_provider_list: parsers.workItemProviders,
  designer_scenario_work_item_list: parsers.workItems,
  designer_scenario_work_item_link: parsers.linkWorkItem,
  designer_scenario_work_item_unlink: parsers.unlinkWorkItem,
}

/** What each Designer tool the app calls returns. */
export type DesignerResults = { [Tool in keyof typeof designerParsers]: ReturnType<typeof designerParsers[Tool]> }

export function callDesigner<K extends keyof DesignerResults>(bridge: ToolBridge, name: K, args: Record<string, unknown>,
  signal?: AbortSignal): Promise<DesignerResults[K]> {
  return createToolClient(bridge).call(name, args, designerParsers[name] as Parser<DesignerResults[K]>, { signal })
}

/**
 * Designer over the tools of the Epic server. The tool client gives every failure its kind and its write outcome.
 * No Designer tool takes an operation ID, so the adapter leaves it out and does not claim `idempotentWrites`.
 */
export function mcpDesignerGateway(bridge: ToolBridge): DesignerGateway & Required<Pick<DesignerGateway, "workspaces">> & { workItems: Required<DesignerWorkItems> } {
  function call<K extends keyof DesignerResults>(name: K, args: object, signal?: AbortSignal) {
    return callDesigner(bridge, name, args as Record<string, unknown>, signal)
  }

  return {
    workspaces: ({ signal } = {}) => call("designer_workspace_list", {}, signal),
    domains: (request, { signal } = {}) => call("designer_domain_list", request, signal),
    scenarios: (request, { signal } = {}) => call("designer_scenario_list", request, signal),
    flow: async (request, { signal } = {}) => confirmedFlow(await call("designer_flow_read", request, signal), request.flowId),
    trace: (request, { signal } = {}) => call("designer_scenario_trace", request, signal),
    implementation: (request, { signal } = {}) => call("designer_implementation_update_read", request, signal),
    workItems: {
      providers: (request, { signal } = {}) => call("designer_work_item_provider_list", request, signal),
      list: (request, { signal } = {}) => call("designer_scenario_work_item_list", request, signal),
      link: ({ operationId: _, ...request }, { signal } = {}) => call("designer_scenario_work_item_link", request, signal),
      unlink: ({ operationId: _, ...request }, { signal } = {}) => call("designer_scenario_work_item_unlink", request, signal),
    },
    async saveScenario({ operationId: _, expectedVersion, ...scenario }, { signal } = {}) {
      // The tool creates a scenario when no version is sent.
      const request = { ...scenario, expectedVersion: expectedVersion ?? undefined }
      return confirmedScenario(await call("designer_scenario_save", { request }, signal), request.id)
    },
    reorderScenarios: async ({ operationId: _, ...request }, { signal } = {}) =>
      confirmedOrder(await call("designer_scenario_reorder", { request }, signal), request.order),
    saveFlow: async ({ operationId: _, ...request }, { signal } = {}) =>
      confirmedFlow(await call("designer_flow_save", { request }, signal), request.id),
  }
}
