import { createContext, useContext, useEffect, useLayoutEffect, useState, type ReactNode } from "react"

import { applyTheme, readThemePreference, resolveTheme, themeStorageKey, writeThemePreference, type Theme } from "@/lib/theme"

const ThemeContext = createContext<{ theme: Theme; setTheme: (theme: Theme) => void } | undefined>(undefined)

export function ThemeProvider({ children, hostTheme }: { children: ReactNode; hostTheme?: Theme }) {
  const [preference, setPreference] = useState(readThemePreference)
  const [systemDark, setSystemDark] = useState(() => window.matchMedia("(prefers-color-scheme: dark)").matches)
  const theme = resolveTheme(preference, hostTheme, systemDark)

  useLayoutEffect(() => applyTheme(theme), [theme])

  useEffect(() => {
    const media = window.matchMedia("(prefers-color-scheme: dark)")
    const update = () => setSystemDark(media.matches)
    update()
    media.addEventListener("change", update)
    const restore = (event: StorageEvent) => {
      if (event.key === themeStorageKey || event.key === null) setPreference(readThemePreference())
    }
    window.addEventListener("storage", restore)
    return () => { media.removeEventListener("change", update); window.removeEventListener("storage", restore) }
  }, [])

  function setTheme(value: Theme) {
    setPreference(value)
    writeThemePreference(value)
  }

  return <ThemeContext.Provider value={{ theme, setTheme }}>{children}</ThemeContext.Provider>
}

export function useTheme() {
  const context = useContext(ThemeContext)
  if (!context) throw new Error("useTheme requires a ThemeProvider.")
  return context
}
