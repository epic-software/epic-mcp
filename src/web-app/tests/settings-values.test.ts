import assert from "node:assert/strict"
import test from "node:test"
import { editableSettingsValues, settingsValidationError } from "../src/lib/settings-values.ts"
import type { SettingsPageDefinition } from "../src/lib/workspace-gateway.ts"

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
