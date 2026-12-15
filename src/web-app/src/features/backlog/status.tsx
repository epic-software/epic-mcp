import { Circle, CircleCheck, CircleDashed } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"

export const stripes = ["bg-emerald-500", "bg-amber-400", "bg-rose-400"]

export function Status({ value }: { value: string }) {
  const complete = ["Verified", "Accepted", "Completed", "Implemented"].includes(value)
  const missing = ["Open", "Absent", "Blocked", "Failed", "Rejected"].includes(value)
  const Icon = complete ? CircleCheck : missing ? Circle : CircleDashed
  const tone = complete ? "bg-emerald-500/10 text-emerald-700 dark:text-emerald-300"
    : missing ? "bg-rose-500/10 text-rose-700 dark:text-rose-300" : "bg-amber-500/10 text-amber-800 dark:text-amber-300"
  return <Badge variant="secondary" className={"min-h-[1.5625rem] gap-1.5 pr-2.5 leading-normal font-semibold [&>svg]:size-3.5 " + tone}>
    <Icon aria-hidden />{value}
  </Badge>
}
