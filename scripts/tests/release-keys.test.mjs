import assert from "node:assert/strict"
import { createPublicKey } from "node:crypto"
import { readFileSync } from "node:fs"
import { test } from "node:test"

const read = path => readFileSync(new URL("../../" + path, import.meta.url), "utf8").replaceAll("\r\n", "\n")
const posix = read("scripts/install.sh")
const windows = read("scripts/install.ps1")
const macos = read("scripts/release/verify-macos-release.sh")

function pins(source) {
  const block = source.match(/^ *# BEGIN EPIC RELEASE KEYS\n([\s\S]*?)^ *# END EPIC RELEASE KEYS$/m)
  assert.ok(block, "Missing release key markers")
  return block[1].trim()
}

function rsaIdentity(key) {
  assert.equal(key.asymmetricKeyType, "rsa")
  assert.equal(key.asymmetricKeyDetails.modulusLength, 3072)
  const { n, e } = key.export({ format: "jwk" })
  return n + "." + e
}

function pemPins(source) {
  const block = pins(source)
  const keys = block.match(/-----BEGIN PUBLIC KEY-----\n[A-Za-z0-9+/=\n]+?-----END PUBLIC KEY-----/g) ?? []
  assert.equal(keys.join("\n"), block, "Unexpected content in the PEM block")
  return keys.map(key => rsaIdentity(createPublicKey(key))).sort()
}

function windowsPins(source) {
  const block = pins(source)
  if (!block) return []
  return block.split("\n").map(line => {
    const key = line.trim().match(/^@\{ Modulus = '([A-Za-z0-9+/=]+)'; Exponent = '([A-Za-z0-9+/=]+)' \}$/)
    assert.ok(key, "Invalid PowerShell release pin")
    const [n, e] = key.slice(1).map(value => {
      const bytes = Buffer.from(value, "base64")
      assert.equal(bytes.toString("base64"), value)
      return bytes.toString("base64url")
    })
    return n + "." + e
  }).sort()
}

test("Windows, Linux and macOS trust the same release keys and require a pin at cutover", () => {
  const policy = posix.match(/^manifest_policy=(rollout|required)$/m)?.[1]
  assert.ok(policy, "Missing Linux manifest policy")
  assert.equal(windows.match(/^\$manifestPolicy = '(rollout|required)'$/m)?.[1], policy)
  const keys = pemPins(posix)
  assert.deepEqual(windowsPins(windows), keys)
  assert.deepEqual(pemPins(macos), keys)
  assert.equal(new Set(keys).size, keys.length, "Duplicate release key")
  if (policy === "required") assert.ok(keys.length, "Manifest enforcement requires a production key")
})
