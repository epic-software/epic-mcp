import { act } from "react"
import assert from "node:assert/strict"
import { test } from "node:test"
import { createDossierOffer } from "../../web-features/knowledge-index/dossier-offer.ts"
import type { IndexGateway } from "@epic/web-features/knowledge-index/gateway"
import { useIndexDossiers } from "../../web-features/knowledge-index/index-dossiers.ts"
import { refusal as refusalOver } from "./index-local-copy-refusal.ts"
import { renderHook } from "./render-hook.ts"

const refusal = "The host offers no dossiers."
const notOffered = () => refusalOver("operation", refusal)
const indexes = ["KB", "GUIDE", "NOTES"].map(shortKey => ({ workspaceId: "workspace", shortKey }))
const entry = { id: "brief", revisionId: "revision", title: "Brief", description: "" }
const live = new AbortController().signal

/** Answers the dossier lists of a page and counts what reached the storage. */
function storage(answer: (shortKey: string) => typeof entry[]) {
  const asked: string[] = []
  const gateway: Pick<IndexGateway, "dossiers"> = {
    async dossiers({ shortKey }) {
      asked.push(shortKey)
      await Promise.resolve()
      return { dossiers: answer(shortKey) }
    },
  }
  return { gateway, asked }
}

const refuses = (failure: Error) => () => { throw failure }

test("a host that offers no dossiers costs the page one refused read, and later reads cost none", async () => {
  const { gateway, asked } = storage(refuses(notOffered()))
  const hook = await renderHook(() => useIndexDossiers(gateway))
  const readAll = () => act(async () => { await Promise.all(indexes.map(index => hook.current.read(index, live))) })

  await readAll()
  assert.deepEqual(asked, ["KB"])
  for (const index of indexes)
    assert.deepEqual(hook.current.groups.get("workspace/" + index.shortKey), { state: "unavailable", message: refusal })

  await readAll()
  await act(() => hook.current.read({ workspaceId: "workspace", shortKey: "NEW" }, live))
  assert.deepEqual(asked, ["KB"])
  assert.deepEqual(hook.current.groups.get("workspace/NEW"), { state: "unavailable", message: refusal })
})

test("a page that is opened again asks the host again", async () => {
  const { gateway, asked } = storage(refuses(notOffered()))
  for (let visit = 0; visit < 2; visit++) {
    const hook = await renderHook(() => useIndexDossiers(gateway))
    await act(async () => { await Promise.all(indexes.map(index => hook.current.read(index, live))) })
  }
  assert.deepEqual(asked, ["KB", "KB"])
})

test("a host that offers dossiers shows the list of every index", async () => {
  const { gateway, asked } = storage(() => [entry])
  const hook = await renderHook(() => useIndexDossiers(gateway))
  await act(async () => { await Promise.all(indexes.map(index => hook.current.read(index, live))) })
  assert.deepEqual([...asked].sort(), ["GUIDE", "KB", "NOTES"])
  for (const index of indexes)
    assert.deepEqual(hook.current.groups.get("workspace/" + index.shortKey), { state: "ready", dossiers: [entry] })
})

// The second message is the one that the app went by before: a host can write it too.
for (const message of ["The host is not reachable.", "This Index operation is not available for connected indexes yet. The host says so."]) {
  test("another failure says nothing about the offer, so each index is read and reports its own: " + message, async () => {
    const { gateway, asked } = storage(refuses(new Error(message)))
    const hook = await renderHook(() => useIndexDossiers(gateway))
    const readAll = () => act(async () => { await Promise.all(indexes.map(index => hook.current.read(index, live))) })
    await readAll()
    assert.equal(asked.length, 3)
    assert.deepEqual(hook.current.groups.get("workspace/NOTES"), { state: "failed", error: message })
    await readAll()
    assert.equal(asked.length, 6)
  })
}

test("the first list is read alone and the others side by side after it, and a failure of one stays with its index", async () => {
  const { gateway, asked } = storage(shortKey => { if (shortKey === "KB") throw new Error("The index is locked."); return [] })
  const hook = await renderHook(() => useIndexDossiers(gateway))
  await act(async () => { await Promise.all(indexes.map(index => hook.current.read(index, live))) })
  assert.deepEqual(asked, ["KB", "GUIDE", "NOTES"])
  assert.deepEqual(hook.current.groups.get("workspace/KB"), { state: "failed", error: "The index is locked." })
  assert.deepEqual(hook.current.groups.get("workspace/GUIDE"), { state: "ready", dossiers: [] })
})

test("a first read that was cancelled hands the question to the next one, and a waiting read that was cancelled sends nothing", async () => {
  const offer = createDossierOffer()
  const first = new AbortController()
  const waiting = new AbortController()
  let sent = 0
  const cancelled = offer.ask(() => new Promise((_resolve, reject) => first.signal.addEventListener("abort", () => reject(first.signal.reason))), first.signal)
  const second = offer.ask(async () => { sent++; throw notOffered() })
  const left = offer.ask(async () => { sent++; return "list" }, waiting.signal)
  const last = offer.ask(async () => { sent++; return "list" })
  const failures = Promise.all([
    assert.rejects(cancelled, error => error === first.signal.reason),
    assert.rejects(second, /The host offers no dossiers/),
  ])
  waiting.abort()
  first.abort()

  await failures
  assert.deepEqual(await left, { asked: false })
  assert.deepEqual(await last, { asked: false })
  assert.equal(sent, 1)
  assert.equal(offer.refusal, refusal)
})
