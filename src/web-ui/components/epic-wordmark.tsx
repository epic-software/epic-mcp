import { cn } from "../utils.ts"

/** The flask that stands beside the name. */
export function EpicFlask({ className }: { className?: string }) {
  return <svg aria-hidden="true" viewBox="0 0 24 30" className={cn("h-7.5 w-6 shrink-0", className)} shapeRendering="crispEdges">
    <path fill="#1c1b36" d="M7 9h10v4h-2v4h2v3h2v3h2v5h-2v1H5v-1H3v-5h2v-3h2v-3h2v-4H7z" />
    <path fill="#a5a8e9" d="M8 10h8v2h-3v6h3v3h2v3h2v3h-2v1H6v-1H4v-3h2v-3h2v-3h3v-6H8z" />
    <path fill="#edf0ff" d="M9 10h6v1h-3v7h3v2h-4v1H8v-2h2v-8H9z" />
    <path fill="#55c6f2" d="M9 21h7v2h2v2h1v2H5v-2h2v-2h2z" />
    <path fill="#25284a" d="M7 23h3v4H7zm4-2h3v6h-3zm4-1h3v7h-3z" />
    <path fill="#b6f0ff" d="M8 24h1v2H8z" />
    <path fill="#9ef6b9" d="M12 22h1v4h-1zM11 7h2v2h-2z" />
    <path fill="#f9da79" d="M16 21h1v5h-1zM16 5h2v2h-2z" />
    <path fill="#73d4ff" d="M11 2h3v3h-3zM7 6h2v2H7z" />
    <path fill="#c3ecff" d="M12 2h1v1h-1zM8 22h1v1H8z" />
  </svg>
}

// Draw the bundled Silkscreen glyphs inline so the MCP host does not need to load a font.
export function EpicWordmark({ label }: { label?: string }) {
  return <svg width="65" height="26" viewBox="0 0 2000 800" fill="currentColor"
    role={label ? "img" : undefined} aria-label={label} aria-hidden={label ? undefined : true}>
    <path fillRule="evenodd" d="M100 212h300v100H200v100h200v100H200v100h200v100H100z M600 212h300v100h100v100H900v100H700v200H600z M700 312v100h196V312z M1200 212h100v500h-100z M1600 212h200v100h100v100h-100V312h-200v300h200V512h100v100h-100v100h-200V612h-100V312h100z" />
  </svg>
}
