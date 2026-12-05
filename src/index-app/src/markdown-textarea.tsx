import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ComponentProps } from "react"
import { Textarea } from "@epic/web-ui/components/textarea"
import { applyMarkdownEdit, markdownForTextarea, resolveTextareaEdit, type TextSelection, type TextareaInput } from "./markdown-edit"

type Props = Omit<ComponentProps<typeof Textarea>, "value" | "defaultValue" | "onChange"> & {
  value: string
  offsets?: readonly number[]
  onValueChange: (value: string, offsets: readonly number[]) => void
}
type Entry = { value: string; offsets: readonly number[]; selection: TextSelection }
const noOffsets: readonly number[] = []
const selection = (node: HTMLTextAreaElement): TextSelection => ({ start: node.selectionStart, end: node.selectionEnd })

export function MarkdownTextarea({ value, offsets = noOffsets, onValueChange, ...props }: Props) {
  const node = useRef<HTMLTextAreaElement>(null)
  const model = useRef({ value, offsets, undo: [] as Entry[], redo: [] as Entry[] })
  const change = useRef(onValueChange)
  change.current = onValueChange
  const pending = useRef<(TextareaInput & { value: string }) | null>(null)
  const composition = useRef<Entry | null>(null)
  const [error, setError] = useState("")
  useLayoutEffect(() => {
    const current = model.current
    if (current.value !== value || current.offsets.length !== offsets.length) {
      model.current = { value, offsets, undo: [], redo: [] }
    } else if (current.offsets.some((offset, index) => offset !== offsets[index])) {
      const cursor = node.current ? selection(node.current) : { start: 0, end: 0 }
      current.undo.push({ value, offsets: current.offsets, selection: cursor })
      current.redo = []
      current.offsets = offsets
    }
  }, [value, offsets])

  const restore = useCallback((direction: "undo" | "redo") => {
    const element = node.current
    if (!element) return
    const current = model.current
    const entry = current[direction].pop()
    if (!entry) return
    current[direction === "undo" ? "redo" : "undo"].push({ value: current.value, offsets: current.offsets, selection: selection(element) })
    current.value = entry.value
    current.offsets = entry.offsets
    pending.current = null
    setError("")
    element.value = markdownForTextarea(entry.value)
    change.current(entry.value, entry.offsets)
    element.setSelectionRange(entry.selection.start, entry.selection.end)
  }, [])

  useEffect(() => {
    const element = node.current!
    const beforeInput = (event: InputEvent) => {
      if (event.inputType === "historyUndo" || event.inputType === "historyRedo") {
        if (event.cancelable) {
          event.preventDefault()
          restore(event.inputType === "historyUndo" ? "undo" : "redo")
        }
        return
      }
      pending.current = { value: model.current.value, before: selection(element), after: selection(element),
        inputType: event.inputType, data: event.data }
    }
    element.addEventListener("beforeinput", beforeInput)
    return () => element.removeEventListener("beforeinput", beforeInput)
  }, [restore])

  return <>
    <Textarea {...props} ref={node} value={markdownForTextarea(value)}
      onKeyDown={event => {
        props.onKeyDown?.(event)
        if (event.defaultPrevented || !(event.ctrlKey || event.metaKey) || event.altKey) return
        if (event.key.toLowerCase() === "z" || event.key.toLowerCase() === "y") {
          event.preventDefault()
          restore(event.key.toLowerCase() === "y" || event.shiftKey ? "redo" : "undo")
        }
      }}
      onCompositionStart={event => {
        props.onCompositionStart?.(event)
        composition.current = { value: model.current.value, offsets: model.current.offsets, selection: selection(event.currentTarget) }
      }}
      onCompositionEnd={event => {
        props.onCompositionEnd?.(event)
        const initial = composition.current
        if (initial && initial.value !== model.current.value) {
          model.current.undo.push(initial)
          model.current.redo = []
        }
        composition.current = null
      }}
      onChange={event => {
        const element = event.currentTarget
        const captured = pending.current
        pending.current = null
        const activeComposition = composition.current
        const before = activeComposition?.selection ?? captured?.before ?? selection(element)
        const previous = activeComposition?.value ?? captured?.value ?? model.current.value
        const native = event.nativeEvent as InputEvent
        try {
          const edit = resolveTextareaEdit(previous, element.value, { before, after: selection(element),
            inputType: activeComposition ? "insertCompositionText" : captured?.inputType ?? native.inputType ?? "",
            data: captured?.data ?? native.data })
          const next = applyMarkdownEdit(previous, edit, activeComposition?.offsets ?? model.current.offsets)
          if (model.current.value === next.value && next.offsets.every((offset, index) => offset === model.current.offsets[index])) return
          if (!activeComposition) {
            model.current.undo.push({ value: model.current.value, offsets: model.current.offsets, selection: before })
            model.current.redo = []
          }
          model.current.value = next.value
          model.current.offsets = next.offsets
          setError("")
          onValueChange(next.value, next.offsets)
        } catch {
          element.value = markdownForTextarea(model.current.value)
          element.setSelectionRange(before.start, before.end)
          setError("Could not apply this edit. Select the text and replace it again.")
        }
      }} />
    {error && <p role="alert">{error}</p>}
  </>
}
