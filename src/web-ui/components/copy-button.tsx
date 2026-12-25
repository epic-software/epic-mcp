import { useState } from "react"
import { Check, Copy } from "lucide-react"
import { Button } from "./button.tsx"

export function CopyButton({ text, label, onUnavailable }: { text: string; label: string; onUnavailable?: () => void }) {
  const [feedback, setFeedback] = useState("")
  async function copy() {
    try {
      await navigator.clipboard.writeText(text)
      setFeedback("Copied")
    } catch {
      setFeedback(onUnavailable ? "" : "Copy unavailable")
      onUnavailable?.()
    }
  }
  return (
    <span className="inline-flex items-center gap-1">
      <Button
        type="button"
        variant="ghost"
        size="icon-sm"
        aria-label={label}
        title={label}
        onClick={copy}
      >
        {feedback === "Copied" ? <Check /> : <Copy />}
      </Button>
      <span role="status" className="text-xs text-muted-foreground">
        {feedback}
      </span>
    </span>
  )
}
