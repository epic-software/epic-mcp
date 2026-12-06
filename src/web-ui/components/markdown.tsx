import { useEffect, useMemo, useState, type MouseEvent } from "react"
import createDOMPurify from "dompurify"
import { marked } from "marked"

import { highlightCode } from "../code-highlighting.mjs"
import { externalHttpUrl } from "../links.mjs"
import { ExternalLinkFallback } from "./external-link-fallback"

const renderer = new marked.Renderer()
renderer.code = ({ text, lang }) => {
  const language = lang?.trim().split(/\s+/, 1)[0] ?? ""
  const tokens = highlightCode("." + language, language, text.split("\n"))
  const code = tokens.map((line) => line.map(({ text, className }) => {
    const escaped = text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
    return className ? `<span class="${className}">${escaped}</span>` : escaped
  }).join("")).join("\n")
  const marker = language.toLowerCase() === "mermaid" ? ' class="language-mermaid"' : ""
  return `<pre class="epic-source-code"><code${marker}>${code}\n</code></pre>\n`
}

const purifier = createDOMPurify()
if (purifier.isSupported) {
  purifier.addHook("uponSanitizeAttribute", (_node, attribute) => {
    if (attribute.attrName === "class") {
      attribute.attrValue = attribute.attrValue.split(/\s+/)
        .filter((name) => /^(epic-source-code|language-mermaid|hljs-[\w-]+)$/.test(name)).join(" ")
    }
  })
}

export function Markdown({ markdown, emptyMessage, openLink }: {
  markdown: string
  emptyMessage: string
  /** Opens an HTTP or HTTPS link through the MCP host. Without one, the reader gets the URL to copy. */
  openLink: ((url: string) => Promise<void>) | undefined
}) {
  const html = useMemo(() => purifier.isSupported ? purifier.sanitize(marked.parse(markdown, { async: false, renderer }), {
    ALLOWED_TAGS: ["a", "blockquote", "br", "code", "del", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr",
      "li", "ol", "p", "pre", "span", "strong", "table", "tbody", "td", "th", "thead", "tr", "ul"],
    ALLOWED_ATTR: ["href", "title", "align", "start", "class"],
    ALLOW_DATA_ATTR: false,
  }).trim() : "", [markdown])
  const [blockedUrl, setBlockedUrl] = useState<string>()
  const [linkError, setLinkError] = useState<string>()

  // biome-ignore lint/correctness/useExhaustiveDependencies(markdown): A changed document clears link feedback for the previous document.
  useEffect(() => {
    setBlockedUrl(undefined)
    setLinkError(undefined)
  }, [markdown])

  // The Markdown comes from documents and pull requests. A link in it must never navigate the app frame,
  // because the host keeps trusting whatever page that frame holds.
  async function followLink(event: MouseEvent<HTMLDivElement>) {
    if (event.defaultPrevented || event.button > 1 || !(event.target instanceof Element)) return
    const href = event.target.closest("a")?.getAttribute("href")?.trim()
    if (href === undefined) return
    event.preventDefault()
    setBlockedUrl(undefined)
    setLinkError(undefined)
    if (href === "#" || href.toLowerCase() === "#top") { window.scrollTo({ top: 0 }); return }
    if (!href || href.startsWith("#")) return
    const url = externalHttpUrl(href)
    if (!url) { setLinkError("Only HTTP and HTTPS links can be opened."); return }
    try {
      if (!openLink) throw new Error("Host link opening is unavailable.")
      await openLink(url)
    } catch { setBlockedUrl(url) }
  }

  if (!html) return <p className="text-sm text-muted-foreground">{emptyMessage}</p>
  return <>
    {/* biome-ignore lint/security/noDangerouslySetInnerHtml: DOMPurify sanitizes the marked output before rendering the preview. */}
    <div className="markdown-content" onClick={followLink} onAuxClick={followLink} dangerouslySetInnerHTML={{ __html: html }} />
    {linkError && <p role="alert" className="text-xs text-destructive">{linkError}</p>}
    {blockedUrl && <ExternalLinkFallback url={blockedUrl} />}
  </>
}
