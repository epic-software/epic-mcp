import type { CheckoutOperation, RepositoryWorktree, WorkspaceRepositoryOverview } from "../../../src/features/workspace/workspace-contracts"
import type { Tool } from "./fake-host"

type Repository = WorkspaceRepositoryOverview["repositories"][number]
const sections = { baseRef: "origin/main", truncated: false }
const worktree = (id: string, branch: string | null, placement: RepositoryWorktree["placement"]): RepositoryWorktree => ({
  id, branch, placement, missing: false, changedFiles: 3, addedLines: 5, deletedLines: 2, commitsAhead: 1,
  uncommitted: 2, lastCommit: "2026-12-07T10:00:00Z", author: "Example author",
})
const repository = (name: string, extra?: Partial<Repository>): Repository => ({
  id: name.toLowerCase(), name, checkoutName: name.toLowerCase(), shortKey: null, placement: "managed",
  state: "ready", canAdopt: false, canClone: true, ...extra,
})

export function repositoryOverviewTools(params: URLSearchParams, workspaceId: string, registered: (workspaceId: string) => { id: string; name: string }[]): Record<string, Tool> {
  const overview = params.has("overview")
  const withFolder = overview && !params.has("noFolder")
  const permitted = withFolder && !params.has("overviewReadOnly")
  const pullRequest = params.has("pullRequestWorktree")
  const longNames = params.has("longOverviewNames")
  const repositories: Repository[] = overview ? [repository("Repository")] : []
  if (params.has("repositoryLifecycle")) repositories.push(
    repository("Missing", { state: "missing" }), repository("External", { placement: "external", canAdopt: true }))
  const branch = longNames ? "feature/workspace-provider-integration-for-repository-registration-and-clone-readback" : "main"
  const worktrees = new Map<string, RepositoryWorktree[]>([
    ["repository", [worktree("worktree-main", branch, "main"), worktree("worktree-outside", "feature/outside", "outside")]],
  ])
  if (params.has("missingOutsideWorktree")) worktrees.get("repository")?.push({
    id: "missing-outside", branch: null, placement: "outside", missing: true, canForget: true,
  })
  if (params.has("lockedMissingWorktree")) worktrees.get("repository")?.push({
    id: "locked-outside", branch: "feature/locked", placement: "outside", missing: true,
    forgetBlockedReason: "Git has locked this worktree registration.",
  })
  const linkedCandidates = new Set<string>()
  let dropped = params.has("repositoryLifecycle")
  let operation: CheckoutOperation | undefined
  let polls = 0
  let failNext = true
  let failCatalog = params.has("failFirstCheckoutCatalog")
  const activityHead = "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207"
  const providerUrl = "https://github.com/team/repository"
  let activityLinkReads = 0
  const mark = (key: string, value: unknown) => { document.documentElement.dataset[key] = JSON.stringify(value) }
  const reply = (structuredContent: Record<string, unknown>) => ({ content: [], structuredContent })
  const checkScope = (args: Parameters<Tool>[0]) => {
    if (args?.workspaceId !== workspaceId) throw new Error("Repository call omitted its workspace scope.")
  }
  const tools: Record<string, Tool> = {
    workspace_repositories_list: args => {
      if (!overview || args?.workspaceId !== workspaceId) return reply({ folder: null,
        repositories: registered(String(args?.workspaceId)).map(item => repository(item.name, { id: item.id, placement: "external" })),
        operations: [], untracked: [], canWrite: false, canCheckout: false })
      if (operation && failCatalog) {
        failCatalog = false
        return { isError: true, content: [{ type: "text", text: "Workspace storage is temporarily unavailable." }],
          _meta: { "epic/failure": { code: "MOD101" } } }
      }
      if (operation && operation.state !== "failed" && ++polls >= 2) {
        const name = operation.checkoutName
        if (operation.state === "cloning") {
          const missing = repositories.find(item => item.checkoutName === name)
          if (missing) missing.state = "ready"
          operation = undefined
        } else if (operation.sourceKey === "provider-broken" && failNext) {
          failNext = false
          operation = { ...operation, state: "failed", error: "Git sign-in is required." }
        } else {
          repositories.push(repository(name))
          if (operation.sourceKey) linkedCandidates.add(operation.sourceKey)
          operation = undefined
        }
      }
      return reply({
        folder: withFolder ? "C:/workspace" : null, canWrite: permitted, canCheckout: permitted,
        repositories, untracked: dropped ? ["discovered"] : [], operations: operation ? [operation] : [],
      })
    },
  }
  if (!overview && !pullRequest) return tools
  return {
    ...tools,
    workspace_repositories_sync: args => {
      checkScope(args)
      if (!permitted) throw new Error("Unexpected synchronization on a read-only host.")
      document.documentElement.dataset.synchronized = String(Number(document.documentElement.dataset.synchronized ?? 0) + 1)
      if (!dropped) return reply({ linked: [], skipped: [] })
      dropped = false
      repositories.push(repository("discovered"))
      return reply({ linked: ["discovered"], skipped: [] })
    },
    repository_worktrees_list: args => {
      checkScope(args)
      mark("includeOutside", args?.includeOutside)
      return reply({ ...sections, worktrees: (worktrees.get(String(args?.repositoryId)) ?? []).map(tree =>
        tree.placement === "outside" && args?.includeOutside === false
          ? { id: tree.id, branch: tree.branch, placement: tree.placement, missing: tree.missing, canForget: tree.canForget,
              forgetBlockedReason: tree.forgetBlockedReason } : tree) })
    },
    repository_main_activity: args => {
      checkScope(args)
      mark("mainActivity", args)
      if (args?.repositoryId === "external") return reply({ baseRef: params.has("staleDefault") ? "origin/gone" : null, commits: [] })
      return reply({ baseRef: sections.baseRef, commits: [
        { sha: activityHead, shortSha: activityHead.slice(0, 7), subject: "Improve checkout layouts", author: "Example author",
          committedAt: "2026-12-07T10:01:00Z" },
        { sha: "aa1603b71234567890abcdef1234567890abcdef", shortSha: "aa1603b", subject: "Tidy checkout headings", author: "Other author",
          committedAt: "2026-12-07T10:00:00Z" },
        { sha: "aa1603b81234567890abcdef1234567890abcdef", shortSha: "aa1603b8", subject: "Initial import", author: "Other author",
          committedAt: "2026-12-06T09:00:00Z" },
        { sha: "aa1603b91234567890abcdef1234567890abcdef", shortSha: "aa1603b9", subject: "Unusual commit offset", author: "Other author",
          committedAt: "2026-01-01T23:00:00+24:00" },
        { sha: "aa1603ba1234567890abcdef1234567890abcdef", shortSha: "aa1603ba", subject: "Another unusual commit offset", author: "Other author",
          committedAt: "2026-01-01T23:00:00+25:00" },
      ] })
    },
    repository_main_activity_links: async args => {
      checkScope(args)
      if (args?.repositoryId !== "repository" || args.baseRef !== sections.baseRef || args.headCommit !== activityHead)
        throw new Error("Main activity link lookup must use the visible repository, branch and head commit.")
      const request = ++activityLinkReads
      mark("mainActivityLinkReads", request)
      if (params.has("localOnly")) return reply({ localOnly: true, incomplete: false, links: {} })
      let number = 42
      if (params.has("holdMainActivityLinks")) {
        if (request === 1) {
          await new Promise<void>(resolve => document.addEventListener("release-main-activity-links", () => resolve(), { once: true }))
          mark("releasedMainActivityLinks", true)
          number = 99
        } else if (request === 2) {
          return { isError: true, content: [{ type: "text", text: "The provider did not respond." }] }
        } else if (request === 4) {
          return reply({ localOnly: false, incomplete: true, links: {} })
        }
      }
      return reply({ localOnly: false, incomplete: params.has("holdMainActivityLinks") && request === 3, links: { [activityHead]: {
        commitUrl: `${providerUrl}/commit/${activityHead}`, pullRequestNumber: number, pullRequestUrl: `${providerUrl}/pull/${number}`,
      } } })
    },
    repository_changes_list: args => {
      checkScope(args)
      mark("changesCheckout", args)
      const branch = [...worktrees.values()].flat().find(tree => tree.id === args?.worktreeId)?.branch ?? null
      return reply({ branch, headCommit: "1234567890", baseRef: null, baseCommit: null, files: [],
        comparison: args?.comparison ?? "workingTree", commit: args?.commit ?? null })
    },
    workspace_repository_candidates_list: args => {
      checkScope(args)
      const name = longNames ? "epic-workspace-provider-integration-for-repository-registration-and-clone-readback" : "broken"
      const candidate = { connectionId: "test-connection", locator: `team/${name}`, name, provider: "GitHub", owner: "team", sourceKey: "provider-broken" }
      const candidates = params.has("sameNameCandidates") ? [candidate, { ...candidate, connectionId: "another-connection",
        locator: "another/broken", owner: "another", sourceKey: "another-broken" }] : [candidate]
      return reply({ repositories: candidates.filter(item => !linkedCandidates.has(item.sourceKey)), errors: [] })
    },
    workspace_repository_link: args => {
      checkScope(args)
      mark("linkRepository", args)
      const checkoutName = String(args?.name)
      polls = 0
      operation = { checkoutName, state: "linking", sourceKey: args?.locator === "team/broken" ? "provider-broken" : undefined }
      return reply({ ...operation })
    },
    repository_clone: args => {
      checkScope(args)
      polls = 0
      operation = { checkoutName: String(args?.repositoryId), state: "cloning" }
      return reply({ ...operation })
    },
    workspace_repository_adoption_preview: args => {
      checkScope(args)
      if (!repositories.find(item => item.id === args?.repositoryId)?.canAdopt) throw new Error("Unexpected adoption check.")
      return params.has("adoptionMismatch")
        ? reply({ eligible: false, reason: "The managed clone and the original repository have different Git origins." })
        : reply({ eligible: true, reason: null })
    },
    workspace_repository_adopt: args => {
      checkScope(args)
      const external = repositories.find(item => item.id === args?.repositoryId)
      if (!external?.canAdopt) throw new Error("Unexpected adopt target.")
      external.placement = "managed"
      external.canAdopt = false
      return reply({ adopted: true })
    },
    repository_worktree_create: args => {
      checkScope(args)
      mark("createWorktree", args)
      const row = worktree("worktree-created", String(args?.newBranch ?? args?.branch), "managed")
      worktrees.get(String(args?.repositoryId))?.push(row)
      return reply({ ...row })
    },
    repository_worktree_remove: args => {
      checkScope(args)
      const missing = args?.worktreeId === "missing-outside"
      if (missing !== (args?.forgetMissing === true)) throw new Error("Worktree removal requested the wrong operation.")
      const confirmation = missing ? "missing-preview" : "worktree-preview"
      const detail = missing ? "The Git registration can still hold staged changes or local commit history." : "This worktree has uncommitted changes."
      const revised = missing && params.has("changedMissingPreview")
      if (revised && args?.confirmation === confirmation) return reply({ removed: false, localWork: [detail], confirmation: "updated-missing-preview" })
      if (args?.confirmation !== (revised ? "updated-missing-preview" : confirmation)) return reply({ removed: false, localWork: [detail], confirmation })
      const key = String(args?.repositoryId)
      worktrees.set(key, (worktrees.get(key) ?? []).filter(tree => tree.id !== args.worktreeId))
      return reply({ removed: true, localWork: [] })
    },
    workspace_repository_delete: args => {
      checkScope(args)
      if (args?.confirmation === "repository-preview" && params.has("changedDeletionPreview")) {
        return reply({ deleted: false, confirmation: "revised-preview", localWork: ["One unpushed commit", "One ignored file"], outsideWorktrees: ["feature/outside"] })
      }
      if (args?.confirmation !== "repository-preview" && args?.confirmation !== "revised-preview") return reply({ deleted: false, confirmation: "repository-preview", localWork: params.has("outsideOnly") ? [] : ["One unpushed commit"],
        outsideWorktrees: ["feature/outside"] })
      const index = repositories.findIndex(item => item.id === args?.repositoryId)
      if (index >= 0) repositories.splice(index, 1)
      return reply({ deleted: true, localWork: [], outsideWorktrees: ["feature/outside"] })
    },
    reviews_pull_request_worktree: async args => {
      checkScope(args)
      mark("pullRequestCheckout", args)
      if (params.has("holdPullRequestCheckout")) {
        await new Promise<void>(resolve => document.addEventListener("release-pull-request-checkout", () => resolve(), { once: true }))
      }
      mark("pullRequestSettled", true)
      return reply({ id: "worktree-pr-42" })
    },
  }
}
