import assert from "node:assert/strict"
import test from "node:test"
import { editableSettingsValues, settingsValidationError } from "../src/features/workspace/settings-values.ts"
import type { SettingsPageDefinition } from "../src/features/workspace/workspace-contracts.ts"

const page: SettingsPageDefinition = { id: "connector.example", title: "Example", fields: [
  { id: "url", label: "Service URL", editor: "url", readOnly: false, maximumLength: null },
  { id: "style", label: "Style", editor: "multiline", readOnly: false, maximumLength: 5 },
  { id: "configured", label: "Token", editor: "status", readOnly: true, maximumLength: null },
 ] }

test("settings edits include only declared writable fields and preserve authored multiline text", () => {
  assert.deepEqual(editableSettingsValues(page, { url: " https://example.test/team ", style: "a\r\nb", configured: true, secret: "excluded" }), { url: "https://example.test/team", style: "a\r\nb" })
})
test("blank URL settings normalize to null without inventing other values", () => {
  assert.deepEqual(editableSettingsValues(page, { url: "  ", style: "" }), { url: null, style: "" })
})
test("settings validation follows the contributed field limit", () => {
  assert.equal(settingsValidationError(page, { style: "12345" }), undefined)
  assert.equal(settingsValidationError(page, { style: "123456" }), "Style cannot exceed 5 characters.")
})

test("settings toggles retain booleans and default to disabled without exposing read-only fields", () => {
  const toggles: SettingsPageDefinition = { id: "workspace.context", title: "Workspace linking", fields: [
    { id: "askBeforeLinking", label: "Ask before linking", editor: "toggle", readOnly: false, maximumLength: null },
    { id: "locked", label: "Locked", editor: "toggle", readOnly: true, maximumLength: null },
  ] }
  assert.deepEqual(editableSettingsValues(toggles, { askBeforeLinking: true, locked: true }), { askBeforeLinking: true })
  assert.deepEqual(editableSettingsValues(toggles, { askBeforeLinking: false }), { askBeforeLinking: false })
  assert.deepEqual(editableSettingsValues(toggles, {}), { askBeforeLinking: false })
})
