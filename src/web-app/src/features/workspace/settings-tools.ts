import type { ToolBridge } from "../../tools/tool-client.ts"
import type { WorkspaceSettingsGateway } from "./workspace-contracts.ts"
import { settingsPages, settingsValues } from "./workspace-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

/** The parser of each settings tool the app calls. Every call below takes it from here. */
export const settingsParsers = {
  settings_pages_list: settingsPages,
  settings_page_get: settingsValues,
  settings_page_save: settingsValues,
}

export function createSettingsTools(bridge: ToolBridge): WorkspaceSettingsGateway {
  const { call } = workspaceToolClient(bridge, settingsParsers)
  // Only a page of the workspace scope names a workspace, so the argument is absent for every other page.
  const owner = (workspaceId?: string) => workspaceId === undefined ? {} : { workspaceId }
  return {
    listSettingsPages: async (signal) => (await call("settings_pages_list", {}, signal)).pages,
    getSettingsPage: (pageId, workspaceId, signal) => call("settings_page_get", { pageId, ...owner(workspaceId) }, signal),
    saveSettingsPage: (pageId, values, workspaceId, signal) => call("settings_page_save", { pageId, values, ...owner(workspaceId) }, signal),
  }
}
