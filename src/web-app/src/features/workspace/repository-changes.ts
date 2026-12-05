import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"

export interface ChangesNavigation {
  repositoryId: string
  repositoryName: string
  headCommit: string | null | undefined
  headError?: boolean
  onSelect: () => void
}

export function changesPage(navigation?: ChangesNavigation): { id: string; title: string; breadcrumbs: AppBreadcrumb[] } {
  if (!navigation) return { id: "changes", title: "Changes", breadcrumbs: [{ title: "Changes" }] }
  return { id: "changes", title: "Changes", breadcrumbs: [
    { title: "Changes", onSelect: navigation.onSelect },
    { title: navigation.repositoryName, onSelect: navigation.onSelect },
    { title: navigation.headError ? "Commit unavailable" : navigation.headCommit === undefined ? "Reading commit..." : navigation.headCommit?.slice(0, 8) ?? "No commits yet" },
  ] }
}

export function nextCommitIndex(current: number, key: string, count: number): number {
  if (count === 0) return -1
  if (key === "Home") return 0
  if (key === "End") return count - 1
  if (key === "ArrowUp") return current < 0 ? count - 1 : (current - 1 + count) % count
  return (current + 1) % count
}

export interface PatchRow {
  kind: "hunk" | "addition" | "deletion" | "context" | "annotation"
  text: string
  oldLine?: number
  newLine?: number
}

export function patchRows(text: string): PatchRow[] {
  const rows: PatchRow[] = []
  let inHunk = false
  let oldLine = 0
  let newLine = 0
  for (const line of text.replace(/\r?\n$/, "").split(/\r?\n/)) {
    if (line.startsWith("diff --git ")) { inHunk = false; continue }
    const hunk = /^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/.exec(line)
    if (hunk) {
      oldLine = Number(hunk[1])
      newLine = Number(hunk[3])
      const count = Number(hunk[4] ?? 1)
      const oldCount = Number(hunk[2] ?? 1)
      const label = count === 0 ? oldCount > 1 ? "Deleted lines " + oldLine + " to " + (oldLine + oldCount - 1) : "Deleted line " + oldLine
        : count > 1 ? "Lines " + newLine + " to " + (newLine + count - 1) : "Line " + newLine
      rows.push({ kind: "hunk", text: label })
      inHunk = true
    } else if (inHunk && line.startsWith("+")) rows.push({ kind: "addition", text: line.slice(1), newLine: newLine++ })
    else if (inHunk && line.startsWith("-")) rows.push({ kind: "deletion", text: line.slice(1), oldLine: oldLine++ })
    else if (inHunk && line.startsWith(" ")) rows.push({ kind: "context", text: line.slice(1), oldLine: oldLine++, newLine: newLine++ })
    else if (inHunk && line.startsWith("\\ No newline")) rows.push({ kind: "annotation", text: "No newline at end of file" })
  }
  return rows
}
