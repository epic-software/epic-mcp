import { useState } from "react"
import { Upload } from "lucide-react"
import { marked } from "marked"
import { Button } from "@epic/web-ui/components/button"

import { encodeFile } from "./gateway"

export function cleanMarkdown(markdown: string) {
  return markdown.replace(/\uE200cite(?:\uE202[\w.-]+)+\uE201/g, "")
}

export function documentTitle(markdown: string) {
  const frontMatter = /^---[ \t]*\r?\n([\s\S]*?)\r?\n---[ \t]*(?:\r?\n|$)/.exec(markdown)
  const title = frontMatter?.[1].match(/^title:[ \t]*(.+)$/m)?.[1].trim()
  if (title) return title.replace(/^(["'])(.*)\1$/, "$2")
  const body = frontMatter ? markdown.slice(frontMatter[0].length) : markdown
  for (const token of marked.lexer(body)) {
    if (token.type === "heading" && token.depth === 1 && token.text.trim()) return token.text.trim()
  }
}

function validateFile(file: File) {
  if (!file.name.toLowerCase().endsWith(".md")) throw new Error("Choose a Markdown file ending in .md.")
  if (file.size > 10 * 1024 * 1024) throw new Error("Markdown uploads are limited to 10 MiB.")
}

export async function prepareMarkdownUpload(file: File) {
  validateFile(file)
  const markdown = new TextDecoder("utf-8", { fatal: true }).decode(await file.arrayBuffer())
  const title = documentTitle(cleanMarkdown(markdown))
  return { fileName: file.name, title: title ?? null, contentBase64: await encodeFile(file) }
}

export function MarkdownDropzone({ multiple = false, disabled = false, onChoose }: {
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
            validateFile(files[0])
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
      <span className="pointer-events-none text-xs font-normal text-muted-foreground">.md files up to 10 MiB each</span>
    </Button>
    {error && <p role="alert" className="mt-2 text-sm text-destructive">{error}</p>}
  </>
}
