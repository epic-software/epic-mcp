import type { ReactNode } from "react"
import { Page } from "@epic/web-ui/chrome/page"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"

export function IndexLayout(props: {
  sidebar?: ReactNode
  crumbs: AppBreadcrumb[]
  actions?: ReactNode
  children: ReactNode
}) {
  return <Page title={props.crumbs.at(-1)?.title ?? "Index"} crumbs={props.crumbs} sidebar={props.sidebar} actions={props.actions}>{props.children}</Page>
}
