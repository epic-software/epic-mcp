import silkscreen from "./assets/silkscreen-latin-400.woff2?inline"

export function loadEpicBrandFont() {
  const bytes = Uint8Array.from(atob(silkscreen.split(",")[1]), character => character.charCodeAt(0))
  document.fonts.add(new FontFace("Silkscreen", bytes, { style: "normal", weight: "400", display: "swap" }))
}
