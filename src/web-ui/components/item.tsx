import type { ComponentProps } from "react"
import { cn } from "../utils"

export function ItemGroup({ className, ...props }: ComponentProps<"div">) {
  return <div role="list" data-slot="item-group" className={cn("flex flex-col", className)} {...props} />
}

export function Item({ className, ...props }: ComponentProps<"div">) {
  return <div role="listitem" data-slot="item" className={cn("flex flex-wrap items-center gap-4 p-4 text-sm", className)} {...props} />
}

export function ItemMedia({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="item-media" className={cn("flex size-8 shrink-0 items-center justify-center self-start rounded-sm border bg-muted [&>svg]:size-4", className)} {...props} />
}

export function ItemContent({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="item-content" className={cn("flex min-w-0 flex-1 flex-col gap-1", className)} {...props} />
}

export function ItemTitle({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="item-title" className={cn("flex items-center gap-2 text-base leading-snug font-semibold", className)} {...props} />
}

export function ItemDescription({ className, ...props }: ComponentProps<"p">) {
  return <p data-slot="item-description" className={cn("wrap-anywhere text-sm text-muted-foreground", className)} {...props} />
}

export function ItemActions({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="item-actions" className={cn("flex flex-wrap items-center gap-2", className)} {...props} />
}
