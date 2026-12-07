import { dictionary, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { WorkspaceIdentity, WorkspaceRepositoryIdentity } from "@epic/web-ui/contracts"
import type {
  ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryCommit,
  RepositoryComparison, RepositoryFolderListing, RepositoryPatch, SettingsFieldDefinition,
  SettingsPageDefinition, SettingsValues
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

export const repositoryCommits = shape<{ commits: RepositoryCommit[] }>({
  commits: list(shape<RepositoryCommit>({
    sha: text, shortSha: text, subject: text, author: text, committedAt: text,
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
