# Epic Designer MCP Tool Design and Evaluation

**Design proposal.** Proposed tool shapes and thresholds are evaluation inputs. Use the Designer module for the shipped tool contracts. [Designer module](../src/Epic.Modules.Designer/DesignerModule.cs).

The primary acceptance criterion is whether the final saved Designer state matches the user's latest agreed intent, including preservation of unrelated state. A valid tool call can still target the wrong step, alter a link, or encode the wrong threshold. Evaluate the domain state and use the tool call trace to explain the result.

Start with scoped identity resolution and clearer write contracts. Epic now previews and creates one complete scenario per call. Evaluate conversation drafts and larger compound operations against that baseline. This is a design reference based on the 7 December 2026 research report. The patterns and benchmark thresholds are candidates for Epic. Protocol behavior is tied to MCP revision `2026-07-28`.

## Where correctness belongs

| Layer | Responsibility |
| --- | --- |
| Agent | Interpret wording and corrections, choose and sequence tools, resolve named references, ask blocking questions, and explain previews and verified results. |
| Host | Present tools and user choices, supply cross-server policy and consent, and carry the inputs and responses its capabilities support. |
| MCP adapter | Describe the operation and its scope, map typed inputs and receipts, resolve the authenticated caller, demand capabilities, and expose recoverable tool errors. |
| Application | Orchestrate the use case, check access to the target, resolve references, enforce concurrency and replay policy, and coordinate the write. |
| Domain | Enforce ownership, active state, valid placement and order, allowed transitions, link validity, and any adopted branch and graph invariants at their aggregate boundaries. |
| Infrastructure | Provide transaction isolation, persistence, and durable operation state where retries or remote work require it. |

Choose a command boundary by what must be consistent after the call. A change that affects order, links, or reachability can be consequential even when it updates one stored record. An application command can coordinate multiple aggregates without merging their ownership. The .NET tool adapter should depend on use-case contracts and keep orchestration and persistence in the existing layers.

## What Epic already provides

| Area | Behavior in the current checkout | Design implication |
| --- | --- | --- |
| Identity and read-back | `designer_workspace_list` and `designer_domain_list` establish scope. `designer_scenario_list` returns full narratives, placement, root flow IDs, and versions. `designer_flow_read` reads one flow's directly owned steps and includes retired steps. `designer_scenario_trace` returns active steps and linked requirements with implementation evidence and work items. | Keep these reads for supported use cases. Evaluate a smaller lookup path for named scenarios, flows, steps, and requirements, especially when tracing would bring in unrelated provider evidence. [Process tools](../src/Epic.Modules.Designer/DesignerProcessTools.cs), [trace tools](../src/Epic.Modules.Designer/DesignerTraceTools.cs), [Designer module](../src/Epic.Modules.Designer/DesignerModule.cs). |
| Writes and ownership | `designer_scenario_create` saves one new scenario, its flow structure, and links to existing shared requirements together. The versioned scenario and flow tools still handle separate edits. Authoring new shared wording uses the requirement tools. | Use the atomic command for a new scenario and keep shared wording edits explicit because they affect every use. [Scenario creation tools](../src/Epic.Modules.Designer/DesignerScenarioCreationTools.cs), [process authoring](../src/Epic.Designer/Authoring/DesignerProcesses.cs), [requirement authoring](../src/Epic.Designer/Authoring/DesignerRequirements.cs). |
| Scenario and flow model | The narrative has alternative outcomes, open questions, and a process diagram. The structured flow has ordered steps and child flows. The process MCP contract has no separately addressable decision outcomes or branch targets. | Treat decision IDs, outcome IDs, typed conditions, and graph edges in the report as illustrative. Evaluate a first-class model only if editing and verifying those elements separately is valuable. Start local-edit experiments with actual Designer concepts such as a step label or placement. [Workflow contracts](../src/Epic.Designer.Contracts/Workflows.cs), [process tools](../src/Epic.Modules.Designer/DesignerProcessTools.cs). |
| Drafts and previews | `designer_scenario_preview` validates a single creation plan without saving. The web app holds step editor drafts across page remounts, and implementation evidence uses a Git inspection preview ID. | Carry reviewed wording versions from the scenario preview into creation. A resumable conversation draft remains a separate proposal. [Scenario creation tools](../src/Epic.Modules.Designer/DesignerScenarioCreationTools.cs), [step drafts](../src/web-app/src/features/designer/step-draft.ts), [Designer module](../src/Epic.Modules.Designer/DesignerModule.cs). |
| Safety and recovery | The module already gives ID and version guidance. Tools enforce capabilities and publish structured success schemas. Storage and tool policy distinguish rejected writes from an unknown commit outcome. Scenario creation can replay its original receipt from the same plan and key. | Use exact replay for scenario creation and read before retrying direct edits with an uncertain outcome. [Tool policy](../src/Epic.Modules.Designer/DesignerToolPolicy.cs), [unit of work](../src/Epic.Designer.Data.Sql/DesignerUnitOfWork.cs), [tool surface tests](../tests/Epic.ContractTests/DesignerToolSurfaceTests.cs). |

## Choosing the tool boundary

| User intent | Pattern to consider | Why |
| --- | --- | --- |
| Find or inspect an existing item | Scoped search, then a targeted read by ID | Read the minimum state needed to disambiguate, answer, or obtain current versions. |
| Correct a single independent detail | Narrow write | A label change, order change, and link change have different effects. Give each distinct intent a clear contract where the domain can enforce its scope. |
| Save a coherent business operation | Task-oriented application command | Scenario registration can span a narrative, ordered flows and steps, and requirement links. One command can validate and persist the full effect. |
| Apply a variable set of related edits | Typed batch or graph command | Use bounded, typed operations and request-local references to avoid dependent round trips. The command should validate the whole proposed result. A generic patch language adds a second contract for the agent to learn. |
| Capture evolving, incomplete intent | Draft, revise, preview, and apply | Keep open questions and late corrections in draft state. Commit through a distinct operation once the user asks to save. |
| Run long or resumable work | MCP Tasks | Consider bulk import, substantial impact analysis, or large graph generation if measured duration or reconnect requirements justify it. |
| Obtain a blocking human decision inside an operation | Multi Round-Trip Request or task input | A caller can ask ordinary conversational questions while drafting. Use protocol interaction when the server itself needs an answer to continue. |

Use the same application rules for direct saves, draft apply, small edits, and any future batch route. Chaining record-level writes transfers ordering, invariant checks, and recovery decisions to the agent. Prefer named commands for recurring business intents and measure tool overlap before widening the surface. The published guidance supports testing small, distinguishable surfaces and compact results with representative tasks. [Building effective agents][agents], [writing effective tools][tool-design].

## Identity, descriptions, and inputs

- Search by human wording within a known workspace, context, scenario, or flow. Return bounded candidates with stable IDs, names, parent context, position or a short distinguishing description, and current version where useful. Cap result sizes and use an explicit read or include option for larger details.
- Return enough information to distinguish one match, no match, and competing matches. Resolve a known ID directly. For unresolved names, narrow the search using available context before asking the user a specific question. Pass stable IDs and versions from tool results to writes. Validate scope, ownership, and current state again on the server.
- Give each tool a distinct `designer_` name and a human-readable title. Describe the request it serves, whether it writes and when, the affected fields and entities, preservation, and retry behavior. Distinguish similarly named operations explicitly. For example, step wording and step movement should route from different user phrases even when their storage path is shared.
- Document every argument in the emitted schema. Include ID provenance and parent membership, required and optional fields, null versus omitted behavior, enum meanings, value bounds, and the version that controls the write. Use narrow schemas and reject unexpected fields where the contract requires it. Inspect the emitted schemas and real calls across target hosts before changing a contract.
- Choose input style by the consequence of a semantic error. Free text preserves nuance and adds interpretation work inside a tool if used to drive writes. Typed fields make validation deterministic and can encode a plausible but wrong interpretation. For consequential facts, consider sending both original wording and typed interpretation, such as `sourceText` with `amount=10000`, `currency=EUR`, and `operator=greaterThan`. Use the source wording during review to spot normalization errors and use the typed data for execution.
- Reference existing objects by persisted ID. Use typed request-local references such as `clientRef` when one operation introduces several related objects. Validate reference uniqueness, type, scope, and resolution. Return the mapping to persisted IDs so follow-up edits can target the same objects.
- Schema validity covers the shape of the call. Application checks still cover existence, authorization, relationships, version conflicts, and all cross-field and graph rules. For graph designs, examples include valid starts and targets, reachability, ordering, and requirement applicability. Define what is valid in the domain, including loops if the business process allows them. [MCP tools][mcp-tools], [OpenAI function calling][function-calling].

### Example contract to evaluate

A generic `save_scenario(scenario: string)` leaves the effect, scope, and structure implicit. A proposed create-only `designer_scenario_draft_apply` would state that it commits one new scenario after the user asks to save. The required inputs would be `draftId`, `expectedDraftVersion`, the scenario name if still needed, and an `idempotencyKey` for that exact save. The contract would identify any related objects created in the same transaction. An edit-in-place variant would need a base scenario identity and versions. Any newly agreed requirement bindings must be included in the applicable validation and preview rules.

The receipt would include the scenario ID and version, created counts, and mappings from any request-local references. A stale draft would return a conflict that points to the exact draft to reload. This gives the model a recovery path and gives the caller evidence of what committed.

## Write scope, concurrency, retries, and recovery

- Make the preservation promise executable. A local wording correction should keep the target's ID, position, requirement links, and other entries intact. An outcome-label tool, if adopted, should also preserve the branch target and sibling outcomes. Return a receipt with changed fields, the new version, and enough preserved IDs or counts for the caller to verify the result. Check identities and associations where counts could hide a substitution.
- Use versions for all retained structures the command can alter, including source and destination parent flows when a move changes both. An older version should lead to a read, re-evaluation of intent against current state, and a deliberate retry. Supplying the current version blindly can overwrite an intervening edit.
- Give retry-sensitive saves a stable idempotency key for the same operation and payload. Scope replay to the authorized actor and workspace. A matching replay should return the original receipt even if the successful run advanced the version. A reused key with a different payload should return a conflict. Persist the receipt and domain write together where possible, and handle simultaneous submissions of the same key so only one takes effect.
- Use one transaction for related changes in a local store. An invalid link or failed step save should reject the complete command. Where a remote system or multiple stores prevent a single transaction, expose durable operation status and a continuation or reconciliation use case. Report completed and pending effects. Resume only missing work, and use the same key after a timeout with an uncertain result.
- Return structured, compact receipts with a committed status, IDs, new versions, important changes and preservation, and created counts or resolved references when useful. Verify by reading the affected state when the receipt is incomplete, the commit outcome is unknown, or the user's request calls for confirmation.
- Use stable error codes, a short user-facing explanation, and enough structured correction data to choose the next step. Examples include ambiguity with candidates, a version conflict with a read target, a missing or mis-scoped reference with its field path, unmet draft requirements, and an unknown write outcome with an operation lookup. Report execution failures as tool errors using `isError` where applicable. Use protocol errors for protocol-level failures. [MCP tools][mcp-tools].

## Conversational capture and preview

Consider a dedicated scenario capture pilot with an explicit, versioned `draftId`. Store the handle and state in the application so a caller can resume after reconnect or from another authorized client. A started or revised draft can hold source wording, a normalized scenario, assumptions, and blocking questions with the affected fields. Give every draft mutation an expected version. Capture a correction against the same handle instead of recreating the draft, and ask only questions whose answers are needed to proceed.

A preview should be read-only and show the draft version, intended creations and edits, ordering, outcomes and links where supported, unresolved questions, and material differences from saved state. Preview and apply should share validation and interpretation. Bind apply to the intended draft version and, for edits, to the affected persisted versions so an intervening change can be reviewed. Use an explicit save intent as the production write boundary. A user who requests a preview can review and revise in place. A complete save request can go directly to the applicable validated command when no separate preview was requested or required by host policy. [Direct calls for approval-sensitive writes][direct-tools].

The proposed path below shows when a draft can become a verified save and when the workflow ends after review.

```mermaid
flowchart TD
    A["Resolve existing references"] --> B["Start or revise draft"]
    B --> C["Preview draft version"]
    C --> D{"User asks to save?"}
    D -->|Revise or clarify| B
    D -->|Preview only| H["End after review"]
    D -->|Save| E{"Validation and versions pass?"}
    E -->|Needs revision or fresh read| B
    E -->|Pass| F["Commit atomically"]
    F --> G["Read back saved state"]
```

With a preview-only request, stop at the preview. If the commit response is lost, use the recovery path in [Write scope, concurrency, retries, and recovery](#write-scope-concurrency-retries-and-recovery).

## MCP placement and .NET implementation

| Interface | Use in Designer |
| --- | --- |
| Tools | Model-discoverable operations and queries. Publish input and success output schemas with effect hints. Keep essential routing information in the tool's name, description, and parameter descriptions. [MCP tools][mcp-tools]. |
| Resources | Client-selected, read-only context such as terminology, a scenario schema, or catalog references. Verify that the intended host attaches the context when it is needed. [MCP resources][mcp-resources]. |
| Prompts | User-invoked templates such as capturing a scenario or reviewing missing decisions. Keep tool references synchronized with the registered surface. [MCP prompts][mcp-prompts]. |
| Server instructions | Cross-tool rules such as resolving IDs before edits, using the latest versions, and using draft tools for exploration when available. Put routing specific to one operation in its description. [MCP architecture][mcp-architecture]. |
| Host and client | Apply consent and cross-server policy, show capability and effect information, and pass user decisions back to the server. Check which metadata, instructions, result fields, and error content each supported host actually shows the model. [MCP architecture][mcp-architecture], [OpenAI MCP integration][mcp-openai]. |

- Use annotations for advisory read-only, destructive, idempotent, and open-world classifications. Enforce access and write guarantees in the application and test them through normal tool entry points. A title, resource, hint, or instruction can be omitted or transformed by a host. [MCP tools][mcp-tools].
- Keep typed .NET request and result records, attribute-based discovery, and the existing module registration. Extend the existing structured result and error mapping for commands and reads. Derive and inspect JSON Schema from method signatures, descriptions, and request DTOs. Treat the research's generic hosting and handler examples as sketches. Epic already pins MCP C# SDK `2.4.1`. Check the package and negotiated capabilities for both stdio and HTTP deployments before adopting revision-specific behavior. [Package versions](../Directory.Packages.props), [MCP C# SDK versioning][sdk].
- MCP `2026-07-28` has a stateless protocol core. Persist draft and operation state explicitly. For Multi Round-Trip Requests, the server returns `resultType: "input_required"` with the requested inputs, and the client reissues the original request with `inputResponses` and any opaque `requestState`. For long-running work, the Tasks extension returns a task handle and supports status, cancellation, and input during execution. Persist handles when work must survive restart. Test capability negotiation and client support before relying on either mechanism. The v2 Tasks wire format has its own extension and requires revision `2026-07-28` or later. [MCP architecture][mcp-architecture], [multi round-trip requests][mrtr], [Tasks specification][tasks], [C# SDK Tasks][sdk-tasks].

## Conversation cases for design review

| Case | Expected behavior and acceptance check |
| --- | --- |
| Find requirements for a named approval step | Resolve the scenario and step within scope. Read linked requirements by stable identity. Distinguish lookalike steps by parent flow or placement. The answer names the intended step's linked requirement IDs and no write occurs. |
| Correct one label or branch | Route wording and topology changes according to their effects. For a wording correction, compare the targeted entity before and after and assert that identity, links, order, and any branch target and sibling outcomes match. Start with step labels in the current model. |
| Capture a rough scenario over several turns | Amend the same draft when the user adds a late director bypass. Ask about the missing rejection path only when the answer is necessary. A preview should include the bypass, the return-for-revision outcome, and the Finance threshold. Assert zero production writes. |
| Save a complete scenario | Resolve requirement IDs and check step bindings. Register the agreed narrative, ordered flow, and links. Verify the persisted IDs, ordering, and exact bindings. Compare atomic creation with the pre-feature sequence of scenario save, flow save, and link calls under injected failure. |
| Correct an interpretation after save | If exactly EUR 10,000 was routed to Finance by mistake, narrow the condition from greater-than-or-equal to strictly greater-than where structured conditions exist. Verify the boundary and that unrelated data survives. Use the same principle for corrections to a saved narrative or diagram in the current model. |
| Recover from a stale write, a lost response, or a partial save | Re-read and reconsider after a conflict. For a lost response, reconcile or replay the same operation and verify one logical write. For a partial external failure, verify completed and pending effects and resume only the missing work. |
| Reject an impossible edit or unrelated chatter | Use a recoverable domain error for invalid references or placement. Check that failed commands produce no unintended writes. Chatter that calls for no application action should trigger no tool call. |

The same separation applies when a workflow combines Designer and provider actions. Resolve identities, show the intended effect when the user asks to review it, and give actions with external effects a visible authorization boundary and an observable receipt. A composite command makes sense when the application can define and recover the business operation across those effects.

## Evaluation plan

Build a benchmark of roughly 100 to 300 realistic conversations, as proposed by the report. Include simple and ambiguous lookups, local wording and order changes, progressive capture across three to eight turns, late exceptions, preview-only, complete saves, stale versions, retries, partial failures, rejected interpretations, invalid requests, and chatter. For each fixture, record initial state, latest agreed intent, expected persisted state, preserved state, expected abstention or blocking questions, and any expected tool routing that matters for the case. Exercise the normal MCP entry points and use repository acceptance requirements as the baseline for existing behavior. Keep the affected domain, process, MCP contract, payload, and browser suites aligned with canonical requirements when behavior changes. [Designer acceptance requirements](../tests/Epic.ContractTests/Requirements/designer-business-acceptance.json).

Score semantic intent separately from structural guarantees. Assert IDs, topology, order, persisted links, versions, and preservation deterministically. Use a blinded semantic reviewer for meaning that assertions cannot capture. Judge against the full transcript and the saved state. A plausible final response is insufficient evidence of a correct write. [Writing effective tools][tool-design], [Microsoft Foundry evaluators][foundry].

| Metric | Measurement |
| --- | --- |
| Intent match | Saved outcomes equivalent to the latest agreed intent divided by eligible save cases. Count failed or missing saves against the denominator. |
| Tool selection and input accuracy | Correct decisions over tool-decision opportunities, including abstention. Semantically correct required arguments over required arguments. Record tool execution success and correct use of results separately. |
| Stable-ID accuracy | Writes targeting the intended persisted entity divided by attempted writes. Track guessed and wrong-scope IDs. |
| Link and unrelated-state preservation | Edits that preserve every unrelated link divided by relevant edits. Apply the same check separately to unrelated identities, order, branches, and scenario data. |
| Graph integrity | Saved scenarios satisfying every adopted invariant divided by saved scenarios. Pair with save completion so rejecting all saves cannot improve the headline result. |
| Clarification quality | Inferable or already answerable questions divided by all questions. Blocking ambiguities that triggered a question divided by all blocking ambiguities. |
| Retry duplication and recovery | Retry cases producing any duplicate entity or link divided by retry cases. Injected failure cases reaching correct final state divided by injected failure cases. |
| Writes before save intent | Preview conversations with any production write before explicit save intent divided by preview conversations. Treat each occurrence as a defect. |
| Cost and latency | Record call count, dependent write count, token use, clarification count, median and p95 latency, and time to recover. |

Run paired comparisons on the same fixtures with the model version, system instructions, temperature, and reasoning configuration held constant. Capture both accuracy and cost. Compare the pre-feature low-level call chains with task-oriented save, direct capture with explicit draft and preview, typed-only input with source wording plus typed input, generic graph patches with named commands, and overlapping descriptions with sharply scoped tools. Inspect the model-visible surface in each target host and record the host, SDK, and protocol revision for each run.

## Implementation order and decision gates

The numeric gates below came from the research report. Use them as starting hypotheses for Epic's benchmark.

| Order | Change to evaluate | Evidence for adoption |
| --- | --- | --- |
| 1 | Improve scoped identity resolution and targeted reads | Fewer guessed IDs, wrong-target writes, oversized reads, and questions answerable from existing data. |
| 2 | Strengthen existing write contracts | Clearer routing and preservation, usable versions and errors, and fewer duplicates or mistaken retries. Confirm actual writes match the descriptions. |
| 3 | Pilot scenario drafts and preview | Any production write in preview-only cases, or at least a 5 percentage point increase in multi-turn intent match. |
| 4 | Promote a recurring multi-call save to a domain command | At least a 5 percentage point gain in complete-save intent match, or at least a 50% reduction in link or graph defects. Require no more than a 20% relative increase in unnecessary clarification. |
| 5 | Consider typed graph or batch edits | More than 25% of successful edits require at least four dependent writes and those chains recover materially worse than single-command edits. Confirm that named commands leave common compositions unserved. |
| 6 | Adopt Tasks or server elicitation for observed cases | p95 regularly exceeds the host's comfortable interactive window, work requires resumability, or the server needs a blocking human decision during execution. |

Resolve scope before committing to a broad redesign. Decide whether structured branches deliver value beyond the existing narrative and diagram, what a durable draft must retain and for how long, and which aggregate versions matter to a complete save. Record any breaking tool rename, input change, output change, or behavior change when proposing it so consumers can evaluate the impact.

## Sources

- *Designing Agent Tools That Turn Conversation Into Accurate Application Work*, supplied research report, 7 December 2026. Source for the example conversations, Epic design options, and candidate benchmark gates.
- [Epic Designer tool registration and server instructions](../src/Epic.Modules.Designer/DesignerModule.cs).
- [Epic Designer workflow contracts](../src/Epic.Designer.Contracts/Workflows.cs).
- [MCP architecture, revision 2026-07-28][mcp-architecture].
- [MCP tools][mcp-tools], [resources][mcp-resources], and [prompts][mcp-prompts].
- [MCP Multi Round-Trip Requests][mrtr] and [Tasks extension][tasks].
- [MCP C# SDK versioning][sdk] and [Tasks integration][sdk-tasks].
- [Anthropic on effective agent architecture][agents] and [tool design and evaluation][tool-design].
- [OpenAI function calling][function-calling], [MCP integration][mcp-openai], and [direct versus programmatic tool calls][direct-tools].
- [Microsoft Foundry evaluation metrics][foundry].

[mcp-architecture]: https://modelcontextprotocol.io/specification/2026-07-28/architecture
[mcp-tools]: https://modelcontextprotocol.io/specification/2026-07-28/server/tools
[mcp-resources]: https://modelcontextprotocol.io/specification/2026-07-28/server/resources
[mcp-prompts]: https://modelcontextprotocol.io/specification/2026-07-28/server/prompts
[mrtr]: https://modelcontextprotocol.io/specification/2026-07-28/basic/patterns/mrtr
[tasks]: https://tasks.extensions.modelcontextprotocol.io/specification/2026-07-28/tasks
[sdk]: https://csharp.sdk.modelcontextprotocol.io/v2/versioning.html
[sdk-tasks]: https://csharp.sdk.modelcontextprotocol.io/v2/concepts/tasks/tasks.html
[agents]: https://www.anthropic.com/research/building-effective-agents
[tool-design]: https://www.anthropic.com/research/writing-tools-for-agents
[function-calling]: https://developers.openai.com/api/docs/guides/function-calling
[direct-tools]: https://developers.openai.com/api/docs/guides/tools-programmatic-tool-calling
[mcp-openai]: https://developers.openai.com/api/docs/guides/tools-connectors-mcp
[foundry]: https://learn.microsoft.com/en-us/azure/foundry/concepts/built-in-evaluators
