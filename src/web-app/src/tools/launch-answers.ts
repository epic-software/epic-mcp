import type { ToolResult } from "./tool-client.ts"

/** The member of the launch result's metadata that holds the answers to the first reads of the opening page. */
export const launchAnswersKey = "epic/launchAnswers"

export interface LaunchAnswers {
  /** When the server read the answers, as the ISO 8601 date-time it sent. */
  readAt: string
  /** The answer to this request, when the launch carried one. */
  find(tool: string, args: Record<string, unknown>): ToolResult | undefined
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

/** Equal requests give equal keys: members are sorted, and a member whose value is undefined is left out, as JSON does. */
function canonical(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(canonical)
  if (!isRecord(value)) return value
  return Object.fromEntries(Object.keys(value).sort().map(key => [key, canonical(value[key])]))
}

function requestKey(tool: string, args: Record<string, unknown>) {
  return JSON.stringify([tool, canonical(args)])
}

function isContentBlock(value: unknown) {
  return isRecord(value) && typeof value.type === "string" && (value.type !== "text" || typeof value.text === "string")
}

function readResult(value: unknown): ToolResult | undefined {
  if (!isRecord(value) || !Array.isArray(value.content) || !value.content.every(isContentBlock)) return undefined
  if (value.isError !== undefined && typeof value.isError !== "boolean") return undefined
  if (value._meta !== undefined && !isRecord(value._meta)) return undefined
  if (value.structuredContent !== undefined && !isRecord(value.structuredContent)) return undefined
  return value as ToolResult
}

/**
 * Reads the answers that the server attached to a launch result. An entry that does not have the expected shape is
 * skipped, so one bad entry costs only its own request. Without a read time or a list there is nothing to answer from.
 */
export function readLaunchAnswers(meta: unknown): LaunchAnswers | undefined {
  const member = isRecord(meta) ? meta[launchAnswersKey] : undefined
  if (!isRecord(member) || typeof member.readAt !== "string" || Number.isNaN(Date.parse(member.readAt))) return undefined
  if (!Array.isArray(member.answers)) return undefined
  const answers = new Map<string, ToolResult>()
  for (const entry of member.answers) {
    if (!isRecord(entry) || typeof entry.tool !== "string" || !isRecord(entry.arguments)) continue
    const result = readResult(entry.result)
    const key = requestKey(entry.tool, entry.arguments)
    if (result && !answers.has(key)) answers.set(key, result)
  }
  return { readAt: member.readAt, find: (tool, args) => answers.get(requestKey(tool, args)) }
}
