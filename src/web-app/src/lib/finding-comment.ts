import { externalHttpUrl } from "@epic/web-ui/links"
import type { CodeExcerptViewModel, ConcernContentRevisionViewModel, ReviewOwnerViewModel } from "../viewmodels/findings.ts"
import type { CommentPlacement } from "./review-contracts.ts"

export function findingCommentPlacement(excerpt: CodeExcerptViewModel | undefined, lines: string): { placement: CommentPlacement | null; error: string } {
  if (!lines.trim()) return { placement: null, error: "" }
  const range = /^([1-9]\d*)(?:\s*-\s*([1-9]\d*))?$/.exec(lines.trim())
  if (!range) return { placement: null, error: "Choose one line or one continuous range, such as 78-82." }
  const startLine = Number(range[1])
  const endLine = Number(range[2] ?? range[1])
  if (endLine < startLine) return { placement: null, error: "The last line must follow the first line." }
  if (!Number.isSafeInteger(startLine) || !Number.isSafeInteger(endLine) || endLine > 2147483647)
    return { placement: null, error: "Choose valid source line numbers." }
  if (!excerpt?.commit || excerpt.firstLine === null)
    return { placement: null, error: "Source coordinates are unavailable. Clear Lines to post a general PR comment." }
  if (startLine < excerpt.firstLine || endLine >= excerpt.firstLine + excerpt.lines.length)
    return { placement: null, error: "Choose lines within the captured source excerpt." }
  return { placement: { path: excerpt.path, startLine, endLine, sourceRevision: excerpt.commit }, error: "" }
}

export interface CommentIncludes {
  reproduction: boolean
  code: boolean
  documentation: boolean
}

export function excerptLineLabel(excerpt: CodeExcerptViewModel | undefined): string {
  if (!excerpt) return ""
  if (excerpt.highlightedLineLabel) return excerpt.highlightedLineLabel
  if (excerpt.highlightedLines.length) {
    const lines = [...excerpt.highlightedLines].sort((a, b) => a - b)
    return lines[0] === lines.at(-1) ? String(lines[0]) : `${lines[0]}-${lines.at(-1)}`
  }
  return excerpt.sourceLines ?? (excerpt.firstLine === null ? "" : `${excerpt.firstLine}-${excerpt.firstLine + excerpt.lines.length - 1}`)
}

export function findingCommentBody(content: ConcernContentRevisionViewModel, body: string | undefined, include: CommentIncludes): string {
  const sections = [body?.trim() || content.claimRationale?.trim() || content.shortDescription]
  if (include.reproduction && content.reproductionReport?.plan.trim())
    sections.push(`### Reproduction steps\n\n${content.reproductionReport.plan}`)
  if (include.code && content.codeExcerpts?.length)
    sections.push("### Related code\n\n" + content.codeExcerpts.map(excerpt => {
      const lines = excerpt.sourceLines ?? (excerpt.firstLine === null ? "" : `${excerpt.firstLine}-${excerpt.firstLine + excerpt.lines.length - 1}`)
      const explanation = content.chainOfEvents?.filter(step => excerpt.id !== null && step.codeExcerptId === excerpt.id).map(step => step.description).join(" ")
      return `- \`${excerpt.path}\`${lines ? ` (lines ${lines})` : ""}${explanation ? `: ${explanation}` : ""}`
    }).join("\n"))
  if (include.documentation && content.citations?.length)
    sections.push("### Documentation references\n\n" + content.citations.map(citation =>
      `- ${citationLink(citation.title, citation.url) ?? citation.reference}${citation.description ? `: ${citation.description}` : ""}`
    ).join("\n"))
  return sections.join("\n\n")
}

// A citation is finding text, so its link follows the rule of the evidence view: absolute HTTP or HTTPS only.
// The title cannot close the link text and the address cannot close the destination.
function citationLink(title: string, href: string | null): string | null {
  const url = href ? externalHttpUrl(href) : null
  if (!url) return null
  const text = title.replace(/[\\[\]]/g, character => "\\" + character).replace(/\s+/g, " ")
  return `[${text}](${url.replace(/[()<>]/g, character => "%" + character.charCodeAt(0).toString(16).toUpperCase())})`
}

export function findingSourceUrl(owner: ReviewOwnerViewModel, excerpt: CodeExcerptViewModel | undefined): string | null {
  if (!owner.pullRequestUrl || !excerpt) return null
  const revision = excerpt.commit || owner.commit || owner.branch
  if (!revision) return null
  try {
    const url = new URL(owner.pullRequestUrl)
    if (url.protocol !== "https:" && url.protocol !== "http:") return null
    const path = excerpt.path.split("/").map(encodeURIComponent).join("/")
    if (url.hostname === "github.com" && /^\/[^/]+\/[^/]+\/pull\/\d+\/?$/.test(url.pathname)) {
      url.pathname = url.pathname.replace(/\/pull\/\d+\/?$/, `/blob/${encodeURIComponent(revision)}/${path}`)
      url.search = ""
      url.hash = excerpt.firstLine === null ? "" : `L${excerpt.firstLine}-L${excerpt.firstLine + excerpt.lines.length - 1}`
      return url.href
    }
    if ((url.hostname === "dev.azure.com" || url.hostname.endsWith(".visualstudio.com")) && /\/_git\/[^/]+\/pullrequest\/\d+\/?$/i.test(url.pathname)) {
      url.pathname = url.pathname.replace(/\/pullrequest\/\d+\/?$/i, "")
      url.search = ""
      url.hash = ""
      url.searchParams.set("path", "/" + excerpt.path)
      url.searchParams.set("version", (excerpt.commit || owner.commit ? "GC" : "GB") + revision)
      if (excerpt.firstLine !== null) {
        url.searchParams.set("line", String(excerpt.firstLine))
        url.searchParams.set("lineEnd", String(excerpt.firstLine + excerpt.lines.length))
        url.searchParams.set("lineStartColumn", "1")
        url.searchParams.set("lineEndColumn", "1")
        url.searchParams.set("lineStyle", "plain")
      }
      return url.href
    }
  } catch { return null }
  return null
}
