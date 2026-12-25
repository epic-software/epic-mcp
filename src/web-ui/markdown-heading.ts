import { marked } from "marked"

const rules = marked.Lexer.rules.block.gfm

/** How much of a line decides what the line is. A longer run of markers alone is read as text. */
const decisive = 4096

/** Characters that no block starts with, so that a line of prose costs one look and no pattern. */
const prose = /^[^\s#>`~*+\-_=<|:\d[\]]/

/** What ends a list item, by the number of spaces that may come before it: another block, or the next item or HTML. */
const itemEnds = [0, 1, 2, 3].map((spaces) => ({
  other: new RegExp(`^ {0,${spaces}}(?:\`\`\`|~~~|#|(?:(?:- *){3,}|(?:_ *){3,}|(?:\\* *){3,})$)`),
  next: new RegExp(`^ {0,${spaces}}(?:(?:[*+-]|\\d{1,9}[.)])(?:[ \\t].*)?$|<(?:[a-z].*>|!--))`, "i"),
}))

/**
 * The text of the first heading of level one, as the shared Markdown view reads the source. Undefined when there is none.
 *
 * The parser of the view runs one pattern over a whole block and nests, so one long paragraph exhausts its stack. This walks the
 * blocks at the top level line by line instead, and asks the rules of that parser about the start of a line only. It can differ from
 * the view after a quote that holds a fence or a list and goes on without its mark.
 */
export function firstHeading(markdown: string) {
  const source = markdown.includes("\r") ? markdown.replace(/\r\n|\r/g, "\n") : markdown
  let start = 0
  /** Where the search for an underline that began at an earlier line stopped, so that no line is searched twice. */
  let underline = { stop: 0, depth: 0 }

  const endOf = (from: number) => {
    const end = source.indexOf("\n", from)
    return end < 0 ? source.length : end
  }
  const lineAt = (from: number) => source.slice(from, Math.min(endOf(from), from + decisive))
  const blankAt = (from: number) => {
    let index = from
    while (source[index] === " " || source[index] === "\t") index++
    return index >= source.length || source[index] === "\n"
  }
  const after = (from: number) => endOf(from) + 1
  /** The start of the first line from here on for which the test holds, or the end of the text. */
  const until = (from: number, test: (from: number) => boolean) => {
    let index = from
    while (index < source.length && !test(index)) index = after(index)
    return index
  }

  /** Whether the line ends a paragraph above it. The parser ends one before a table, but not in a quote. */
  function interrupts(from: number, quoted = false) {
    if (blankAt(from)) return true
    const line = lineAt(from)
    const next = after(from)
    const delimiter = !quoted && next < source.length && /^ {0,3}[|:-]/.test(source.slice(next, next + 4))
    if (!delimiter && prose.test(line)) return false
    const text = "a\n" + line + "\n" + (delimiter ? lineAt(next) + "\n" : "")
    return rules.paragraph.exec(text)![0].length <= 2
  }

  /** The depth of the heading whose text starts at this line and whose underline follows it, or 0. Its text ends before `stop`. */
  function underlined(from: number) {
    if (!prose.test(source.slice(from, from + 1)) && !rules.lheading.test(lineAt(from) + "\n=")) return { stop: from, depth: 0 }
    if (underline.stop > from) return underline
    let depth = 0
    const stop = until(after(from), (index) => {
      if (prose.test(source.slice(index, index + 1))) return false
      if (endOf(index) - index <= decisive) {
        const mark = /^ {0,3}(=+|-+) *$/.exec(lineAt(index))
        if (mark) depth = mark[1][0] === "=" ? 1 : 2
        if (mark) return true
      }
      return !lineAt(index).trim() || rules.lheading.exec("a\n" + lineAt(index) + "\n=")?.[2] !== "="
    })
    underline = { stop, depth }
    return underline
  }

  function afterFence(from: number, mark: string) {
    const close = until(after(from), (index) => {
      const line = lineAt(index)
      const text = line.replace(/^ {1,3}/, "")
      return text.startsWith(mark) && endOf(index) - index <= decisive && /^[~`]* *$/.test(text.slice(mark.length))
    })
    return after(close)
  }

  function afterList(from: number, bullet: string) {
    const ordered = bullet.length > 1
    const item = new RegExp(`^( {0,3}${ordered ? "\\d{1,9}" : ""}\\${bullet.at(-1)})((?:[\\t ].*)?)$`)
    const width = (line: string) => {
      const column = line.replace(/\t/g, "    ").search(/[^ ]/)
      return column < 0 ? 0 : column
    }
    let index = from
    while (index < source.length) {
      const first = lineAt(index)
      const cap = item.exec(first)
      if (!cap || rules.hr.test(first)) break
      let content = cap[2].replace(/^\t+/, (tabs) => " ".repeat(3 * tabs.length))
      let blank = !content.trim()
      let indent = blank ? 1 : cap[2].search(/[^ ]/)
      if (indent > 4) indent = 1
      content = content.slice(indent)
      indent += cap[1].length
      index = after(index)
      if (blank && index < source.length && blankAt(index)) {
        index = after(index)
        continue
      }
      const { other, next } = itemEnds[Math.min(3, indent - 1)]
      while (index < source.length) {
        const line = lineAt(index)
        if (!prose.test(line) && (other.test(line) || next.test(line))) break
        const empty = !line.trim()
        if (!empty && width(line) < indent && (blank || width(content) >= 4 || other.test(content))) break
        blank ||= empty
        content = line.replace(/\t/g, "    ").slice(indent)
        index = after(index)
      }
    }
    return index
  }

  function afterQuote(from: number) {
    let fence = ""
    let open = false
    let block = true
    return until(from, (index) => {
      const line = lineAt(index)
      if (!/^ {0,3}>/.test(line)) return !open || interrupts(index, true)
      const text = line.replace(/^(?: {0,3}> ?)+/, "")
      const mark = /^ {0,3}(`{3,}|~{3,})/.exec(text)?.[1]
      if (fence) {
        if (mark?.startsWith(fence)) fence = ""
        open = false
      } else {
        fence = mark ?? ""
        // Only a paragraph goes on without its mark. Code does not, and neither does an empty line.
        open = !mark && !!text.trim() && (open && !block || !/^(?: {4}| {0,3}\t)/.test(text))
        block = !mark && (/^ {0,3}#{1,6}(?:\s|$)/.test(text) || rules.hr.test(text))
      }
      return false
    })
  }

  /** The start of the block after the HTML block at this line, or undefined when the line starts none. */
  function afterHtml(from: number) {
    const cap = rules.html.exec(lineAt(from) + "\n")
    if (!cap) return undefined
    const find = (close: string, at: number) => {
      const found = source.indexOf(close, at)
      return found < 0 ? source.length : found + close.length
    }
    const open = source.indexOf("<", from)
    if (cap[1]) {
      const close = new RegExp(`</${cap[1]}>`, "gi")
      close.lastIndex = open
      return close.test(source) ? after(close.lastIndex) : source.length
    }
    if (source.startsWith("<!--", open)) return after(/^<!---?>/.test(source.slice(open, open + 6)) ? open : find("-->", open + 4))
    if (source.startsWith("<?", open)) return find("?>", open + 2)
    if (source.startsWith("<![CDATA[", open)) return find("]]>", open + 9)
    if (source.startsWith("<!", open)) return find(">", open + 3)
    return until(after(from), blankAt)
  }

  while (start < source.length) {
    if (blankAt(start)) {
      start = after(start)
      continue
    }
    const line = lineAt(start)
    if (!prose.test(line)) {
      if (/^(?: {4}| {0,3}\t)/.test(line)) {
        start = after(start)
        continue
      }
      const fence = /^ {0,3}(`{3,}(?=[^`]*$)|~{3,})/.exec(line)
      if (fence) {
        start = afterFence(start, fence[1])
        continue
      }
      const heading = /^ {0,3}(#{1,6})(?=\s|$)/.exec(line)
      if (heading) {
        const text = heading[1].length === 1 && headingText(source.slice(start + heading[0].length, endOf(start)))
        if (text) return text
        start = after(start)
        continue
      }
      if (rules.hr.test(line)) {
        start = after(start)
        continue
      }
      if (/^ {0,3}>/.test(line)) {
        start = afterQuote(start)
        continue
      }
      const list = rules.list.exec(line)
      if (list) {
        start = afterList(start, list[1].trim())
        continue
      }
      const html = afterHtml(start)
      if (html !== undefined) {
        start = html
        continue
      }
      const definition = /^ {0,3}\[/.test(line) && rules.def.exec(source.slice(start, start + decisive))
      if (definition) {
        start += definition[0].length
        continue
      }
    }
    const next = after(start)
    if (next < source.length && /^ {0,3}[|:-]/.test(source.slice(next, next + 4)) && marked.lexer(line + "\n" + lineAt(next))[0].type === "table") {
      start = until(after(next), (index) => blankAt(index) ||
        !prose.test(source.slice(index, index + 1)) && !rules.table.exec("a|b\n-|-\n" + lineAt(index) + "\n")![3])
      continue
    }
    const { stop, depth } = underlined(start)
    if (depth) {
      const text = depth === 1 && source.slice(start, stop).trim()
      if (text) return text
      start = after(stop)
      continue
    }
    start = until(next, (index) => interrupts(index))
  }
}

/** The text of a heading line without its closing marks, which count only after a space. */
function headingText(line: string) {
  const text = line.trim()
  let end = text.length
  while (text[end - 1] === "#") end--
  return end === 0 || text[end - 1] === " " ? text.slice(0, end).trim() : text
}
