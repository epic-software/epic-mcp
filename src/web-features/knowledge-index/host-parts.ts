import type { ComponentType, ReactNode } from "react"
import type { GatewayError } from "../errors.ts"
import type { DossierEntry } from "./dossier-model.ts"
import type { IndexLocation, IndexScope, IndexSources, KnowledgeIndex, Workspace } from "./navigation.ts"

/** What the pages of Index tell the frame of a local copy. */
export interface LocalCopyPageProps {
  location: IndexLocation
  /** The index on screen. Absent on a dashboard. */
  index?: KnowledgeIndex
  workspace?: Workspace
  sources?: IndexSources
  dossiers?: readonly DossierEntry[]
  busy: boolean
  /** A run may have changed what is stored of the index, so the page reads it again. */
  onChanged: (index: IndexScope) => void
  onOpenIndex: (index: IndexScope) => void
  children: ReactNode
}

export interface LocalCopyMarkProps {
  kind: "index" | "document" | "dossier"
  id?: string
  /** The index the row belongs to, on a page that can show rows of several. */
  index?: IndexScope
  compact?: boolean
}

/** The parts of a shell that keeps a second copy of an index. The view places them and knows nothing about them. */
export interface LocalCopySlots {
  /** Stands around every page of Index, inside the providers of the view. */
  Page: ComponentType<LocalCopyPageProps>
  Mark: ComponentType<LocalCopyMarkProps>
  Action: ComponentType
  Notice: ComponentType
}

/** Lets the open lists follow the server without a Refresh. Absent: they change on Refresh and on navigation alone. */
export interface LiveReads {
  /** Whether the access behind the reads has ended. Then no later read can succeed. */
  ended(): boolean
  /** Hears once that the access ended. The returned function stops listening. */
  onEnded(listener: () => void): () => void
  /** What the reader sees then. */
  readonly endedMessage: string
  /** Whether the lists on screen stay when a read failed like this, beside those that the view keeps anyway. */
  keepsLast(failure: GatewayError): boolean
}
