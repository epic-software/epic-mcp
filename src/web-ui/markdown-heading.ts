import { marked } from "marked"

/** The text of the first heading of level one, as the shared Markdown view reads the source. Undefined when there is none. */
export function firstHeading(markdown: string) {
  for (const token of marked.lexer(markdown)) {
    if (token.type === "heading" && token.depth === 1 && token.text.trim()) return token.text.trim() as string
  }
}
