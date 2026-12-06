import { AppBridge } from "@modelcontextprotocol/ext-apps/app-bridge"
import type { Parser } from "@epic/web-ui/payload"
import { designerParsers } from "../../../src/features/designer/designer-payloads"
import { indexParsers } from "../../../src/features/index/index-payloads"
import * as workspace from "../../../src/lib/workspace-payloads"
import * as review from "../../../src/features/reviews/review-payloads"
import * as pullRequest from "../../../src/features/reviews/pull-request-payloads"
import { readEpicLaunch, readWorkspaceEntry } from "../../../src/shell/launch"

type Call = Parameters<NonNullable<AppBridge["oncalltool"]>>[0]
type Result = Awaited<ReturnType<NonNullable<AppBridge["oncalltool"]>>>
export type Tool = (args: Call["arguments"], name: string) => Result | undefined | Promise<Result | undefined>

function required(read: (value: unknown) => unknown, expected: string): Parser<unknown> {
  return value => {
    const result = read(value)
    if (result === undefined) throw new Error(`the result must be ${expected}`)
    return result
  }
}

// The parser the app applies to each tool the fake host answers.
const parsers: Record<string, Parser<unknown>> = {
  ...designerParsers,
  epic_open: required(readEpicLaunch, "an Epic launch"),
  workspace_open: required(readWorkspaceEntry, "a Workspace entry"),
  workspace_launch: workspace.workspaceIdentity,
  workspace_context_link: workspace.workspaceContextSelection,
  workspace_context_unlink: workspace.workspaceContextSelection,
  repository_changes_list: workspace.repositoryChangeList,
  settings_pages_list: workspace.settingsPages,
  settings_page_get: workspace.settingsValues,
  settings_page_save: workspace.settingsValues,
  workspace_findings_list: review.reviewSnapshot,
  workspace_flag_decide: review.flagDecisionReceipt,
  reviews_finding_detail: review.findingDetail,
  reviews_finding_issue_target: review.findingIssueTarget,
  reviews_flag_detail: review.flagDetail,
  reviews_catalog: pullRequest.reviewCatalog,
  reviews_list: pullRequest.reviewMembership,
  reviews_pull_request_detail: pullRequest.pullRequestDetail,
  index_catalog: indexParsers.catalog,
  index_sources: indexParsers.sources,
  index_create: indexParsers.create,
  index_document_read: indexParsers.read,
  index_dossier_activity: indexParsers.dossierActivity,
  index_dossier_list: indexParsers.dossiers,
  index_dossier_read: indexParsers.dossier,
  index_dossier_upload: indexParsers.dossierUpload,
  index_upload: indexParsers.upload,
}

const unparsed = new WeakSet<object>()

/** Marks a reply a case makes malformed on purpose. The fake host passes it to the app unparsed. */
export function malformed<T extends object>(reply: T): T {
  unparsed.add(reply)
  return reply
}

/**
 * Parses a successful reply with the app's parser for the tool, so a hand-written reply that drifts from the host's
 * shape fails at its source. The failure is also recorded on the page, for a case in which no assertion reads the reply.
 */
export function parsed<T extends { isError?: boolean; structuredContent?: unknown }>(tool: string, reply: T): T {
  if (reply.isError || unparsed.has(reply)) return reply
  try {
    if (!Object.hasOwn(parsers, tool)) throw new Error("the fake host has no parser for it")
    parsers[tool](reply.structuredContent, "")
  } catch (failure) {
    const message = `The fake ${tool} reply does not parse: ${failure instanceof Error ? failure.message : String(failure)}`
    document.documentElement.dataset.unparsedFakeReply = message
    throw new Error(message)
  }
  return reply
}

export function fakeHost({ tools }: { tools: Record<string, Tool> }) {
  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {}, serverResources: {} }, { hostContext: { theme: "light" } })
  bridge.oncalltool = async ({ name, arguments: args }) => {
    const handler = Object.hasOwn(tools, name) ? tools[name] : undefined
    const reply = await handler?.(args, name)
    if (!reply) throw new Error("Unexpected tool or arguments: " + name)
    return parsed(name, reply)
  }
  return bridge
}
