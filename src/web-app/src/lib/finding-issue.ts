import type { CodeExcerptViewModel, ConcernContentRevisionViewModel } from "../viewmodels/findings.ts"
import type { CommentIncludes } from "./finding-comment.ts"

// The limits GitHub puts on an issue. The server checks them again.
export const issueTitleLimit = 256
export const issueBodyLimit = 65536

const controlCharacters = /[\u0000-\u001f\u007f]/

/** Proposes a title from a revision: one line, within the limit. */
export function findingIssueTitle(content: ConcernContentRevisionViewModel): string {
  return content.title.replace(/[\u0000-\u001f\u007f]+/g, " ").replace(/\s+/g, " ").trim().slice(0, issueTitleLimit)
}

export function findingIssueTitleError(title: string): string | null {
  if (!title.trim()) return "An issue needs a title."
  if (controlCharacters.test(title)) return "An issue title is one line."
  return title.length > issueTitleLimit ? `An issue title holds at most ${issueTitleLimit} characters.` : null
}

export function findingIssueBodyError(body: string): string | null {
  if (!body.trim()) return "An issue needs a text."
  return body.length > issueBodyLimit ? `An issue text holds at most ${issueBodyLimit} characters.` : null
}

export function findingIssueIncludesAvailable(content: ConcernContentRevisionViewModel): CommentIncludes {
  return {
    reproduction: Boolean(content.reproductionReport?.plan.trim()),
    code: Boolean(content.codeExcerpts?.length),
    documentation: Boolean(content.citations?.length),
  }
}

/**
 * Proposes the issue text from a revision. Quoted code goes into fenced blocks: GitHub links no mention and no
 * issue reference inside a fence, so source text cannot notify anyone.
 */
export function findingIssueBody(content: ConcernContentRevisionViewModel, include: CommentIncludes): string {
  const sections = [content.shortDescription.trim()]
  const rationale = content.claimRationale?.trim()
  if (rationale && rationale !== sections[0]) sections.push(rationale)
  sections.push(`**Severity:** ${content.severity.label}`)
  if (include.code && content.codeExcerpts?.length)
    sections.push("### Related code\n\n" + content.codeExcerpts.map(excerpt => codeSection(content, excerpt)).join("\n\n"))
  if (include.reproduction && content.reproductionReport?.plan.trim())
    sections.push(`### Reproduction steps\n\n${content.reproductionReport.plan.trim()}`)
  if (include.documentation && content.citations?.length)
    sections.push("### Documentation references\n\n" + content.citations.map(citation =>
      `- ${citation.url ? `[${citation.title}](${citation.url})` : citation.reference}${citation.description ? `: ${citation.description}` : ""}`
    ).join("\n"))
  return sections.join("\n\n")
}

function codeSection(content: ConcernContentRevisionViewModel, excerpt: CodeExcerptViewModel): string {
  const lines = excerpt.sourceLines ?? (excerpt.firstLine === null ? "" : `${excerpt.firstLine}-${excerpt.firstLine + excerpt.lines.length - 1}`)
  const explanation = content.chainOfEvents?.filter(step => excerpt.id !== null && step.codeExcerptId === excerpt.id).map(step => step.description).join(" ")
  const code = excerpt.lines.join("\n")
  const heading = `${inlineCode(excerpt.path)}${lines ? ` (lines ${lines})` : ""}${excerpt.commit ? ` at ${inlineCode(excerpt.commit)}` : ""}${explanation ? `: ${explanation}` : ""}`
  const fence = "`".repeat(Math.max(3, longestBacktickRun(code) + 1))
  return `${heading}\n\n${fence}${/^[\w#+.-]+$/.test(excerpt.language) ? excerpt.language : ""}\n${code}\n${fence}`
}

function inlineCode(text: string): string {
  const fence = "`".repeat(longestBacktickRun(text) + 1)
  return fence.length > 1 ? `${fence} ${text} ${fence}` : `\`${text}\``
}

function longestBacktickRun(text: string): number {
  return Math.max(0, ...(text.match(/`+/g) ?? []).map(run => run.length))
}
