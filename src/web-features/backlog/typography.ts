import { registerBundledFont } from "@epic/web-ui/brand-font"
import regular from "./assets/open-sans-400.woff2?inline"
import semibold from "./assets/open-sans-600.woff2?inline"
import bold from "./assets/open-sans-700.woff2?inline"

export function loadBacklogFonts() {
  const faces = [
    registerBundledFont("Open Sans", regular, "400"),
    registerBundledFont("Open Sans", semibold, "600"),
    registerBundledFont("Open Sans", bold, "700"),
  ]
  return () => {
    for (const face of faces) document.fonts.delete(face)
  }
}
