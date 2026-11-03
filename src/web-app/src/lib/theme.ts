export type Theme = "light" | "dark"

const storageKey = "ddd-workspace-theme"

function applyTheme(theme: Theme) {
  document.documentElement.classList.toggle("dark", theme === "dark")
  document.documentElement.style.colorScheme = theme
}

export function initializeTheme() {
  let saved: string | null = null
  try { saved = localStorage.getItem(storageKey) } catch { /* The OS preference still works when browser storage is unavailable. */ }
  const theme = saved === "light" || saved === "dark"
    ? saved
    : window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light"
  applyTheme(theme)
}

export function saveTheme(theme: Theme) {
  applyTheme(theme)
  try { localStorage.setItem(storageKey, theme) } catch { /* Keep the toggle usable when browser storage is unavailable. */ }
}
