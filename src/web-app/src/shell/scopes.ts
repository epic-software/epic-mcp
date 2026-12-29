import type { ViewDrafts } from "@epic/web-ui/chrome/leave-guard"
import { workspaceSetupDraft } from "../contracts/epic-module.ts"
import type { ViewId } from "@epic/web-ui/router"
import { createScope, type OpenDraft, type Scope } from "@epic/web-ui/scope"

const labels = (drafts: readonly OpenDraft[]) => [...new Set(drafts.map(draft => draft.label))]

/**
 * The lifetimes inside one launch, and what ends each of them.
 * The launch scope holds what belongs to no workspace. A new launch from the host ends it, and everything below with it.
 * The draft of Workspace setup is in the launch scope and has an end of its own: the commit that leaves setup discards it.
 * The workspace scope holds what belongs to the selected workspace. A committed workspace change ends it.
 * Each view has a page scope for the sites that still report a draft from component state. A confirmed page discard ends it.
 * Every change here runs in an event handler. The shell renders again because the same handler sets its state.
 * That holds for the first scopes too: the handler of the launch result makes them with the launch scope, and no render makes one.
 */
export function createShellScopes(launch: Scope, views: readonly ViewId[]) {
  let workspace = createScope(launch)
  let shown: ViewId | undefined
  const pages = new Map<ViewId, ViewDrafts>()
  const openPage = (view: ViewId) => {
    pages.set(view, { page: createScope(workspace), workspace, visible: () => shown === view })
  }
  views.forEach(openPage)
  // A held draft names the page that shows it, so a page link out of that page can ask about it.
  const held = (hash: string | undefined) => hash === undefined ? []
    : [launch, workspace].flatMap(scope => scope.drafts.dirty().filter(draft => draft.href === hash).map(draft => ({ scope, draft })))

  return {
    launch,
    get workspace() { return workspace },
    view: (view: ViewId) => pages.get(view),
    /** The shell records the view it shows, after the views have run their effects. It makes or ends no scope. */
    show(view: ViewId) { shown = view },
    /** The drafts a page link out of `hash` discards: what the mounted page of the view reports, and the held drafts of that page. */
    pageDrafts: (view: ViewId, hash?: string) =>
      labels([...pages.get(view)?.page.drafts.dirty() ?? [], ...held(hash).map(item => item.draft)]),
    discardPage(view: ViewId, hash?: string) {
      for (const { scope, draft } of held(hash)) scope.drafts.discard(draft.key)
      pages.get(view)?.page.end()
      openPage(view)
    },
    /**
     * The drafts a workspace change discards. A draft of the launch scope survives it and is not named,
     * except the draft of the Workspace setup that the change leaves: `setup` is its draft id.
     */
    workspaceDrafts: (setup?: string) => labels([
      ...launch.drafts.dirty().filter(draft => setup !== undefined && draft.key === workspaceSetupDraft(setup)),
      ...[workspace, ...[...pages.values()].map(view => view.page)].flatMap(scope => scope.drafts.dirty()),
    ]),
    /**
     * What a committed selection does to the scopes, in the handler that commits it.
     * A commit that leaves Workspace setup discards the setup draft: `leftSetup` is its draft id. The launch scope would hold it past its form.
     * A changed workspace, or a confirmed discard, ends the workspace scope with its pages and makes the next ones.
     * Returns whether the workspace scope is a new one.
     */
    commit({ changed, discardDrafts, leftSetup }: { changed: boolean; discardDrafts: boolean; leftSetup: string | undefined }) {
      if (leftSetup !== undefined) launch.drafts.discard(workspaceSetupDraft(leftSetup))
      if (!changed && !discardDrafts) return false
      workspace.end()
      workspace = createScope(launch)
      views.forEach(openPage)
      return true
    },
  }
}

export type ShellScopes = ReturnType<typeof createShellScopes>
