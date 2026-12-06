import { useState } from "react"

// The host may refuse to open a link. The caller then shows the blocked URL so the reader can copy it.
export function useExternalLink(openLink: (url: string) => Promise<void>) {
  const [blockedUrl, setBlockedUrl] = useState<string | null>(null)

  async function open(url: string) {
    setBlockedUrl(null)
    try { await openLink(url) } catch { setBlockedUrl(url) }
  }

  return { open, blockedUrl, clear: () => setBlockedUrl(null) }
}
