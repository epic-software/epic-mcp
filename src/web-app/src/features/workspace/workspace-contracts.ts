export type RepositoryComparison = "workingTree" | "againstMain" | "previousCommit" | "againstCommit"
export type ChangeLayer = "staged" | "unstaged" | "conflict" | "committed"

export interface ChangedFile {
  path: string
  oldPath?: string | null
  layer: ChangeLayer
  status: string
}

export interface RepositoryChangeList {
  branch: string | null
  headCommit: string | null
  baseRef: string | null
  baseCommit: string | null
  files: ChangedFile[]
  comparison: RepositoryComparison
  commit: string | null
}

export interface RepositoryCommit {
  sha: string
  shortSha: string
  subject: string
  author: string
  committedAt: string
}

export type RepositoryPatch = { state: "text"; text: string }
  | { state: "binary" | "conflict" | "tooLarge" | "empty" | "directory" }

export interface RepositoryFolderListing {
  path: string
  parent: string | null
  folders: { name: string; path: string }[]
}

// The owner of a settings page decides what its values are; the form narrows each value where it uses it.
export type SettingsValues = Record<string, unknown>
export interface SettingsFieldDefinition {
  id: string
  label: string
  editor: "url" | "multiline" | "status" | "toggle" | "folder"
  readOnly: boolean
  maximumLength?: number | null
}
/** What the values of a settings page belong to: this Epic installation, or one workspace. */
type SettingsScope = "installation" | "workspace"
export interface SettingsPageDefinition {
  id: string
  title: string
  fields: SettingsFieldDefinition[]
  scope: SettingsScope
}

export interface WorkspaceChangesGateway {
  listRepositoryChanges(repositoryId: string, comparison: RepositoryComparison, signal?: AbortSignal, commit?: string): Promise<RepositoryChangeList>
  listRepositoryCommits(repositoryId: string, query?: string, signal?: AbortSignal): Promise<RepositoryCommit[]>
  readRepositoryPatch(repositoryId: string, file: ChangedFile, changes: RepositoryChangeList, signal?: AbortSignal): Promise<RepositoryPatch>
}

/** A page of the workspace scope names its workspace: Epic refuses the call without one. A page of the installation leaves it out. */
export interface WorkspaceSettingsGateway {
  listSettingsPages(signal?: AbortSignal): Promise<SettingsPageDefinition[]>
  getSettingsPage(pageId: string, workspaceId?: string, signal?: AbortSignal): Promise<SettingsValues>
  saveSettingsPage(pageId: string, values: SettingsValues, workspaceId?: string, signal?: AbortSignal): Promise<SettingsValues>
}
