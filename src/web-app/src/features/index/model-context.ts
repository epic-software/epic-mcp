import type { ModelContextPart, ModelContextSlot } from "@epic/web-ui/model-context"
import type { NamedStorage } from "./index-storage.ts"

/**
 * Adds the storage of the page to what the Index view has open. The identifiers carry the argument names of the Index
 * tools, so a page whose calls name a storage passes it on: the model then reaches the index the person sees and not
 * one of the same key in the other storage. In a connected installation every page names one, and a write needs it.
 * A workspace has no storage. The page of the storage on this PC says so in its name.
 */
export function storedPart(slot: ModelContextSlot, part: ModelContextPart | undefined, storage: NamedStorage | undefined): ModelContextPart | undefined {
  if (!part || !storage) return part
  return {
    view: storage === "local" && slot === "page" && part.view ? "Local " + part.view.toLowerCase() : part.view,
    items: part.items?.map(item => item.kind === "workspace" ? item : { ...item, ids: { ...item.ids, storage } }),
  }
}
