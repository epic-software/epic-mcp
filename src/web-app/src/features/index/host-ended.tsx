import { createContext, useContext } from "react"

/**
 * True once Epic's access to the host has ended. Nothing can be read any more, and the page says so in one alert of
 * its own. Every view keeps what it already read; where a read failed or never finished it shows `NotRead`, with no
 * alert, no retry and no progress that cannot end.
 */
export const HostAccessEnded = createContext(false)

export const useHostAccessEnded = () => useContext(HostAccessEnded)

/** What a part of a page shows that was never read when Epic's access to the host ended. */
export function NotRead({ className = "text-sm text-muted-foreground" }: { className?: string }) {
  return <p className={className}>Not read.</p>
}
