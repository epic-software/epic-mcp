import type { ComponentProps } from "react"
import { Tooltip as TooltipPrimitive } from "radix-ui"
import { cn } from "../utils.ts"

function TooltipProvider({ delayDuration = 350, ...props }: ComponentProps<typeof TooltipPrimitive.Provider>) {
  return <TooltipPrimitive.Provider delayDuration={delayDuration} {...props} />
}

function TooltipContent({ className, sideOffset = 4, ...props }: ComponentProps<typeof TooltipPrimitive.Content>) {
  return <TooltipPrimitive.Portal>
    <TooltipPrimitive.Content sideOffset={sideOffset} data-slot="tooltip-content" data-epic-ui
      className={cn("z-50 max-w-64 rounded-lg bg-foreground px-3 py-1.5 wrap-anywhere text-xs text-background", className)} {...props} />
  </TooltipPrimitive.Portal>
}

export { TooltipProvider, TooltipContent }
export const Tooltip = TooltipPrimitive.Root
export const TooltipTrigger = TooltipPrimitive.Trigger
