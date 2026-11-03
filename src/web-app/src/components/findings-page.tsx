import { useRef, useState } from "react"
import {
  ChevronDown,
  ChevronRight,
  ChevronsDownUp,
  ChevronsUpDown,
  Eye,
  Filter,
  GitPullRequest,
  MessageSquare,
  Plus,
  RotateCcw,
  Search,
  SlidersHorizontal,
} from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/components/ui/dialog"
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
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { Textarea } from "@/components/ui/textarea"
import {
  ConcernSummary,
  ReviewComment,
  reviewTabClass,
  reviewTabListClass,
} from "@/components/finding-detail-page"
import {
  CodeExcerpt,
  PublicationBadge,
  SeverityBadge,
  SeverityIcon,
  severityClasses,
} from "@/components/review-primitives"
import {
  collectionHref,
  filterReviewRows,
  findingHref,
  formatReviewDate,
  groupReviewRows,
  reviewRows,
} from "@/lib/finding-navigation"
import { cn } from "@/lib/utils"
import type {
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRemarkViewModel,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

const emptyFilters: ReviewFilters = {
  query: "",
  severity: "",
  repositoryKey: "",
  publication: "",
}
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
        <SelectContent>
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

function NewSampleFinding({
  onCreate,
}: {
  onCreate: (input: { title: string; description: string }) => string
}) {
  const [open, setOpen] = useState(false)
  const [title, setTitle] = useState("")
  const [description, setDescription] = useState("")
  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogTrigger asChild>
        <Button size="sm">
          <Plus />
          New Finding
        </Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>New sample Finding</DialogTitle>
          <DialogDescription>
            Create a direct Finding in the sample repository. It stays in memory
            until reload and has no originating Flag.
          </DialogDescription>
        </DialogHeader>
        <form
          className="grid gap-5"
          onSubmit={(event) => {
            event.preventDefault()
            if (!title.trim() || !description.trim()) return
            const id = onCreate({ title, description })
            setTitle("")
            setDescription("")
            setOpen(false)
            window.location.hash = findingHref(id)
          }}
        >
          <div className="grid gap-2">
            <Label htmlFor="sample-finding-title">Title</Label>
            <Input
              id="sample-finding-title"
              required
              maxLength={200}
              value={title}
              onChange={(event) => setTitle(event.target.value)}
            />
          </div>
          <div className="grid gap-2">
            <Label htmlFor="sample-finding-description">
              Short description
            </Label>
            <Textarea
              id="sample-finding-description"
              required
              rows={4}
              value={description}
              onChange={(event) => setDescription(event.target.value)}
            />
          </div>
          <p className="text-xs leading-6 text-muted-foreground">
            Severity, attribution and evidence remain unspecified until
            supplied.
          </p>
          <DialogFooter>
            <Button
              type="button"
              variant="outline"
              onClick={() => setOpen(false)}
            >
              Cancel
            </Button>
            <Button
              type="submit"
              disabled={!title.trim() || !description.trim()}
            >
              Create sample Finding
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function FindingsPage({
  model,
  collection,
  onSaveRemark,
  onCreateSample,
  onReset,
}: {
  model: ReviewWorkspaceViewModel
  collection: ReviewCollection
  onSaveRemark: (
    id: string,
    draft: Partial<
      Pick<ReviewRemarkViewModel, "body" | "lineLabel" | "categoryDraft">
    >,
  ) => void
  onCreateSample: (input: { title: string; description: string }) => string
  onReset: () => void
}) {
  const [filters, setFilters] = useState<ReviewFilters>(emptyFilters)
  const [grouping, setGrouping] = useState<ReviewGrouping>("severity")
  const [columns, setColumns] = useState({
    location: true,
    category: true,
    reporter: true,
  })
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [quickview, setQuickview] = useState<{
    id: string
    mode: "summary" | "comment"
  } | null>(null)
  const [feedback, setFeedback] = useState("")
  const searchRef = useRef<HTMLInputElement>(null)
  const rows = reviewRows(model, collection)
  const filtered = filterReviewRows(rows, filters)
  const groups = groupReviewRows(filtered, grouping)
  const allCollapsed =
    groups.length > 0 && groups.every((group) => collapsed.has(group.key))
  const selectedRow = rows.find((row) => row.id === quickview?.id)
  const activeFilters = [
    filters.severity,
    filters.repositoryKey,
    filters.publication,
  ].filter(Boolean).length
  const totalColumns = 3 + Object.values(columns).filter(Boolean).length
  const repositories = [
    ...new Map(
      rows.map((row) => [
        row.owner.repositoryKey,
        { value: row.owner.repositoryKey, label: row.owner.repositoryName },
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
    setQuickview({ id: row.id, mode: "summary" })
  }
  const collectionLabel = collections.find(
    (item) => item.value === collection,
  )!.label
  return (
    <div className="mx-auto w-full min-w-0 max-w-[1600px] space-y-6 px-4 py-6 sm:px-8 lg:px-12">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="space-y-2">
          <h1 className="flex items-center gap-3 text-2xl font-semibold tracking-tight">
            Findings
            <Badge variant="secondary" className="rounded-md font-normal">
              {model.findings.length +
                model.flags.filter((flag) => flag.state === "Raised").length}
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
        <div className="flex flex-wrap items-center gap-2">
          <Button
            size="sm"
            variant="outline"
            onClick={() => {
              onReset()
              setFeedback("Sample data restored. Browser drafts were cleared.")
            }}
          >
            <RotateCcw />
            Reset sample data
          </Button>
          <NewSampleFinding onCreate={onCreateSample} />
          <Badge variant="outline">Sample data</Badge>
        </div>
      </div>
      <Tabs
        value={collection}
        onValueChange={(value) => {
          setFilters(emptyFilters)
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
              <span className="rounded bg-muted px-1.5 text-[10px]">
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
                  className="w-72 max-w-[calc(100vw-2rem)] space-y-4"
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
                    value={filters.repositoryKey}
                    onChange={(value) => changeFilter("repositoryKey", value)}
                    options={repositories}
                  />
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
                    onClick={() => setFilters(emptyFilters)}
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
          <p className="text-xs leading-6 text-muted-foreground">
            Sample preview. Category and comment edits stay in memory. Reload
            restores the sample. Posting is not connected.
          </p>
          <p role="status" className="text-xs text-muted-foreground">
            {feedback ||
              `${filtered.length} of ${rows.length} ${collection === "flags" ? "flags" : "findings"} in ${groups.length} ${groups.length === 1 ? "group" : "groups"}`}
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
                    setFilters(emptyFilters)
                    searchRef.current?.focus()
                  }}
                >
                  Clear search and filters
                </Button>
              )}
            </div>
          ) : (
            <div
              role="region"
              aria-label={`${collectionLabel} table, scroll horizontally for all columns`}
              tabIndex={0}
              className="min-w-0 overflow-hidden rounded-lg border bg-card outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              <Table
                aria-label={collectionLabel}
                className="min-w-[1040px] table-fixed"
              >
                <TableHeader>
                  <TableRow className="hover:bg-transparent">
                    <TableHead className="w-32 pl-4">
                      {collection === "flags" ? "Flag" : "Finding"}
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
                        className={cn(
                          "border-y px-0 py-0",
                          severityClasses[group.tone],
                        )}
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
                            className="rounded-sm border-current/15 px-1.5 py-0 text-[10px] text-current"
                          >
                            {group.rows.length}
                          </Badge>
                          <span className="ml-auto font-normal opacity-75">
                            {
                              group.rows.filter(
                                (row) =>
                                  row.remark?.publicationStatus === "Posted",
                              ).length
                            }{" "}
                            posted
                          </span>
                        </Button>
                      </TableCell>
                    </TableRow>
                    {!collapsed.has(group.key) &&
                      group.rows.map((row) => (
                        <TableRow
                          key={row.id}
                          className="hover:bg-muted/20"
                        >
                          <TableCell className="space-y-2 px-4 py-5 align-top whitespace-normal">
                            <div>
                              {row.kind === "Finding" ? (
                                <Button
                                  asChild
                                  variant="link"
                                  className="h-auto p-0 font-mono text-xs font-semibold text-foreground"
                                >
                                  <a href={findingHref(row.id)}>{row.id}</a>
                                </Button>
                              ) : (
                                <Button
                                  variant="link"
                                  className="h-auto p-0 font-mono text-xs font-semibold text-foreground"
                                  onClick={() => openRow(row)}
                                >
                                  {row.id}
                                </Button>
                              )}
                            </div>
                            {row.remark && (
                              <PublicationBadge
                                status={row.remark.publicationStatus}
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
                              {row.kind === "Finding" ? (
                                <Button
                                  asChild
                                  variant="link"
                                  className="h-auto justify-start p-0 text-left text-xs leading-6 font-semibold whitespace-normal text-foreground"
                                >
                                  <a href={findingHref(row.id)}>
                                    {row.content.title}
                                  </a>
                                </Button>
                              ) : (
                                <Button
                                  variant="link"
                                  className="h-auto justify-start p-0 text-left text-xs leading-6 font-semibold whitespace-normal text-foreground"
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
                                {row.remark?.path ??
                                  row.content.codeExcerpts?.[0]?.path ??
                                  "Not supplied"}
                              </p>
                              <p className="text-[10px] text-muted-foreground">
                                {row.remark?.lineLabel
                                  ? `Lines ${row.remark.lineLabel}`
                                  : "No line placement"}
                              </p>
                            </TableCell>
                          )}
                          {columns.category && (
                            <TableCell className="py-5">
                              {row.remark ? (
                                <Input
                                  aria-label={`Category for ${row.id}`}
                                  className="h-8 text-xs"
                                  placeholder="Unassigned"
                                  value={row.remark.categoryDraft}
                                  onChange={(event) =>
                                    onSaveRemark(row.id, {
                                      categoryDraft: event.target.value,
                                    })
                                  }
                                />
                              ) : (
                                <span className="text-xs text-muted-foreground">
                                  Unassigned
                                </span>
                              )}
                            </TableCell>
                          )}
                          {columns.reporter && (
                            <TableCell className="space-y-1 py-5 whitespace-normal">
                              <p className="text-xs font-medium">
                                {row.content.reporter?.name ?? "Not supplied"}
                              </p>
                              <p className="text-[10px] text-muted-foreground">
                                {row.content.reporter?.role}
                              </p>
                            </TableCell>
                          )}
                          <TableCell className="pr-4">
                            <div className="flex justify-end gap-1">
                              <Button
                                size="icon-sm"
                                variant="ghost"
                                aria-label={`Quickview ${row.id}`}
                                onClick={() => openRow(row)}
                              >
                                <Eye />
                              </Button>
                              <Button
                                size="icon-sm"
                                variant="ghost"
                                aria-label={`Comment ${row.id}`}
                                disabled={row.kind === "Flag"}
                                onClick={() =>
                                  setQuickview({ id: row.id, mode: "comment" })
                                }
                              >
                                <MessageSquare />
                              </Button>
                              {row.kind === "Finding" && (
                                <Button
                                  asChild
                                  size="icon-sm"
                                  variant="outline"
                                  aria-label={`Details ${row.id}`}
                                >
                                  <a href={findingHref(row.id)}>
                                    <Search />
                                  </a>
                                </Button>
                              )}
                            </div>
                          </TableCell>
                        </TableRow>
                      ))}
                  </TableBody>
                ))}
              </Table>
            </div>
          )}
          <p className="pt-2 text-xs text-muted-foreground">
            Showing {filtered.length} of {rows.length}{" "}
            {collection === "flags" ? "flags" : "findings"}
          </p>
        </TabsContent>
      </Tabs>
      <Sheet
        open={Boolean(selectedRow)}
        onOpenChange={(open) => {
          if (!open) setQuickview(null)
        }}
      >
        <SheetContent className="w-full gap-0 overflow-y-auto sm:max-w-2xl">
          <SheetHeader className="border-b p-6 pr-12">
            <SheetTitle>
              {selectedRow?.id}:{" "}
              {quickview?.mode === "comment" ? "Review comment" : "Quick view"}
            </SheetTitle>
            <SheetDescription>{selectedRow?.content.title}</SheetDescription>
          </SheetHeader>
          {selectedRow && (
            <div className="space-y-6 p-6">
              <SeverityBadge severity={selectedRow.content.severity} />
              {quickview?.mode === "comment" ? (
                <ReviewComment
                  key={selectedRow.id}
                  id={selectedRow.id}
                  remark={selectedRow.remark}
                  onSave={onSaveRemark}
                />
              ) : (
                <>
                  <ConcernSummary content={selectedRow.content} />
                  {selectedRow.content.codeExcerpts?.[0] && (
                    <CodeExcerpt
                      excerpt={selectedRow.content.codeExcerpts[0]}
                    />
                  )}
                  {selectedRow.kind === "Flag" && (
                    <p className="text-xs leading-6 text-muted-foreground">
                      Raised Flag. Acceptance and dismissal require a connected
                      review workflow.
                    </p>
                  )}
                </>
              )}
              {selectedRow.kind === "Finding" && (
                <Button
                  asChild
                  variant="outline"
                  onClick={() => setQuickview(null)}
                >
                  <a href={findingHref(selectedRow.id)}>
                    Open full details
                    <ChevronRight />
                  </a>
                </Button>
              )}
            </div>
          )}
        </SheetContent>
      </Sheet>
    </div>
  )
}
