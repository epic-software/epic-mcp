import assert from "node:assert/strict"
import test from "node:test"
import { editableSettingsValues, settingsValidationError, settingsValueLength } from "../src/features/workspace/settings-values.ts"
import type { SettingsPageDefinition } from "../src/features/workspace/workspace-contracts.ts"

const page: SettingsPageDefinition = { id: "connector.example", title: "Example", scope: "installation", fields: [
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
  const toggles: SettingsPageDefinition = { id: "workspace.context", title: "Workspace linking", scope: "installation", fields: [
    { id: "askBeforeLinking", label: "Ask before linking", editor: "toggle", readOnly: false, maximumLength: null },
    { id: "locked", label: "Locked", editor: "toggle", readOnly: true, maximumLength: null },
  ] }
  assert.deepEqual(editableSettingsValues(toggles, { askBeforeLinking: true, locked: true }), { askBeforeLinking: true })
  assert.deepEqual(editableSettingsValues(toggles, { askBeforeLinking: false }), { askBeforeLinking: false })
  assert.deepEqual(editableSettingsValues(toggles, {}), { askBeforeLinking: false })
})

const folderPage: SettingsPageDefinition = { id: "workspace.folder", title: "Workspace folder", scope: "workspace", fields: [
  { id: "folder", label: "Folder", editor: "folder", readOnly: false, maximumLength: 12 },
  { id: "state", label: "Folder state", editor: "status", readOnly: true, maximumLength: null },
] }
const [folderField] = folderPage.fields

test("a folder is saved without the spaces around it, and its read-only state is not sent", () => {
  assert.deepEqual(editableSettingsValues(folderPage, { folder: "  C:\\Epic\\second ", state: "Ready" }), { folder: "C:\\Epic\\second" })
})
test("a blank folder is saved as no folder, which clears it", () => {
  assert.deepEqual(editableSettingsValues(folderPage, { folder: "   ", state: "Ready" }), { folder: null })
  assert.deepEqual(editableSettingsValues(folderPage, { folder: null, state: "Not set" }), { folder: null })
})
test("a folder counts against its limit as it is saved", () => {
  assert.equal(settingsValueLength(folderField, " C:\\Epic\\dev  "), 11)
  assert.equal(settingsValueLength(folderField, null), 0)
  assert.equal(settingsValidationError(folderPage, { folder: "  C:\\Epic\\work  " }), undefined)
  assert.equal(settingsValidationError(folderPage, { folder: "C:\\Epic\\works" }), "Folder cannot exceed 12 characters.")
})
test("other text counts against its limit as it is typed", () => {
  assert.equal(settingsValueLength(page.fields[1], " 123 "), 5)
  assert.equal(settingsValidationError(page, { style: " 1234 " }), "Style cannot exceed 5 characters.")
})
