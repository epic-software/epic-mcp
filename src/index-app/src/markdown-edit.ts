export const markdownForTextarea = (value: string) => value.replace(/\r\n|\r/g, "\n")

export interface TextSelection { start: number; end: number }
export interface MarkdownEdit extends TextSelection { text: string }
export interface TextareaInput {
  before: TextSelection
  after: TextSelection
  inputType: string
  data?: string | null
}

function rawOffset(value: string, normalizedOffset: number) {
  let offset = 0
  for (let count = 0; count < normalizedOffset; count++, offset++)
    if (value[offset] === "\r" && value[offset + 1] === "\n") offset++
  return offset
}

export function applyMarkdownEdit(previous: string, edit: MarkdownEdit): string {
  const normalized = markdownForTextarea(previous)
  if (edit.start < 0 || edit.end < edit.start || edit.end > normalized.length)
    throw new RangeError("The edit is outside the Markdown text.")
  const rawStart = rawOffset(previous, edit.start)
  const rawEnd = rawOffset(previous, edit.end)
  const prefix = previous.slice(0, rawStart)
  const suffix = previous.slice(rawEnd)
  const separator = prefix.match(/\r\n|\r|\n/g)?.at(-1)
    ?? suffix.match(/\r\n|\r|\n/)?.[0] ?? previous.match(/\r\n|\r|\n/)?.[0] ?? "\n"
  return prefix + markdownForTextarea(edit.text).replace(/\n/g, separator) + suffix
}

export function resolveTextareaEdit(previous: string, nextValue: string, input: TextareaInput): MarkdownEdit {
  const before = markdownForTextarea(previous)
  const next = markdownForTextarea(nextValue)
  const candidate = (start: number, end: number, text?: string | null): MarkdownEdit | undefined => {
    if (start < 0 || end < start || end > before.length) return
    const length = next.length - before.length + end - start
    if (length < 0) return
    const inserted = text == null ? next.slice(start, start + length) : markdownForTextarea(text)
    if (before.slice(0, start) + inserted + before.slice(end) === next) return { start, end, text: inserted }
  }
  if (input.inputType.startsWith("delete")) {
    if (input.before.start !== input.before.end) {
      const selected = candidate(input.before.start, input.before.end, "")
      if (selected) return selected
    }
    const start = input.inputType.endsWith("Backward") ? input.after.start
      : Math.min(input.before.start, input.after.start)
    const deleted = candidate(start, start + before.length - next.length, "")
    if (deleted) return deleted
  } else {
    const selected = candidate(input.before.start, input.before.end)
    if (selected) return selected
    if (input.data != null) {
      const inserted = markdownForTextarea(input.data)
      const start = input.after.start - inserted.length
      const replaced = candidate(start, start + before.length - next.length + inserted.length, inserted)
      if (replaced) return replaced
    }
  }
  let start = 0
  while (start < before.length && start < next.length && before[start] === next[start]) start++
  let oldEnd = before.length
  let newEnd = next.length
  while (oldEnd > start && newEnd > start && before[oldEnd - 1] === next[newEnd - 1]) { oldEnd--; newEnd-- }
  if (before.slice(start, oldEnd).includes("\n") || next.slice(start, newEnd).includes("\n"))
    throw new Error("The browser did not provide a Markdown edit range.")
  return { start, end: oldEnd, text: next.slice(start, newEnd) }
}
