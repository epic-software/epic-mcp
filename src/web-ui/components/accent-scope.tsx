import { createContext, useContext, type ReactNode } from "react"

/** The accents that @epic/web-tokens names beside its default. */
export type Accent = "organization" | "sign-up"

const AccentContext = createContext<Accent | undefined>(undefined)

/**
 * Gives its content a named accent. The dialogs, sheets and menus of this package mount outside their page,
 * so they read the accent of the place that opens them and carry it themselves.
 */
export function AccentScope({ accent, children }: { accent: Accent; children: ReactNode }) {
  return <AccentContext.Provider value={accent}><div data-accent={accent} className="contents">{children}</div></AccentContext.Provider>
}

export function useAccent() {
  return useContext(AccentContext)
}
