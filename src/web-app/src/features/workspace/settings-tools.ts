import type { ToolBridge } from "@epic/web-ui/tools"
import type { WorkspaceSettingsGateway } from "../../lib/workspace-gateway.ts"
import { settingsPages, settingsValues } from "../../lib/workspace-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

export function createSettingsTools(bridge: ToolBridge): WorkspaceSettingsGateway {
  const { call } = workspaceToolClient(bridge)
  return {
    listSettingsPages: async (signal) => (await call("settings_pages_list", {}, settingsPages, signal)).pages,
    getSettingsPage: (pageId, signal) => call("settings_page_get", { pageId }, settingsValues, signal),
    saveSettingsPage: (pageId, values, signal) => call("settings_page_save", { pageId, values }, settingsValues, signal),
  }
}
