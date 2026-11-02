import assert from "node:assert/strict"
import { mkdtempSync, rmdirSync, unlinkSync } from "node:fs"
import { createServer } from "node:http"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { test } from "node:test"

import { parseBoundedContext, parseConcept, ValidationError, type BoundedContext, type Concept, type DomainModel } from "../src/domain/model.ts"
import { createApiHandler } from "./api.ts"
import { ConflictError, ModelStore, NotFoundError } from "./store.ts"

const contextInput = { name: "Payments", purpose: "Model payment handling.", scope: "", exclusions: "", notes: "", reviewStatus: "Draft" as const }
const conceptInput = { name: "Payment", definition: "A recorded payment.", kind: null, notes: "", reviewStatus: "Draft" as const }

test("seed preserves context evidence and imports the draft Finding structure with shared references", () => {
  const store = new ModelStore(":memory:")
  try {
    const model = store.readModel()
    assert.equal(model.boundedContexts.length, 1)
    const context = model.boundedContexts[0]
    assert.equal(context.id, "CTX-PR-REVIEW")
    assert.equal(context.name, "Review & resolution process")
    assert.equal(context.reviewStatus, "Draft")
    for (let question = 1; question <= 5; question++) assert.match(context.notes, new RegExp(`Q-CTX-0${question}`))
    assert.match(context.notes, /Business approval: not recorded/)
    assert.match(context.notes, /not available at their referenced paths/)
    assert.equal(model.concepts.length, 31)
    assert.ok(model.concepts.every((concept) => concept.contextId === context.id && concept.reviewStatus === "Draft"))
    assert.deepEqual(model.concepts.filter((concept) => concept.kind === "AggregateRoot").map((concept) => concept.name), ["Finding", "Flag", "Remark"])
    assert.equal(model.concepts.filter((concept) => concept.kind === "Entity").length, 2)
    assert.equal(model.concepts.filter((concept) => concept.kind === "ValueObject").length, 15)
    assert.equal(model.relationships.length, 24)
    assert.match(model.concepts.find((concept) => concept.name === "Finding")!.notes, /InitialContentRevisionId retains the accepted basis/)
    assert.match(model.concepts.find((concept) => concept.name === "Flag")!.notes, /newer recommendation explicitly describes terminal Dismissed/)
  } finally { store.close() }
})

test("edits persist across reopening without seed overwrite, duplication or approval propagation", () => {
  const directory = mkdtempSync(join(tmpdir(), "ddd-model-"))
  const path = join(directory, "model.sqlite")
  let store = new ModelStore(path)
  try {
    const original = store.getContext("CTX-PR-REVIEW")
    store.saveContext({ ...original, name: "Reviewed boundary", reviewStatus: "Approved", notes: "Preserved user notes." }, original.id)
    const finding = store.getConcept(original.id, "CON-FINDING")
    store.saveConcept(original.id, { ...finding, definition: "An edited concern." }, finding.id)
    store.close()
    store = new ModelStore(path)
    const model = store.readModel()
    assert.equal(model.boundedContexts.length, 1)
    assert.equal(model.concepts.length, 31)
    assert.equal(model.boundedContexts[0].name, "Reviewed boundary")
    assert.equal(model.boundedContexts[0].notes, "Preserved user notes.")
    assert.equal(model.boundedContexts[0].reviewStatus, "Approved")
    assert.ok(model.concepts.every((concept) => concept.reviewStatus === "Draft"))
    assert.equal(store.getConcept(original.id, finding.id).definition, "An edited concern.")
    assert.equal(store.getConcept(original.id, finding.id).kind, "AggregateRoot")
    assert.equal(model.relationships.length, 24)
  } finally { store.close(); unlinkSync(path); rmdirSync(directory) }
})

test("concepts require an existing parent and updates cannot cross context boundaries", () => {
  const store = new ModelStore(":memory:")
  try {
    const context = store.saveContext(contextInput, undefined, true)
    const concept = store.saveConcept(context.id, conceptInput, undefined, true)
    assert.throws(() => store.saveConcept("missing", conceptInput, undefined, true), NotFoundError)
    assert.throws(() => store.saveConcept("CTX-PR-REVIEW", conceptInput, concept.id), NotFoundError)
    assert.throws(() => store.database.prepare("UPDATE concept SET context_id = 'missing' WHERE id = ?").run(concept.id), /FOREIGN KEY/)
    assert.equal(store.getConcept(context.id, concept.id).contextId, context.id)
  } finally { store.close() }
})

test("concept names are unique within their context but can have different meanings across contexts", () => {
  const store = new ModelStore(":memory:")
  try {
    const context = store.saveContext(contextInput, undefined, true)
    store.saveConcept(context.id, { ...conceptInput, name: "Finding" }, undefined, true)
    assert.throws(() => store.saveConcept(context.id, { ...conceptInput, name: " finding " }, undefined, true), ConflictError)
    assert.equal(store.readModel().concepts.filter((concept) => concept.name === "Finding").length, 2)
  } finally { store.close() }
})

test("validation requires meaningful names and definitions and rejects unsupported classifications and review states", () => {
  assert.throws(() => parseBoundedContext({ ...contextInput, name: "  " }), ValidationError)
  assert.throws(() => parseBoundedContext({ ...contextInput, purpose: "" }), ValidationError)
  assert.throws(() => parseBoundedContext({ ...contextInput, reviewStatus: "Published" }), ValidationError)
  assert.throws(() => parseConcept({ ...conceptInput, definition: " " }), ValidationError)
  assert.throws(() => parseConcept({ ...conceptInput, kind: "Service" }), ValidationError)
  assert.throws(() => parseConcept({ ...conceptInput, name: 42 }), ValidationError)
  assert.throws(() => parseConcept({ ...conceptInput, name: "x".repeat(201) }), ValidationError)
  assert.throws(() => parseConcept([]), ValidationError)
  assert.equal(parseConcept(conceptInput).kind, null)
  assert.throws(() => parseConcept({ ...conceptInput, kind: "Aggregate" }), ValidationError)
  for (const kind of ["AggregateRoot", "Entity", "ValueObject"]) assert.equal(parseConcept({ ...conceptInput, kind }).kind, kind)
})

test("HTTP API supports model reads, context and concept creation and scoped editing with stable IDs", async (t) => {
  const store = new ModelStore(":memory:")
  const server = createServer(createApiHandler(store))
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve))
  t.after(async () => { await new Promise<void>((resolve) => server.close(() => resolve())); store.close() })
  const address = server.address() as { port: number }
  async function call(path: string, method = "GET", value?: unknown) {
    return fetch(`http://127.0.0.1:${address.port}${path}`, { method, headers: { "Content-Type": "application/json" }, body: value === undefined ? undefined : JSON.stringify(value) })
  }
  const initial = await (await call("/api/model")).json() as DomainModel
  assert.equal(initial.concepts.length, 31)
  const createdContextResponse = await call("/api/bounded-contexts", "POST", contextInput)
  assert.equal(createdContextResponse.status, 201)
  const context = await createdContextResponse.json() as BoundedContext
  assert.ok(context.id.startsWith("CTX-"))
  const createdConceptResponse = await call(`/api/bounded-contexts/${context.id}/concepts`, "POST", conceptInput)
  assert.equal(createdConceptResponse.status, 201)
  const concept = await createdConceptResponse.json() as Concept
  const updatedResponse = await call(`/api/bounded-contexts/${context.id}/concepts/${concept.id}`, "PUT", { ...conceptInput, name: "Settled payment", kind: "ValueObject", reviewStatus: "Approved", contextId: "CTX-PR-REVIEW" })
  assert.equal(updatedResponse.status, 200)
  const updated = await updatedResponse.json() as Concept
  assert.equal(updated.id, concept.id)
  assert.equal(updated.contextId, context.id)
  assert.equal(updated.kind, "ValueObject")
  assert.equal(updated.reviewStatus, "Approved")
  const detail = await (await call(`/api/bounded-contexts/${context.id}`)).json() as BoundedContext & { concepts: Concept[] }
  assert.equal(detail.concepts.length, 1)
  assert.equal(detail.concepts[0].name, "Settled payment")
  const editedContext = await call(`/api/bounded-contexts/${context.id}`, "PUT", { ...contextInput, name: "Collections" })
  assert.equal(editedContext.status, 200)
  assert.equal((await editedContext.json()).id, context.id)
  assert.equal((await (await call("/api/bounded-contexts")).json()).length, 2)
  assert.equal((await (await call(`/api/bounded-contexts/${context.id}/concepts`)).json()).length, 1)
  assert.equal((await call(`/api/bounded-contexts/CTX-PR-REVIEW/concepts/${concept.id}`, "PUT", conceptInput)).status, 404)
  assert.equal((await call(`/api/bounded-contexts/${context.id}/concepts`, "POST", { ...conceptInput, name: updated.name.toLowerCase() })).status, 409)
  assert.equal((await call("/api/bounded-contexts/missing/concepts")).status, 404)
  assert.equal((await call("/api/bounded-contexts", "POST", { ...contextInput, name: "" })).status, 400)
  assert.equal((await call("/api/unknown")).status, 404)
  assert.equal((await call(`/api/bounded-contexts/${context.id}`, "DELETE")).status, 405)
  const malformed = await fetch(`http://127.0.0.1:${address.port}/api/bounded-contexts`, { method: "POST", headers: { "Content-Type": "application/json" }, body: "{" })
  assert.equal(malformed.status, 400)
})

