import { useState } from "react"
import { Moon, Sun } from "lucide-react"

import { Button } from "@/components/ui/button"
import { saveTheme } from "@/lib/theme"

export function ThemeToggle() {
  const [dark, setDark] = useState(() => document.documentElement.classList.contains("dark"))
  const Icon = dark ? Sun : Moon

  return (
    <Button
      type="button"
      variant="ghost"
      size="icon"
      className="shrink-0"
      aria-label="Toggle day and night mode"
      aria-pressed={dark}
      title={dark ? "Switch to day mode" : "Switch to night mode"}
      onClick={() => {
        saveTheme(dark ? "light" : "dark")
        setDark(!dark)
      }}
    >
      <Icon aria-hidden="true" />
    </Button>
  )
}
