import { useState } from "react"
import { Upload } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { firstHeading } from "@epic/web-ui/markdown-heading"

export function cleanMarkdown(markdown: string) {
  return markdown.replace(/\uE200cite(?:\uE202[\w.-]+)+\uE201/g, "")
}

export function documentTitle(markdown: string) {
  const frontMatter = /^---[ \t]*\r?\n([\s\S]*?)\r?\n---[ \t]*(?:\r?\n|$)/.exec(markdown)
  const title = frontMatter?.[1].match(/^title:[ \t]*(.+)$/m)?.[1].trim()
  if (title) return title.replace(/^(["'])(.*)\1$/, "$2")
  const body = frontMatter ? markdown.slice(frontMatter[0].length) : markdown
  return firstHeading(body)
}

/** The longest title that Index stores. */
const maximumTitle = 200

/** The largest file that the server takes, as a person reads it. */
export function uploadLimit(maximumBytes: number) {
  const mebibyte = 1024 * 1024
  return maximumBytes >= mebibyte ? Math.floor(maximumBytes / mebibyte * 10) / 10 + " MiB" : Math.floor(maximumBytes / 1024) + " KiB"
}

function validateFile(file: File, maximumBytes: number | undefined) {
  if (!file.name.toLowerCase().endsWith(".md")) throw new Error("Choose a Markdown file ending in .md.")
  if (maximumBytes !== undefined && file.size > maximumBytes) throw new Error("Markdown uploads are limited to " + uploadLimit(maximumBytes) + ".")
}

function encodeFile(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => {
      if (typeof reader.result === "string") resolve(reader.result.slice(reader.result.indexOf(",") + 1))
      else reject(new Error("The selected file could not be read."))
    }
    reader.onerror = () => reject(new Error("The selected file could not be read."))
    reader.readAsDataURL(file)
  })
}

export async function prepareMarkdownUpload(file: File, maximumBytes: number | undefined) {
  validateFile(file, maximumBytes)
  const content = await file.arrayBuffer()
  let markdown: string
  try {
    markdown = new TextDecoder("utf-8", { fatal: true }).decode(content)
  } catch {
    throw new Error("The Markdown file must contain valid UTF-8.")
  }
  const title = documentTitle(cleanMarkdown(markdown))
  // The person cannot correct a heading that is too long for a title here. Without a title the document has its file name.
  return { fileName: file.name, title: title && title.length <= maximumTitle ? title : null, contentBase64: await encodeFile(file) }
}

export function MarkdownDropzone({ multiple = false, disabled = false, maximumBytes, onChoose }: {
  /** The largest file that the server takes. */
  maximumBytes: number | undefined
  multiple?: boolean
  disabled?: boolean
  onChoose: (files: File[]) => void
}) {
  const [dragging, setDragging] = useState(false)
  const [error, setError] = useState("")
  return <>
    <Button type="button" variant="outline" disabled={disabled} data-dragging={dragging}
      className="h-auto w-full max-w-md flex-col gap-2 rounded-xl whitespace-normal border-2 border-dashed px-4 py-8 data-[dragging=true]:border-primary data-[dragging=true]:bg-accent"
      onClick={() => {
        setError("")
        onChoose([])
      }}
      onDragOver={(event) => {
        if (!event.dataTransfer.types.includes("Files")) return
        event.preventDefault()
        if (disabled) return
        event.dataTransfer.dropEffect = "copy"
        setDragging(true)
      }}
      onDragLeave={() => setDragging(false)}
      onDrop={(event) => {
        event.preventDefault()
        setDragging(false)
        if (disabled) return
        const files = Array.from(event.dataTransfer.files)
        try {
          if (!files.length) return
          if (!multiple) {
            if (files.length !== 1) throw new Error("Drop one Markdown file at a time.")
            validateFile(files[0], maximumBytes)
          }
          setError("")
          onChoose(files)
        } catch (failure) {
          setError(failure instanceof Error ? failure.message : "Could not open the dropped files.")
        }
      }}>
      <Upload className="size-6" aria-hidden />
      <span className="pointer-events-none">{multiple
        ? "Drop Markdown files here or click to browse"
        : "Drop a Markdown file here or click to browse"}</span>
      <span className="pointer-events-none text-xs font-normal text-muted-foreground">.md files{maximumBytes !== undefined && " up to " + uploadLimit(maximumBytes) + " each"}</span>
    </Button>
    {error && <p role="alert" className="mt-2 text-sm text-destructive">{error}</p>}
  </>
}
