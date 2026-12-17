import { createContext, Fragment, useContext, type ReactNode } from "react"
import { Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator } from "./breadcrumb.tsx"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "./select.tsx"
import { followPage, PageNavigation } from "../chrome/leave-guard.tsx"

type Choice = { id: string; name: string }
type BreadcrumbPicker = {
  label: string
  current?: Choice
  options: readonly Choice[]
  onSelect: (id: string) => void
  disabled?: boolean
}

export type AppBreadcrumb = { title: string; href?: string; onSelect?: () => void; disabled?: boolean; picker?: BreadcrumbPicker }

export type WorkspaceBreadcrumbNavigation = {
  current?: Choice
  workspaces: readonly Choice[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const WorkspaceNavigation = createContext<WorkspaceBreadcrumbNavigation | undefined>(undefined)

function BreadcrumbSelect({ label, current, options, onSelect, disabled }: BreadcrumbPicker) {
  return <Select value={current?.id ?? ""} onValueChange={onSelect} disabled={disabled}>
    <SelectTrigger aria-label={"Switch " + label} title={current?.name} size="sm"
      className="min-w-0 max-w-[min(45vw,16rem)] border-0 px-0 font-medium shadow-none dark:bg-transparent">
      <SelectValue placeholder={"Select " + label}>{current?.name}</SelectValue>
    </SelectTrigger>
    <SelectContent position="popper" align="start" className="w-max">
      {options.map(option => <SelectItem key={option.id} value={option.id} className="wrap-anywhere">{option.name}</SelectItem>)}
    </SelectContent>
  </Select>
}

function WorkspaceSelect({ navigation }: { navigation: WorkspaceBreadcrumbNavigation }) {
  return <BreadcrumbSelect label="workspace" current={navigation.current} options={navigation.workspaces}
    onSelect={navigation.onSelect} disabled={navigation.disabled} />
}

export function WorkspaceDialogSelect() {
  const navigation = useContext(WorkspaceNavigation)
  return navigation && <WorkspaceSelect navigation={navigation} />
}

export function AppBreadcrumbs({ crumbs, sidebarTrigger, inert }: { crumbs: AppBreadcrumb[]; sidebarTrigger?: ReactNode; inert?: boolean }) {
  const workspaceNavigation = useContext(WorkspaceNavigation)
  const navigate = useContext(PageNavigation)
  if (!sidebarTrigger && !workspaceNavigation && !crumbs.length) return null
  const hasPicker = crumbs.some(crumb => crumb.picker)
  // The minimum width makes the page header wrap wide actions onto their own line on a narrow screen.
  return <Breadcrumb className="flex min-w-36 flex-1 items-center gap-3">
    {sidebarTrigger}
    <div className={hasPicker ? "min-w-0" : "min-w-0 overflow-x-auto"}>
      <BreadcrumbList className={hasPicker ? "flex-nowrap text-sm font-medium [&>li]:min-w-0" : "w-max flex-nowrap text-sm font-medium"}>
        {workspaceNavigation && <BreadcrumbItem>
          <WorkspaceSelect navigation={workspaceNavigation} />
        </BreadcrumbItem>}
        {crumbs.map(({ title, href, onSelect, disabled, picker }, index) => <Fragment key={`${index}-${title}`}>
          {(workspaceNavigation || index > 0) && <BreadcrumbSeparator className="shrink-0" />}
          <BreadcrumbItem inert={inert}>
            {picker ? <BreadcrumbSelect {...picker} /> : onSelect ? <BreadcrumbLink asChild className="cursor-pointer underline-offset-4 hover:underline focus-visible:underline">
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
