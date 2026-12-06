import { createContext } from "react"
import type { WorkspaceBreadcrumbNavigation } from "@epic/web-ui/components/app-breadcrumbs"

export type ViewPicker = { navigation?: WorkspaceBreadcrumbNavigation; usesSharedWorkspace: boolean }
export const RegisterViewPicker = createContext<((picker: ViewPicker | undefined) => void) | undefined>(undefined)
