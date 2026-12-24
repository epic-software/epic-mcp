import { Input } from "./input.tsx"

export function ExternalLinkFallback({ url }: { url: string }) {
  return <>
    <p role="alert" className="text-xs text-destructive">The host could not open this link. Copy the URL to open it in your browser.</p>
    <Input aria-label="Provider URL" readOnly value={url} onFocus={event => event.currentTarget.select()} className="h-8 font-mono text-xs" />
  </>
}
