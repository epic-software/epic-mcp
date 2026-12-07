import type { DraftOptions, Scope } from "@epic/web-ui/scope"
import { editableSettingsValues } from "./settings-values.ts"
import type { SettingsPageDefinition, SettingsValues } from "./workspace-contracts.ts"

const prefix = "settings:"

export const settingsDraftKey = (pageId: string) => prefix + pageId

/**
 * The draft of one settings page. Settings belong to no workspace, so the launch scope holds it and a workspace change keeps it.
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

/** The settings page that holds a draft, so a return to Settings opens on it. */
export function draftedSettingsPage(scope: Scope) {
  return scope.drafts.dirty().find(draft => draft.key.startsWith(prefix))?.key.slice(prefix.length)
}
