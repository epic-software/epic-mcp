import { useMemo } from "react"
import createDOMPurify from "dompurify"
import { marked } from "marked"

import { highlightCode } from "../code-highlighting.mjs"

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

export function Markdown({ markdown, emptyMessage }: { markdown: string; emptyMessage: string }) {
  const html = useMemo(() => purifier.isSupported ? purifier.sanitize(marked.parse(markdown, { async: false, renderer }), {
    ALLOWED_TAGS: ["a", "blockquote", "br", "code", "del", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr",
      "li", "ol", "p", "pre", "span", "strong", "table", "tbody", "td", "th", "thead", "tr", "ul"],
    ALLOWED_ATTR: ["href", "title", "align", "start", "class"],
    ALLOW_DATA_ATTR: false,
  }).trim() : "", [markdown])

  if (!html) return <p className="text-sm text-muted-foreground">{emptyMessage}</p>
  return <div className="markdown-content" dangerouslySetInnerHTML={{ __html: html }} />
}
