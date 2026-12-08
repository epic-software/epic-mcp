import type { SettingsFieldDefinition, SettingsPageDefinition, SettingsValues } from "./workspace-contracts.ts"

/** A URL and a folder are saved without the spaces around them, and an empty one is saved as no value. */
const trimmed = (field: SettingsFieldDefinition) => field.editor === "url" || field.editor === "folder"

export function editableSettingsValues(page: SettingsPageDefinition, values: SettingsValues): SettingsValues {
  return Object.fromEntries(page.fields.filter(field => !field.readOnly).map(field => {
    if (field.editor === "toggle") return [field.id, values[field.id] === true]
    const value = typeof values[field.id] === "string" ? values[field.id] as string : ""
    return [field.id, trimmed(field) ? value.trim() || null : value]
  }))
}

/** The number of characters a field counts against its maximum. A folder counts as it is saved, so spaces around it do not count. */
export function settingsValueLength(field: SettingsFieldDefinition, value: unknown): number {
  if (typeof value !== "string") return 0
  return field.editor === "folder" ? value.trim().length : value.length
}

export function settingsValidationError(page: SettingsPageDefinition, values: SettingsValues): string | undefined {
  for (const field of page.fields) {
    if (!field.readOnly && field.editor !== "folder" && field.maximumLength != null && settingsValueLength(field, values[field.id]) > field.maximumLength)
      return field.label + " cannot exceed " + field.maximumLength + " characters."
  }
  return undefined
}
