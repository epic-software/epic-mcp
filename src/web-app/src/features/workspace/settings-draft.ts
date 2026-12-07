import type { DraftOptions, Scope } from "@epic/web-ui/scope"
import { editableSettingsValues } from "./settings-values.ts"
import type { SettingsPageDefinition, SettingsValues } from "./workspace-contracts.ts"

/**
 * The key of the draft of a page that belongs to this Epic installation.
 * The launch scope holds it: the page belongs to no workspace, so a workspace change keeps its draft.
 */
export const settingsDraftKey = (pageId: string) => "settings:" + pageId

/**
 * The key of the draft of a page that belongs to one workspace.
 * The workspace scope holds it, so a workspace change ends it. The key names the workspace too: the values are that workspace's.
 */
export const workspaceSettingsDraftKey = (workspaceId: string, pageId: string) => "settings.workspace:" + workspaceId + ":" + pageId

/**
 * The draft of one settings page.
 * The baseline is what Epic last returned: only a difference in an editable value is a draft, and the baseline moves when the values reload.
 * Until the first read there is no baseline and nothing to edit.
 */
export function settingsDraft(page: SettingsPageDefinition, href: string): DraftOptions<SettingsValues | undefined> {
  const editable = (values: SettingsValues) => JSON.stringify(editableSettingsValues(page, values))
  return {
    label: page.title, href, initial: undefined,
    dirty: (values, saved) => values !== undefined && saved !== undefined && editable(values) !== editable(saved),
    rebaseValue(values, saved, next) {
      if (!values || !saved || !next) return next
      const previous = editableSettingsValues(page, saved)
      const edited = editableSettingsValues(page, values)
      return { ...next, ...Object.fromEntries(Object.keys(edited)
        .filter(field => edited[field] !== previous[field]).map(field => [field, values[field]])) }
    },
  }
}

/**
 * The settings page that holds a draft, so a return to Settings opens on it.
 * A draft of the selected workspace comes first: a workspace change ends it, and a draft of the installation stays.
 */
export function draftedSettingsPage(scopes: { launch: Scope; workspace: Scope }, workspaceId?: string) {
  const drafted = (scope: Scope, keyStart: string) =>
    scope.drafts.dirty().find(draft => draft.key.startsWith(keyStart))?.key.slice(keyStart.length)
  return (workspaceId === undefined ? undefined : drafted(scopes.workspace, workspaceSettingsDraftKey(workspaceId, "")))
    ?? drafted(scopes.launch, settingsDraftKey(""))
}
