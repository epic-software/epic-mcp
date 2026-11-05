import { useId } from "react"
import { Moon, Sun } from "lucide-react"

import { useTheme } from "@/components/theme-provider"
import { Label } from "@/components/ui/label"
import { Switch } from "@/components/ui/switch"
import { cn } from "@/lib/utils"

export function ThemeSwitch() {
  const id = useId()
  const { theme, setTheme } = useTheme()

  return <div className="flex shrink-0 items-center gap-2">
    <Sun aria-hidden="true" className={cn("size-4", theme === "light" ? "text-foreground" : "text-muted-foreground")} />
    <Label htmlFor={id} className="sr-only">Dark mode</Label>
    <Switch id={id} checked={theme === "dark"} onCheckedChange={checked => setTheme(checked ? "dark" : "light")}
      title={theme === "dark" ? "Switch to light theme" : "Switch to dark theme"} />
    <Moon aria-hidden="true" className={cn("size-4", theme === "dark" ? "text-foreground" : "text-muted-foreground")} />
  </div>
}
