import assert from "node:assert/strict"
import { mkdtempSync, readFileSync, rmSync } from "node:fs"
import { createServer } from "node:http"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { DatabaseSync } from "node:sqlite"
import { test } from "node:test"

import { parseConceptField, ValidationError, type ConceptField } from "../src/domain/model.ts"
import { createApiHandler } from "./api.ts"
import { ConflictError, ModelStore, NotFoundError } from "./store.ts"

const contextId = "CTX-PR-REVIEW"
const conceptId = "CON-FINDING"
const input = { name: "CreatedAt", dataType: "datetime", required: true, notes: "Use UTC." }

test("fields require meaningful bounded text and an explicit required flag", () => {
  assert.deepEqual(parseConceptField({ ...input, name: " CreatedAt ", dataType: " datetime " }), input)
  for (const value of [null, [], { ...input, name: " " }, { ...input, name: "a".repeat(201) }, { ...input, dataType: " " }, { ...input, dataType: "a".repeat(121) }, { ...input, required: "false" }, { ...input, required: undefined }, { ...input, notes: 1 }]) {
    assert.throws(() => parseConceptField(value), ValidationError)
  }
})

test("field edits preserve identity, enforce owner scope and reject duplicate names without data loss", (t) => {
  const store = new ModelStore(":memory:")
  t.after(() => store.close())
  assert.deepEqual(store.readModel().fields, [])
  const first = store.saveField(contextId, conceptId, input, undefined, true)
  const other = store.saveField(contextId, "CON-FLAG", input, undefined, true)
  assert.throws(() => store.saveField(contextId, conceptId, { ...input, name: " createdat " }, undefined, true), ConflictError)
  assert.throws(() => store.saveField(contextId, "CON-FLAG", input, first.id), NotFoundError)
  assert.throws(() => store.saveField("missing", conceptId, input, undefined, true), NotFoundError)
  assert.throws(() => store.removeField(contextId, "CON-FLAG", first.id), NotFoundError)
  const updated = store.saveField(contextId, conceptId, { ...input, name: "RecordedAt", required: false }, first.id)
  assert.equal(updated.id, first.id)
  assert.equal(updated.required, false)
  assert.deepEqual(store.readModel().fields.find((field) => field.id === first.id), updated)
  const duplicate = store.saveField(contextId, conceptId, { ...input, name: "Other" }, undefined, true)
  assert.throws(() => store.saveField(contextId, conceptId, { ...input, name: "recordedat" }, duplicate.id), ConflictError)
  assert.equal(store.readModel().fields.find((field) => field.id === duplicate.id)!.name, "Other")
  assert.throws(() => store.database.prepare("UPDATE concept_field SET context_id = 'missing' WHERE id = ?").run(first.id), /FOREIGN KEY/)
  store.removeField(contextId, conceptId, first.id)
  assert.throws(() => store.removeField(contextId, conceptId, first.id), NotFoundError)
  assert.ok(store.readModel().fields.some((field) => field.id === other.id))
  assert.equal(store.getConcept(contextId, conceptId).name, "Finding")
  assert.equal(store.readModel().relationships.length, 24)
})

test("version-two initialization adds empty fields and preserves definitions, links and later field edits across reopening", () => {
  const directory = mkdtempSync(join(tmpdir(), "ddd-fields-"))
  const path = join(directory, "model.sqlite")
  const previous = new DatabaseSync(path)
  const schema = readFileSync(new URL("./schema.sql", import.meta.url), "utf8")
  previous.exec(schema.slice(0, schema.indexOf("CREATE TABLE concept_field")))
  previous.exec("INSERT INTO bounded_context (id, name, purpose, review_status) VALUES ('CTX-USER', 'User boundary', 'Preserve this.', 'Approved'); INSERT INTO concept (id, context_id, name, definition, kind, review_status) VALUES ('ROOT', 'CTX-USER', 'User root', 'User definition.', 'AggregateRoot', 'Approved'), ('CHILD', 'CTX-USER', 'User child', 'Child definition.', 'Entity', 'Draft'); INSERT INTO concept_relationship VALUES ('CTX-USER', 'ROOT', 'Child', 'CHILD', 'Contains'); PRAGMA user_version = 2;")
  previous.close()
  let store = new ModelStore(path)
  try {
    assert.equal(store.database.prepare("PRAGMA user_version").get()!.user_version, 3)
    const before = store.readModel()
    assert.equal(before.concepts.length, 2)
    assert.equal(before.relationships.length, 1)
    assert.deepEqual(before.fields, [])
    const field = store.saveField("CTX-USER", "ROOT", input, undefined, true)
    store.close()
    store = new ModelStore(path)
    assert.deepEqual(store.readModel(), { ...before, fields: [field] })
    store.saveField("CTX-USER", "ROOT", { ...input, required: false }, field.id)
    store.close()
    store = new ModelStore(path)
    assert.equal(store.readModel().fields[0].required, false)
    store.removeField("CTX-USER", "ROOT", field.id)
    store.close()
    store = new ModelStore(path)
    assert.deepEqual(store.readModel().fields, [])
  } finally { store.close(); rmSync(directory, { recursive: true }) }
})

test("HTTP fields support scoped create, read, edit and removal with validation and conflict responses", async (t) => {
  const store = new ModelStore(":memory:")
  const server = createServer(createApiHandler(store))
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve))
  t.after(async () => { await new Promise<void>((resolve) => server.close(() => resolve())); store.close() })
  const base = `http://127.0.0.1:${(server.address() as { port: number }).port}`
  const path = `/api/bounded-contexts/${contextId}/concepts/${conceptId}/fields`
  const send = (url: string, method = "GET", body?: unknown) => fetch(base + url, { method, headers: { "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) })
  const response = await send(path, "POST", input)
  assert.equal(response.status, 201)
  const field = await response.json() as ConceptField
  assert.deepEqual(await (await send(path)).json(), [field])
  assert.equal((await send(path, "POST", { ...input, name: "createdat" })).status, 409)
  assert.equal((await send(path, "POST", { ...input, required: "yes" })).status, 400)
  assert.equal((await send(path, "POST", null)).status, 400)
  assert.equal((await send(path.replace(conceptId, "CON-FLAG") + `/${field.id}`, "PUT", input)).status, 404)
  assert.equal((await send(path.replace(contextId, "missing"), "POST", input)).status, 404)
  const edited = await send(`${path}/${field.id}`, "PUT", { ...input, required: false })
  assert.equal(edited.status, 200)
  assert.equal((await edited.json()).required, false)
  assert.equal((await (await send("/api/model")).json()).fields.length, 1)
  assert.equal((await send(path, "PUT", input)).status, 405)
  assert.equal((await send(`${path}/${field.id}`, "DELETE")).status, 200)
  assert.deepEqual(await (await send(path)).json(), [])
  assert.equal((await send(`${path}/${field.id}`, "PUT", input)).status, 404)
})
