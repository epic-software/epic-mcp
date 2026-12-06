// An app view opens only absolute HTTP and HTTPS destinations, and only through the MCP host.
// Returns the normalized URL, or null for every other scheme and for relative references.
export function externalHttpUrl(href: string): string | null {
  let url: URL
  try { url = new URL(href) } catch { return null }
  return url.protocol === "https:" || url.protocol === "http:" ? url.href : null
}
