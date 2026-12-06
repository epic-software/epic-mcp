import type { ConcernContentRevisionViewModel } from "./findings.ts"

// The limits GitHub puts on an issue. The server checks them again.
export const issueTitleLimit = 256
export const issueBodyLimit = 65536

// biome-ignore lint/suspicious/noControlCharactersInRegex: Issue titles must exclude the ASCII control range.
const controlCharacters = /[\u0000-\u001f\u007f]/

/** Proposes a title from a revision: one line, within the limit. */
export function findingIssueTitle(content: ConcernContentRevisionViewModel): string {
  // biome-ignore lint/suspicious/noControlCharactersInRegex: Issue titles must exclude the ASCII control range.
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

/** The author reviews and edits the suggested text before publication. */
export function findingIssueBody(content: ConcernContentRevisionViewModel): string {
  return [...new Set([content.shortDescription.trim(), content.claimRationale?.trim()].filter(Boolean))].join("\n\n")
}
