import { useToolRead } from "@epic/web-features/tool-read"
import { useEffect, useState } from "react"
import { ArrowUp, Folder } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import type { RepositoryFolderListing } from "./workspace-contracts"

/** Lists the folders below a path on the computer that runs Epic. Without a path it lists where browsing starts. */
export type BrowseFolders = (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>

/**
 * The content of the dialog that picks a folder on the computer that runs Epic.
 * The caller owns the Dialog around it, and renders it outside its own form: the address bar here is a form too.
 */
export function FolderPicker({ title, browseFolders, onSelect }: {
  title: string
  browseFolders: BrowseFolders
  onSelect: (path: string) => void
}) {
  const [request, setRequest] = useState<{ path?: string }>({})
  const [address, setAddress] = useState("")
  const [lastListing, setLastListing] = useState<RepositoryFolderListing>()
  const { data, error, status, reload } = useToolRead(["workspace_browse_folders", request.path],
    signal => browseFolders(request.path, signal))
  const loading = status === "idle" || status === "loading"
  const listing = data ?? lastListing
  useEffect(() => {
    if (!data) return
    setLastListing(data)
    setAddress(data.path)
  }, [data])

  function navigate(path: string) {
    setAddress(path)
    if (path === request.path) reload()
    else setRequest({ path })
  }
  const parent = listing?.parent
  const selected = status === "ready" && data?.parent && address === data.path ? data.path : undefined

  return (
    <DialogContent className="min-w-0 bg-card">
      <DialogHeader>
        <DialogTitle>{title}</DialogTitle>
        <DialogDescription>Browse folders on the computer running Epic.</DialogDescription>
      </DialogHeader>
      <form className="flex min-w-0 gap-2" onSubmit={(event) => { event.preventDefault(); if (!loading && address.trim()) navigate(address) }}>
        <Input aria-label="Folder path" value={address} onChange={(event) => setAddress(event.target.value)} disabled={loading} />
        <Button type="submit" variant="outline" disabled={loading || !address.trim()}>Go</Button>
      </form>
      <div className="min-w-0 space-y-2">
        {parent && <Button type="button" variant="ghost" size="sm" disabled={loading} onClick={() => navigate(parent)}><ArrowUp aria-hidden="true" /> Parent folder</Button>}
        {loading ? <p role="status" className="px-2 text-sm text-muted-foreground">Loading folders…</p>
          : listing?.folders.length ? <ul aria-label="Folders" className="max-h-[40dvh] overflow-auto rounded-md border border-border p-1">
            {listing.folders.map((folder) => <li key={folder.path}>
              <Button type="button" variant="ghost" className="w-full justify-start text-left" onClick={() => navigate(folder.path)}>
                <Folder aria-hidden="true" className="text-primary" /><span className="truncate">{folder.name}</span>
              </Button>
            </li>)}
          </ul>
            : listing && <p className="px-2 text-sm text-muted-foreground">This folder has no subfolders.</p>}
        {error && <p role="alert" className="text-sm text-destructive">{error.message}</p>}
      </div>
      <DialogFooter>
        <Button type="button" disabled={!selected} onClick={() => { if (selected) onSelect(selected) }}
          className="bg-action text-action-foreground hover:bg-action/90">Use this folder</Button>
      </DialogFooter>
    </DialogContent>
  )
}
