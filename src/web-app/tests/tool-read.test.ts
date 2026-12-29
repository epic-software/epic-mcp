import assert from "node:assert/strict"
import { test } from "node:test"
import { createToolRead } from "@epic/web-features/tool-read"
import { ToolError } from "../src/tools/tool-client.ts"

test("a superseded read cannot replace newer data", async () => {
  const read = createToolRead<string>()
  let late: (value: string) => void = () => {}
  let oldSignal: AbortSignal | undefined
  const previous = read.load(signal => {
    oldSignal = signal
    return new Promise(resolve => { late = resolve })
  })
  await read.load(async () => "new workspace")
  assert.equal(oldSignal?.aborted, true)
  late("old workspace")
  await previous
  assert.equal(read.getSnapshot().data, "new workspace")
})

test("a local write cancels a read in flight so its late reply cannot replace the write", async () => {
  const read = createToolRead<string>()
  let late: (value: string) => void = () => {}
  let readSignal: AbortSignal | undefined
  const pending = read.load(signal => {
    readSignal = signal
    return new Promise(resolve => { late = resolve })
  })
  read.update("saved")
  assert.equal(readSignal?.aborted, true)
  late("stale read")
  await pending
  assert.deepEqual(read.getSnapshot(), { status: "ready", data: "saved" })
})

test("leaving a read scope restores the settled view and ignores the canceled reply", async () => {
  const read = createToolRead<string>()
  await read.load(async () => "last good")
  const scope = new AbortController()
  let finish: (value: string) => void = () => {}
  let inFlight: AbortSignal | undefined
  const pending = read.load(signal => {
    inFlight = signal
    return new Promise(resolve => { finish = resolve })
  }, undefined, scope.signal)

  scope.abort()
  assert.equal(inFlight?.aborted, true)
  assert.deepEqual(read.getSnapshot(), { status: "ready", data: "last good" })
  await read.load(async () => "new route")
  finish("old route")
  assert.equal(await pending, undefined)
  assert.deepEqual(read.getSnapshot(), { status: "ready", data: "new route" })
})

test("a transient rejection can retain the latest data and reload can repair it", async () => {
  const read = createToolRead<string>()
  await read.load(async () => "last good")
  const error = new ToolError("rejected", "example", "The service is temporarily unavailable.", { code: "MOD101" })
  await read.load(async () => { throw error }, { keepLastOn: failure => failure.code === "MOD101" })
  assert.deepEqual(read.getSnapshot(), { status: "failed", data: "last good", error })
  await read.load(async () => "restored")
  assert.deepEqual(read.getSnapshot(), { status: "ready", data: "restored" })
})
