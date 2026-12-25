import assert from "node:assert/strict"
import { test } from "node:test"
import { launchAnswersKey, readLaunchAnswers } from "../src/tools/launch-answers.ts"

const connectedCatalog = { content: [], structuredContent: { workspaces: [], indexes: [{ shortKey: "GUIDE" }] } }
const localCatalog = { content: [], structuredContent: { workspaces: [], indexes: [{ shortKey: "notes" }] } }

const readAt = "2026-12-15T10:00:00+00:00"

function answersOf(list: unknown) {
  return readLaunchAnswers({ [launchAnswersKey]: { readAt, answers: list } })
}

test("the read time of the launch answers is returned as the server sent it", () => {
  const answers = answersOf([])

  assert.equal(answers?.readAt, "2026-12-15T10:00:00+00:00")
})

test("a launch answer is found for its tool and arguments", () => {
  const answers = answersOf([
    { tool: "index_catalog", arguments: { storage: "connected" }, result: connectedCatalog },
    { tool: "index_catalog", arguments: { storage: "local" }, result: localCatalog },
  ])

  assert.equal(answers?.find("index_catalog", { storage: "local" }), localCatalog)
})

test("a launch answer matches arguments whose members come in another order", () => {
  const dossiers = { content: [], structuredContent: { dossiers: [] } }
  const answers = answersOf([
    { tool: "index_dossier_list", arguments: { workspaceId: "team", shortKey: "GUIDE", storage: "connected" }, result: dossiers },
  ])

  assert.equal(answers?.find("index_dossier_list", { storage: "connected", shortKey: "GUIDE", workspaceId: "team" }), dossiers)
})

test("a member whose value is undefined counts as absent when a launch answer is matched", () => {
  const answers = answersOf([{ tool: "index_catalog", arguments: {}, result: connectedCatalog }])

  assert.equal(answers?.find("index_catalog", { storage: undefined }), connectedCatalog)
})

test("a request with other arguments has no launch answer", () => {
  const answers = answersOf([{ tool: "index_catalog", arguments: { storage: "connected" }, result: connectedCatalog }])

  assert.equal(answers?.find("index_catalog", {}), undefined)
})

test("a request for another tool has no launch answer", () => {
  const answers = answersOf([{ tool: "index_catalog", arguments: {}, result: connectedCatalog }])

  assert.equal(answers?.find("index_sources", {}), undefined)
})

test("malformed launch answers are skipped and the well-formed ones are kept", () => {
  const answers = answersOf([
    null,
    "index_catalog",
    { tool: 42, arguments: {}, result: connectedCatalog },
    { tool: "index_catalog", arguments: ["local"], result: connectedCatalog },
    { tool: "index_catalog", arguments: { storage: "local" }, result: { structuredContent: {} } },
    { tool: "index_catalog", arguments: { storage: "local" }, result: { content: [{ type: "text", text: 7 }] } },
    { tool: "index_catalog", arguments: { storage: "local" }, result: { content: [], isError: "yes" } },
    { tool: "index_catalog", arguments: { storage: "connected" }, result: connectedCatalog },
  ])

  assert.deepEqual([answers?.find("index_catalog", { storage: "local" }), answers?.find("index_catalog", { storage: "connected" })],
    [undefined, connectedCatalog])
})

test("metadata without a list of launch answers gives no answers", () => {
  assert.deepEqual([readLaunchAnswers(undefined), readLaunchAnswers({}), readLaunchAnswers({ [launchAnswersKey]: { readAt } }), readLaunchAnswers("answers")],
    [undefined, undefined, undefined, undefined])
})

test("launch answers without a read time give no answers", () => {
  const answers = readLaunchAnswers({ [launchAnswersKey]: { answers: [] } })

  assert.equal(answers, undefined)
})

test("launch answers whose read time is not a date-time give no answers", () => {
  const answers = readLaunchAnswers({ [launchAnswersKey]: { readAt: "yesterday", answers: [] } })

  assert.equal(answers, undefined)
})

test("launch answers sent as a bare list give no answers", () => {
  const answers = readLaunchAnswers({ [launchAnswersKey]: [{ tool: "index_catalog", arguments: {}, result: connectedCatalog }] })

  assert.equal(answers, undefined)
})
