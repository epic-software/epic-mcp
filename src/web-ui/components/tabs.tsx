import * as React from "react"
import { Tabs as TabsPrimitive } from "radix-ui"

import { cn } from "../utils.ts"

export const reviewTabListClass =
  "flex-wrap justify-start gap-x-1 gap-y-2 rounded-none border-0 bg-transparent p-0 pb-1"
export const reviewTabClass =
  "relative shrink-0 text-sm data-[state=active]:bg-transparent data-[state=active]:text-primary data-[state=active]:shadow-none after:absolute after:inset-x-0 after:-bottom-1 after:h-0.5 after:rounded-full data-[state=active]:after:bg-primary"
export const reviewTabCountClass = "rounded bg-muted px-1.5 text-[10px]"

function Tabs({ className, ...props }: React.ComponentProps<typeof TabsPrimitive.Root>) {
  return <TabsPrimitive.Root data-slot="tabs" className={cn("flex min-w-0 flex-col gap-4", className)} {...props} />
}

function TabsList({ className, ...props }: React.ComponentProps<typeof TabsPrimitive.List>) {
  return <TabsPrimitive.List data-slot="tabs-list" className={cn("inline-flex w-fit max-w-full items-center gap-1 rounded-xl bg-muted p-1.5", className)} {...props} />
}

function TabsTrigger({ className, ...props }: React.ComponentProps<typeof TabsPrimitive.Trigger>) {
  return <TabsPrimitive.Trigger data-slot="tabs-trigger" className={cn("inline-flex min-w-0 cursor-pointer items-center justify-center gap-1.5 rounded-lg px-3 py-2 text-[13px] leading-5 font-medium whitespace-nowrap text-muted-foreground outline-none transition-colors hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring disabled:pointer-events-none disabled:opacity-50 data-[state=active]:bg-card data-[state=active]:text-foreground data-[state=active]:shadow-[inset_0_0_0_1px_var(--border)] [&_svg]:size-3.5 [&_svg]:shrink-0", className)} {...props} />
}

function TabsContent({ className, ...props }: React.ComponentProps<typeof TabsPrimitive.Content>) {
  return <TabsPrimitive.Content data-slot="tabs-content" className={cn("min-w-0 outline-none focus-visible:ring-2 focus-visible:ring-ring", className)} {...props} />
}

export { Tabs, TabsContent, TabsList, TabsTrigger }
