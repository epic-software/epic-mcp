import assert from "node:assert/strict"
import { mkdtempSync, readFileSync, rmdirSync, unlinkSync } from "node:fs"
import { createServer } from "node:http"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { DatabaseSync } from "node:sqlite"
import { test, type TestContext } from "node:test"

import { describeConceptStructure } from "../src/domain/concept-structure.ts"
import { parseRelationship, ValidationError, type BoundedContext, type Concept, type ConceptInput, type DomainModel } from "../src/domain/model.ts"
import { createApiHandler } from "./api.ts"
import { ConflictError, ModelStore, NotFoundError } from "./store.ts"

const contextId = "CTX-PR-REVIEW"
const findingId = "CON-FINDING"
function memory(t: TestContext) { const store = new ModelStore(":memory:"); t.after(() => store.close()); return store }
function create(store: ModelStore, name: string, kind: ConceptInput["kind"]) {
  return store.saveConcept(contextId, { name, definition: `${name} definition.`, kind, reviewStatus: "Draft", notes: "" }, undefined, true)
}

test("Finding structure separates owned identity, origin and Notes from shared revision evidence and other roots", (t) => {
  const store = memory(t)
  const model = store.readModel()
  const items = describeConceptStructure(findingId, model.concepts, model.relationships)
  assert.deepEqual(items.slice(0, 2).map((item) => item.membership), ["Owned", "Owned"])
  assert.deepEqual(items.filter((item) => item.membership === "Owned").map((item) => item.concept.name), ["FindingId", "FindingOrigin", "Note"])
  assert.deepEqual(items.filter((item) => item.concept.kind === "Entity").map((item) => item.concept.name), ["Note", "ConcernContentRevision", "VerificationObservation"])
  assert.equal(items.filter((item) => item.concept.kind === "ValueObject").length, 15)
  assert.equal(items.find((item) => item.concept.name === "Reporter")!.membership, "Referenced")
  assert.equal(items.find((item) => item.concept.name === "ConcernContentRevision")!.paths.length, 2)
  assert.ok(items.find((item) => item.concept.name === "LineRange")!.paths.some((path) => path.includes("SourcePin")))
  assert.deepEqual(items.filter((item) => item.concept.kind === "AggregateRoot").map((item) => item.concept.name), ["Flag"])
  assert.ok(model.relationships.filter((edge) => edge.targetId === "CON-CONTENT-REVISION").every((edge) => edge.kind === "References"))
  assert.match(store.getConcept(contextId, "CON-REPORTER").notes, /not inferred from RaisedBy/)
  assert.match(store.getConcept(contextId, "CON-SOURCE-PIN").notes, /without a fabricated file path/)
  assert.match(store.getConcept(contextId, "CON-REPRODUCTION-REPORT").notes, /null run inventory means provenance is unavailable/)
  assert.match(store.getConcept(contextId, "CON-CONTENT-REVISION").notes, /null-versus-empty distinctions/)
})

test("shared value definitions can have several containers while entity definitions have one owner", (t) => {
  const store = memory(t)
  const entity = create(store, "Owned evidence", "Entity")
  const other = create(store, "Other root", "AggregateRoot")
  store.saveRelationship(contextId, findingId, { role: "Evidence", targetId: entity.id, kind: "Contains" })
  assert.throws(() => store.saveRelationship(contextId, other.id, { role: "Evidence", targetId: entity.id, kind: "Contains" }), ValidationError)
  store.saveRelationship(contextId, other.id, { role: "EvidenceReference", targetId: entity.id, kind: "References" })
  store.saveRelationship(contextId, findingId, { role: "IdentityFormat", targetId: "CON-LINE-RANGE", kind: "Contains" })
  assert.equal(store.readModel().relationships.filter((edge) => edge.targetId === "CON-LINE-RANGE" && edge.kind === "Contains").length, 2)
  assert.throws(() => store.saveRelationship(contextId, findingId, { role: "OtherRoot", targetId: other.id, kind: "Contains" }), ValidationError)
  assert.throws(() => store.saveRelationship(contextId, "CON-REPORTER", { role: "Entity", targetId: entity.id, kind: "Contains" }), ValidationError)
})

test("containment rejects cycles and reference traversal stops at aggregate roots and reference cycles", (t) => {
  const store = memory(t)
  const a = create(store, "A value", "ValueObject")
  const b = create(store, "B value", "ValueObject")
  store.saveRelationship(contextId, a.id, { role: "B", targetId: b.id, kind: "Contains" })
  assert.throws(() => store.saveRelationship(contextId, b.id, { role: "A", targetId: a.id, kind: "Contains" }), ValidationError)
  assert.throws(() => store.saveRelationship(contextId, a.id, { role: "Self", targetId: a.id, kind: "Contains" }), ValidationError)
  store.saveRelationship(contextId, b.id, { role: "A", targetId: a.id, kind: "References" })
  const model = store.readModel()
  assert.equal(describeConceptStructure(a.id, model.concepts, model.relationships).length, 1)
  const other = create(store, "Other boundary", "AggregateRoot")
  const privateValue = create(store, "Private value", "ValueObject")
  store.saveRelationship(contextId, other.id, { role: "Private", targetId: privateValue.id, kind: "Contains" })
  store.saveRelationship(contextId, findingId, { role: "Other", targetId: other.id, kind: "References" })
  const updated = store.readModel()
  assert.ok(!describeConceptStructure(findingId, updated.concepts, updated.relationships).some((item) => item.concept.id === privateValue.id))
})

test("scope is enforced by the API store and composite foreign keys", (t) => {
  const store = memory(t)
  const context = store.saveContext({ name: "Other context", purpose: "Other scope.", reviewStatus: "Draft" }, undefined, true)
  const target = store.saveConcept(context.id, { name: "Foreign value", definition: "Foreign.", kind: "ValueObject", reviewStatus: "Draft" }, undefined, true)
  assert.throws(() => store.saveRelationship(contextId, findingId, { role: "Foreign", targetId: target.id, kind: "References" }), NotFoundError)
  assert.throws(() => store.database.prepare("INSERT INTO concept_relationship (context_id, source_id, role, target_id, kind) VALUES (?, ?, ?, ?, ?)").run(contextId, findingId, "Foreign", target.id, "References"), /FOREIGN KEY/)
  assert.throws(() => parseRelationship({ role: " ", targetId: findingId, kind: "Contains" }), ValidationError)
  assert.throws(() => parseRelationship({ role: "r".repeat(121), targetId: findingId, kind: "References" }), ValidationError)
  assert.throws(() => parseRelationship({ role: "Example", targetId: "", kind: "References" }), ValidationError)
  assert.throws(() => parseRelationship({ role: "Example", targetId: findingId, kind: "Extends" }), ValidationError)
})

test("classification changes cannot invalidate owned members or turn a contained entity into a root", (t) => {
  const store = memory(t)
  const finding = store.getConcept(contextId, findingId)
  assert.throws(() => store.saveConcept(contextId, { ...finding, kind: "Entity" }, findingId), ValidationError)
  const entity = store.createMember(contextId, findingId, { concept: { name: "Owned entity", definition: "Owned.", kind: "Entity", reviewStatus: "Draft" }, role: "Owned" })
  assert.throws(() => store.saveConcept(contextId, { ...entity, kind: "AggregateRoot" }, entity.id), ValidationError)
  assert.equal(store.getConcept(contextId, entity.id).kind, "Entity")
  const model = store.readModel()
  for (const edge of model.relationships.filter((edge) => edge.sourceId === findingId && edge.kind === "Contains")) store.removeRelationship(contextId, findingId, edge.role)
  assert.equal(store.saveConcept(contextId, { ...finding, kind: "Entity" }, findingId).kind, "Entity")
})

test("member creation is atomic on invalid ownership, conflicting role or duplicate name", (t) => {
  const store = memory(t)
  const before = store.readModel()
  assert.throws(() => store.createMember(contextId, findingId, { concept: { name: "Invalid root child", definition: "Invalid.", kind: "AggregateRoot", reviewStatus: "Draft" }, role: "Invalid" }), ValidationError)
  assert.throws(() => store.createMember(contextId, findingId, { concept: { name: "Unused value", definition: "Unused.", kind: "ValueObject", reviewStatus: "Draft" }, role: "Origin" }), ConflictError)
  assert.throws(() => store.createMember(contextId, findingId, { concept: { name: "Reporter", definition: "Duplicate.", kind: "ValueObject", reviewStatus: "Draft" }, role: "Duplicate" }), ConflictError)
  assert.deepEqual(store.readModel(), before)
})

test("unlinking retains reusable definitions and shared membership promotes an owned path", (t) => {
  const store = memory(t)
  store.saveRelationship(contextId, findingId, { role: "Severity", targetId: "CON-SEVERITY", kind: "Contains" })
  let model = store.readModel()
  assert.equal(describeConceptStructure(findingId, model.concepts, model.relationships).find((item) => item.concept.id === "CON-SEVERITY")!.membership, "Owned")
  store.removeRelationship(contextId, findingId, "Severity")
  model = store.readModel()
  assert.equal(describeConceptStructure(findingId, model.concepts, model.relationships).find((item) => item.concept.id === "CON-SEVERITY")!.membership, "Referenced")
  assert.equal(store.getConcept(contextId, "CON-SEVERITY").name, "Severity")
})

test("version-one schema update preserves user records and imports Finding once", () => {
  const directory = mkdtempSync(join(tmpdir(), "ddd-structure-"))
  const path = join(directory, "model.sqlite")
  const previous = new DatabaseSync(path)
  const schema = readFileSync(new URL("./schema.sql", import.meta.url), "utf8")
  previous.exec(schema.slice(0, schema.indexOf("CREATE TABLE concept_relationship")).replace("'AggregateRoot'", "'Aggregate'"))
  const seed = JSON.parse(readFileSync(new URL("./seed.json", import.meta.url), "utf8")) as DomainModel
  for (const context of seed.boundedContexts) previous.prepare("INSERT INTO bounded_context VALUES (?, ?, ?, ?, ?, ?, ?)").run(context.id, "User boundary title", context.purpose, context.scope, context.exclusions, "User boundary notes", "Approved")
  for (const concept of seed.concepts) previous.prepare("INSERT INTO concept VALUES (?, ?, ?, ?, ?, ?, ?)").run(concept.id, concept.contextId, concept.name, concept.definition, concept.kind === "AggregateRoot" ? "Aggregate" : concept.kind, concept.id === "CON-REPOSITORY" ? "User repository notes" : concept.notes, concept.reviewStatus)
  previous.prepare("INSERT INTO concept VALUES (?, ?, ?, ?, ?, ?, ?)").run("USER-ROOT", contextId, "User root", "User definition", "Aggregate", "User root notes", "Approved")
  previous.exec("PRAGMA user_version = 1")
  previous.close()
  let store = new ModelStore(path)
  try {
    assert.equal(store.database.prepare("PRAGMA user_version").get()!.user_version, 3)
    assert.equal(store.getContext(contextId).name, "User boundary title")
    assert.equal(store.getContext(contextId).notes, "User boundary notes")
    assert.equal(store.getContext(contextId).reviewStatus, "Approved")
    assert.equal(store.getConcept(contextId, "CON-REPOSITORY").notes, "User repository notes")
    assert.equal(store.getConcept(contextId, "USER-ROOT").kind, "AggregateRoot")
    assert.equal(store.getConcept(contextId, "USER-ROOT").reviewStatus, "Approved")
    const reporter = store.getConcept(contextId, "CON-REPORTER")
    store.saveConcept(contextId, { ...reporter, notes: "User reporter notes" }, reporter.id)
    store.removeRelationship(contextId, findingId, "Notes")
    store.close()
    store = new ModelStore(path)
    assert.equal(store.readModel().concepts.length, 32)
    assert.equal(store.readModel().relationships.length, 23)
    assert.equal(store.getConcept(contextId, reporter.id).notes, "User reporter notes")
  } finally { store.close(); unlinkSync(path); rmdirSync(directory) }
})

test("HTTP structure, member creation and relationship editing preserve context scope and ownership", async (t) => {
  const store = memory(t)
  const server = createServer(createApiHandler(store))
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve))
  t.after(() => new Promise<void>((resolve) => server.close(() => resolve())))
  const base = `http://127.0.0.1:${(server.address() as { port: number }).port}/api/bounded-contexts/${contextId}/concepts/${findingId}`
  const send = (path: string, method = "GET", body?: unknown) => fetch(base + path, { method, headers: { "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) })
  const structureResponse = await send("/structure")
  assert.equal(structureResponse.status, 200)
  const structure = await structureResponse.json() as { root: Concept; items: { concept: Concept }[] }
  assert.equal(structure.root.kind, "AggregateRoot")
  assert.equal(structure.items.filter((item) => item.concept.kind === "Entity").length, 3)
  const created = await send("/members", "POST", { concept: { name: "Review annotation", definition: "A modeled annotation.", kind: "Entity", reviewStatus: "Draft" }, role: "Annotations" })
  assert.equal(created.status, 201)
  const member = (await created.json()).concept as Concept
  const edgeResponse = await send("/relationships/Annotations", "PUT", { targetId: member.id, kind: "References" })
  assert.equal(edgeResponse.status, 200)
  assert.equal((await edgeResponse.json()).kind, "References")
  assert.equal((await send("/relationships/Annotations", "DELETE")).status, 200)
  assert.equal(store.getConcept(contextId, member.id).name, "Review annotation")
  assert.equal((await (await send("/relationships")).json()).length, 5)
  assert.equal((await send("/relationships/Invalid", "PUT", { targetId: "CON-FLAG", kind: "Contains" })).status, 400)
  assert.equal((await send("/relationships/Missing", "PUT", { targetId: "missing", kind: "References" })).status, 404)
  assert.equal((await send("/relationships/Invalid", "PUT", null)).status, 400)
  assert.equal((await send("/members", "POST", { concept: { name: "Should roll back", definition: "Invalid member.", kind: "AggregateRoot", reviewStatus: "Draft" }, role: "Invalid" })).status, 400)
  assert.ok(!store.readModel().concepts.some((concept) => concept.name === "Should roll back"))
  const other = store.saveContext({ name: "Other", purpose: "Other scope", reviewStatus: "Draft" }, undefined, true) as BoundedContext
  assert.equal((await fetch(base.replace(contextId, other.id) + "/structure")).status, 404)
})
