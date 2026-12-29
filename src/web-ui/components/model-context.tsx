import { createContext, useContext, useEffect, useMemo, type ReactNode } from "react"
import { createModelContextReporter, type ModelContextHost, type ModelContextPart, type ModelContextReporter, type ModelContextSlot } from "../model-context.ts"

const Reporter = createContext<ModelContextReporter | undefined>(undefined)

// Gives one connected view one reporter, so its parts reach the host as a single context.
export function ModelContextProvider({ app, children }: { app: ModelContextHost; children: ReactNode }) {
  const reporter = useMemo(() => createModelContextReporter(app), [app])
  useEffect(() => () => reporter.cancel(), [reporter])
  return <Reporter.Provider value={reporter}>{children}</Reporter.Provider>
}

/** The reporter of this view, for a shell that hands it to a shared feature. Undefined outside a provider. */
export function useModelContextReporter() {
  return useContext(Reporter)
}

// Tells the model what this part of the view has open, and withdraws it when the part is hidden or closed.
// Outside a provider, as in a component fixture, it does nothing.
export function useModelContext(slot: ModelContextSlot, part: ModelContextPart | undefined) {
  const reporter = useModelContextReporter()
  // The part is rebuilt on every render. Its content decides whether the host hears about it.
  const content = JSON.stringify(part ?? null)
  useEffect(() => reporter?.set(slot, JSON.parse(content) as ModelContextPart | null ?? undefined), [reporter, slot, content])
}
