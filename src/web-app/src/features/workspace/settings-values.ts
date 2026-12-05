import type { SettingsPageDefinition, SettingsValues } from "../../lib/workspace-gateway.ts"

export function editableSettingsValues(page: SettingsPageDefinition, values: SettingsValues): SettingsValues {
  return Object.fromEntries(page.fields.filter(field => !field.readOnly).map(field => {
    if (field.editor === "toggle") return [field.id, values[field.id] === true]
    const value = typeof values[field.id] === "string" ? values[field.id] as string : ""
    return [field.id, field.editor === "url" ? value.trim() || null : value]
  }))
}

export function settingsValidationError(page: SettingsPageDefinition, values: SettingsValues): string | undefined {
  for (const field of page.fields) {
    const value = values[field.id]
    if (!field.readOnly && field.maximumLength != null && typeof value === "string" && value.length > field.maximumLength)
      return field.label + " cannot exceed " + field.maximumLength + " characters."
  }
  return undefined
}
