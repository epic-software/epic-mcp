import type { ComponentProps, ReactNode } from "react"
import { ExternalLink } from "lucide-react"

import { Button } from "./button.tsx"
import { useExternalLink } from "./use-external-link.tsx"
import { ExternalLinkFallback } from "./external-link-fallback.tsx"

type ProviderLinkProps = {
  url: string
  /** Asks the host to open the page. Without a host to ask, the link is an ordinary one that opens a new tab. */
  openLink?: (url: string) => Promise<void>
  children: ReactNode
  variant?: ComponentProps<typeof Button>["variant"]
  title?: string
  inline?: boolean
}

const inlineClass = "h-auto min-h-6 max-w-full p-0 text-foreground underline underline-offset-4 hover:decoration-2"

export function ProviderLink({ openLink, ...props }: ProviderLinkProps) {
  if (openLink) return <HostLink openLink={openLink} {...props} />
  const { url, children, variant = "outline", title, inline = false } = props
  return <div className={inline ? "inline" : "min-w-0 max-w-full"}>
    <Button asChild variant={inline ? "link" : variant} size="sm" title={title} className={inline ? inlineClass : undefined}>
      <a href={url} target="_blank" rel="noopener noreferrer">{children}{!inline && <ExternalLink aria-hidden="true" />}</a>
    </Button>
  </div>
}

function HostLink({ url, openLink, children, variant = "outline", title, inline = false }: ProviderLinkProps & { openLink: (url: string) => Promise<void> }) {
  const link = useExternalLink(openLink)

  return <div className={inline ? "inline" : "min-w-0 max-w-full"}>
    <Button type="button" variant={inline ? "link" : variant} size="sm" title={title}
      className={inline ? inlineClass : undefined}
      onClick={() => link.open(url)}>{children}{!inline && <ExternalLink aria-hidden="true" />}</Button>
    {link.blockedUrl === url && (
      <div className="mt-1 min-w-0 max-w-full space-y-1">
        <ExternalLinkFallback url={url} />
      </div>
    )}
  </div>
}

export { ExternalLinkFallback as ProviderLinkFallback }
