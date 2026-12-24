import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { emptyIndexFixtures, indexFixtures, indexTextFixtures, lastActivityFixture } from "@epic/web-features/knowledge-index/fixtures"
import { createIndexMemory } from "@epic/web-features/knowledge-index/memory"
import { indexParsers, textPart } from "@epic/web-features/knowledge-index/payloads"

const [workspace] = indexParsers.catalog(indexFixtures.catalog, "").workspaces
const scope = { workspaceId: workspace.id, shortKey: "wire" }
const seeded = indexParsers.dossier(indexFixtures.dossier, "")
const address = { ...scope, dossierId: seeded.dossier.id }
const upload = { ...scope, uploadId: "upload", folderId: indexParsers.sources(indexFixtures.sources, "").folders[0].id, fileName: "note.md",
  contentBase64: Buffer.from("# Nöte\n").toString("base64"), title: null, description: "" }
const conflict = { name: "GatewayError", kind: "write-rejected", writeOutcome: "Rejected" }

test("the Index in memory starts with the records of the fixtures and answers whole texts", async () => {
  const memory = createIndexMemory()
  assert.deepEqual(await memory.catalog(), indexFixtures.catalog)
  assert.deepEqual(await memory.sources(scope), indexFixtures.sources)
  assert.deepEqual(await memory.dossiers(scope), indexFixtures.dossiers)
  assert.deepEqual(await memory.sources({ ...scope, shortKey: "empty" }), emptyIndexFixtures.sources)
  assert.deepEqual(await memory.dossiers({ ...scope, shortKey: "empty" }), emptyIndexFixtures.dossiers)
  const { window: _, ...mainPage } = seeded.mainPage
  assert.deepEqual(await memory.dossier(address), { ...seeded, mainPage })
  const { window: __, ...page } = indexParsers.dossierPage(indexFixtures.dossierPage, "")
  const revision = { ...address, revisionId: seeded.dossier.revisionId }
  assert.deepEqual(await memory.dossierPage({ ...revision, pageId: page.id }), page)
  const { markdown } = textPart(indexFixtures.document, "")
  assert.deepEqual(await memory.document({ ...scope, documentId: seeded.sources[0].id }), { markdown })
  assert.deepEqual(await memory.dossierSource({ ...revision, documentId: seeded.sources[0].id }), { markdown })
  assert.deepEqual(await memory.document({ ...scope, documentId: "3f8h1wzt" }), indexTextFixtures.whole)
  await assert.rejects(memory.sources({ ...scope, shortKey: "gone" }), { name: "GatewayError", kind: "rejected" })
  await assert.rejects(memory.dossier({ ...address, revisionId: "gone" }), { name: "GatewayError", kind: "rejected" })
})

test("the Index in memory pages the activity by two revisions", async () => {
  const memory = createIndexMemory()
  const first = await memory.dossierActivity(address)
  assert.deepEqual(first, indexFixtures.dossierActivity)
  assert.deepEqual(await memory.dossierActivity({ ...address, beforeSequence: first.nextBeforeSequence }), lastActivityFixture)
})

test("a dossier edit in memory makes a revision, refuses a stale one and answers a repeat with its receipt", async () => {
  const memory = createIndexMemory()
  const editing = memory.dossierEditing!
  const draft = { ...await editing.draft(address), revisionId: "second", title: "Pump test 2" }
  const saved = await editing.save({ ...scope, draft })
  assert.deepEqual(saved, { ...seeded.dossier, revisionId: "second", title: "Pump test 2" })
  assert.deepEqual(await editing.save({ ...scope, draft }), saved)
  await assert.rejects(editing.save({ ...scope, draft: { ...draft, revisionId: "third" } }), conflict)

  const newest = await memory.dossier(address)
  assert.deepEqual([newest.dossier, newest.mainPage.statements, newest.sources], [saved, seeded.mainPage.statements, seeded.sources])
  // The text of a statement stands in the page that is read, and at a place of the page that is edited.
  assert.equal(newest.mainPage.markdown, seeded.mainPage.markdown)
  assert.deepEqual([draft.mainPage.markdown, draft.mainPage.embeds],
    ["# Overview\n\n\n", [{ statementRevisionId: seeded.mainPage.statements[0].revisionId, offset: 12 }]])
  assert.equal((await memory.dossier({ ...address, revisionId: seeded.dossier.revisionId })).dossier.title, "Pump test")
  assert.deepEqual((await memory.dossierActivity(address)).revisions.map(({ sequence }) => sequence), [4, 3])

  const source = { ...address, uploadRevisionId: "third", folderId: null, fileName: "note.md", contentBase64: upload.contentBase64, title: null, executiveSummary: null }
  assert.equal((await editing.uploadSource(source)).revisionId, "third")
  assert.equal((await editing.uploadSource(source)).revisionId, "third")
  const { sources } = await memory.dossier(address)
  assert.deepEqual(sources.map(({ originalFileName, size }) => [originalFileName, size]), [["evidence.md", 39], ["note.md", 8]])
  assert.equal((await memory.dossierSource({ ...address, revisionId: "third", documentId: sources[1].id })).markdown, "# Nöte\n")
})

test("an upload in memory answers a repeat with the first receipt and refuses a second file of the same name", async () => {
  const memory = createIndexMemory({ maximumUploadBytes: 8 })
  assert.equal(memory.maximumUploadBytes, 8)
  const { receipt, created } = await memory.upload!(upload)
  assert.deepEqual([receipt.size, created], [8, true])
  assert.deepEqual(await memory.upload!(upload), { receipt, created: false })
  assert.equal((await memory.document({ ...scope, documentId: receipt.documentId })).markdown, "# Nöte\n")
  await assert.rejects(memory.upload!({ ...upload, uploadId: "other" }), { kind: "write-rejected", writeOutcome: "NotCommitted" })
  await assert.rejects(memory.upload!({ ...upload, uploadId: "large", fileName: "large.md", contentBase64: Buffer.from("123456789").toString("base64") }), conflict)
})

test("a new index and a new folder in memory are listed, and only an ID that is kept answers a repeat", async () => {
  const request = { operationId: "one", workspaceId: workspace.id, shortKey: "new", title: "New", description: "" }
  const kept = createIndexMemory({ idempotentWrites: true })
  assert.deepEqual(await kept.createIndex!(request), await kept.createIndex!(request))
  await assert.rejects(kept.createIndex!({ ...request, title: "Other" }), conflict)
  await kept.createFolder!({ operationId: "two", ...scope, shortKey: "new", name: "Sources" })
  assert.deepEqual((await kept.sources({ ...scope, shortKey: "new" })).folders.map(({ name }) => name), ["Sources"])

  const plain = createIndexMemory()
  await plain.createIndex!(request)
  assert.equal((await plain.catalog()).indexes.length, 3)
  await assert.rejects(plain.createIndex!(request), conflict)
})

test("a summary in memory is there after its request, and each option leaves its members out", async () => {
  const memory = createIndexMemory()
  const { requestId, delivery } = await memory.summaries!.request({ ...scope, documentId: seeded.sources[0].id, suggestTitle: false })
  assert.equal(delivery, "accepted")
  assert.equal((await memory.summaries!.status({ requestId })).completed, true)
  assert.equal((await memory.sources(scope)).documents[0].description, "A summary of Evidence.")

  const reading = createIndexMemory({ creates: false, uploads: false, dossierEditing: false, summaries: false })
  assert.deepEqual([reading.createIndex, reading.createFolder, reading.upload, reading.maximumUploadBytes, reading.dossierEditing, reading.summaries],
    Array(6).fill(undefined))
})

test("the Index in memory records its calls and fails the one that a test planned", async () => {
  const memory = createIndexMemory()
  const lost = new GatewayError("transport", "The connection was lost.")
  memory.failNext("createFolder", lost, { applied: true })
  await assert.rejects(memory.createFolder!({ operationId: "one", ...scope, name: "Notes" }), lost)
  assert.ok((await memory.sources(scope)).folders.some(({ name }) => name === "Notes"))
  assert.deepEqual(memory.calls.map(({ operation }) => operation), ["createFolder", "sources"])
})
