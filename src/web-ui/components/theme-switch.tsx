import { Contrast } from "lucide-react"

import { useTheme } from "./theme-provider.tsx"
import { Button } from "./button.tsx"

export function ThemeSwitch() {
  const { theme, setTheme } = useTheme()
  const nextTheme = theme === "dark" ? "light" : "dark"
  const label = `Switch to ${nextTheme} theme`

  return <Button type="button" variant="outline" size="icon-sm" aria-label={label} title={label}
    className="shrink-0" onClick={() => setTheme(nextTheme)}>
    <Contrast aria-hidden="true" />
  </Button>
}
