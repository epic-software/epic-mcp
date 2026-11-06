import { useState, type ComponentProps, type ReactNode } from "react"
import { ExternalLink } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"

export function AzureDevOpsLink({ url, openLink, children, variant = "outline" }: {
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
    {blocked && <>
      <p role="alert" className="text-xs text-destructive">The host could not open this link. Copy the URL to open it in your browser.</p>
      <Input aria-label="Azure DevOps URL" readOnly value={url} onFocus={event => event.currentTarget.select()} className="h-8 font-mono text-xs" />
    </>}
  </div>
}
