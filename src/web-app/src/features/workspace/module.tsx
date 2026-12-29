import { createContext, useContext, useMemo, useState, type ReactNode } from "react"
import { page, type EpicFeature, type PageContext, type WorkspaceIdentity } from "../../contracts/epic-module.ts"
import { href } from "@epic/web-ui/router"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { Page } from "@epic/web-ui/chrome/page"
import { AccentScope } from "@epic/web-ui/components/accent-scope"
import { Button } from "@epic/web-ui/components/button"
import { createWorkspaceTools } from "./workspace-tools"
import { createSettingsTools } from "./settings-tools"
import { ChangesPage } from "./changes-page"
import { changesBreadcrumbs, type ChangesNavigation } from "./repository-changes"
import { SettingsPage } from "./settings-page"
import { WorkspaceSetup } from "./workspace-setup"
import { useWorkspaceRepositoryCatalog } from "./repository-catalog"
import { RepositoriesOverview } from "./repositories-overview"
import { changesRoute, repositoriesHref, repositoriesRoute, settingsHref, settingsRoute, worktreeHref, worktreeRoute } from "./routes"

const home = href(changesRoute, {})
const repositorySection = { id: "repositories" }

const RepositoryCatalog = createContext<ReturnType<typeof useWorkspaceRepositoryCatalog> | null>(null)

function WorkspaceScope({ context, children }: { context: PageContext; children: ReactNode }) {
  const { active, services, workspace, workspaceEntry } = context
  const gateway = useMemo(() => createWorkspaceTools(services.bridge, workspace?.id), [services.bridge, workspace?.id])
  const catalog = useWorkspaceRepositoryCatalog(gateway, active && workspaceEntry?.mode !== "setup" ? workspace?.id : undefined)
  return <RepositoryCatalog.Provider value={catalog}>{children}</RepositoryCatalog.Provider>
}

type WorkspacePageProps = {
  context: PageContext; showSettings?: boolean; overview?: boolean; worktree?: { repositoryId: string; worktreeId: string }
}

/** The pages of a workspace take the accent of the organization pages of the portal. Reviews in the same view keep the default. */
function WorkspacePage(props: WorkspacePageProps) {
  return <AccentScope accent="organization"><WorkspaceContent {...props} /></AccentScope>
}

function WorkspaceContent({ context, showSettings, overview, worktree }: WorkspacePageProps) {
  const { workspace, workspaceEntry, services, workspaceError, workspacePending, workspaces } = context
  const catalog = useContext(RepositoryCatalog)
  const gateway = useMemo(() => createWorkspaceTools(services.bridge, workspace?.id, worktree?.worktreeId), [services.bridge, workspace?.id, worktree?.worktreeId])
  const settings = useMemo(() => createSettingsTools(services.bridge), [services.bridge])
  useModelContext("page", showSettings && workspaceEntry?.mode !== "setup" ? { view: "Settings" } : undefined)
  if (workspaceEntry?.mode === "setup") return <Page title="Workspace setup" crumbs={[]}>
    <WorkspaceSetup key={workspaceEntry.draftId} entry={workspaceEntry}
      scope={context.scopes.launch} gateway={gateway} holdSelection={context.holdWorkspaceSelection} onOpenWorkspace={context.selectWorkspace}
      onWorkspaceRegistered={context.addWorkspace}
      onOpenWithoutLinking={context.openWithoutLinking} />
  </Page>
  // Settings show without a workspace too. A page that belongs to a workspace then says why it has no form.
  if (showSettings) return <Page title="Settings"><SettingsPage scopes={context.scopes} workspace={workspace} onBack={context.leaveSettings}
    withoutWorkspace={workspaceError ?? (workspacePending ? "Opening Epic workspace..."
      : workspaces?.length ? "Select a workspace to see these settings. They belong to one workspace." : "No workspace is available to this Epic host.")}
    href={settingsHref} gateway={settings} browseFolders={gateway.browseFolders} /></Page>
  if (workspaceError) return <Page title="Workspace"><div className="space-y-3 p-6">
    <p role="alert">{workspaceError}</p>
    {context.retryWorkspace && <Button variant="outline" onClick={context.retryWorkspace}>Try again</Button>}
  </div></Page>
  if (workspacePending) return <Page title="Workspace"><p className="p-6" role="status">Opening Epic workspace...</p></Page>
  if (!workspace) return <Page title={overview ? "Overview" : "Changes"} section={context.section}><p className="p-6" role="status">{workspaces?.length
    ? overview ? "Select a workspace to see its repositories." : "Select a workspace to see repository changes."
    : "No workspace is available to this Epic host."}</p></Page>
  if (!catalog) throw new Error("Workspace requires a repository catalog scope.")
  const repositories = catalog.data?.repositories ?? workspace.repositories ?? []
  if (overview) return <Page title="Overview" crumbs={[{ title: "Repositories", href: repositoriesHref }, { title: "Overview" }]} section={context.section}>
    <RepositoriesOverview key={workspace.id} gateway={gateway} catalog={catalog} checkoutActions={context.checkoutActions} />
  </Page>
  if (worktree) {
    const checkout = repositories.find(repository => repository.id === worktree.repositoryId)
      ?? { id: worktree.repositoryId, name: "Repository" }
    return <Page title="Changes" crumbs={[{ title: "Repositories", href: repositoriesHref }, { title: checkout.name }, { title: "Changes" }]} section={context.section}>
      <ChangesPage key={worktree.worktreeId} gateway={gateway} repositories={[]} checkout={checkout} />
    </Page>
  }
  return <WorkspaceChanges key={workspace.id} repositories={repositories} gateway={gateway} />
}

function WorkspaceChanges({ repositories, gateway }: { repositories: NonNullable<WorkspaceIdentity["repositories"]>; gateway: ReturnType<typeof createWorkspaceTools> }) {
  const [navigation, setNavigation] = useState<ChangesNavigation>()
  const crumbs = changesBreadcrumbs(repositories.some(repository => repository.id === navigation?.repositoryId) ? navigation : undefined)
  return <Page title="Changes" crumbs={crumbs}>
    <ChangesPage gateway={gateway} repositories={repositories} onNavigationChange={setNavigation} />
  </Page>
}

export const workspaceFeature: EpicFeature = {
  view: "workspace", title: "Workspace", home, usesWorkspaceEntry: true, Scope: WorkspaceScope,
  checkoutDetails: worktreeHref,
  showsNavigation: context => context.workspaceEntry?.mode !== "setup",
  pages: [
    page(repositoriesRoute, {
      nav: { label: "Repositories", href: repositoriesHref, order: 10 },
      section: { ...repositorySection, entry: { label: "Overview", href: repositoriesHref, order: 10 } },
      workspaceDestination: repositoriesHref,
    }, (_, context) => <WorkspacePage context={context} overview />),
    page(worktreeRoute, { section: repositorySection, workspaceDestination: repositoriesHref },
      (worktree, context) => <WorkspacePage context={context} worktree={worktree} />),
    page(changesRoute, { nav: { label: "Changes", href: home, order: 30 } }, (_, context) => <WorkspacePage context={context} />),
    page(settingsRoute, { workspaceDestination: settingsHref }, (_, context) => <WorkspacePage context={context} showSettings />),
  ],
}
