import { createElement, useEffect, useMemo, useState, type ComponentType, type MouseEvent, type ReactNode } from "react"
import createDOMPurify from "dompurify"
import { marked } from "marked"

import { highlightCode } from "../code-highlighting.ts"
import { externalHttpUrl } from "../links.ts"
import { ExternalLinkFallback } from "./external-link-fallback.tsx"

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

function renderSanitizedNode(node: Node, key: number, MermaidDiagram: MarkdownDiagram | undefined): ReactNode {
  if (node.nodeType === Node.TEXT_NODE) return node.textContent
  if (!(node instanceof HTMLElement)) return null

  if (MermaidDiagram && node.localName === "pre") {
    const code = node.querySelector(":scope > code.language-mermaid")
    const source = code?.textContent
    if (source?.trim()) return <MermaidDiagram key={`${key}:${source}`} source={source} />
  }

  // DOMPurify has already limited these to the Markdown attribute allowlist.
  const props: Record<string, string | number> = { key }
  for (const { name, value } of node.attributes) props[name === "class" ? "className" : name] = value
  const children = Array.from(node.childNodes, (child, index) => renderSanitizedNode(child, index, MermaidDiagram))
  return createElement(node.localName, props, ...children)
}

/** Gives each HTTP and HTTPS link of sanitized HTML a tab of its own, for a shell without a host that opens links. */
function newTabLinks(html: string) {
  const template = document.createElement("template")
  template.innerHTML = html
  for (const link of template.content.querySelectorAll("a[href]")) {
    const url = externalHttpUrl(link.getAttribute("href")!.trim())
    if (!url) continue
    link.setAttribute("href", url)
    link.setAttribute("target", "_blank")
    link.setAttribute("rel", "noopener noreferrer")
  }
  return template.innerHTML
}

/** The HTML of the text, or undefined for a text with a block so long that the parser exhausts its stack. */
function parse(markdown: string) {
  try {
    return marked.parse(markdown, { async: false, renderer })
  } catch (failure) {
    if (failure instanceof RangeError) return undefined
    throw failure
  }
}

type MarkdownDiagram = ComponentType<{ source: string }>

export function Markdown({ markdown, emptyMessage, openLink, MermaidDiagram }: {
  markdown: string
  emptyMessage: string
  /**
   * Opens an HTTP or HTTPS link through the host, and leaves the reader the URL to copy when the host does not.
   * Without a host to ask, the link is an ordinary one that opens a new tab.
   */
  openLink: ((url: string) => Promise<void>) | undefined
  MermaidDiagram?: MarkdownDiagram | undefined
}) {
  const ordinaryLinks = !openLink
  const content = useMemo(() => {
    if (!purifier.isSupported) return ""
    const parsed = parse(markdown)
    if (parsed === undefined) return undefined
    const sanitized = purifier.sanitize(parsed, {
      ALLOWED_TAGS: ["a", "blockquote", "br", "code", "del", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr",
        "li", "ol", "p", "pre", "span", "strong", "table", "tbody", "td", "th", "thead", "tr", "ul"],
      ALLOWED_ATTR: ["href", "title", "align", "start", "class"],
      ALLOW_DATA_ATTR: false,
    }).trim()
    const html = ordinaryLinks ? newTabLinks(sanitized) : sanitized
    if (!html || !MermaidDiagram) return html

    // Only diagram readers need React children. Parse the sanitized HTML in a detached template
    // so block whitespace is preserved and React can own every mounted diagram and disclosure.
    const template = document.createElement("template")
    template.innerHTML = html
    return Array.from(template.content.childNodes, (node, index) => renderSanitizedNode(node, index, MermaidDiagram))
  }, [markdown, MermaidDiagram, ordinaryLinks])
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
    const link = event.target.closest("a")
    const href = link?.getAttribute("href")?.trim()
    if (!link || href === undefined) return
    if (!openLink && link.target === "_blank") return
    event.preventDefault()
    setBlockedUrl(undefined)
    setLinkError(undefined)
    if (href === "#" || href.toLowerCase() === "#top") { window.scrollTo({ top: 0 }); return }
    if (!href || href.startsWith("#")) return
    const url = externalHttpUrl(href)
    if (!url) { setLinkError("Only HTTP and HTTPS links can be opened."); return }
    try { await openLink?.(url) } catch { setBlockedUrl(url) }
  }

  if (content === undefined) return <>
    <p className="text-sm text-muted-foreground">This text is too long to format. It is shown as it was written.</p>
    <pre className="mt-3 text-sm whitespace-pre-wrap wrap-anywhere">{markdown}</pre>
  </>
  if (!content.length) return <p className="text-sm text-muted-foreground">{emptyMessage}</p>
  const linkEvents = { onClick: followLink, onAuxClick: followLink }
  return <>
    {typeof content === "string"
      // biome-ignore lint/security/noDangerouslySetInnerHtml: DOMPurify sanitizes the Marked output.
      ? <div className="epic-markdown" {...linkEvents} dangerouslySetInnerHTML={{ __html: content }} />
      : <div className="epic-markdown" {...linkEvents}>{content}</div>}
    {linkError && <p role="alert" className="text-xs text-destructive">{linkError}</p>}
    {blockedUrl && <ExternalLinkFallback url={blockedUrl} />}
  </>
}
