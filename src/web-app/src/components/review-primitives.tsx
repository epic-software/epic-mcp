import { useMemo, useState } from "react"
import {
  Check,
  ChevronDown,
  Copy,
  FileCode2,
  ShieldAlert,
  TriangleAlert,
  CircleAlert,
  Info,
} from "lucide-react"

import { highlightCode } from "@/lib/code-highlighting"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import {
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger,
} from "@/components/ui/collapsible"
import type {
  CodeExcerptViewModel,
  ConcernContentRevisionViewModel,
  PublicationStatus,
  SeverityTone,
} from "@/viewmodels/findings"
import { cn } from "@/lib/utils"

export const severityClasses: Record<SeverityTone, string> = {
  critical:
    "border-red-200/70 bg-red-50 text-red-800 dark:border-red-900/60 dark:bg-red-950/40 dark:text-red-200",
  high: "border-orange-200/70 bg-orange-50 text-orange-900 dark:border-orange-900/60 dark:bg-orange-950/35 dark:text-orange-200",
  medium:
    "border-amber-200/70 bg-amber-50 text-amber-900 dark:border-amber-900/60 dark:bg-amber-950/30 dark:text-amber-200",
  low: "border-blue-200/70 bg-blue-50 text-blue-800 dark:border-blue-900/60 dark:bg-blue-950/40 dark:text-blue-200",
  neutral: "border-border bg-muted text-muted-foreground",
}

export function SeverityIcon({ tone }: { tone: SeverityTone }) {
  const Icon =
    tone === "critical"
      ? ShieldAlert
      : tone === "high"
        ? TriangleAlert
        : tone === "medium"
          ? CircleAlert
          : Info
  return <Icon className="size-3.5 shrink-0" aria-hidden="true" />
}

export function SeverityBadge({
  severity,
}: {
  severity: ConcernContentRevisionViewModel["severity"]
}) {
  return (
    <Badge
      variant="outline"
      className={cn(
        "rounded-[5px] font-normal",
        severityClasses[severity.tone],
      )}
    >
      <SeverityIcon tone={severity.tone} />
      {severity.label}
    </Badge>
  )
}

export function PublicationBadge({ status }: { status: PublicationStatus }) {
  return (
    <span className="inline-flex items-center gap-1.5 text-xs text-muted-foreground">
      <span
        aria-hidden="true"
        className={cn(
          "size-1.5 rounded-full",
          status === "Posted"
            ? "bg-emerald-600 dark:bg-emerald-400"
            : status === "History unavailable"
              ? "bg-amber-600 dark:bg-amber-400"
              : "bg-muted-foreground/60",
        )}
      />
      {status}
    </span>
  )
}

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

export function CodeExcerpt({ excerpt }: { excerpt: CodeExcerptViewModel }) {
  const tokens = useMemo(() => highlightCode(excerpt.path, excerpt.language, excerpt.lines), [excerpt])
  return (
    <section
      aria-label={`Source code: ${excerpt.path}`}
      className="min-w-0 overflow-hidden rounded-xl border bg-card shadow-xs"
    >
      <div className="flex min-w-0 items-center gap-3 border-b px-4 py-2">
        <FileCode2
          className="size-4 shrink-0 text-muted-foreground"
          aria-hidden="true"
        />
        <span
          className="min-w-0 flex-1 truncate font-mono text-xs font-semibold"
          title={excerpt.path}
        >
          {excerpt.path.split("/").at(-1)}{excerpt.sourceLines && `:${excerpt.sourceLines}`}
        </span>
        <span className="text-[10px] text-muted-foreground">
          {excerpt.language}
        </span>
        <CopyButton
          text={excerpt.lines.join("\r\n")}
          label={`Copy ${excerpt.path}`}
        />
      </div>
      {excerpt.repositoryKey && <p className="px-4 py-2 text-xs text-muted-foreground">Source: {excerpt.repositoryKey} / {excerpt.commit ?? "Commit not supplied"}. {excerpt.firstLine === null ? "Line numbers unknown." : ""}</p>}
      <div
        tabIndex={0}
        role="region"
        aria-label={`Scrollable code: ${excerpt.path}`}
        className="max-h-[40rem] overflow-auto bg-code-background text-code-foreground outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"
      >
        <pre className="min-w-max py-3.5 font-mono text-xs leading-6">
          <code className="epic-source-code">
            {excerpt.lines.map((line, index) => (
              <span
                key={index}
                className={cn(
                  "flex border-l-2 border-transparent pr-5",
                  excerpt.firstLine !== null && excerpt.highlightedLines.includes(excerpt.firstLine + index) && "border-code-highlight bg-code-highlight/10",
                )}
              >
                <span
                  aria-hidden="true"
                  className="w-[54px] shrink-0 pr-4 text-right text-code-gutter"
                >
                  {excerpt.firstLine === null ? "" : excerpt.firstLine + index}
                </span>
                <span>{line ? tokens[index]?.map((token, tokenIndex) => (
                  <span key={tokenIndex} className={token.className}>{token.text}</span>
                )) : " "}</span>
                {"\n"}
              </span>
            ))}
          </code>
        </pre>
      </div>
    </section>
  )
}

export function EmptyEvidence({ children }: { children: React.ReactNode }) {
  return (
    <p className="rounded-lg border border-dashed bg-muted/20 p-5 text-sm leading-6 text-muted-foreground">
      {children}
    </p>
  )
}

export function RecordDetails({ children }: { children: React.ReactNode }) {
  return (
    <Collapsible className="border-t pt-4">
      <CollapsibleTrigger asChild>
        <Button
          variant="ghost"
          size="sm"
          className="group -ml-2 text-xs text-muted-foreground"
        >
          <ChevronDown
            aria-hidden="true"
            className="transition-transform group-data-[state=open]:rotate-180"
          />
          Record details
        </Button>
      </CollapsibleTrigger>
      <CollapsibleContent className="space-y-4 pt-4">
        {children}
      </CollapsibleContent>
    </Collapsible>
  )
}
