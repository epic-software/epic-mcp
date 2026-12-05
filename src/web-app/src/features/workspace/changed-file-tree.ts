import type { ChangedFile } from "../../lib/workspace-gateway.ts"

export interface ChangedFileNode {
  name: string
  path: string
  children: string[]
  file?: ChangedFile
}

export function changedFileId(file: ChangedFile): string {
  return JSON.stringify([file.layer, "file", file.path])
}

export function changedFileTree(files: ChangedFile[]) {
  const rootId = "root"
  const nodes = new Map<string, ChangedFileNode>([[rootId, { name: "Changed files", path: "", children: [] }]])
  for (const file of files) {
    const segments = file.path.split("/")
    const name = segments.pop() || segments.pop() || file.path
    let parentId = rootId
    for (let index = 0; index < segments.length; index++) {
      const path = segments.slice(0, index + 1).join("/")
      const id = JSON.stringify([file.layer, "folder", path])
      if (!nodes.has(id)) {
        nodes.set(id, { name: segments[index], path, children: [] })
        nodes.get(parentId)!.children.push(id)
      }
      parentId = id
    }
    const id = changedFileId(file)
    nodes.set(id, { name, path: file.path, children: [], file })
    nodes.get(parentId)!.children.push(id)
  }
  for (const node of nodes.values()) {
    node.children.sort((left, right) => {
      const a = nodes.get(left)!
      const b = nodes.get(right)!
      return Number(Boolean(a.file)) - Number(Boolean(b.file)) || a.name.localeCompare(b.name)
    })
  }
  return { rootId, nodes, expandedItems: [...nodes].filter(([, node]) => !node.file).map(([id]) => id) }
}

export function changedFileType(path: string): "csharp" | "powershell" | "javascript" | "markdown" | undefined {
  const extension = /\.([^./]+)$/.exec(path)?.[1].toLowerCase()
  if (extension === "cs" || extension === "csx") return "csharp"
  if (extension === "ps1" || extension === "psm1" || extension === "psd1") return "powershell"
  if (extension === "js" || extension === "jsx" || extension === "mjs" || extension === "cjs") return "javascript"
  if (extension === "md" || extension === "markdown") return "markdown"
}
