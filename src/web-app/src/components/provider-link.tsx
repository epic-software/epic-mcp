import type { ComponentProps, ReactNode } from "react"
import { ExternalLink } from "lucide-react"

import { Button } from "@/components/ui/button"
import { useExternalLink } from "@/hooks/use-external-link"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"

export function ProviderLink({ url, openLink, children, variant = "outline", title, inline = false }: {
  url: string
  openLink: (url: string) => Promise<void>
  children: ReactNode
  variant?: ComponentProps<typeof Button>["variant"]
  title?: string
  inline?: boolean
}) {
  const link = useExternalLink(openLink)

  return <div className={inline ? "inline" : "min-w-0 max-w-full"}>
    <Button type="button" variant={inline ? "link" : variant} size="sm" title={title}
      className={inline ? "h-auto min-h-6 max-w-full p-0 text-foreground underline underline-offset-4" : undefined}
      onClick={() => link.open(url)}>{children}{!inline && <ExternalLink aria-hidden="true" />}</Button>
    {link.blockedUrl === url && (
      <div className="mt-1 min-w-0 max-w-full space-y-1">
        <ExternalLinkFallback url={url} />
      </div>
    )}
  </div>
}

export { ExternalLinkFallback as ProviderLinkFallback }
