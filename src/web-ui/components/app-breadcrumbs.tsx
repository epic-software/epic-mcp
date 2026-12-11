import { createContext, Fragment, useContext, type ReactNode } from "react"
import { Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator } from "./breadcrumb.tsx"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "./select.tsx"
import { followPage, PageNavigation } from "../chrome/leave-guard.tsx"

export type AppBreadcrumb = { title: string; href?: string; onSelect?: () => void; disabled?: boolean }

export type WorkspaceBreadcrumbNavigation = {
  current?: { id: string; name: string }
  workspaces: readonly { id: string; name: string }[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const WorkspaceNavigation = createContext<WorkspaceBreadcrumbNavigation | undefined>(undefined)

function WorkspaceSelect({ navigation }: { navigation: WorkspaceBreadcrumbNavigation }) {
  return <Select value={navigation.current?.id ?? ""} onValueChange={navigation.onSelect} disabled={navigation.disabled}>
    <SelectTrigger aria-label="Switch workspace" size="sm" className="max-w-[min(45vw,16rem)] border-0 px-0 font-medium shadow-none dark:bg-transparent">
      <SelectValue placeholder="Select workspace">{navigation.current?.name}</SelectValue>
    </SelectTrigger>
    <SelectContent position="popper" align="start">
      {navigation.workspaces.map(workspace => <SelectItem key={workspace.id} value={workspace.id}>{workspace.name}</SelectItem>)}
    </SelectContent>
  </Select>
}

export function WorkspaceDialogSelect() {
  const navigation = useContext(WorkspaceNavigation)
  return navigation && <WorkspaceSelect navigation={navigation} />
}

export function AppBreadcrumbs({ crumbs, sidebarTrigger, inert }: { crumbs: AppBreadcrumb[]; sidebarTrigger?: ReactNode; inert?: boolean }) {
  const workspaceNavigation = useContext(WorkspaceNavigation)
  const navigate = useContext(PageNavigation)
  if (!sidebarTrigger && !workspaceNavigation && !crumbs.length) return null
  // The minimum width makes the page header wrap wide actions onto their own line on a narrow screen.
  return <Breadcrumb className="flex min-w-36 flex-1 items-center gap-3">
    {sidebarTrigger}
    <div className="min-w-0 overflow-x-auto">
      <BreadcrumbList className="w-max flex-nowrap text-sm font-medium">
        {workspaceNavigation && <BreadcrumbItem>
          <WorkspaceSelect navigation={workspaceNavigation} />
        </BreadcrumbItem>}
        {crumbs.map(({ title, href, onSelect, disabled }, index) => <Fragment key={`${index}-${title}`}>
          {(workspaceNavigation || index > 0) && <BreadcrumbSeparator className="shrink-0" />}
          <BreadcrumbItem inert={inert}>
            {onSelect ? <BreadcrumbLink asChild className="cursor-pointer underline-offset-4 hover:underline focus-visible:underline">
              <button type="button" disabled={disabled} onClick={onSelect}>{title}</button>
            </BreadcrumbLink> : index === crumbs.length - 1 ? <BreadcrumbPage>{title}</BreadcrumbPage>
              : href ? <BreadcrumbLink href={href} className="underline-offset-4 hover:underline focus-visible:underline" onClick={followPage(navigate, href)}>{title}</BreadcrumbLink>
                : <span>{title}</span>}
          </BreadcrumbItem>
        </Fragment>)}
      </BreadcrumbList>
    </div>
  </Breadcrumb>
}
