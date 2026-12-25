import assert from "node:assert/strict"
import { test } from "node:test"
import { saveDossier } from "../../web-features/knowledge-index/dossier-save.ts"
import { newDossier } from "@epic/web-features/knowledge-index/dossier-model"
import type { IndexDossierEditing } from "@epic/web-features/knowledge-index/gateway"

test("a successful dossier write returns its receipt without invoking presentation or read callbacks", async () => {
  const draft = { ...newDossier(), expectedRevisionId: "old", title: "Saved" }
  const receipt = { id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description }
  const saved: unknown[] = []
  const editing: Pick<IndexDossierEditing, "save"> = { save: async request => {
    saved.push(request)
    return receipt
  } }
  const result = await saveDossier(editing, { workspaceId: "workspace", shortKey: "research" }, draft)
  assert.deepEqual(result, receipt)
  assert.deepEqual(saved, [{ workspaceId: "workspace", shortKey: "research", draft }])
})

test("a rejected dossier write propagates its failure and returns no acknowledgement", async () => {
  let calls = 0
  const editing: Pick<IndexDossierEditing, "save"> = { save: async () => { calls++; throw new Error("Save rejected") } }
  await assert.rejects(saveDossier(editing, { workspaceId: "workspace", shortKey: "research" }, newDossier()), /Save rejected/)
  assert.equal(calls, 1)
})
