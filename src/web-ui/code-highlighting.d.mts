export interface CodeToken {
  text: string
  className: string
}

export function highlightCode(path: string, language: string, lines: readonly string[]): CodeToken[][]
