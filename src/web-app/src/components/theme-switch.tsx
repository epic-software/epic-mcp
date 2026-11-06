import { Moon, Sun } from "lucide-react"

import { useTheme } from "@/components/theme-provider"
import { Button } from "@/components/ui/button"

export function ThemeSwitch() {
  const { theme, setTheme } = useTheme()
  const nextTheme = theme === "dark" ? "light" : "dark"
  const label = `Switch to ${nextTheme} theme`
  const Icon = nextTheme === "light" ? Sun : Moon

  return <Button type="button" variant="ghost" size="icon-sm" aria-label={label} title={label}
    className="shrink-0" onClick={() => setTheme(nextTheme)}>
    <Icon aria-hidden="true" />
  </Button>
}
