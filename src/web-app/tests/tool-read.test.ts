import assert from "node:assert/strict"
import { test } from "node:test"
import { createToolRead } from "@epic/web-ui/tool-read"
import { ToolError } from "@epic/web-ui/tools"

test("a superseded read cannot replace newer data or a local write", async () => {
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
  read.update("saved result")
  assert.equal(read.getSnapshot().data, "saved result")
})

test("a transient rejection can retain the latest data and reload can repair it", async () => {
  const read = createToolRead<string>()
  await read.load(async () => "last good")
  const error = new ToolError("rejected", "example", "MOD101: temporarily unavailable")
  await read.load(async () => { throw error }, { keepLastOn: failure => failure.code === "MOD101" })
  assert.deepEqual(read.getSnapshot(), { status: "failed", data: "last good", error })
  await read.load(async () => "restored")
  assert.deepEqual(read.getSnapshot(), { status: "ready", data: "restored" })
})
