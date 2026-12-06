import { createContext, Fragment, useContext } from "react"
import { Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator } from "./breadcrumb.tsx"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "./select.tsx"
import { PageNavigation } from "../chrome/leave-guard.tsx"

export type AppBreadcrumb = { title: string; href?: string; onSelect?: () => void; disabled?: boolean }

export type WorkspaceBreadcrumbNavigation = {
  current?: { id: string; name: string }
  workspaces: { id: string; name: string }[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const WorkspaceNavigation = createContext<WorkspaceBreadcrumbNavigation | undefined>(undefined)

function WorkspaceSelect({ navigation }: { navigation: WorkspaceBreadcrumbNavigation }) {
  return <Select value={navigation.current?.id ?? ""} onValueChange={navigation.onSelect} disabled={navigation.disabled}>
    <SelectTrigger aria-label="Switch workspace" size="sm" className="border-0 px-0 font-medium shadow-none dark:bg-transparent">
      <SelectValue placeholder="Select workspace" />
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

export function AppBreadcrumbs({ workspaceNavigation, crumbs }: {
  workspaceNavigation?: WorkspaceBreadcrumbNavigation
  crumbs: AppBreadcrumb[]
}) {
  const navigate = useContext(PageNavigation)
  return <Breadcrumb className="min-w-0 flex-1 overflow-x-auto">
    <BreadcrumbList className="w-max flex-nowrap text-sm font-medium">
      {workspaceNavigation && <BreadcrumbItem>
        <WorkspaceSelect navigation={workspaceNavigation} />
      </BreadcrumbItem>}
      {crumbs.map(({ title, href, onSelect, disabled }, index) => <Fragment key={`${index}-${title}`}>
        {(workspaceNavigation || index > 0) && <BreadcrumbSeparator className="shrink-0" />}
        <BreadcrumbItem>
          {onSelect ? <BreadcrumbLink asChild className="cursor-pointer underline-offset-4 hover:underline focus-visible:underline">
            <button type="button" disabled={disabled} onClick={onSelect}>{title}</button>
          </BreadcrumbLink> : index === crumbs.length - 1 ? <BreadcrumbPage>{title}</BreadcrumbPage>
            : href ? <BreadcrumbLink href={href} className="underline-offset-4 hover:underline focus-visible:underline" onClick={event => {
              if (!navigate || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
              event.preventDefault()
              navigate(href)
            }}>{title}</BreadcrumbLink>
              : <span>{title}</span>}
        </BreadcrumbItem>
      </Fragment>)}
    </BreadcrumbList>
  </Breadcrumb>
}
