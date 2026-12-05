import type { ModelContextPart, OpenItem } from "@epic/web-ui/model-context"
import type { PullRequestIdentity } from "./lib/workspace-gateway.ts"
import type { FindingDetailViewModel, ReviewCollection, ReviewRowViewModel } from "./viewmodels/findings.ts"

type Named = { id: string; name: string }

function workspaceItem(workspace: Named): OpenItem {
  return { kind: "workspace", title: workspace.name, ids: { workspaceId: workspace.id } }
}

function repositoryItem(repositoryId: string, name: string | undefined): OpenItem {
  return { kind: "repository", title: name, ids: { repositoryId } }
}

// Which Epic module the person is in, and the workspace it works on. Index names its own workspace on its page.
export function epicModuleContext({ module, workspace, setup }: {
  module: "workspace" | "index" | "designer" | null
  workspace?: Named
  setup?: boolean
}): ModelContextPart | undefined {
  if (!module) return undefined
  if (module === "index") return { view: "Index" }
  return {
    view: module === "designer" ? "Designer" : setup ? "Workspace setup" : "Workspace",
    items: workspace && !setup ? [workspaceItem(workspace)] : [],
  }
}

const collectionViews: Record<ReviewCollection, string> = { findings: "Findings", flags: "Flags", archive: "Archive" }

// What the Workspace page has open. The identifiers carry the argument names of the Reviews tools:
// repositoryId, identity (of a pull request), findingId, flagId and revisionId. Never the evidence or a diff.
export function workspacePageContext({ pageId, repositories, changes, pullRequest, collection, record, finding, flag }: {
  pageId: string
  repositories?: readonly Named[]
  changes?: { repositoryId: string; repositoryName: string }
  pullRequest?: { repositoryId: string; identity: PullRequestIdentity; repositoryName?: string; title?: string | null }
  collection?: ReviewCollection
  record?: { kind: "Finding" | "Flag"; id: string } | null
  finding?: FindingDetailViewModel | null
  flag?: ReviewRowViewModel | null
}): ModelContextPart {
  const repositoryName = (id: string) => repositories?.find(repository => repository.id === id)?.name
  if (pullRequest) {
    const { repositoryId, identity, title } = pullRequest
    return {
      view: "Pull request",
      items: [
        repositoryItem(repositoryId, pullRequest.repositoryName ?? repositoryName(repositoryId)),
        {
          kind: "pull request",
          title,
          ids: {
            "identity.repository.provider": identity.repository.provider,
            "identity.repository.organization": identity.repository.organization,
            "identity.repository.nativeRepositoryId": identity.repository.nativeRepositoryId,
            "identity.reference": identity.reference,
          },
        },
      ],
    }
  }
  if (collection && record) {
    const owner = (finding?.finding ?? flag)?.owner
    const content = finding?.content ?? flag?.content
    const displayId = finding?.finding.displayId ?? flag?.displayId
    const title = content ? [displayId, content.title].filter(Boolean).join(": ") : displayId
    const ids = record.kind === "Finding"
      ? { findingId: record.id, revisionId: finding?.finding.currentContentRevisionId }
      : { flagId: record.id, revisionId: flag?.content.id }
    return {
      view: record.kind === "Finding" ? "Finding" : flag?.flagState && flag.flagState !== "Raised" ? `Flag (${flag.flagState})` : "Flag",
      items: [
        ...(owner ? [repositoryItem(owner.repositoryId, owner.repositoryName)] : []),
        { kind: record.kind.toLowerCase(), title, ids: { ...ids, pullRequestNumber: owner?.pullRequestNumber } },
      ],
    }
  }
  if (collection) return { view: collectionViews[collection] }
  if (pageId === "changes") {
    return { view: "Changes", items: changes ? [repositoryItem(changes.repositoryId, changes.repositoryName)] : [] }
  }
  return { view: pageId === "repositories" ? "Repositories" : pageId === "settings" ? "Settings" : undefined }
}
