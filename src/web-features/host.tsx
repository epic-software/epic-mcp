import { createContext, useContext, useEffect } from "react"
import type { ModelContextPart, ModelContextSlot } from "@epic/web-ui/model-context"

/**
 * The writes that a shell can allow or refuse one by one, by feature. Another feature adds its own line.
 * A new backlog and another name are plan changes for the server too, but a shell can treat them differently.
 */
export interface FeatureWrites {
  backlog: "change" | "renameBacklog" | "createBacklog" | "decide" | "saveRequirement"
}

/**
 * What the application around a view can do for it. Every member is optional: a view tests for the capability and
 * never asks which shell it runs in. A shell without a host provides nothing.
 */
export interface HostCapabilities {
  /** Tells the model of the host what one part of the view has open. The returned function withdraws it. */
  reportOpen?: (slot: ModelContextSlot, part: ModelContextPart | undefined) => () => void
  /**
   * The person can read here and not write, because the shell cannot send edits or because the person lacks the right.
   * A view then offers no control that writes. The gateway still refuses a write that arrives anyway.
   */
  readOnly?: boolean
  /**
   * What the person may write in each feature, when the shell knows more than `readOnly` can say. A write that is not named
   * is allowed. A view offers no control for a write that is `false`. With `readOnly` nothing here counts.
   */
  writes?: { readonly [Feature in keyof FeatureWrites]?: { readonly [Write in FeatureWrites[Feature]]?: boolean } }
}

const Capabilities = createContext<HostCapabilities>({})
export const HostCapabilitiesProvider = Capabilities.Provider

/** Tells which writes of a feature the shell takes from this view. */
export function useWrites<Feature extends keyof FeatureWrites>(feature: Feature) {
  const { readOnly, writes } = useContext(Capabilities)
  return (write: FeatureWrites[Feature]) => !readOnly && (writes?.[feature]?.[write] ?? true)
}

/** Reports what this part of the view has open, and withdraws it when the part is hidden or closed. */
export function useOpenItems(slot: ModelContextSlot, part: ModelContextPart | undefined) {
  const { reportOpen } = useContext(Capabilities)
  // The part is rebuilt on every render. Its content decides whether the host hears about it.
  const content = JSON.stringify(part ?? null)
  useEffect(() => reportOpen?.(slot, JSON.parse(content) as ModelContextPart | null ?? undefined), [reportOpen, slot, content])
}
