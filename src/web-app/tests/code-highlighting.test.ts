import assert from "node:assert/strict"
import { test } from "node:test"
import { highlightCode } from "../src/lib/code-highlighting.ts"

test("code highlighting preserves source lines and spans multiline tokens", () => {
  const lines = ["/* first", "second */", "", 'var value = "<tag>";']
  const result = highlightCode("handler.cs", "", lines)
  assert.deepEqual(result.map(line => line.map(token => token.text).join("")), lines)
  assert.match(result[0][0].className, /hljs-comment/)
  assert.match(result[1][0].className, /hljs-comment/)
  assert(result[3].some(token => token.text.includes("<tag>") && token.className.includes("hljs-string")))
})

test("embedded PowerShell and unrecognized languages retain their source text", () => {
  const script = ['  $address = "127.0.0.1"']
  assert(highlightCode("pipeline.yml", "", script)[0].some(token => token.className.includes("hljs-variable")))
  assert.deepEqual(highlightCode("source.unknown", "", ["<script>"]), [[{ text: "<script>", className: "" }]])
})
