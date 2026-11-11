import { useState, type ComponentProps, type ReactNode } from "react"
import { ExternalLink } from "lucide-react"

import { Button } from "@/components/ui/button"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"

export function ProviderLink({ url, openLink, children, variant = "outline" }: {
  url: string
  openLink: (url: string) => Promise<void>
  children: ReactNode
  variant?: ComponentProps<typeof Button>["variant"]
}) {
  const [blocked, setBlocked] = useState(false)

  return <div className="min-w-0 max-w-full space-y-1">
    <Button variant={variant} size="sm" onClick={async () => {
      setBlocked(false)
      try { await openLink(url) } catch { setBlocked(true) }
    }}>{children}<ExternalLink aria-hidden="true" /></Button>
    {blocked && <ExternalLinkFallback url={url} />}
  </div>
}

export { ExternalLinkFallback as ProviderLinkFallback }
