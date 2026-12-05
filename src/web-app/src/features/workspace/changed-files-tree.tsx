import { useMemo } from "react"
import { hotkeysCoreFeature, syncDataLoaderFeature } from "@headless-tree/core"
import { useTree } from "@headless-tree/react"
import { Folder, FolderOpen } from "lucide-react"

import { ChangedFileIcon } from "./changed-file-icon"
import { Tree, TreeItem, TreeItemLabel } from "../../components/reui/tree"
import { Badge } from "@epic/web-ui/components/badge"
import { changedFileId, changedFileTree, type ChangedFileNode } from "./changed-file-tree"
import type { ChangedFile } from "../../lib/workspace-gateway"

const statusLabels: Record<string, string> = {
  A: "Added", D: "Deleted", M: "Modified", R: "Renamed", C: "Copied",
  T: "Type changed", U: "Conflict", "?": "Untracked",
}

export function ChangedFilesTree({ files, label, selected, onSelect }: {
  files: ChangedFile[]
  label: string
  selected?: ChangedFile
  onSelect: (file: ChangedFile) => void
}) {
  const model = useMemo(() => changedFileTree(files), [files])
  const selectedId = selected && changedFileId(selected)
  const tree = useTree<ChangedFileNode>({
    rootItemId: model.rootId,
    initialState: { expandedItems: model.expandedItems },
    getItemName: item => item.getItemData().name,
    isItemFolder: item => !item.getItemData().file,
    dataLoader: {
      getItem: id => model.nodes.get(id)!,
      getChildren: id => model.nodes.get(id)!.children,
    },
    onPrimaryAction: item => {
      const file = item.getItemData().file
      if (file) onSelect(file)
    },
    features: [syncDataLoaderFeature, hotkeysCoreFeature],
  })

  return <Tree tree={tree} aria-label={label} indent={16}>
    {tree.getItems().map(item => {
      const node = item.getItemData()
      const file = node.file
      const isSelected = item.getId() === selectedId
      const FolderIcon = item.isExpanded() ? FolderOpen : Folder
      return <TreeItem key={item.getId()} item={item} type="button" className="min-w-0 text-left"
        aria-selected={isSelected} data-selected={isSelected}
        title={file?.oldPath ? `${node.path}\nFrom ${file.oldPath}` : node.path}>
        <TreeItemLabel className="min-w-0 gap-2 bg-transparent text-xs">
          {!file || file.path.endsWith("/") ? <FolderIcon aria-hidden="true" className="size-4 text-muted-foreground" />
            : <ChangedFileIcon path={file.path} />}
          <span className="min-w-0 flex-1 truncate font-mono">{node.name}
            {file?.oldPath && <span className="block truncate font-sans text-muted-foreground">From {file.oldPath}</span>}
          </span>
          {file && <Badge variant="outline" className="shrink-0 text-[10px]">{statusLabels[file.status] ?? file.status}</Badge>}
        </TreeItemLabel>
      </TreeItem>
    })}
  </Tree>
}
