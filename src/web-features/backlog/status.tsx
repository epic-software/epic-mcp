import { Circle, CircleCheck, CircleDashed } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"

// The coverage colours of the portal's project dashboard.
export const stripes = ["bg-emerald-500", "bg-amber-400", "bg-rose-400"]

export function Status({ value }: { value: string }) {
  const complete = ["Verified", "Accepted", "Completed", "Implemented"].includes(value)
  const missing = ["Open", "Absent", "Blocked", "Failed", "Rejected"].includes(value)
  const Icon = complete ? CircleCheck : missing ? Circle : CircleDashed
  const tone = complete ? "text-positive" : missing ? "text-destructive" : "text-amber"
  return <Badge variant="status" className={"min-h-[1.5625rem] gap-1.5 pr-2.5 leading-normal [&>svg]:size-3.5 " + tone}>
    <Icon aria-hidden />{value}
  </Badge>
}
