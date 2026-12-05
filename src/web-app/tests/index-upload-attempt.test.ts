import assert from "node:assert/strict"
import { test } from "node:test"
import { attemptUpload, createUploadRequest, uploadRefused, type UploadCommand } from "../src/features/index/upload-attempt.ts"

const command: UploadCommand = {
  workspaceId: "11111111-1111-1111-1111-111111111111", shortKey: "research",
  folderId: "22222222-2222-2222-2222-222222222222", fileName: "Evidence.md",
  contentBase64: "YQ==", title: null, description: "",
}

test("identical uploads retain their operation identity across intervening attempts and module reloads", async () => {
  const first = await createUploadRequest(command)
  await createUploadRequest({ ...command, fileName: "Other.md" })
  assert.equal((await createUploadRequest({ ...command })).uploadId, first.uploadId)
  const moduleUrl = new URL("../src/features/index/upload-attempt.ts", import.meta.url)
  moduleUrl.searchParams.set("reload", "true")
  const reloaded: typeof import("../src/features/index/upload-attempt.ts") = await import(moduleUrl.href)
  assert.equal((await reloaded.createUploadRequest(command)).uploadId, first.uploadId)
  assert.match(first.uploadId, /^[0-9a-f]{8}-[0-9a-f]{4}-8[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/)
})

test("upload identity ignores object property order and uses admitted title defaults", async () => {
  const first = await createUploadRequest(command)
  const reordered: UploadCommand = { contentBase64: command.contentBase64, description: command.description,
    fileName: command.fileName, folderId: command.folderId, shortKey: command.shortKey,
    title: command.title, workspaceId: command.workspaceId }
  assert.equal((await createUploadRequest(reordered)).uploadId, first.uploadId)
  assert.equal((await createUploadRequest({ ...command, title: "Evidence" })).uploadId, first.uploadId)
})

test("changing any upload scope content or metadata changes the operation identity", async () => {
  const first = await createUploadRequest(command)
  const variants: Partial<UploadCommand>[] = [
    { workspaceId: crypto.randomUUID() }, { shortKey: "other" }, { folderId: crypto.randomUUID() },
    { fileName: "Other.md" }, { contentBase64: "Yg==" }, { title: "Chosen title" }, { description: "Chosen description" },
  ]
  for (const change of variants)
    assert.notEqual((await createUploadRequest({ ...command, ...change })).uploadId, first.uploadId)
})

test("a local preparation failure leaves no request to retry", async () => {
  const error = new Error("File is unreadable.")
  const result = await attemptUpload(undefined, async () => { throw error }, async () => assert.fail("Sent an unreadable file"))
  assert.deepEqual(result, { status: "failed", error, request: undefined })
})

test("only a refusal that rules out a prior commit releases a retried upload", async () => {
  const request = await createUploadRequest(command)
  const refused = uploadRefused("Permission denied.", "Rejected")
  const moduleUrl = new URL("../src/features/index/upload-attempt.ts?gateway-entry", import.meta.url)
  const gateway: typeof import("../src/features/index/upload-attempt.ts") = await import(moduleUrl.href)
  const conflict = gateway.uploadRefused("That filename already exists.", "NotCommitted")
  const unknown = new Error("Connection lost.")
  for (const [pending, error, retained] of [
    [undefined, refused, undefined],
    [undefined, unknown, request],
    [request, refused, request],
    [request, unknown, request],
    [request, conflict, undefined],
  ] as const) {
    const result = await attemptUpload(pending, async () => {
      assert.equal(pending, undefined, "A retry must never prepare the file again")
      return request
    }, async sent => {
      assert.equal(sent, request)
      throw error
    })
    assert.deepEqual(result, { status: "failed", error, request: retained })
  }
})
