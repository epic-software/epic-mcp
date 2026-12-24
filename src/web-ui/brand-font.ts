import silkscreen from "./assets/silkscreen-latin-400.woff2?inline"

// MCP app hosts can block font URLs. Register the bundled bytes without a network or data URL request.
export function loadEpicBrandFont() {
  const bytes = Uint8Array.from(atob(silkscreen.split(",")[1]), character => character.charCodeAt(0))
  document.fonts.add(new FontFace("Silkscreen", bytes, { style: "normal", weight: "400", display: "swap" }))
}
