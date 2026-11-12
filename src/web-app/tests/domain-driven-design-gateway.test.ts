import assert from "node:assert/strict"
import { test } from "node:test"
import type { BoundedContextInput } from "../src/modules/domain-driven-design/domain/model.ts"
import { createDomainDrivenDesignGateway } from "../src/modules/domain-driven-design/gateway.ts"

test("an unselected DomainDrivenDesign module makes no model read or edit requests", async () => {
  let calls = 0
  const gateway = createDomainDrivenDesignGateway(async <T>() => { calls++; return {} as T }, false)
  await assert.rejects(gateway.readModel(), /Enable the DomainDrivenDesign module/)
  await assert.rejects(gateway.saveBoundedContext({ name: "Payments", purpose: "Settle orders", scope: "Payments", exclusions: "Fulfilment", notes: "Keep settlement atomic", reviewStatus: "Draft", expectedVersion: 0 }), /Enable the DomainDrivenDesign module/)
  assert.equal(calls, 0)
})

test("selected model edits preserve the caller version and cancellation at the new module boundary", async () => {
  const controller = new AbortController()
  const requests: { name: string; args: Record<string, unknown>; signal?: AbortSignal }[] = []
  const gateway = createDomainDrivenDesignGateway(async <T>(name: string, args: Record<string, unknown>, signal?: AbortSignal) => {
    requests.push({ name, args, signal }); return {} as T
  }, true)
  await gateway.readModel(controller.signal)
  const input: BoundedContextInput = { name: "Payments", purpose: "Settle orders", scope: "Payments", exclusions: "Fulfilment", notes: "Keep settlement atomic", reviewStatus: "Draft", expectedVersion: 7 }
  await gateway.saveBoundedContext(input, "context")
  assert.deepEqual(requests, [
    { name: "domain_driven_design_model_get", args: {}, signal: controller.signal },
    { name: "domain_driven_design_context_update", args: { id: "context", input }, signal: undefined },
  ])
})
