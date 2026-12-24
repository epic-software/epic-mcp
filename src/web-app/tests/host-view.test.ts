import assert from "node:assert/strict"
import { test } from "node:test"
import { hostViewKey, readHostView } from "../src/tools/host-view.ts"

const ticket = "abcdefghijklmnop_-0123456789"
const expiresAt = "2026-12-15T11:00:00Z"
const meta = (member: unknown) => ({ [hostViewKey]: member })

test("a host view with an https origin, a base64url ticket and an expiry is read", () => {
  assert.deepEqual(readHostView(meta({ origin: "https://host.example", ticket, expiresAt })),
    { origin: "https://host.example", ticket, expiresAt })
})

test("a host view whose origin has a port is read with that port", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example:8443", ticket, expiresAt }))?.origin, "https://host.example:8443")
})

test("a host view whose origin ends in the root slash is read without the slash", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example/", ticket, expiresAt }))?.origin, "https://host.example")
})

test("a ticket of 16 characters is read", () => {
  assert.ok(readHostView(meta({ origin: "https://host.example", ticket: "a".repeat(16), expiresAt })))
})

test("a ticket of 512 characters is read", () => {
  assert.ok(readHostView(meta({ origin: "https://host.example", ticket: "a".repeat(512), expiresAt })))
})

test("launch metadata without a host view gives none", () => {
  assert.equal(readHostView({}), undefined)
})

test("launch metadata that is no object gives no host view", () => {
  assert.equal(readHostView(undefined), undefined)
})

test("a host view that is no object is refused", () => {
  assert.equal(readHostView(meta("https://host.example")), undefined)
})

test("an http origin is refused", () => {
  assert.equal(readHostView(meta({ origin: "http://host.example", ticket, expiresAt })), undefined)
})

test("an origin of another scheme is refused", () => {
  assert.equal(readHostView(meta({ origin: "javascript:alert(1)", ticket, expiresAt })), undefined)
})

test("an origin with a path is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example/api", ticket, expiresAt })), undefined)
})

test("an origin with a query is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example?x=1", ticket, expiresAt })), undefined)
})

test("an origin with a fragment is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example#x", ticket, expiresAt })), undefined)
})

test("an origin with user information is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://user:secret@host.example", ticket, expiresAt })), undefined)
})

test("an origin that is no URL is refused", () => {
  assert.equal(readHostView(meta({ origin: "host.example", ticket, expiresAt })), undefined)
})

test("an origin that is no text is refused", () => {
  assert.equal(readHostView(meta({ origin: 1, ticket, expiresAt })), undefined)
})

test("a ticket of 15 characters is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket: "a".repeat(15), expiresAt })), undefined)
})

test("a ticket of 513 characters is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket: "a".repeat(513), expiresAt })), undefined)
})

test("a ticket with characters outside base64url is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket: "abcdefghijklmnop+/=", expiresAt })), undefined)
})

test("a ticket with a space is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket: "abcdefghijklmnop qrs", expiresAt })), undefined)
})

test("a ticket that is no text is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket: 1234567890123456, expiresAt })), undefined)
})

test("an expiry that is no date is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "tomorrow" })), undefined)
})

test("a host view without an expiry is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket })), undefined)
})

test("an expiry with an offset is read", () => {
  assert.ok(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "2026-12-15T11:00:00+00:00" })))
})

test("an expiry with fractions of a second is read", () => {
  assert.ok(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "2026-12-15T11:00:00.1234567Z" })))
})

test("an expiry that is a number in text is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "1" })), undefined)
})

test("an expiry that is a year is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "2026" })), undefined)
})

test("an expiry that is a date without a time is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "2026-12-15" })), undefined)
})

test("an expiry without a zone is refused", () => {
  assert.equal(readHostView(meta({ origin: "https://host.example", ticket, expiresAt: "2026-12-15T11:00:00" })), undefined)
})