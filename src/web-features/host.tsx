import { createContext, useContext, useEffect } from "react"
import type { Appearance, RenderDiagram } from "@epic/web-ui/diagram-renderer"
import type { ModelContextPart, ModelContextSlot } from "@epic/web-ui/model-context"
import type { LiveReads, LocalCopySlots } from "./knowledge-index/host-parts.ts"

export type { LiveReads, LocalCopyMarkProps, LocalCopyPageProps, LocalCopySlots } from "./knowledge-index/host-parts.ts"

/**
 * The writes that a shell can allow or refuse one by one, by feature. Another feature adds its own line.
 * A new backlog and another name are plan changes for the server too, but a shell can treat them differently.
 */
export interface FeatureWrites {
  backlog: "change" | "renameBacklog" | "createBacklog" | "decide" | "saveRequirement"
  /** A new scenario, an edited one and a new process flow are one save for the server. The other names are those of the gateway. */
  designer: "createScenario" | "saveScenario" | "createFlow" | "reorderScenarios" | "saveFlow" | "linkWorkItem" | "unlinkWorkItem"
  /** `saveDossier` covers a new dossier and an edited one. `uploadSource` adds a document to a dossier. */
  index: "createIndex" | "createFolder" | "upload" | "saveDossier" | "uploadSource"
}

/** The parts of a feature that a shell may be unable to serve. */
export interface FeatureParts {
  designer: "implementation" | "workItems"
  index: "localCopies" | "summaries"
  /** `findings` is the list with its records, and `excerpt` the code of the reviewed commit. */
  reviews: "findings" | "excerpt"
}

/** One short statement for the reader per part, in the words of the shell. */
export type PartStatements = { readonly [Feature in keyof FeatureParts]?: { readonly [Part in FeatureParts[Feature]]?: string } }

/**
 * What the application around a view can do for it. Every member is optional: a view tests for the capability and
 * never asks which shell it runs in. A shell without a host provides nothing.
 */
export interface HostCapabilities {
  /** Tells the model of the host what one part of the view has open. The returned function withdraws it. */
  reportOpen?: (slot: ModelContextSlot, part: ModelContextPart | undefined) => () => void
  /** Opens a page of another site. It rejects when the host does not. Without it a view has an ordinary link that opens a new tab. */
  openLink?: (url: string) => Promise<void>
  /**
   * Makes the function that draws Mermaid source in the look a view asks for, such as `createMermaidRenderer` of the shared UI
   * over one source. It keeps its identity while the page lives. Without it a view shows the source.
   */
  diagrams?: (appearance: Appearance) => RenderDiagram
  /**
   * What the shell cannot serve, by feature, each with a short statement for the reader, such as where the data is recorded.
   * The view shows the statement in the place of that part and offers nothing there that would call the gateway.
   */
  unavailable?: PartStatements
  /**
   * What a reader has to know about the origin of the records of a part, such as that they were reported by the sender and not
   * checked against the provider here. The view shows it with those records. A shell whose records were read at the provider
   * leaves it out.
   */
  origin?: PartStatements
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
  /** What a shell brings to the pages of Index. Without it they have no local copy and follow the server on Refresh alone. */
  index?: { readonly localCopies?: LocalCopySlots; readonly liveReads?: LiveReads }
}

const Capabilities = createContext<HostCapabilities>({})
export const HostCapabilitiesProvider = Capabilities.Provider

export function useHostCapabilities() {
  return useContext(Capabilities)
}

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
