import { useHostCapabilities } from "../host.tsx"

/** Who recorded something and when. The time is in the language and the time zone of the reader. */
export function RecordedNote({ act = "Recorded", by, at, inline = false }: { act?: string; by?: string; at: string; inline?: boolean }) {
  const note = <>{act}{by && <> by <span className="wrap-anywhere">{by}</span></>} on <time dateTime={at}>{new Date(at).toLocaleString()}</time></>
  return inline ? <span className="text-xs">({note})</span> : <p className="text-xs text-muted-foreground">{note}</p>
}

/** What the shell states about the origin of its records. A shell whose records were checked at the provider states nothing. */
export function useOrigins() {
  return useHostCapabilities().origin?.designer
}

export function OriginNote({ children }: { children?: string }) {
  return children ? <p className="text-xs text-muted-foreground">{children}</p> : null
}
