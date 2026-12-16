// Draw the bundled Silkscreen glyphs inline so the MCP host does not need to load a font.
export function EpicWordmark({ label, className }: { label?: string; className?: string }) {
  return <svg width="65" height="26" viewBox="0 0 2000 800" fill="currentColor" className={className}
    role={label ? "img" : undefined} aria-label={label} aria-hidden={label ? undefined : true}>
    <path fillRule="evenodd" d="M100 212h300v100H200v100h200v100H200v100h200v100H100z M600 212h300v100h100v100H900v100H700v200H600z M700 312v100h196V312z M1200 212h100v500h-100z M1600 212h200v100h100v100h-100V312h-200v300h200V512h100v100h-100v100h-200V612h-100V312h100z" />
  </svg>
}
