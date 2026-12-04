import { useState, type ComponentProps, type ReactNode } from "react"
import { ExternalLink } from "lucide-react"

import { Button } from "@/components/ui/button"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"

export function ProviderLink({ url, openLink, children, variant = "outline", title, inline = false }: {
  url: string
  openLink: (url: string) => Promise<void>
  children: ReactNode
  variant?: ComponentProps<typeof Button>["variant"]
  title?: string
  inline?: boolean
}) {
  const [blocked, setBlocked] = useState(false)

  return <div className={inline ? "inline" : "min-w-0 max-w-full"}>
    <Button type="button" variant={inline ? "link" : variant} size="sm" title={title}
      className={inline ? "h-auto min-h-6 max-w-full p-0 text-foreground underline underline-offset-4" : undefined} onClick={async () => {
      setBlocked(false)
      try { await openLink(url) } catch { setBlocked(true) }
    }}>{children}{!inline && <ExternalLink aria-hidden="true" />}</Button>
    {blocked && (
      <div className="mt-1 min-w-0 max-w-full space-y-1">
        <ExternalLinkFallback url={url} />
      </div>
    )}
  </div>
}

export { ExternalLinkFallback as ProviderLinkFallback }
