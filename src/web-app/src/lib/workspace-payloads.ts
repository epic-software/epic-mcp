import { dictionary, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { RepositoryFolderListing } from "../features/workspace/workspace-tools.ts"
import type { WorkspaceContext, WorkspaceContextSelection } from "@epic/web-ui/contracts"
import type {
  ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryCommit,
  RepositoryComparison, RepositoryPatch, SettingsFieldDefinition,
  SettingsPageDefinition, SettingsValues, WorkspaceIdentity, WorkspaceRepositoryIdentity,
} from "./workspace-gateway.ts"

// Parsers for the Workspace, repository and settings tool results.

const context = shape<WorkspaceContext>({
  authority: text, threadId: optional(nullable(text)), projectId: optional(nullable(text)),
})
export const workspaceContextSelection = shape<WorkspaceContextSelection>({
  workspaceId: nullable(text),
  source: nullable(oneOf("thread", "project")),
  context: nullable(context),
  requiresConfirmation: optional(flag),
  requestedWorkspaceId: optional(nullable(text)),
})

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

export const repositoryCommits = list(shape<RepositoryCommit>({
  sha: text, shortSha: text, subject: text, author: text, committedAt: text,
}))

const textPatch = shape<Extract<RepositoryPatch, { state: "text" }>>({ state: oneOf("text"), text })
const emptyPatch = shape<Exclude<RepositoryPatch, { state: "text" }>>({
  state: oneOf("binary", "conflict", "tooLarge", "empty", "directory"),
})
export const repositoryPatch: Parser<RepositoryPatch> = (value, path) =>
  typeof value === "object" && value !== null && "state" in value && value.state === "text"
    ? textPatch(value, path) : emptyPatch(value, path)

const settingsField = shape<SettingsFieldDefinition>({
  id: text,
  label: text,
  editor: oneOf("url", "multiline", "status", "toggle"),
  readOnly: flag,
  maximumLength: optional(nullable(number)),
})
export const settingsPages = shape<{ pages: SettingsPageDefinition[] }>({
  pages: list(shape<SettingsPageDefinition>({ id: text, title: text, fields: list(settingsField) })),
})
// The server passes the values of a settings page through as its owner wrote them, so only the object is checked.
export const settingsValues: Parser<SettingsValues> = dictionary(value => value)
