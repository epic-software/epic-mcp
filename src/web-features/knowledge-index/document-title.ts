import { firstHeading } from "@epic/web-ui/markdown-heading"

export function cleanMarkdown(markdown: string) {
  return markdown.replace(/\uE200cite(?:\uE202[\w.-]+)+\uE201/g, "")
}

/** The title that a document gives itself: the one of its front matter, or its first heading. A document of any size is read line by line. */
export function documentTitle(markdown: string) {
  const { title, length } = frontMatter(markdown)
  return title ? title.replace(/^(["'])(.*)\1$/, "$2") : firstHeading(markdown.slice(length))
}

/** The title in the front matter and the length of the front matter, which is 0 for a document without one. */
function frontMatter(markdown: string): { title?: string; length: number } {
  const lineEnd = (from: number) => {
    const end = markdown.indexOf("\n", from)
    return end < 0 ? markdown.length : end
  }
  const marks = (from: number, end: number) => end - from < 1000 && /^---[ \t]*\r?$/.test(markdown.slice(from, end))
  const first = lineEnd(0)
  if (first === markdown.length || !marks(0, first)) return { length: 0 }
  let title: string | undefined
  for (let start = first + 1, line = 0; start < markdown.length; line++) {
    const end = lineEnd(start)
    if (line > 0 && marks(start, end)) return { title, length: Math.min(end + 1, markdown.length) }
    if (!title && markdown.startsWith("title:", start)) title = markdown.slice(start + 6, end).trim()
    start = end + 1
  }
  return { length: 0 }
}
