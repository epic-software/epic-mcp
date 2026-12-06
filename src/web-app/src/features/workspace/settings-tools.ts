import type { ToolBridge } from "@epic/web-ui/tools"
import type { WorkspaceSettingsGateway } from "../../lib/workspace-gateway.ts"
import { settingsPages, settingsValues } from "../../lib/workspace-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

/** The parser of each settings tool the app calls. Every call below takes it from here. */
export const settingsParsers = {
  settings_pages_list: settingsPages,
  settings_page_get: settingsValues,
  settings_page_save: settingsValues,
}

export function createSettingsTools(bridge: ToolBridge): WorkspaceSettingsGateway {
  const { call } = workspaceToolClient(bridge, settingsParsers)
  return {
    listSettingsPages: async (signal) => (await call("settings_pages_list", {}, signal)).pages,
    getSettingsPage: (pageId, signal) => call("settings_page_get", { pageId }, signal),
    saveSettingsPage: (pageId, values, signal) => call("settings_page_save", { pageId, values }, signal),
  }
}
