import { useState } from "react"
import { MarkdownTextarea } from "../../../web-features/knowledge-index/markdown-textarea.tsx"

export function Markdown() {
  const [value, setValue] = useState("A\r\n\nB")
  return <><MarkdownTextarea aria-label="Markdown" value={value} onValueChange={setValue} />
    <output aria-label="Raw Markdown">{JSON.stringify(value)}</output></>
}
