export function externalMarkdownUrl(href: string): string | null {
  if (href.startsWith("#")) return null
  const url = new URL(href)
  if (url.protocol !== "https:" && url.protocol !== "http:")
    throw new Error("Only HTTP and HTTPS links can be opened.")
  return url.href
}
