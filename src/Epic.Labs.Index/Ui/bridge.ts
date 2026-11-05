import { applyTheme, isTheme } from "@/lib/theme"

type PendingCall = {
  resolve(value: unknown): void
  reject(error: Error): void
}

let nextId = 0
const pending = new Map<number, PendingCall>()

window.addEventListener("message", (event) => {
  if (event.source !== window.parent) return
  if (event.data?.type === "epic-index-theme") {
    if (isTheme(event.data.theme)) applyTheme(event.data.theme)
    return
  }
  if (event.data?.type !== "epic-index-result") return
  if (isTheme(event.data.theme)) applyTheme(event.data.theme)
  const call = pending.get(event.data.id)
  if (!call) return
  pending.delete(event.data.id)
  if (event.data.error) call.reject(new Error(event.data.error))
  else call.resolve(event.data.value)
})

export function callIndex<T>(operation: string, args: Record<string, unknown> = {}): Promise<T> {
  return new Promise((resolve, reject) => {
    const id = ++nextId
    const timeout = setTimeout(() => {
      pending.delete(id)
      reject(new Error("Epic did not respond. Reopen Index and try again."))
    }, 60_000)
    pending.set(id, {
      resolve(value) { clearTimeout(timeout); resolve(value as T) },
      reject(error) { clearTimeout(timeout); reject(error) },
    })
    window.parent.postMessage({ type: "epic-index-call", id, operation, args }, "*")
  })
}

export function encodeFile(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => {
      if (typeof reader.result === "string") resolve(reader.result.slice(reader.result.indexOf(",") + 1))
      else reject(new Error("The selected file could not be read."))
    }
    reader.onerror = () => reject(new Error("The selected file could not be read."))
    reader.readAsDataURL(file)
  })
}
