import { Contrast } from "lucide-react"

import { useTheme } from "./theme-provider"
import { Button } from "./button"

export function ThemeSwitch() {
  const { theme, setTheme } = useTheme()
  const nextTheme = theme === "dark" ? "light" : "dark"
  const label = `Switch to ${nextTheme} theme`

  return <Button type="button" variant="ghost" size="icon-sm" aria-label={label} title={label}
    className="shrink-0" onClick={() => setTheme(nextTheme)}>
    <Contrast aria-hidden="true" />
  </Button>
}
