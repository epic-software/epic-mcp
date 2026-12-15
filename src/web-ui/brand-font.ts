import silkscreen from "./assets/silkscreen-latin-400.woff2?inline"

// MCP app hosts can block font URLs. Register the bundled bytes without a network or data URL request.
export function registerBundledFont(family: string, source: string, weight: string) {
  const bytes = Uint8Array.from(atob(source.split(",")[1]), character => character.charCodeAt(0))
  const face = new FontFace(family, bytes, { style: "normal", weight, display: "swap" })
  document.fonts.add(face)
  return face
}

export function loadEpicBrandFont() {
  registerBundledFont("Silkscreen", silkscreen, "400")
}
