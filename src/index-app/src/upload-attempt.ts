export type UploadCommand = {
  workspaceId: string
  shortKey: string
  folderId: string
  fileName: string
  contentBase64: string
  title: string | null
  description: string
}

export type UploadRequest = UploadCommand & { uploadId: string }

export async function createUploadRequest(command: UploadCommand): Promise<UploadRequest> {
  const canonical = JSON.stringify([
    "index-upload-v1", command.workspaceId.toLowerCase(), command.shortKey, command.folderId.toLowerCase(),
    command.fileName, command.contentBase64, command.title ?? command.fileName.slice(0, -3), command.description,
  ])
  const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(canonical)))
  const identity = digest.slice(0, 16)
  identity[6] = (identity[6] & 0x0f) | 0x80
  identity[8] = (identity[8] & 0x3f) | 0x80
  const hex = Array.from(identity, value => value.toString(16).padStart(2, "0")).join("")
  const uploadId = [hex.slice(0, 8), hex.slice(8, 12), hex.slice(12, 16), hex.slice(16, 20), hex.slice(20)].join("-")
  return { ...command, uploadId }
}

export type UploadReceipt = {
  uploadId: string
  destination: { workspaceId: string; shortKey: string }
  documentId: string
  folderId: string
  originalFileName: string
  size: number
}
export type UploadResult = { receipt: UploadReceipt; created: boolean }
