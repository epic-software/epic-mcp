import { dictionary, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { WorkspaceIdentity, WorkspaceRepositoryIdentity } from "@epic/web-ui/contracts"
import type {
  ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryCommit,
  RepositoryComparison, RepositoryFolderListing, RepositoryMainActivity, RepositoryMainActivityLinks, RepositoryPatch, SettingsFieldDefinition,
  SettingsPageDefinition, SettingsValues, WorkspaceRepositoryOverview, RepositoryWorktree, RepositoryWorktrees, WorktreeRemoval, CheckoutOperation, RepositoryCandidates
} from "./workspace-contracts.ts"

// Parsers for the Workspace, repository and settings tool results.

export const repositoryFolderListing = shape<RepositoryFolderListing>({
  path: text,
  parent: nullable(text),
  folders: list(shape<RepositoryFolderListing["folders"][number]>({ name: text, path: text })),
})

export const workspaceIdentity = shape<WorkspaceIdentity>({
  id: text,
  code: text,
  name: text,
  repositories: optional(list(shape<WorkspaceRepositoryIdentity>({ id: text, name: text }))),
})

const comparison: Parser<RepositoryComparison> = oneOf("workingTree", "againstMain", "previousCommit", "againstCommit")
const layer: Parser<ChangeLayer> = oneOf("staged", "unstaged", "conflict", "committed")
const changedFile = shape<ChangedFile>({ path: text, oldPath: optional(nullable(text)), layer, status: text })
export const repositoryChangeList = shape<RepositoryChangeList>({
  branch: nullable(text),
  headCommit: nullable(text),
  baseRef: nullable(text),
  baseCommit: nullable(text),
  files: list(changedFile),
  comparison,
  commit: nullable(text),
})

const repositoryCommit = shape<RepositoryCommit>({
  sha: text, shortSha: text, subject: text, author: text, committedAt: text,
})

export const repositoryCommits = shape<{ commits: RepositoryCommit[] }>({ commits: list(repositoryCommit) })

export const repositoryMainActivity = shape<RepositoryMainActivity>({
  baseRef: nullable(text),
  commits: list(repositoryCommit),
})

export const repositoryMainActivityLinks = shape<RepositoryMainActivityLinks>({
  incomplete: flag,
  localOnly: flag,
  links: dictionary(shape<RepositoryMainActivityLinks["links"][string]>({
    commitUrl: nullable(text), pullRequestNumber: nullable(number), pullRequestUrl: nullable(text),
  })),
})

type PatchWindow = { offset: number; totalLength: number; nextOffset: number | null }
type TextPatch = Extract<RepositoryPatch, { state: "text" }> & { window?: PatchWindow; patchDigest?: string }
const textPatch = shape<TextPatch>({
  state: oneOf("text"), text,
  window: optional(shape<PatchWindow>({ offset: number, totalLength: number, nextOffset: nullable(number) })),
  patchDigest: optional(text),
})
const emptyPatch = shape<Exclude<RepositoryPatch, { state: "text" }>>({
  state: oneOf("binary", "conflict", "tooLarge", "empty", "directory"),
})
export const repositoryPatch: Parser<TextPatch | Exclude<RepositoryPatch, { state: "text" }>> = (value, path) =>
  typeof value === "object" && value !== null && "state" in value && value.state === "text"
    ? textPatch(value, path) : emptyPatch(value, path)

export const checkoutOperation = shape<CheckoutOperation>({
  checkoutName: text, state: oneOf("linking", "cloning", "failed"), error: optional(nullable(text)), sourceKey: optional(nullable(text)),
})

export const workspaceRepositories = shape<WorkspaceRepositoryOverview>({
  folder: nullable(text),
  canWrite: flag,
  canCheckout: flag,
  repositories: list(shape<WorkspaceRepositoryOverview["repositories"][number]>({
    id: text, name: text, checkoutName: text, shortKey: nullable(text), placement: oneOf("managed", "external"),
    state: oneOf("ready", "missing"), canAdopt: flag, canClone: flag,
  })),
  untracked: list(text),
  operations: list(checkoutOperation),
})

const count = optional(nullable(number))
const worktreeText = optional(nullable(text))
export const worktree = shape<RepositoryWorktree>({
  id: text, branch: nullable(text), placement: oneOf("main", "managed", "outside"), missing: flag, canForget: optional(flag),
  changedFiles: count, addedLines: count, deletedLines: count, commitsAhead: count, uncommitted: count,
  lastCommit: worktreeText, author: worktreeText, statsError: worktreeText, forgetBlockedReason: worktreeText,
})
export const repositoryWorktrees = shape<RepositoryWorktrees>({
  baseRef: nullable(text), truncated: flag, worktrees: list(worktree),
})

export const repositoryCandidates = shape<RepositoryCandidates>({
  repositories: list(shape<RepositoryCandidates["repositories"][number]>({
    connectionId: text, locator: text, name: text, provider: text, owner: text, sourceKey: text,
  })),
  errors: list(shape<RepositoryCandidates["errors"][number]>({ connectionId: text, message: text })),
})
export const repositorySync = shape<{ linked: string[]; skipped: { checkoutName: string; message: string }[]; recoveredWorktreeRemovals?: string[] }>({
  linked: list(text), skipped: list(shape<{ checkoutName: string; message: string }>({ checkoutName: text, message: text })),
  recoveredWorktreeRemovals: optional(list(text)),
})
export const repositoryAdoption = shape<{ eligible: boolean; reason: string | null }>({ eligible: flag, reason: nullable(text) })
export const repositoryAdopted = shape<{ adopted: true }>({ adopted: oneOf(true) })
export const repositoryDeleted = shape<{ deleted: boolean; localWork: string[]; outsideWorktrees: string[]; cleanupError?: string | null; confirmation?: string | null }>({
  deleted: flag, localWork: list(text), outsideWorktrees: list(text), cleanupError: optional(nullable(text)), confirmation: optional(nullable(text)),
})
export const worktreeRemoved = shape<WorktreeRemoval>({
  removed: flag, localWork: list(text), confirmation: optional(nullable(text)), cleanupError: optional(nullable(text)),
})

const settingsField = shape<SettingsFieldDefinition>({
  id: text,
  label: text,
  editor: oneOf("url", "multiline", "status", "toggle", "folder"),
  readOnly: flag,
  maximumLength: optional(nullable(number)),
})
export const settingsPages = shape<{ pages: SettingsPageDefinition[] }>({
  pages: list(shape<SettingsPageDefinition>({
    id: text, title: text, fields: list(settingsField), scope: oneOf("installation", "workspace"),
  })),
})
// The server passes the values of a settings page through as its owner wrote them, so only the object is checked.
export const settingsValues: Parser<SettingsValues> = dictionary(value => value)
