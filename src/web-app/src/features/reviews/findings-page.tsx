import { DraftGuard, followPage, PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceDialogSelect } from "@epic/web-ui/components/app-breadcrumbs"
import { navigateHash } from "@epic/web-ui/router"
import { WorkspaceFindingsAction } from "./live-review"
import { FindingQuickviewComment } from "./finding-quickview-comment"
import type { CommentAttempt } from "./comment-attempt"
import type { FindingCommentReceipt, PostFindingComment } from "./review-contracts"
import { useCallback, useContext, useRef, useState, type Dispatch, type SetStateAction } from "react"
import { useQuickviewDetail } from "./use-quickview-detail"
import {
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronsDownUp,
  ChevronsUpDown,
  Eye,
  Filter,
  GitPullRequest,
  MessageSquare,
  Search,
  SlidersHorizontal,
  X,
} from "lucide-react"

import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@epic/web-ui/components/dropdown-menu"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from "@epic/web-ui/components/popover"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@epic/web-ui/components/select"
import {
  Sheet,
  SheetClose,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "../../components/ui/sheet"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@epic/web-ui/components/table"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabCountClass, reviewTabListClass } from "@epic/web-ui/components/tabs"
import { ConcernSummary } from "./finding-detail-page"
import {
  PublicationBadge,
  SeverityBadge,
  SeverityIcon,
  severityClasses,
} from "./review-primitives"
import {
  collectionHref,
  emptyReviewFilters,
  filterReviewRows,
  findingHref,
  flagHref,
  formatReviewDate,
  formatReviewTimestamp,
  groupReviewRows,
  findingDetail,
  listedRecordIds,
  primaryCodeExcerpt,
  reviewRows,
  reviewPublicationStatus,
} from "./finding-navigation"
import { cn } from "@epic/web-ui/utils"
import type {
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewWorkspaceViewModel,
} from "./findings"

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
  grouping,
  setGrouping,
  onReadDetail,
  openLink,
  onPostComment,
  commentState,
  guardComments,
}: {
  model: ReviewWorkspaceViewModel
  collection: ReviewCollection
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  grouping: ReviewGrouping
  setGrouping: (grouping: ReviewGrouping) => void
  onReadDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<FindingCommentReceipt[] | undefined>
  openLink: (url: string) => Promise<void>
  commentState: [Map<string, CommentAttempt>, Dispatch<SetStateAction<Map<string, CommentAttempt>>>]
  guardComments: boolean
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
}) {
  const [columns, setColumns] = useState({
    location: true,
    reporter: true,
  })
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [quickview, setQuickview] = useState<{
    id: string
    mode: "summary" | "comment"
  } | null>(null)
  if (!guardComments && quickview) setQuickview(null)
  const navigate = useContext(PageNavigation)
  const [commentDirty, setCommentDirty] = useState(false)
  const [commentAttempts, setCommentAttempts] = commentState
  const searchRef = useRef<HTMLInputElement>(null)
  const rows = reviewRows(model, collection)
  const filtered = filterReviewRows(rows, filters)
  const groups = groupReviewRows(filtered, grouping)
  const allCollapsed =
    groups.length > 0 && groups.every((group) => collapsed.has(group.key))
  const navigationIds = listedRecordIds(rows, filters, grouping, "Finding")
  // A publication status change can filter the row out while its quickview still needs the history retry.
  const selectedRow = quickview ? rows.find(row => row.kind === "Finding" && row.id === quickview.id) : undefined
  const selectedDetail = selectedRow ? findingDetail(model, selectedRow.id) : null
  const selectedId = selectedRow?.id
  const missingRevision = selectedRow && !selectedDetail ? selectedRow.content.id : undefined
  const { error: detailError, retryDetail, retryEvidence } = useQuickviewDetail(selectedId, missingRevision, onReadDetail)
  const setCommentAttempt = useCallback<Dispatch<SetStateAction<CommentAttempt | undefined>>>(update => {
    if (!selectedId) return
    setCommentAttempts(current => {
      const previous = current.get(selectedId)
      const next = typeof update === "function" ? update(previous) : update
      if (next === previous) return current
      const attempts = new Map(current)
      if (next) attempts.set(selectedId, next)
      else attempts.delete(selectedId)
      return attempts
    })
  }, [selectedId, setCommentAttempts])
  const selectedPosition = selectedId ? navigationIds.indexOf(selectedId) : -1
  const previousId = selectedPosition > 0 ? navigationIds[selectedPosition - 1] : undefined
  const nextId = selectedPosition >= 0 ? navigationIds[selectedPosition + 1] : undefined
  function navigateQuickview(id: string) {
    const finding = rows.find(row => row.kind === "Finding" && row.id === id)
    if (finding) setQuickview({ id, mode: finding.owner.hasPullRequest && quickview?.mode === "comment" ? "comment" : "summary" })
  }
  const activeFilters = [
    filters.severity,
    filters.repositoryId,
    filters.branch,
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
        <WorkspaceFindingsAction />
      </div>
      <Tabs
        value={collection}
        onValueChange={(value) => {
          setFilters(emptyReviewFilters)
          setCollapsed(new Set())
          navigateHash(collectionHref(value as ReviewCollection))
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
                    <Label htmlFor="review-branch">Branch</Label>
                    <Input id="review-branch" value={filters.branch ?? ""}
                      onChange={(event) => changeFilter("branch", event.target.value)} />
                  </div>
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
              className="min-w-[56rem] table-fixed"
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
                    {columns.reporter && (
                      <TableHead className="w-36">Reporter</TableHead>
                    )}
                    <TableHead className="sticky right-0 z-10 w-32 border-l bg-card pr-4 text-right">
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
                        const href = row.kind === "Flag" ? flagHref(row.id) : findingHref(row.id, collection === "archive")
                        const excerpt = primaryCodeExcerpt(row.content)
                        const location = row.content.location
                        const path = excerpt?.path ?? location?.path ?? row.remark?.path
                        const lines = excerpt ? excerpt.highlightedLineLabel || excerpt.sourceLines
                          : location ? location.sourceLines : row.remark?.lineLabel
                        return <TableRow
                          key={`${row.kind}:${row.id}`}
                          className="hover:bg-muted/20"
                        >
                          <TableCell className="space-y-2 px-4 py-5 align-top whitespace-normal">
                            <div>
                              <Button
                                asChild
                                variant="link"
                                className="h-auto max-w-full justify-start p-0 text-left font-mono text-xs font-semibold whitespace-normal wrap-anywhere text-foreground"
                              >
                                <a href={href} onClick={followPage(navigate, href)}>{row.displayId ?? row.id}</a>
                              </Button>
                            </div>
                            <SeverityBadge severity={row.content.severity} />
                            {reviewPublicationStatus(row) !== "Not posted" && (
                              <PublicationBadge
                                status={reviewPublicationStatus(row)}
                              />
                            )}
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
                              <Button
                                asChild
                                variant="link"
                                className="h-auto min-w-0 max-w-full justify-start p-0 text-left text-xs leading-6 font-semibold whitespace-normal wrap-anywhere text-foreground"
                              >
                                <a href={href} onClick={followPage(navigate, href)}>
                                  {row.content.title}
                                </a>
                              </Button>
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
                              {row.owner.branch ?? row.source?.branch ?? row.owner.repositoryName}
                              {row.owner.pullRequestObservedAt && <span>Last observed <time dateTime={row.owner.pullRequestObservedAt}>{new Date(row.owner.pullRequestObservedAt).toLocaleString()}</time></span>}
                            </p>
                          </TableCell>
                          {columns.location && (
                            <TableCell className="space-y-1 py-5 whitespace-normal">
                              <p className="break-all font-mono text-[10px] leading-5">
                                {path ?? "Not supplied"}
                              </p>
                              <p className="text-[10px] text-muted-foreground">
                                {lines ? `Lines ${lines}` : "No line placement"}
                              </p>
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
                          <TableCell className="sticky right-0 z-10 border-l bg-card pr-4">
                            <div className="flex justify-end gap-1">
                              {row.kind === "Finding" && <>
                                <Button
                                  size="icon-sm"
                                  variant="ghost"
                                  aria-label={`Quickview ${row.displayId ?? row.id}`}
                                  onClick={() => setQuickview({ id: row.id, mode: "summary" })}
                                >
                                  <Eye />
                                </Button>
                                {row.owner.hasPullRequest && (
                                  <Button
                                    size="icon-sm"
                                    variant="ghost"
                                    aria-label={`Comment ${row.displayId ?? row.id}`}
                                    onClick={() => setQuickview({ id: row.id, mode: "comment" })}
                                  >
                                    <MessageSquare />
                                  </Button>
                                )}
                              </>}
                              <Button asChild size="icon-sm" variant="outline">
                                <a href={href} onClick={followPage(navigate, href)} aria-label={`Details ${row.displayId ?? row.id}`}>
                                  <Search />
                                </a>
                              </Button>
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
      <DraftGuard label="Reviews comment" dirty={guardComments && commentDirty} />
      <Sheet
        open={Boolean(selectedRow)}
        onOpenChange={(open) => {
          if (!open) setQuickview(null)
        }}
      >
        <SheetContent showCloseButton={false} className="w-full gap-0 overflow-y-auto sm:w-[min(64rem,calc(100vw-2rem))] sm:max-w-none">
          <div className="sticky top-0 z-10 flex shrink-0 flex-wrap items-center gap-3 border-b bg-background px-6 py-4">
            <span className="text-sm text-muted-foreground">Quickview</span>
            <WorkspaceDialogSelect />
            {selectedRow && <Button asChild variant="outline" size="sm">
              <a href={findingHref(selectedRow.id, collection === "archive")} onClick={followPage(navigate, findingHref(selectedRow.id, collection === "archive"))}>Open finding</a>
            </Button>}
            <SheetClose asChild>
              <Button type="button" variant="outline" size="icon" aria-label="Close quickview" className="ml-auto">
                <X aria-hidden="true" />
              </Button>
            </SheetClose>
          </div>
          <SheetHeader className="gap-4 border-b p-6 pr-12">
            {selectedPosition >= 0 && (
              <nav aria-label="Finding navigation" className="flex flex-wrap items-center justify-between gap-2 border-b pb-4">
                <Button size="sm" variant="outline" disabled={!previousId}
                  onClick={() => previousId && navigateQuickview(previousId)}>
                  <ChevronLeft />
                  Previous finding
                </Button>
                <span role="status" className="text-xs tabular-nums text-muted-foreground">
                  {selectedPosition + 1} of {navigationIds.length} findings
                </span>
                <Button size="sm" variant="outline" disabled={!nextId}
                  onClick={() => nextId && navigateQuickview(nextId)}>
                  Next finding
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
              </>}
            </SheetDescription>
          </SheetHeader>
          {selectedRow && (
            <div className="space-y-6 p-6">
              {detailError && <div>
                <p role="alert">{detailError}</p>
                <Button type="button" variant="outline" onClick={retryEvidence}>Retry evidence</Button>
              </div>}
              {!selectedDetail && !detailError && <p role="status">Loading evidence...</p>}
              {(quickview?.mode !== "comment" || !selectedRow.owner.hasPullRequest) && <ConcernSummary content={selectedRow.content} compact />}
              {selectedDetail && <FindingQuickviewComment
                key={`${selectedRow.id}:${selectedRow.content.id}`}
                row={selectedRow} initialContent={selectedDetail.initialContent} openLink={openLink} onPostComment={onPostComment}
                onCheckComment={retryDetail} onDirtyChange={setCommentDirty} attempt={commentAttempts.get(selectedRow.id)} setAttempt={setCommentAttempt} />}
            </div>
          )}
        </SheetContent>
      </Sheet>
    </div>
  )
}
