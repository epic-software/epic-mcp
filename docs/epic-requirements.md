| Field | Value |
|---|---|
| Feature | Epic MCP baseline |
| Document | Canonical requirements |
| Last updated | 2026-11-02 15:32:34 +01:00 |
| Time zone | Europe/Berlin, UTC+01:00 |
| Purpose | Own expected baseline behavior and stable test requirement anchors. |
| Scope | C# behavior selected from the report and explicit baseline choices. |
| Authority | Local source and recorded checks; no business or deployment sign-off |

# Epic baseline requirements

- The report supplies the modular loading design. Caller-contract details live in source XML comments. This page owns the expected invariants and links each test category to one stable anchor.
- Requirement anchors are semantic names, not backlog or ticket identifiers. Every test method declares exactly one Requirement trait.
- [Verification](epic-verification.md) records observed results. A written rule is not a passed check.

## selection

- Reject selection mistakes before code loading.
- Treat missing or blank selection as core only. Trim tokens and return ordinal order. Duplicate IDs and malformed tokens have distinct MOD002 and MOD003 classifications.
- The catalog, not the parser, resolves known module IDs.

## project-boundaries

- Keep business implementations independent.
- Each business project and the host reference only Epic.Mcp as a project dependency. Epic.Mcp has no project reference back to them.

## feature-validation

- Validate metadata before any lifecycle call.
- Reject invalid kinds, blank primitive names, duplicate kind/name pairs, duplicate actions and missing primitive associations. The same name in different kinds is allowed.

## startup-failures

- Fail selected composition before transport output.
- Reject unknown IDs, incompatible manifests, absent required selection, cycles, ID mismatch, package defects, registration failure, invalid scope capture and initialization failure with their MOD classifications.
- The catalog must not enable dependencies implicitly.

## composition-discovery

- Advertise exactly the initialized composition.
- Compare actual SDK tools, resources and prompts with independent wire literals and module descriptors for all eight selections.

## composition-isolation

- Load only selected module implementations.
- Use a fresh process for each load assertion. Keep business assemblies out of Default, unify the shared contract identity, and initialize selected modules once.
- An unselected broken private dependency cannot affect readiness. Conflicting private versions stay in separate contexts.

## composition-capabilities

- Derive UI capability existence from successful initialization.
- Return the exact selected module and authorized action sets. Expose the efficiency asset only while its owning capability exists and is permitted.

## disabled-calls

- Reject direct access to absent capabilities.
- A valid request to an unselected module must fail server-side. A disabled call must not cause its implementation assembly to load.

## authorization

- Check caller permission independently of selection.
- Deny forbidden MCP and UI calls before business invocation. Reject missing bearer credentials on protected HTTP routes. Filter capability discovery by permission.

## rate-budget

- Keep permission denial ahead of budget acquisition.
- A denied action consumes no permit. An allowed action requests one synchronous permit and disposes its lease. Exhaustion returns the stable retry classification.
- Tests control the SDK limiter core; they do not race the production timer.

## optional-evaluation

- Keep host submissions independent of an absent prompt module.
- Return null evaluation when the ready composition lacks prompt evaluation. Do not invoke an absent or forbidden evaluator.
- Forward original prompt text and caller token, await evaluation, and preserve dependent exception identity.

## analysis-orchestration

- Keep external analysis behind an application-owned port.
- Create an adapter per operation. Forward the original request and token. Retain a result only after successful completion.
- Failures and cooperative cancellation retain no unfinished result.

## analysis-retention

- Keep process-local result storage bounded.
- Evict the oldest queued completed result when the documented retention limit is exceeded. Result identity does not imply durable Finding identity.

## roslyn-contract

- Project external syntax diagnostics without field swaps.
- Validate source input and forward cancellation. Preserve diagnostic ID, severity and one-based source coordinates. Diagnostic language is not a fixed business contract.

## finding-validation

- Validate a Finding before persistence.
- Preserve distinct identity, operation key and registration time. Trim title and description, and enforce required fields and documented UTF-16 limits.

## finding-forwarding

- Keep application validation separate from persistence.
- Invalid registration causes zero repository calls. Valid registration forwards the original request and token and awaits the repository result.
- Preserve original repository results and exceptions.

## finding-storage

- Keep durable replay ownership atomic.
- Store Finding content and its unique operation key in one SQLite transaction. Matching replay returns original identity and registration time. Conflicting content is rejected.
- Retrieval and bounded query project persisted fields without swaps. Runtime unavailability has safe MOD101 output and retains the original inner failure locally.

## finding-recovery

- Reconcile a known commit after response loss.
- Discard a committed response and reuse the same operation key after process restart. Recover the original Finding identity.
- This check does not inject an interrupted transaction or an ambiguous external-system commit.

## prompt-rules

- Keep baseline scoring deterministic and bounded.
- Validate prompt text, select one instruction line and evaluate the documented text rules. Pin scores and ordered diagnostics with independent expected literals.
- These rules are an implementation choice, not evidence of business approval.

## prompt-metrics

- Record only successful evaluations.
- Count UTF-16 input units, successful evaluations and mean rounded rule scores. Preserve consistent concurrent snapshots. Rejected or cancelled evaluation changes no measurements.

## mcp-wire

- Exercise production registrations through controlled JSON transport.
- Use the real SDK request path and the real production module registration. Independently inspect request method, identity, payload, input schema and result JSON.
- Successful wire fixtures must satisfy the production contract. Invalid fixtures must be labelled deliberate.

## http-input

- Reject invalid action JSON before business work.
- Valid action input uses the selected module's JSON response schema. Null, non-object and missing required action input must not produce a successful operation.

## cancellation

- Observe explicit protocol and caller cancellation.
- Forward linked caller tokens through application ports and cancel blocked work cooperatively. An explicit MCP cancellation notification targets its exact request identity.
- Cancelling a local wait alone is not proof of remote cancellation.

## shutdown

- Cancel active work and dispose selected services once.
- Normal host shutdown must allow selected work to observe cancellation before process exit. Fixture evidence must prove each selected disposable ran once.
- Do not infer disposal from the shutdown counter or attempt ALC unloading.

## Sources

- [Architecture report](../../ddd-process/epic-base-architecture.md)
- [Current architecture](epic-architecture.md)
- [Shared caller contracts](../src/Epic.Mcp/ModuleContracts.cs)
- [Testing boundaries](epic-testing.md)
- [Verification receipts](epic-verification.md)
