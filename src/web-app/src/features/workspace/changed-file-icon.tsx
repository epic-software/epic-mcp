import { File } from "lucide-react"

import { changedFileType } from "./changed-file-tree"

export function ChangedFileIcon({ path }: { path: string }) {
  const type = changedFileType(path)
  const props = { className: "size-4 shrink-0", viewBox: "0 0 24 24" }
  if (type === "csharp") return <svg aria-hidden="true" {...props} data-file-type="csharp">
    <path fill="#7c3ab9" d="m12 1 10 5.5v11L12 23 2 17.5v-11Z" />
    <text x="12" y="15.5" textAnchor="middle" fill="white" fontFamily="Arial, sans-serif" fontSize="10" fontWeight="700">C#</text>
  </svg>
  if (type === "powershell") return <svg aria-hidden="true" {...props} data-file-type="powershell">
    <path fill="#2671be" d="M5 3h18l-4 18H1Z" />
    <path d="m7 7 5 5-7 5m8 0h5" fill="none" stroke="white" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
  </svg>
  if (type === "javascript") return <svg aria-hidden="true" {...props} data-file-type="javascript">
    <rect x="2" y="2" width="20" height="20" rx="2" fill="#f7df1e" />
    <text x="19.5" y="19" textAnchor="end" fill="#202020" fontFamily="Arial, sans-serif" fontSize="12" fontWeight="700">JS</text>
  </svg>
  if (type === "markdown") return <svg aria-hidden="true" {...props} data-file-type="markdown" className="size-4 shrink-0 text-sky-700 dark:text-sky-300">
    <rect x="1" y="4" width="22" height="16" rx="2" fill="none" stroke="currentColor" strokeWidth="1.5" />
    <path d="M4 16V8h2l2 3 2-3h2v8h-2v-5l-2 3-2-3v5Zm12-8h3v5h2l-3.5 4-3.5-4h2Z" fill="currentColor" />
  </svg>
  return <File aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />
}
