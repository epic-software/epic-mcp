import { createContext, useContext } from "react"

import type { ConceptSegment } from "@/modules/domain-driven-design/lib/concept-matching"

export interface ConceptDefinitionsValue {
  contextId?: string
  matchers: Map<string, (text: string) => ConceptSegment[]>
}

export const ConceptDefinitionsContext = createContext<ConceptDefinitionsValue>({ matchers: new Map() })

export function useConceptDefinitions() {
  return useContext(ConceptDefinitionsContext)
}
