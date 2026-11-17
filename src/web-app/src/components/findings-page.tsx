import { ReviewDecisionConflict } from "@/lib/review-feed"
import { ReviewDecisionRejected } from "@/lib/review-gateway"
import { FindingQuickview } from "@/components/finding-quickview"
import { ChainDetails, CitationDetails, ReproductionDetails } from "@/components/review-evidence"
import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FlagVerdict, FlagDecisionReceipt, FlagDecisionAttempts } from "@/lib/review-contracts"
import { useEffect, useRef, useState, type Dispatch, type SetStateAction } from "react"
import {
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronsDownUp,
  ChevronsUpDown,
  CircleDot,
  Eye,
  Filter,
  GitPullRequest,
  MessageSquare,
  Search,
  SlidersHorizontal,
  X,
} from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from "@/components/ui/popover"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  Sheet,
  SheetClose,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabCountClass, reviewTabListClass } from "@/components/ui/tabs"
import {
  ConcernSummary,
  ReviewComment,
} from "@/components/finding-detail-page"
import {
  PublicationBadge,
  SeverityBadge,
  SeverityIcon,
  severityClasses,
} from "@/components/review-primitives"
import {
  canDecideFlag,
  collectionHref,
  emptyReviewFilters,
  filterReviewRows,
  findingHref,
  formatReviewDate,
  formatReviewTimestamp,
  groupReviewRows,
  findingDetail,
  primaryCodeExcerpt,
  reviewRows,
  reviewPublicationStatus,
} from "@/lib/finding-navigation"
import { cn } from "@/lib/utils"
import type {
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

const collections: { value: ReviewCollection; label: string }[] = [
  { value: "flags", label: "Flags" },
  { value: "findings", label: "Findings" },
  { value: "archive", label: "Archive" },
]

function FilterSelect({
  label,
  value,
  onChange,
  options,
}: {
  label: string
  value: string
  onChange: (value: string) => void
  options: { value: string; label: string }[]
}) {
  return (
    <div className="grid gap-2">
      <Label>{label}</Label>
      <Select
        value={value || "all"}
        onValueChange={(next) => onChange(next === "all" ? "" : next)}
      >
        <SelectTrigger aria-label={label} className="w-full">
          <SelectValue />
        </SelectTrigger>
        <SelectContent position="popper" align="start">
          <SelectItem value="all">All</SelectItem>
          {options.map((option) => (
            <SelectItem key={option.value} value={option.value}>
              {option.label}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  )
}

export function FindingsPage({
  model,
  collection,
  filters,
  setFilters,
  onDecideFlag,
  onReadDetail,
  openLink,
  onPostComment,
  onReadIssueTarget,
  onOpenIssue,
  decisionAttempts = {},
}: {
  model: ReviewWorkspaceViewModel
  collection: ReviewCollection
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  onDecideFlag: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
  onReadDetail: (kind: "Finding" | "Flag", id: string, signal?: AbortSignal) => Promise<void>
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
  onReadIssueTarget: (findingId: string) => Promise<FindingIssueTarget>
  onOpenIssue: (command: OpenFindingIssue) => Promise<FindingIssueReceipt>
  decisionAttempts?: FlagDecisionAttempts
}) {
  const [grouping, setGrouping] = useState<ReviewGrouping>("severity")
  const [columns, setColumns] = useState({
    location: true,
    category: true,
    reporter: true,
  })
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [quickview, setQuickview] = useState<{
    id: string
    kind: ReviewRowViewModel["kind"]
    mode: "summary" | "comment" | "issue"
  } | null>(null)
  const [detailError, setDetailError] = useState("")
  useEffect(() => {
    if (!quickview) return
    const controller = new AbortController()
    setDetailError("")
    void onReadDetail(quickview.kind, quickview.id, controller.signal).catch(error => {
      if (!controller.signal.aborted) setDetailError(error instanceof Error ? error.message : "Could not load evidence.")
    })
    return () => controller.abort()
  }, [quickview?.kind, quickview?.id, onReadDetail])
  const [savingDecision, setSavingDecision] = useState(false)
  const [decisionError, setDecisionError] = useState("")
  const searchRef = useRef<HTMLInputElement>(null)
  const rows = reviewRows(model, collection)
  const filtered = filterReviewRows(rows, filters)
  const groups = groupReviewRows(filtered, grouping)
  const allCollapsed =
    groups.length > 0 && groups.every((group) => collapsed.has(group.key))
  const orderedRows = groups.flatMap((group) => group.rows)
  const selectedRow = orderedRows.find((row) => row.id === quickview?.id && row.kind === quickview.kind)
  const selectedDetail = selectedRow?.kind === "Finding" ? findingDetail(model, selectedRow.id) : null
  const navigationRows = orderedRows.filter(row => row.kind === selectedRow?.kind)
  const recordLabel = selectedRow?.kind === "Flag" ? "flag" : "finding"
  const selectedPosition = navigationRows.findIndex(row => row === selectedRow)
  const previousRow = navigationRows[selectedPosition - 1]
  const nextRow = selectedPosition >= 0 ? navigationRows[selectedPosition + 1] : undefined
  const activeFilters = [
    filters.severity,
    filters.repositoryId,
    filters.publication,
    filters.pullRequestNumber,
  ].filter(Boolean).length
  const totalColumns = 3 + Object.values(columns).filter(Boolean).length
  const repositories = [
    ...new Map(
      rows.map((row) => [
        row.owner.repositoryId,
        { value: row.owner.repositoryId, label: row.owner.repositoryName },
      ]),
    ).values(),
  ]
  const severities = [
    ...new Set(rows.map((row) => row.content.severity.label)),
  ].map((value) => ({ value, label: value }))
  function changeFilter(key: keyof ReviewFilters, value: string) {
    setFilters((current) => ({ ...current, [key]: value }))
  }
  function toggleGroup(key: string) {
    setCollapsed((current) => {
      const next = new Set(current)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }
  function openRow(row: ReviewRowViewModel) {
    setDecisionError("")
    setQuickview({ id: row.id, kind: row.kind, mode: "summary" })
  }
  async function decideFlag(verdict: FlagVerdict) {
    if (!selectedRow || savingDecision) return
    const attempt = decisionAttempts[selectedRow.id]
    if (attempt ? attempt.verdict !== verdict : !canDecideFlag(selectedRow, false, detailError)) return
    setSavingDecision(true)
    setDecisionError("")
    try {
      await onDecideFlag(selectedRow.id, verdict, attempt?.expectedRevisionId ?? selectedRow.content.id)
      setQuickview(null)
    } catch (error) {
      setDecisionError(error instanceof ReviewDecisionConflict ? "This Flag already has a saved or pending decision. Refresh reviews."
        : error instanceof Error ? error.message : "Could not save the Flag decision.")
      if (error instanceof ReviewDecisionRejected) {
        try { await onReadDetail("Flag", selectedRow.id) }
        catch { setDetailError("Could not reload Flag evidence. Reopen the Flag before deciding.") }
      }
    } finally {
      setSavingDecision(false)
    }
  }

  const collectionLabel = collections.find(
    (item) => item.value === collection,
  )!.label
  return (
    <div className="mx-auto w-full min-w-0 max-w-[1600px] space-y-6 px-4 py-6 sm:px-8 lg:px-12">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="space-y-2">
          <h1 className="flex items-center gap-3 text-3xl leading-tight font-semibold tracking-tight">
            {collectionLabel}
            <Badge variant="secondary" className="rounded-md font-normal">
              {rows.length}
            </Badge>
          </h1>
          <p className="text-xs text-muted-foreground">
            {repositories.length === 1
              ? repositories[0].label
              : "All repositories"}
            <span className="px-2" aria-hidden="true">
              /
            </span>
            Repository review
          </p>
        </div>
      </div>
      <Tabs
        value={collection}
        onValueChange={(value) => {
          setFilters(emptyReviewFilters)
          setCollapsed(new Set())
          window.location.hash = collectionHref(value as ReviewCollection)
        }}
        className="gap-4"
      >
        <TabsList
          aria-label="Finding collections"
          className={reviewTabListClass}
        >
          {collections.map((item) => (
            <TabsTrigger
              key={item.value}
              value={item.value}
              className={reviewTabClass}
            >
              {item.label}
              <span className={reviewTabCountClass}>
                {reviewRows(model, item.value).length}
              </span>
            </TabsTrigger>
          ))}
        </TabsList>
        <TabsContent value={collection} className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="relative w-full sm:max-w-sm">
              <Search
                aria-hidden="true"
                className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground"
              />
              <Input
                ref={searchRef}
                type="search"
                aria-label="Search findings"
                placeholder="Search findings..."
                value={filters.query}
                onChange={(event) => changeFilter("query", event.target.value)}
                className="pl-9"
              />
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <Popover>
                <PopoverTrigger asChild>
                  <Button variant="outline" size="sm">
                    <Filter />
                    Filters
                    {activeFilters > 0 && (
                      <Badge variant="secondary">{activeFilters}</Badge>
                    )}
                  </Button>
                </PopoverTrigger>
                <PopoverContent
                  align="end"
                  collisionPadding={8}
                  className="max-h-(--radix-popover-content-available-height) w-72 max-w-[calc(100vw-2rem)] space-y-4 overflow-y-auto"
                >
                  <h2 className="text-sm font-semibold">
                    Filter {collectionLabel.toLowerCase()}
                  </h2>
                  <FilterSelect
                    label="Severity"
                    value={filters.severity}
                    onChange={(value) => changeFilter("severity", value)}
                    options={severities}
                  />
                  <FilterSelect
                    label="Repository"
                    value={filters.repositoryId}
                    onChange={(value) => changeFilter("repositoryId", value)}
                    options={repositories}
                  />
                  <div className="grid gap-2">
                    <Label htmlFor="review-pr-number">PR number</Label>
                    <Input id="review-pr-number" inputMode="numeric" placeholder="e.g. 7600"
                      value={filters.pullRequestNumber}
                      onChange={(event) => changeFilter("pullRequestNumber", event.target.value)} />
                  </div>
                  {collection !== "flags" && (
                    <FilterSelect
                      label="Publication"
                      value={filters.publication}
                      onChange={(value) => changeFilter("publication", value)}
                      options={["Not posted", "Posted", "Needs linking"].map(
                        (value) => ({ value, label: value }),
                      )}
                    />
                  )}
                  <Button
                    variant="outline"
                    size="sm"
                    onClick={() => setFilters(emptyReviewFilters)}
                  >
                    Clear filters
                  </Button>
                </PopoverContent>
              </Popover>
              <DropdownMenu>
                <DropdownMenuTrigger asChild>
                  <Button variant="outline" size="sm">
                    <SlidersHorizontal />
                    View
                  </Button>
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end">
                  <DropdownMenuLabel>Group by</DropdownMenuLabel>
                  <DropdownMenuRadioGroup
                    value={grouping}
                    onValueChange={(value) => {
                      setGrouping(value as ReviewGrouping)
                      setCollapsed(new Set())
                    }}
                  >
                    {[
                      ["severity", "Severity"],
                      ["repository", "Repository"],
                      ["none", "None"],
                    ].map(([value, label]) => (
                      <DropdownMenuRadioItem key={value} value={value}>
                        {label}
                      </DropdownMenuRadioItem>
                    ))}
                  </DropdownMenuRadioGroup>
                  <DropdownMenuSeparator />
                  <DropdownMenuLabel>Columns</DropdownMenuLabel>
                  {(
                    [
                      ["location", "Location"],
                      ["category", "Category draft"],
                      ["reporter", "Reporter"],
                    ] as const
                  ).map(([key, label]) => (
                    <DropdownMenuCheckboxItem
                      key={key}
                      checked={columns[key]}
                      onSelect={(event) => event.preventDefault()}
                      onCheckedChange={(checked) =>
                        setColumns((current) => ({
                          ...current,
                          [key]: checked,
                        }))
                      }
                    >
                      {label}
                    </DropdownMenuCheckboxItem>
                  ))}
                </DropdownMenuContent>
              </DropdownMenu>
              <Button
                variant="ghost"
                size="sm"
                disabled={groups.length === 0}
                onClick={() =>
                  setCollapsed(
                    allCollapsed
                      ? new Set()
                      : new Set(groups.map((group) => group.key)),
                  )
                }
              >
                {allCollapsed ? <ChevronsUpDown /> : <ChevronsDownUp />}
                {allCollapsed ? "Expand all" : "Collapse all"}
              </Button>
            </div>
          </div>
          <p role="status" className="text-xs text-muted-foreground">
            {`${filtered.length} of ${rows.length} ${collection === "flags" ? "flags" : collection === "archive" ? "records" : "findings"} in ${groups.length} ${groups.length === 1 ? "group" : "groups"}`}
          </p>
          {filtered.length === 0 ? (
            <div className="flex min-h-56 flex-col items-center justify-center gap-3 rounded-lg border border-dashed p-6 text-center">
              <Search
                className="size-6 text-muted-foreground"
                aria-hidden="true"
              />
              <h2 className="text-sm font-semibold">
                {rows.length === 0
                  ? `No ${collectionLabel.toLowerCase()} yet`
                  : "No matching records"}
              </h2>
              <p className="text-sm text-muted-foreground">
                {rows.length === 0
                  ? "This collection is empty."
                  : "Try another search or clear the filters."}
              </p>
              {rows.length > 0 && (
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => {
                    setFilters(emptyReviewFilters)
                    searchRef.current?.focus()
                  }}
                >
                  Clear search and filters
                </Button>
              )}
            </div>
          ) : (
            <Table
              aria-label={collectionLabel}
              className="min-w-[1040px] table-fixed"
              containerProps={{
                role: "region",
                "aria-label": `${collectionLabel} table, scroll horizontally for all columns`,
                tabIndex: 0,
                className: "min-w-0 rounded-lg border bg-card outline-none focus-visible:ring-2 focus-visible:ring-ring",
              }}
            >
                <TableHeader>
                  <TableRow className="hover:bg-transparent">
                    <TableHead className="w-32 pl-4">
                      {collection === "flags" ? "Flag" : collection === "archive" ? "Record" : "Finding"}
                    </TableHead>
                    <TableHead>Description</TableHead>
                    {columns.location && (
                      <TableHead className="w-44">Location</TableHead>
                    )}
                    {columns.category && (
                      <TableHead className="w-36">Category draft</TableHead>
                    )}
                    {columns.reporter && (
                      <TableHead className="w-36">Reporter</TableHead>
                    )}
                    <TableHead className="w-32 text-right pr-4">
                      Actions
                    </TableHead>
                  </TableRow>
                </TableHeader>
                {groups.map((group) => (
                  <TableBody key={group.key}>
                    <TableRow className="hover:bg-transparent">
                      <TableCell
                        colSpan={totalColumns}
                        className="border-y bg-muted/40 px-0 py-0"
                      >
                        <Button
                          variant="ghost"
                          className="h-10 w-full justify-start rounded-none px-4 text-xs hover:bg-black/5 dark:hover:bg-white/5"
                          aria-expanded={!collapsed.has(group.key)}

                          onClick={() => toggleGroup(group.key)}
                        >
                          {collapsed.has(group.key) ? (
                            <ChevronRight className="size-3.5" />
                          ) : (
                            <ChevronDown className="size-3.5" />
                          )}
                          <SeverityIcon tone={group.tone} />
                          <span>{group.label}</span>
                          <Badge
                            variant="outline"
                            className={cn("rounded-sm px-1.5 py-0 font-mono text-[10px]", severityClasses[group.tone])}
                          >
                            {group.rows.length}
                          </Badge>
                          <span className="ml-auto font-normal opacity-75">
                            {
                              group.rows.filter(
                                (row) =>
                                  reviewPublicationStatus(row) === "Posted",
                              ).length
                            }{" "}
                            posted
                          </span>
                        </Button>
                      </TableCell>
                    </TableRow>
                    {!collapsed.has(group.key) &&
                      group.rows.map((row) => {
                        const excerpt = primaryCodeExcerpt(row.content)
                        const lines = excerpt?.highlightedLineLabel || excerpt?.sourceLines || row.remark?.lineLabel
                        return <TableRow
                          key={`${row.kind}:${row.id}`}
                          className="hover:bg-muted/20"
                        >
                          <TableCell className="space-y-2 px-4 py-5 align-top whitespace-normal">
                            <div>
                              {row.kind === "Finding" ? (
                                <Button
                                  asChild
                                  variant="link"
                                  className="h-auto max-w-full justify-start p-0 text-left font-mono text-xs font-semibold whitespace-normal wrap-anywhere text-foreground"
                                >
                                  <a href={findingHref(row.id)}>{row.displayId ?? row.id}</a>
                                </Button>
                              ) : (
                                <Button
                                  variant="link"
                                  className="h-auto max-w-full justify-start p-0 text-left font-mono text-xs font-semibold whitespace-normal wrap-anywhere text-foreground"
                                  onClick={() => openRow(row)}
                                >
                                  {row.displayId ?? row.id}
                                </Button>
                              )}
                            </div>
                            {reviewPublicationStatus(row) !== "Not posted" && (
                              <PublicationBadge
                                status={reviewPublicationStatus(row)}
                              />
                            )}
                            {(row.hasOpenedIssue || row.issuePublications?.some(issue => issue.status === "Opened")) && <Badge variant="outline" className="gap-1 rounded-sm text-[10px] font-normal" aria-label="GitHub issue opened"><CircleDot aria-hidden="true" className="size-3" />Issue opened</Badge>}
                            <p className="text-[10px] text-muted-foreground">
                              {formatReviewDate(row.date)}
                            </p>
                            <Badge
                              variant="outline"
                              className="rounded-sm px-1.5 text-[9px] font-normal text-muted-foreground"
                            >
                              {row.originLabel}
                            </Badge>
                          </TableCell>
                          <TableCell className="space-y-2 py-5 align-top whitespace-normal">
                            <div className="flex flex-wrap items-center gap-2">
                              {row.kind === "Finding" ? (
                                <Button
                                  asChild
                                  variant="link"
                                  className="h-auto min-w-0 max-w-full justify-start p-0 text-left text-xs leading-6 font-semibold whitespace-normal wrap-anywhere text-foreground"
                                >
                                  <a href={findingHref(row.id)}>
                                    {row.content.title}
                                  </a>
                                </Button>
                              ) : (
                                <Button
                                  variant="link"
                                  className="h-auto min-w-0 max-w-full justify-start p-0 text-left text-xs leading-6 font-semibold whitespace-normal wrap-anywhere text-foreground"
                                  onClick={() => openRow(row)}
                                >
                                  {row.content.title}
                                </Button>
                              )}
                              <SeverityBadge severity={row.content.severity} />
                            </div>
                            <p className="text-xs leading-6 text-muted-foreground">
                              {row.content.shortDescription}
                            </p>
                            <p className="flex flex-wrap items-center gap-1.5 text-[10px] text-muted-foreground">
                              <GitPullRequest
                                className="size-3"
                                aria-hidden="true"
                              />
                              {row.owner.pullRequestNumber === null
                                ? "Repository review"
                                : `PR #${row.owner.pullRequestNumber}`}
                              <span aria-hidden="true">/</span>
                              {row.owner.branch ?? row.owner.repositoryName}
                            </p>
                          </TableCell>
                          {columns.location && (
                            <TableCell className="space-y-1 py-5 whitespace-normal">
                              <p className="break-all font-mono text-[10px] leading-5">
                                {excerpt?.path ?? row.remark?.path ??
                                  "Not supplied"}
                              </p>
                              <p className="text-[10px] text-muted-foreground">
                                {lines ? `Lines ${lines}` : "No line placement"}
                              </p>
                            </TableCell>
                          )}
                          {columns.category && (
                            <TableCell className="py-5">
                              <span className="text-xs text-muted-foreground">{row.remark?.categoryDraft || "Unassigned"}</span>
                            </TableCell>
                          )}
                          {columns.reporter && (
                            <TableCell className="space-y-1 py-5 whitespace-normal">
                              <p className="text-xs font-medium">
                                {row.content.reporter?.name ?? row.raisedBy?.name ?? "Not supplied"}
                              </p>
                              <p className="text-[10px] text-muted-foreground">
                                {row.content.reporter ? row.content.reporter.role : row.raisedBy && "Raised the source Flag"}
                              </p>
                            </TableCell>
                          )}
                          <TableCell className="pr-4">
                            <div className="flex justify-end gap-1">
                              <Button
                                size="icon-sm"
                                variant="ghost"
                                aria-label={`Quickview ${row.displayId ?? row.id}`}
                                onClick={() => openRow(row)}
                              >
                                <Eye />
                              </Button>
                              <Button
                                size="icon-sm"
                                variant="ghost"
                                aria-label={`Comment ${row.displayId ?? row.id}`}
                                disabled={row.kind === "Flag"}
                                onClick={() =>
                                  setQuickview({ id: row.id, kind: row.kind, mode: "comment" })
                                }
                              >
                                <MessageSquare />
                              </Button>
                              {row.kind === "Finding" && (
                                <Button
                                  asChild
                                  size="icon-sm"
                                  variant="outline"
                                  aria-label={`Details ${row.displayId ?? row.id}`}
                                >
                                  <a href={findingHref(row.id)}>
                                    <Search />
                                  </a>
                                </Button>
                              )}
                            </div>
                          </TableCell>
                        </TableRow>
                      })}
                  </TableBody>
                ))}
            </Table>
          )}
          <p className="pt-2 text-xs text-muted-foreground">
            Showing {filtered.length} of {rows.length} loaded{" "}
            {collection === "flags" ? "flags" : collection === "archive" ? "records" : "findings"}
          </p>
        </TabsContent>
      </Tabs>
      {selectedRow?.kind === "Finding" && <FindingQuickview
        key={selectedRow.id + ":" + selectedRow.content.id}
        row={selectedRow} initialContent={selectedDetail?.initialContent}
        tab={quickview?.mode === "summary" ? "overview" : quickview?.mode ?? "overview"}
        onTabChange={tab => setQuickview({ id: selectedRow.id, kind: selectedRow.kind, mode: tab === "overview" ? "summary" : tab })}
        onClose={() => setQuickview(null)} detailError={detailError}
        summary={<ConcernSummary content={selectedRow.content} compact />}
        openLink={openLink} onPostComment={onPostComment} onReadIssueTarget={onReadIssueTarget} onOpenIssue={onOpenIssue}
        navigation={locked => <nav aria-label="Finding navigation" className="flex flex-wrap items-center justify-between gap-2 border-b pb-3">
          <Button size="sm" variant="outline" disabled={!previousRow || locked}
            onClick={() => previousRow && setQuickview({ id: previousRow.id, kind: previousRow.kind, mode: quickview?.mode ?? "summary" })}><ChevronLeft />Previous finding</Button>
          <span role="status" className="text-xs tabular-nums text-muted-foreground">{selectedPosition + 1} of {navigationRows.length} findings</span>
          <Button size="sm" variant="outline" disabled={!nextRow || locked}
            onClick={() => nextRow && setQuickview({ id: nextRow.id, kind: nextRow.kind, mode: quickview?.mode ?? "summary" })}>Next finding<ChevronRight /></Button>
        </nav>} />}
      <Sheet
        open={Boolean(selectedRow && selectedRow.kind !== "Finding")}
        onOpenChange={(open) => {
          if (!open) setQuickview(null)
        }}
      >
        <SheetContent showCloseButton={false} className="w-full gap-0 overflow-y-auto sm:w-[min(64rem,calc(100vw-2rem))] sm:max-w-none">
          <div className="sticky top-0 z-10 flex shrink-0 items-center gap-3 border-b bg-background px-6 py-4">
            <span className="text-sm text-muted-foreground">Quickview</span>
            <SheetClose asChild>
              <Button type="button" variant="outline" size="icon" aria-label="Close quickview" className="ml-auto">
                <X aria-hidden="true" />
              </Button>
            </SheetClose>
          </div>
          <SheetHeader className="gap-4 border-b p-6 pr-12">
            {selectedRow && (
              <nav aria-label={selectedRow.kind === "Flag" ? "Flag navigation" : "Finding navigation"} className="flex flex-wrap items-center justify-between gap-2 border-b pb-4">
                <Button size="sm" variant="outline" disabled={!previousRow || savingDecision}
                  onClick={() => previousRow && setQuickview({ id: previousRow.id, kind: previousRow.kind, mode: quickview?.mode ?? "summary" })}>
                  <ChevronLeft />
                  Previous {recordLabel}
                </Button>
                <span role="status" className="text-xs tabular-nums text-muted-foreground">
                  {selectedPosition + 1} of {navigationRows.length} {recordLabel}s
                </span>
                <Button size="sm" variant="outline" disabled={!nextRow || savingDecision}
                  onClick={() => nextRow && setQuickview({ id: nextRow.id, kind: nextRow.kind, mode: quickview?.mode ?? "summary" })}>
                  Next {recordLabel}
                  <ChevronRight />
                </Button>
              </nav>
            )}
            {selectedRow && (
              <div className="flex flex-wrap items-center gap-3">
                <span className="min-w-0 max-w-full wrap-anywhere font-mono text-sm">{selectedRow.displayId ?? selectedRow.id}</span>
                <SeverityBadge severity={selectedRow.content.severity} />
              </div>
            )}
            <SheetTitle className="wrap-anywhere text-2xl leading-tight tracking-tight">{selectedRow?.content.title}</SheetTitle>
            <SheetDescription>
              {selectedRow && <>
                Reporter: {selectedRow.content.reporter?.name ?? "Not supplied"}.
                {selectedRow.raisedBy && <> Flag raised by {selectedRow.raisedBy.name} at {formatReviewTimestamp(selectedRow.raisedBy.raisedAt) ?? "Time not supplied"}.</>}
                {selectedRow.decision && <> {selectedRow.decision.verdict} by {selectedRow.decision.decidedBy} at {formatReviewTimestamp(selectedRow.decision.decidedAt) ?? "Time not supplied"}.</>}

              </>}
            </SheetDescription>
          </SheetHeader>
          {selectedRow && (
            <div className="space-y-6 p-6">
              {detailError && <p role="alert">{detailError}</p>}
              {selectedRow.content.evidenceLoaded === false && !detailError && <p role="status">Loading evidence...</p>}
              {quickview?.mode === "comment" ? (
                <ReviewComment
                  key={selectedRow.id}
                  remark={selectedRow.remark}
                />
              ) : (
                <>
                  <ConcernSummary content={selectedRow.content} compact={selectedRow.kind !== "Flag"} />
                  {selectedRow.kind === "Flag" && selectedRow.content.evidenceLoaded !== false && <>
                    <section className="space-y-3 border-t pt-5"><h3 className="font-semibold">Chain of events and source evidence</h3><ChainDetails content={selectedRow.content} /></section>
                    <section className="space-y-3 border-t pt-5"><h3 className="font-semibold">Reproduction and verification</h3><ReproductionDetails content={selectedRow.content} /></section>
                    <section className="space-y-3 border-t pt-5"><h3 className="font-semibold">Sources</h3><CitationDetails content={selectedRow.content} openLink={openLink} /></section>
                  </>}
                  {selectedRow.kind === "Flag" && selectedRow.originLabel === "Raised" && (
                    <div className="space-y-2">
                      {decisionError && <p role="alert" className="text-sm text-destructive">{decisionError}</p>}
                      {decisionAttempts[selectedRow.id] && <div className="space-y-2">
                        <p role="status" className="text-sm">Decision unconfirmed. Check its status before choosing another verdict.</p>
                        <Button disabled={savingDecision} onClick={() => void decideFlag(decisionAttempts[selectedRow.id].verdict)}>
                          {savingDecision ? "Checking..." : "Check decision status"}
                        </Button>
                      </div>}
                      <div className="flex flex-wrap justify-end gap-2">
                        <Button variant="outline" disabled={Boolean(decisionAttempts[selectedRow.id]) || !canDecideFlag(selectedRow, savingDecision, detailError)} onClick={() => void decideFlag("Dismissed")}>Dismiss</Button>
                        <Button disabled={Boolean(decisionAttempts[selectedRow.id]) || !canDecideFlag(selectedRow, savingDecision, detailError)} onClick={() => void decideFlag("Accepted")}>Accept</Button>
                      </div>
                    </div>
                  )}
                </>
              )}
              {selectedRow.kind === "Flag" && selectedRow.decision?.findingId && <Button asChild variant="outline"><a href={findingHref(selectedRow.decision.findingId)}>Open accepted Finding</a></Button>}
            </div>
          )}
        </SheetContent>
      </Sheet>
    </div>
  )
}
