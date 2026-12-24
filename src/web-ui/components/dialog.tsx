"use client"

import * as React from "react"
import { cn } from "../utils.ts"
import { useAccent } from "./accent-scope.tsx"
import { XIcon } from "lucide-react"
import { Dialog as DialogPrimitive } from "radix-ui"

import { Button, buttonVariants } from "./button.tsx"
import { DraftInteractionLocked } from "../chrome/leave-guard.tsx"

function Dialog({
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Root>) {
  return <DialogPrimitive.Root data-slot="dialog" {...props} />
}

function DialogTrigger({
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Trigger>) {
  return <DialogPrimitive.Trigger data-slot="dialog-trigger" {...props} />
}

function DialogPortal({
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Portal>) {
  return <DialogPrimitive.Portal data-slot="dialog-portal" {...props} />
}

function DialogClose({
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Close>) {
  return <DialogPrimitive.Close data-slot="dialog-close" {...props} />
}

function DialogOverlay({
  className,
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Overlay>) {
  return (
    <DialogPrimitive.Overlay
      data-slot="dialog-overlay"
      data-epic-ui
      className={cn(
        "fixed inset-0 z-50 bg-(--overlay)",
        className
      )}
      {...props}
    />
  )
}

/**
 * Radix gives the focus back to the trigger of a dialog. A dialog that a page opens by itself has none, and its focus
 * would be lost. So the content remembers what had the focus when it opened, and gives it back when it closes.
 */
function DialogContent({
  className,
  children,
  showCloseButton = true,
  onOpenAutoFocus,
  onCloseAutoFocus,
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Content> & {
  showCloseButton?: boolean
}) {
  const locked = React.useContext(DraftInteractionLocked)
  const opener = React.useRef<Element>(null)
  function rememberFocus(event: Event) {
    // Before the handler of the caller, which can move the focus into the dialog.
    opener.current = document.activeElement
    onOpenAutoFocus?.(event)
  }
  function returnFocus(event: Event) {
    onCloseAutoFocus?.(event)
    const element = opener.current
    opener.current = null
    if (event.defaultPrevented || !(element instanceof HTMLElement) || !element.isConnected || element === document.body) return
    // A person who is somewhere else already, which a dialog that is not modal allows, stays there.
    if (document.activeElement && document.activeElement !== document.body) return
    element.focus()
    // An element that cannot take the focus now, such as a disabled button, leaves it to Radix.
    if (document.activeElement === element) event.preventDefault()
  }
  const accent = useAccent()
  return (
    <DialogPortal data-slot="dialog-portal">
      <DialogOverlay />
      <DialogPrimitive.Content
        inert={locked}
        data-slot="dialog-content"
        data-epic-ui
        data-accent={accent}
        className={cn(
          "fixed top-[50%] left-[50%] z-50 grid max-h-[calc(100svh-2rem)] w-full max-w-[calc(100%-2rem)] translate-x-[-50%] translate-y-[-50%] gap-4 overflow-y-auto rounded-2xl border bg-card p-6 text-card-foreground outline-none sm:max-w-lg",
          // The panel of the portal: a violet tint at the top right and the deep shadow.
          "bg-[image:radial-gradient(ellipse_75%_180px_at_90%_0,color-mix(in_srgb,var(--violet)_7%,transparent),transparent)] shadow-[inset_0_1px_color-mix(in_srgb,white_6%,transparent),0_18px_54px_-24px_#020b1a38]",
          className
        )}
        {...props}
        onOpenAutoFocus={rememberFocus}
        onCloseAutoFocus={returnFocus}
      >
        {children}
        {showCloseButton && (
          <DialogPrimitive.Close
            data-slot="dialog-close"
            className={cn(buttonVariants({ variant: "ghost", size: "icon" }), "absolute top-3 right-3")}
          >
            <XIcon />
            <span className="sr-only">Close</span>
          </DialogPrimitive.Close>
        )}
      </DialogPrimitive.Content>
    </DialogPortal>
  )
}

function DialogHeader({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="dialog-header"
      className={cn("flex flex-col gap-2", className)}
      {...props}
    />
  )
}

function DialogFooter({
  className,
  showCloseButton = false,
  children,
  ...props
}: React.ComponentProps<"div"> & {
  showCloseButton?: boolean
}) {
  return (
    <div
      data-slot="dialog-footer"
      className={cn(
        "flex flex-wrap justify-end gap-2 pt-2",
        className
      )}
      {...props}
    >
      {children}
      {showCloseButton && (
        <DialogPrimitive.Close asChild>
          <Button variant="outline">Close</Button>
        </DialogPrimitive.Close>
      )}
    </div>
  )
}

function DialogTitle({
  className,
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Title>) {
  return (
    <DialogPrimitive.Title
      data-slot="dialog-title"
      className={cn("pr-8 text-lg font-semibold tracking-tight", className)}
      {...props}
    />
  )
}

function DialogDescription({
  className,
  ...props
}: React.ComponentProps<typeof DialogPrimitive.Description>) {
  return (
    <DialogPrimitive.Description
      data-slot="dialog-description"
      className={cn("text-sm leading-6 text-muted-foreground", className)}
      {...props}
    />
  )
}

export {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogOverlay,
  DialogPortal,
  DialogTitle,
  DialogTrigger,
}
