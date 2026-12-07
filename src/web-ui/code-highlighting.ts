import bash from "highlight.js/lib/languages/bash"
import csharp from "highlight.js/lib/languages/csharp"
import css from "highlight.js/lib/languages/css"
import javascript from "highlight.js/lib/languages/javascript"
import json from "highlight.js/lib/languages/json"
import powershell from "highlight.js/lib/languages/powershell"
import python from "highlight.js/lib/languages/python"
import sql from "highlight.js/lib/languages/sql"
import typescript from "highlight.js/lib/languages/typescript"
import xml from "highlight.js/lib/languages/xml"
import yaml from "highlight.js/lib/languages/yaml"
import { createLowlight } from "lowlight"

const highlighter = createLowlight({ bash, csharp, css, javascript, json, powershell, python, sql, typescript, xml, yaml })

const extensions = new Map(Object.entries({
  cs: "csharp", csx: "csharp", ps1: "powershell", psm1: "powershell", psd1: "powershell",
  yml: "yaml", yaml: "yaml", json: "json", ts: "typescript", tsx: "typescript",
  js: "javascript", jsx: "javascript", mjs: "javascript", cjs: "javascript", css: "css",
  html: "xml", xml: "xml", csproj: "xml", sql: "sql", py: "python", sh: "bash", bash: "bash",
}))

export interface CodeToken { text: string; className: string }

type Child = ReturnType<typeof highlighter.highlight>["children"][number]

export function highlightCode(path: string, language: string, lines: readonly string[]): CodeToken[][] {
  const declared = language.trim().toLowerCase().replace(/^c#$/, "csharp")
  const extension = path.split(/[./\\]/).at(-1)?.toLowerCase() ?? ""
  const inferred = extensions.get(extension)
  const grammar = declared || (inferred === "yaml" && /^\s*\$[\w:]+\s*=/.test(lines.join("\n"))
    ? "powershell" : inferred)
  const plain = () => lines.map(text => [{ text, className: "" }])
  if (!grammar || !highlighter.registered(grammar)) return plain()

  try {
    const result: CodeToken[][] = [[]]
    const tree = highlighter.highlight(grammar, lines.join("\n"))
    function append(node: Child, classes: string) {
      if (node.type === "text") {
        node.value.split("\n").forEach((text, index) => {
          if (index > 0) result.push([])
          if (text) result[result.length - 1].push({ text, className: classes })
        })
      } else if (node.type === "element") {
        const own = node.properties.className
        const combined = Array.isArray(own) ? [classes, ...own].filter(Boolean).join(" ") : classes
        for (const child of node.children) append(child, combined)
      }
    }
    for (const node of tree.children) append(node, "")
    return result
  } catch {
    return plain()
  }
}
