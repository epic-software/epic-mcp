import { createContext, useContext, useEffect } from "react"
import type { ModelContextPart, ModelContextSlot } from "@epic/web-ui/model-context"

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
}

const Capabilities = createContext<HostCapabilities>({})
export const HostCapabilitiesProvider = Capabilities.Provider

/** Whether the shell takes no edits from this view. */
export function useReadOnly() {
  return useContext(Capabilities).readOnly ?? false
}

/** Reports what this part of the view has open, and withdraws it when the part is hidden or closed. */
export function useOpenItems(slot: ModelContextSlot, part: ModelContextPart | undefined) {
  const { reportOpen } = useContext(Capabilities)
  // The part is rebuilt on every render. Its content decides whether the host hears about it.
  const content = JSON.stringify(part ?? null)
  useEffect(() => reportOpen?.(slot, JSON.parse(content) as ModelContextPart | null ?? undefined), [reportOpen, slot, content])
}
