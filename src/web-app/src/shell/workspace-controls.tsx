import type { ReactNode } from "react"
import type { WorkspaceContext, WorkspaceIdentity } from "../contracts/epic-module.ts"
import type { ViewId } from "@epic/web-ui/router"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"

import type { EpicView } from "./routes"
import type { useWorkspaceSelection } from "./workspace-selection"

type Selection = ReturnType<typeof useWorkspaceSelection>

export function AppSelector({ views, active, selectView }: {
  views: readonly EpicView[]; active: ViewId; selectView: (id: ViewId) => void
}) {
  if (views.length < 2) return null
  return <select aria-label="Epic module" value={active}
    className="h-8 shrink-0 rounded-lg border border-input bg-background focus-visible:outline-2 focus-visible:outline-ring px-2 text-sm text-foreground"
    onChange={event => {
      const view = views.find(item => item.id === event.target.value)
      if (view) selectView(view.id)
    }}>
    {views.map(view => <option key={view.id} value={view.id}>{view.title}</option>)}
  </select>
}

export function WorkspaceControls({ workspace, linkContext, canLinkWorkspaces, selection, blocked, showWorkspaceLinks, displayControl }: {
  workspace?: WorkspaceIdentity; linkContext?: WorkspaceContext; canLinkWorkspaces: boolean; selection: Selection
  blocked: boolean; showWorkspaceLinks: boolean; displayControl?: ReactNode
}) {
  const { transition } = selection
  const linking = transition.phase === "linking"
  return <>
    {showWorkspaceLinks && selection.source === "project" && <span className="text-xs text-muted-foreground">Project default</span>}
    {showWorkspaceLinks && selection.source === "recent" && <span className="text-xs text-muted-foreground"
      title="This chat is not linked to this workspace. Epic opened the workspace you selected last.">Last opened</span>}
    {showWorkspaceLinks && canLinkWorkspaces && selection.source === "recent" && linkContext?.threadId && workspace &&
      <Button variant="ghost" size="sm" disabled={blocked} onClick={selection.linkCurrent}>Link this workspace</Button>}
    {showWorkspaceLinks && canLinkWorkspaces && selection.source === "thread" && linkContext?.projectId && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={selection.restoreDefault}>Use project default</Button>}
    {showWorkspaceLinks && canLinkWorkspaces && linkContext?.projectId && workspace && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={() => selection.setDefault(workspace)}>Set project default</Button>}
    {linking && <p role="status" className="text-xs">Linking workspace...</p>}
    {transition.phase === "idle" && transition.message && <p role="status" className="text-xs">{transition.message}</p>}
    {transition.phase === "failed" && <p role="alert" className="text-xs text-destructive">{transition.message}</p>}
    {displayControl}
  </>
}

type DraftDecision = { labels: readonly string[]; action: string; keep: () => void; discard: () => void }

export function WorkspaceDialogs({ draftGuard, selection, hasProject }: {
  draftGuard?: DraftDecision; selection: Selection; hasProject: boolean
}) {
  const { transition } = selection
  return <>
    <Dialog open={draftGuard !== undefined} onOpenChange={open => { if (!open) draftGuard?.keep() }}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Discard drafts?</DialogTitle>
          <DialogDescription>{draftGuard?.action} discards {draftGuard?.labels.length === 1 ? "the open draft" : "the open drafts"} in {draftGuard?.labels.join(", ")}.</DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <Button variant="outline" onClick={draftGuard?.keep}>Keep drafts</Button>
          <Button variant="destructive" onClick={draftGuard?.discard}>Discard drafts</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
    <Dialog open={transition.phase === "confirming"} onOpenChange={open => { if (!open) selection.cancel() }}>
      <DialogContent>
        {transition.phase === "confirming" && <><DialogHeader>
          <DialogTitle>Link {transition.intent.workspace.name}?</DialogTitle>
          <DialogDescription>{transition.intent.scope === "project"
            ? "Use this workspace as the project default. Existing chat exceptions will keep their linked workspace."
            : hasProject
              ? "Link this chat to the workspace. Also use it as the project default if the project has no default yet."
              : "Use this workspace by default when Epic opens in this chat."}</DialogDescription>
        </DialogHeader>
        {transition.message && <p role="alert" className="text-sm text-destructive">{transition.message}</p>}
        <DialogFooter className="flex-wrap">
          <Button variant="ghost" onClick={selection.cancel}>Cancel</Button>
          {transition.intent.kind === "open" && <Button variant="outline"
            onClick={selection.openConfirmedWithoutLinking}>Open without linking</Button>}
          <Button variant="contrast" onClick={selection.confirm}>Link workspace</Button>
        </DialogFooter></>}
      </DialogContent>
    </Dialog>
  </>
}
