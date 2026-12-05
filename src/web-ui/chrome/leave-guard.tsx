import { createContext, useContext, useEffect } from "react"
import type { ViewId } from "../router/route.ts"

export const LeaveGuard = createContext<((view: ViewId, label?: string) => void) | null>(null)

export function useLeaveGuard(view: ViewId, active: boolean, label: string) {
  const setGuard = useContext(LeaveGuard)
  // Hidden React Activities disconnect effects but retain the draft. The shell clears guards when a switch commits.
  useEffect(() => { setGuard?.(view, active ? label : undefined) }, [view, active, label, setGuard])
}
