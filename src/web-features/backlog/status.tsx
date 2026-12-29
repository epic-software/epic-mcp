import { Circle, CircleCheck, CircleDashed } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"

// Verified, partial and open.
export const stripes = ["bg-coverage-verified", "bg-coverage-partial", "bg-coverage-open"]

// The tones of status() in project/ui.js of the portal. A result that is only open is quiet, a failed one is an error.
function tone(value: string) {
  if (["Ready", "Verified", "Completed"].includes(value)) return "text-positive"
  if (["Blocked", "Failed", "Stale"].includes(value)) return "text-destructive"
  if (["Partial", "In progress", "Pending", "Considering"].includes(value)) return "text-amber"
  return "text-muted-foreground"
}

export function Status({ value }: { value: string }) {
  const complete = ["Verified", "Accepted", "Completed", "Implemented"].includes(value)
  const missing = ["Open", "Absent", "Blocked", "Failed", "Rejected"].includes(value)
  const Icon = complete ? CircleCheck : missing ? Circle : CircleDashed
  return <Badge variant="status" className={"min-h-[1.5625rem] gap-1.5 pr-2.5 leading-normal [&>svg]:size-3.5 " + tone(value)}>
    <Icon aria-hidden />{value}
  </Badge>
}
