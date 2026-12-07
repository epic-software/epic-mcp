import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { readFileSync } from "node:fs"
import test from "node:test"

const check = readFileSync(new URL("../release/check-sandbox-signer.sh", import.meta.url), "utf8").replace(/\r\n/g, "\n")
const vault = "https://sandbox.vault.azure.net/keys"
const mockAzure = String.raw`
az() {
  case "$8" in
    */keys\?*) operation=list ;;
    */sign\?*) operation=sign ;;
    *) operation=read ;;
  esac
  reason=ForbiddenByRbac
  if [[ "$operation" == "$FIXTURE_OPERATION" ]]; then
    reason=ForbiddenByFirewall
  fi
  printf 'ERROR: Forbidden({\n  "error": {"code":"Forbidden","innererror":{"code":"%s"}}\n})\n' "$reason" >&2
  return 1
}
`

function run(operation = "") {
  const command = process.env.EPIC_TEST_SHELL ?? (process.platform === "win32" ? "C:/Program Files/Git/bin/bash.exe" : "bash")
  const result = spawnSync(command, [], {
    input: mockAzure + check,
    encoding: "utf8",
    env: { ...process.env, FIXTURE_OPERATION: operation, RELEASE_KEY_ID: vault + "/assigned/" + "a".repeat(32),
      SANDBOX_UNASSIGNED_KEY_ID: vault + "/unassigned/" + "b".repeat(32) },
  })
  if (result.error) throw result.error
  return result
}

test("the sandbox check accepts an RBAC denial for each restricted operation", () => {
  const result = run()
  assert.equal(result.status, 0, result.stderr)
  assert.match(result.stdout, /denied key reads, key listing, and signing/)
})

for (const [operation, label] of Object.entries({
  read: "Reading the assigned key",
  list: "Listing vault keys",
  sign: "Signing with an unassigned key",
})) {
  test("a firewall denial fails the sandbox check for " + operation, () => {
    const result = run(operation)
    assert.equal(result.status, 1, result.stderr)
    assert.match(result.stderr, new RegExp(label + " did not return a Key Vault RBAC denial"))
  })
}
