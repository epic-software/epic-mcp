export type Theme = "light" | "dark"
export type ThemePreference = Theme | "system"

export const themeStorageKey = "epic-ui-theme"
type ThemeStorage = Pick<Storage, "getItem" | "setItem">
const browserStorage = () => window.localStorage

export function isTheme(value: unknown): value is Theme {
  return value === "light" || value === "dark"
}

export function readThemePreference(getStorage: () => ThemeStorage = browserStorage): ThemePreference {
  try {
    const value = getStorage().getItem(themeStorageKey)
    return isTheme(value) ? value : "system"
  } catch {
    // Opaque MCP app origins can deny access to browser storage.
    return "system"
  }
}

export function writeThemePreference(theme: Theme, getStorage: () => ThemeStorage = browserStorage): void {
  try { getStorage().setItem(themeStorageKey, theme) }
  catch { /* Keep the current session usable when persistence is unavailable. */ }
}

export function resolveTheme(preference: ThemePreference, hostTheme: Theme | undefined, systemDark: boolean): Theme {
  return preference === "system" ? hostTheme ?? (systemDark ? "dark" : "light") : preference
}

export function applyTheme(theme: Theme, root: HTMLElement = document.documentElement): void {
  root.classList.toggle("dark", theme === "dark")
  root.dataset.theme = theme
  root.style.colorScheme = theme
}

export function initializeTheme(): void {
  applyTheme(resolveTheme(readThemePreference(), undefined, window.matchMedia("(prefers-color-scheme: dark)").matches))
}
