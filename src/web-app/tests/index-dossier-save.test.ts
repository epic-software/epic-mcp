import assert from "node:assert/strict"
import { test } from "node:test"
import { saveDossier } from "../src/features/index/dossier-save.ts"
import { newDossier } from "../src/features/index/dossier-model.ts"
import type { IndexGateway } from "../src/features/index/gateway.ts"

test("a successful dossier write returns its receipt without invoking presentation or read callbacks", async () => {
  const draft = { ...newDossier(), expectedRevisionId: "old", title: "Saved" }
  const receipt = { id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description }
  const calls: string[] = []
  const gateway: Pick<IndexGateway, "call"> = { call: async <T>(operation: string) => {
    calls.push(operation)
    if (operation !== "dossierSave") throw new Error("Read unavailable")
    return receipt as T
  } }
  const result = await saveDossier(gateway, { workspaceId: "workspace", shortKey: "research" }, draft)
  assert.deepEqual(result, receipt)
  assert.deepEqual(calls, ["dossierSave"])
})

test("a rejected dossier write propagates its failure and returns no acknowledgement", async () => {
  let calls = 0
  const gateway: Pick<IndexGateway, "call"> = { call: async () => { calls++; throw new Error("Save rejected") } }
  await assert.rejects(saveDossier(gateway, { workspaceId: "workspace", shortKey: "research" }, newDossier()), /Save rejected/)
  assert.equal(calls, 1)
})
