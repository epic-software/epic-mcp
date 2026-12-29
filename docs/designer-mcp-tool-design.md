# Epic Designer MCP tool design recommendations

The tools that record evidence and work item links on a host are described in [Designer evidence on a host](designer-evidence-on-a-host.md).

**Design proposal.** The sample commands and evaluation gates describe proposals. Use the Designer module for the shipped tool contracts. [Designer module](../src/Epic.Modules.Designer/DesignerModule.cs).

Research synthesis recorded on 7 December 2026. Scope covers conversational authoring of scenarios, flows, steps, decisions, and requirement links. The recommendations describe candidate changes to Designer.

## Executive summary

A Designer operation succeeds when the stored model matches the conversation. A successful tool receipt can still leave the user with the wrong number of scenarios, a misleading process sketch, or requirements attached at the wrong level. The agent needs to understand what one call changes and then verify the resulting structure.

- Improve the existing authoring prompt, tool descriptions, field guidance, and readback instructions first. Preserve the current stable IDs, version guards, and scoped access checks.
- Evaluate the complete conversation against persisted Designer state. Use lookup, single edits, draft conversations, explicit authoring requests, and corrections as separate tasks.
- Add a compound authoring operation if the evaluations show that clients struggle to apply related changes reliably. Give the operation enough intent and version information to validate the complete change before writing.
- Extend the stored model when a real workflow needs addressable decisions, guaranteed diagram round-tripping, or direct scenario-level requirements. Each extension solves a distinct problem.

## What the release-delivery case taught us

The initial wording referred to a scenario and processes beneath it. The agent created one overview scenario with six child flows. The later clarification called for six peer scenarios in one section. The stored model could represent either structure, and all the individual writes were valid. The discrepancy was visible only by comparing the result with the intended catalogue.

The correction moved the six existing flows and retained 29 step IDs, 33 shared requirements, and 71 links. The old overview flow was left empty and unassigned. Use those counts as fixture expectations for structural correction and identity preservation.

| Layer | What to check in Designer |
| --- | --- |
| Intent interpretation | Capture the requested object type, count, scope, placement, and hierarchy before mutating. Explicit peer titles and count resolve vague relational language. |
| Tool selection | A scenario save creates or edits one catalogue item. Saving six child flows under it still yields one scenario. |
| Tool metadata | Explain the difference between catalogue placement and process containment at the point where the agent chooses a tool. |
| Domain model | The existing model can store peer scenarios and subordinate flows. Durable branches and direct scenario applicability are separate design decisions. |
| Verification | Read the catalogue and scenario trace. Compare saved identities, ordering, root assignments, branches, and requirement targets with the intended result. |

## Model the business unit first

| Designer concept | How to recognize it |
| --- | --- |
| Section | Organizes catalogue items. It does not have a business trigger or execution outcome. |
| Scenario | Has a recognizable trigger, a participant or responsible system, and an outcome someone can inspect independently. It can have a root process flow. |
| Subprocess | Decomposes a containing process. Its result normally determines how that process continues. It can be represented as a child flow. |
| Step | A recognizable action, check, observation, or state transition with one principal responsibility and a stable identity. |
| Decision | Evaluates a known fact or condition and selects among explicit outcomes. Each outcome names a continuation, stop, retry, or handoff. |
| Alternative outcome | Records what happens on a non-success path and where execution goes. Record the decision that produces it when that relationship matters. |

Use the actor, trigger, and independent outcome test early. A key rotation can fail or succeed independently of a beta publication and has a different trigger. Checking signing provenance ordinarily belongs inside publication. A catalogue grouping can contain both workflows without implying that one executes the other.

## Design for the conversation

- Distinguish the user's request to look up, outline, revise a draft, or save. An outline can accumulate across messages. Keep confirmed facts, assumptions, and questions separate so a later correction can update the right part of the draft.
- Resolve the workspace, context, section, and existing records through reads. Match known names or IDs, ask when the destination remains ambiguous, and surface multiple plausible matches. Use discovered IDs for existing objects and allocate new stable IDs only for intended creations.
- Read existing scenarios and requirements before creating counterparts. Prefer editing or reusing the matching record when the user describes the same business unit or rule. Confirm identity before replacing wording or structure.
- Clarify when plausible interpretations change which records will be created or replaced, their hierarchy, the relevant scope, or a requirement's target. Resolve small naming and phrasing decisions from context. An explicit peer count with named scenarios needs no hierarchy question.
- Capture the structural intent in one compact plan. Include count, ordered titles, actual catalogue placement, hierarchy, and whether items are new or existing. Show the plan for unclear or consequential changes. Treat an unambiguous save request as authorization to carry out that stated operation, subject to the application's access controls.
- When a user gives new information before save, revise the plan. When they correct a committed result, read the current state and make the smallest identity-preserving edit. Distinguish a proposal from a verified saved result in the final reply.

## Choose a tool shape by the work it represents

| Pattern | Good fit in Designer | Trade-off to evaluate |
| --- | --- | --- |
| Search, list, and resolve | Find a context, scenario, step, or canonical requirement by name and return its stable identity. | Narrow discovery saves context and reduces wrong-target writes. A detailed read still needs to provide content and current versions. |
| Read and trace | Inspect exactly one flow, see where a requirement is used, or verify a scenario after saving. | Keep ordinary authoring readback usable even when hosted evidence is unavailable. Use trace for detail and a compact result when the agent only needs identities and counts. |
| Single-record write | Rename a scenario, edit one step, or attach a requirement to a particular active step. | Fine control and a small effect boundary. Several independent calls can expose intermediate state or leave a partial edit. |
| Task-oriented authoring | Save a complete scenario or a related set whose catalogue shape, steps, and links must agree. | The application sees the whole intent. The request is larger and needs explicit ownership, versions, and write semantics. |
| Preview and apply | Inspect a correction, multi-record authoring request, or move before committing. | Guard a useful preview against stale state. Measure whether an extra call avoids rework and when it adds friction. |
| Draft and resume | Refine a substantial or collaborative outline across messages or sessions. | Start with a conversational draft. Add persisted drafts if people need to resume, share, or review them independently. |
| Asynchronous operation | Consider for long-running or cross-system work where an ordinary command cannot wait for the outcome. | Requires durable progress, a way to inspect or cancel work, and specific reconciliation rules. A normal local edit can stay synchronous. |

These patterns can coexist. An agent should be able to read a trace or edit one step even if a compound authoring operation exists. The choice depends on the coherence boundary of the user's action and the cost of partial completion.

## Put guidance where the agent can use it

| Layer | Include |
| --- | --- |
| Module or server instructions | Short rules shared by several tools, such as peer scenarios versus child flows, explicit scope, stable identity, canonical requirements, and readback after an unknown outcome. |
| Tool name, title, and description | The object the tool acts on, what one call reads or changes, when to choose it, and the prerequisite that distinguishes it from a similar tool. |
| Input schema | Real field names, where IDs and versions come from, allowed values and combinations, and the difference between omitting, clearing, and replacing a value. Include examples for confusing fields where the client surfaces them. |
| Output schema and receipt | The saved or projected identifiers, versions, counts, placement, links and outcome the agent needs for its next decision. Keep results compact enough to use. |
| Prompt or resource | A reusable conversational authoring workflow, an example, or reference semantics. Verify whether the client loads it. Critical boundaries also belong in the tool description and application behavior. |
| Application rules | Authorization, validation, version checks, identity uniqueness, reference integrity, transaction scope, and retry behavior. These must hold independently of how the client interprets metadata. |

Review the published tools/list payload. Epic already uses SDK-generated parameter descriptions and nested record descriptions. A source comment or prompt only helps if the client exposes it where the agent chooses the tool. Keep the vocabulary consistent between the UI, prompt, tool descriptions, schemas, and examples. [Current Designer workflow schema descriptions](../src/Epic.Modules.Designer/SchemaText/WorkflowsSchemaText.cs) · [MCP tools specification](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)

## Improve the existing authoring prompt

Before atomic creation, the “Author a scenario” prompt ended at saving the narrative and optional root. It now resolves scenario and requirement IDs, routes review to `designer_scenario_preview`, and uses `designer_scenario_create` for an explicitly requested save of one scenario with its flow and existing requirement links. Catalogue and trace reads verify the result. [Current Designer prompt](../src/Epic.Modules.Designer/DesignerPrompts.cs)

- Confirm whether the proposed content describes one scenario, several peers, or steps within an existing one. Set the intended catalogue result before saving.
- Capture the sketch, including decisions and alternate outcomes, and map each step to the relevant requirement. Mark proposed rules separately from requirements stated by the user or found in a source.
- Resolve existing flows, steps, and requirements before choosing create, attach, edit, or link. Record source references when they establish facts or wording.
- Carry the requirement wording versions shown in preview into a requested save. End review-only requests after returning the preview. Ask again when a new choice materially changes the approved scope.
- Finish with catalogue and trace readback. Compare the complete result with the requested structure and coverage.

## Rewrite the tools with their actual contracts

| Tool | Suggested description or addition |
| --- | --- |
| `designer_scenario_preview` | Validates one planned scenario and shows its placement, flows, steps, and the wording versions of linked requirements. |
| `designer_scenario_create` | Saves one new scenario and its supplied process structure and links to existing requirements in one commit. An exact retry returns the saved receipt. |
| `designer_scenario_save` | Creates or edits exactly one catalogue scenario. Use a separate scenario identity for each requested peer. A child flow represents a subprocess within a scenario. Provide the current version for an edit. A new unused flow UUID creates this scenario's root in the same save. |
| `designer_flow_save` | Saves one root or child flow and the supplied changes to its own steps. It does not create a catalogue scenario. Use actual structure versions whenever changing an existing flow or touching its parent. Positions under a parent are shared by its steps and child flows. Omitted steps stay as they are. |
| `designer_scenario_flow_set` | Assigns or clears the root reference on one scenario in the same context. Select a root that has no parent. This operation does not reparent the selected flow. Read the scenario version and flow placement before calling. |
| `designer_requirement_link` | Applies one canonical workspace requirement to one active step that enforces, verifies, or is constrained by it. Reuse the requirement ID when the same rule applies elsewhere. Supply wording to create a requirement. Existing wording conflicts through this tool rather than changing the requirement. |
| `designer_scenario_trace` | Reads a scenario's root and descendants, active steps, and the requirements linked to those steps. Each association identifies its step. Use it to verify authoring and as the entry point for implementation evidence. |

The table combines the registered creation tools with description guidance for the direct edit tools. The report's illustrative `sectionId`, `createRootFlow`, and `canonicalText` fields describe possible changes. The current contract uses `workspaceId`, `domainId`, a stable scenario `id`, `narrative.placement.section`, `newProcessFlowId`, and requirement `description`. The edit guard is the version from the relevant read. Advertise the actual wire contract and test examples against it. [Scenario and flow tools](../src/Epic.Modules.Designer/DesignerProcessTools.cs) · [Requirement tools](../src/Epic.Modules.Designer/DesignerRequirementTools.cs) · [Workflow schema descriptions](../src/Epic.Modules.Designer/SchemaText/WorkflowsSchemaText.cs)

For a narrow correction, give the agent this path. Read the existing scenario trace, read the flow with the affected step and current structure version, update that step by ID, and read the trace again. An existing step cannot move to another flow through a step edit. Reparenting its containing flow preserves the step's identity. [Workflow schema descriptions](../src/Epic.Modules.Designer/SchemaText/WorkflowsSchemaText.cs) · [Designer process service](../src/Epic.Designer/Authoring/DesignerProcesses.cs)

## Make process sketches useful for inspecting decisions

A sketch should answer what starts the work, who acts, which facts are checked, and where each decision goes. A branch label such as “Failed” needs an explicit next action, wait condition, terminal outcome, or handoff. Retain the detailed ordered steps and associate requirements with the actual check.

| Stage | Success path | Alternate path |
| --- | --- | --- |
| Receive candidate and check approval | Continue with the reviewed candidate and approval. | Await approval and stop before publication. |
| Check beta eligibility | Select the eligible tag and commit. | Skip an already covered commit or return an ineligible candidate for correction. |
| Sign the manifest and verify provenance | Verify the signature and provenance for the fixed artifact set. | Stop before creating a tag when signing, signature verification, or provenance fails. |
| Stage and verify the draft | Upload the expected files and compare the tag, commit, file hashes, and inventory. | Keep the draft unpublished. Resume only a matching draft after correction. Route conflicts to recovery. |
| Publish and confirm | Verify the immutable release, download digests, and retain the evidence. | Record the publication failure. Retry the identified operation or hand off to release recovery. |
| Hand off to promotion | Make the verified beta available for an independent stable promotion decision. | Preserve the current stable release until another eligible beta is approved. |

The report's beta sketch illustrates decision structure. Keep examples aligned with our release design. Key Vault signs a manifest that binds the final file digests. Windows binary signing and build provenance are separate controls. Write requirements for the actual checks rather than assigning one generic signature to every file. [Release maintenance](release-maintenance.md)

## Choose one authority for process structure

- The current model stores ordered steps plus scenario narrative and optional Mermaid. Record actions as stable steps and document each decision against the step that evaluates its predicate. Keep branch outcomes, terminals, and handoffs explicit in the sketch and scenario narrative.
- While diagrams are authored separately, check that depicted steps exist, branch destinations resolve, and success and alternative outcomes agree with the stored process. Check successor order where a flow is declared linear. Use stable references in the authoring input so matching does not depend on captions alone.
- Consider a canonical authoring representation from which Designer can produce the step outline and Mermaid at save time. Test that it can round-trip through the current storage without losing necessary details. Treat stored Markdown or Mermaid as a presentation projection when a durable graph becomes authoritative.
- Persist typed action, decision, terminal, and transition data when people need to query branches, link requirements directly to decisions, edit and round-trip sketches reliably, or regenerate diagrams without preserving separately edited source. Validate the start, explicit decision outcomes, valid targets, and reachable continuations. Represent legitimate waits, retries, and recovery handoffs explicitly.
- Keep visual and semantic verification separate. A diagram can render correctly while its paths disagree with the saved steps or requirements.

## Link requirements at the place they apply

- Reuse one canonical requirement ID across steps and contexts within the workspace. A public-key pin parity rule can apply to beta verification, installer acceptance, and the overlap check during a key rotation. Each link points to a specific enforcement or verification step.
- Use the lowest-level valid target. If a decision has no persisted ID, link the requirement to the real step that evaluates the predicate. A summary paragraph and a Mermaid node do not substitute for a saved link.
- Preserve canonical wording. Reusing an ID with materially different text is a conflict. An explicit wording edit uses the retained wording version and affects every use. The trace and assessments should keep the association and wording version visible so readers can see when evidence predates the new wording.
- Distinguish direct step links from the scenario trace's aggregated view. A requirement visible in the trace has one or more step associations today. It is not automatically a direct constraint on the scenario.
- Consider a direct scenario target for a real whole-scenario rule, such as an authorization control that applies throughout an episode. Model the target as an explicit union of supported types. Keep direct scenario links and step links distinguishable in the trace. A synthetic step would misstate how the process works.
- Validate scope, active targets, uniqueness, and referential integrity on writes. Report or prevent dangling associations. A retire or unlink operation should follow the existing history semantics rather than erasing prior assessments. [Requirement service](../src/Epic.Designer/Authoring/DesignerRequirements.cs) · [Requirement schema descriptions](../src/Epic.Modules.Designer/SchemaText/RequirementsSchemaText.cs) · [Scenario trace](../src/Epic.Designer/ReadModels/DesignerTraces.cs)

## Preserve identity during correction and reparenting

- Treat moving, editing, retiring, and replacing as different actions. A flow that becomes a peer scenario's root should retain its ID and the IDs of its steps when their meaning stays the same.
- Read the current scenario version and the affected flow structure versions, including the parent the flow leaves and the parent it joins. Validate that the destination belongs to the intended context and that the flow is eligible for the requested placement. Assign only a valid root to a scenario.
- Preview a structural correction with the before and after placement, IDs that will be reused, affected links, and empty flows that may become unassigned. Keep unassigned-flow cleanup a distinct action. Creating a peer scenario does not itself justify deleting an empty former root.
- Read both the catalogue and affected traces after a move. Verify that every original step and requirement association is still present where intended, that there are no duplicates, and that unrelated records were not changed. [Process placement rules](../src/Epic.Designer.Domain/ProcessFlowRules.cs) · [Designer process service](../src/Epic.Designer/Authoring/DesignerProcesses.cs)

## Consider a reusable compound authoring operation

Use one operation for deliberate creation or correction of related scenarios when their structure and links have to succeed as a unit. The report calls the candidate `designer_scenarios_author`. The operation should accept generic Designer data, with release delivery as a test case.

| Contract part | What the caller or result should describe |
| --- | --- |
| Target and mode | Resolved workspace, domain, and section. Declare preview or apply and whether the request creates, edits, or moves named records. Make the effect on unrelated items explicit. |
| Intended structure | Ordered scenario drafts, their placement, root or child flow shape, and each scenario's trigger and outcome. Where the user gave an explicit peer count, carry it as an independent constraint to check against the proposed set. |
| Identity and references | Stable IDs and versions for existing records. Unique request-local keys for new scenarios, flows, and steps so links can be resolved before IDs are assigned. |
| Requirements | Existing canonical IDs or new IDs with proposed wording. Link each to a supported real target. Reject unsupported target kinds explicitly. |
| Write guards | Expected versions for every changed existing structure and a replay key for a committed operation. A preview should identify relevant preconditions to recheck at apply. |
| Receipt | Actual status, item IDs and mappings, versions, counts, resulting placement and link summary. Include issues or a readback path when the data needs reconciliation. |

The server can enforce the intent that reaches it. A one-item array carries no evidence that the user requested six peers. Protect against misinterpretation by carrying explicit count and topology from the conversation, comparing them to the proposed changes, and evaluating the client as well as the server. Compare the intended delta with the affected records when editing a populated section. An exact whole-section count is meaningful only for a task that explicitly governs the entire section.

For example, a user asks to capture two peer scenarios and names both. A proposed command would carry the resolved scope, the expected count of two, the peer relationship, and the two complete drafts. Each draft can refer to its new steps by local key. If a link refers to a misspelled step key, the preview identifies the link and neither scenario is written. Once corrected and applied, the receipt maps draft keys to saved scenario, flow, and step IDs. The agent can read those traces directly. Today, `designer_scenario_create` commits each peer separately with its flows and links. The proposed compound command would commit the pair together.

## Validate the whole command before writing

- Resolve targets under the authenticated caller. Validate the workspace, context, section, scope, and authority for every affected root, step, and requirement. Derive access from existing server policy and retained ownership.
- Check empty or duplicate request keys, required narrative fields, intended counts, supported placement, valid flow IDs, distinct positions, hierarchy cycles, and parent or root constraints. Respect existing title policy. Do not silently deduplicate meaningfully distinct scenarios.
- Check expected versions of every retained scenario and structure involved. A stale dependency should be visible before any partial changes are committed. Recheck mutable preconditions at the actual write boundary to avoid a race after validation.
- Validate all step and requirement references, canonical wording conflicts, active targets and link identity. When the contract accepts typed decisions, validate distinct outcomes, reachable targets, and defined terminal or continuation paths.
- Return the specific field and offending item when a request can be corrected. A preview should identify the exact change set without writing records or consuming the apply operation's replay key.

## Keep the write and replay boundary explicit

Current Designer code uses a SQLite unit of work for single write operations and distinguishes a rejected write from an unconfirmed commit. Scenario save can persist the new root and its scenario in one store write. These are building blocks for an authoring command. A sequence of existing MCP calls still has separate effects. [Designer process service](../src/Epic.Designer/Authoring/DesignerProcesses.cs) · [Designer unit of work](../src/Epic.Designer.Data.Sql/DesignerUnitOfWork.cs)

- Prefer one local transaction for the full validated change when all participating records can share the Designer write boundary. Use the existing application and domain behaviors inside it so ordinary constraints still apply. Prove the transaction with a forced failure after intermediate writes.
- If an operation must span stores or external services, give it a durable operation ID, per-item states, and a clear way to inspect and resume. State which changes were committed. Do not advertise all-or-nothing behavior for an operation that can partially complete.
- Bind a replay key to the caller, scope, operation, and canonical request fingerprint. A matching retry returns the committed result. Reusing that key for a different payload yields a conflict. Persist the replay record and write in the same transaction, and protect concurrent same-key requests.
- Recheck authorization before revealing a replay result. After authorizing a matching committed replay, return it before running version checks meant for a new write. The operation's own commit can legitimately have changed those versions.
- Pass cancellation through the application and storage layers. Roll back cancellation before commit. If the connection ends after commit or the commit cannot be confirmed, read the retained result or reconcile through the operation ID before repeating any mutation. [MCP transport and cancellation semantics](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports)

The report's sample implementation illustrates responsibility boundaries. Its replay lookup needs additional checks before it is suitable as the production contract. It shows a stored fingerprint without comparing it on replay and has no explicit expected peer count or retained-structure versions in the request shown. Preserve these guarantees in code and test them directly.

## Make receipts and errors actionable

| Outcome | What the agent should learn |
| --- | --- |
| Saved | Which records were affected, how request-local keys resolve to stable IDs, their resulting versions and positions, and how to verify the result. |
| Preview | What would happen and which versions would need to remain current. Make the absence of persistence explicit. |
| Invalid structure or missing branch | Which scenario or step failed, the invalid field or outcome, and what needs correction before another attempt. |
| Stale version | The affected record and a safe read to refresh it. Include the current version where the caller is allowed to see it. Reconcile the user's edit against the new state. |
| Canonical wording conflict | The requirement ID and retained wording when authorized. Preserve the known identity and decide whether to reuse the current wording or make an explicit versioned edit. |
| Access denied | Which authorized action or destination is needed, without revealing inaccessible object details. |
| Outcome unconfirmed | A reconciliation path using the retained identifiers, trace, or operation receipt. Prompt the agent to read the state before retrying. |

Epic already maps declared application errors through `DesignerToolPolicy` and can mark a write outcome rejected or unknown. Extend this path with compact recoverable information where existing clients can consume it. Keep domain exceptions transport-independent, and avoid returning internal exception details or content beyond the caller's scope. [Current tool policy](../src/Epic.Modules.Designer/DesignerToolPolicy.cs)

## Separate MCP requirements from SDK and product choices

- The MCP tools specification uses an object-rooted input schema. The 2026-07-28 revision defaults to JSON Schema 2020-12 when no dialect is specified and allows JSON values beyond objects as structured results. A declared output schema constrains successful structured results. The client should validate those results. Test the receipt shape on the repository's actual client and protocol path. [MCP tools specification](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)
- Malformed protocol requests and unknown tools use JSON-RPC errors. Correctable input or application failures belong in tool error results with information the client can act on. Keep cancellation distinct from a business rejection. Test actual success, error, and cancellation serialization. [MCP tools specification](https://modelcontextprotocol.io/specification/2026-07-28/server/tools) · [MCP transports](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports)
- Read-only, destructive, idempotent, and open-world flags describe expected behavior. They are hints for clients. Authorize and validate in code. If a tool can both preview and write, its overall metadata must reflect its write capability. Consider a separate preview tool when a read-only contract matters. [MCP tools specification](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)
- Distinguish HTTP authorization and protected resource discovery from authorization within Designer. Use the applicable protocol guidance when exposing Designer on HTTP and retain workspace capability and ownership checks on every application operation. [MCP authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)
- Epic already pins the C# SDK to 2.4.1. Register the tool through the existing Designer module and use its typed contracts, schema descriptions, structured results, capability demands, and cancellation token. The SDK release fixes serialization issues including omitted required null values. Exercise the exact nullable and structured cases in our wire tests. Treat the report's standalone stdio and ASP.NET Core registration examples as reference code for different transports. [Pinned packages](../Directory.Packages.props) · [Designer MCP adapter](../src/Epic.Modules.Designer/DesignerProcessTools.cs) · [C# SDK 2.4.1 release](https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.4.1)

## Verify the saved result against the user’s intent

- Read the catalogue to check the intended scenario IDs, titles, scope, order, and peer or child relationships. Confirm the correct root for each scenario and the absence of an unintended umbrella item.
- Read traces for the affected scenarios. Check that the expected active steps exist once, each modeled decision has the expected success and alternate path evidence, and every intended requirement resolves to the correct enforcing step. Check that unrelated links remain out of the changed set.
- For a correction, compare the pre-edit and post-edit identities and expected changes. In the release fixture, all 29 steps, 33 shared requirements, and 71 links must survive the move. Report an empty former root distinctly from a scenario or missing link.
- Treat trace completeness and implementation evidence separately. The current trace projects active step links from a scoped snapshot and filters hosted evidence based on what the caller can access. Missing evidence access does not mean a linked requirement was removed. [Current trace implementation](../src/Epic.Designer/ReadModels/DesignerTraces.cs)

## Evaluate realistic conversations

Run the same cases against the pre-feature tool sequence, the registered single-scenario preview and create tools, and any future compound tool candidate. Assert against the stored result as well as the agent's selection, arguments, questions, and final report.

| Case | Expected observation |
| --- | --- |
| Look up a requirement on an existing step | Resolve the intended workspace and step. Answer with its trace. No writes occur. |
| Edit one decision outcome | Read the stored version, update only the intended content, and preserve the step identity and links. |
| Outline a process over several messages | Incorporate the user's new exception and show the draft. Save only when the conversation requests it. |
| Ambiguous scenario versus child flows | Use surrounding evidence or ask one hierarchy question before a structure-changing write. |
| Explicit peer scenarios and placement | Create the requested peers in order with the right roots. No extra hierarchy question or umbrella record. |
| Existing scenario described again | Resolve the matching identity. Avoid a duplicate when the intended action is to update it. |
| Replay or two concurrent identical requests | Return the same stored identities without duplicate scenarios, flows, requirements, or links. |
| Same replay key with changed request | Report a conflict without leaking the previous result or applying the changed request. |
| Failure during the fourth item | Roll back an atomic command. For an explicitly partial operation, report the confirmed subset and safe resume point. |
| Stale scenario or parent version | Reject the incomplete or stale change and identify the state to reread. No lost update. |
| Conflicting requirement wording | Keep canonical wording and identity. Return an actionable conflict. |
| Missing outcome or invalid branch target | Identify the unresolved path before applying a command that claims complete decisions. |
| Cross-context or unauthorized target | Reject the operation without creating links or disclosing inaccessible state. |
| Correction from umbrella to peer scenarios | Reuse the existing steps and retain every requirement link. Surface the empty former flow. |
| Cancellation before and after commit | Verify rollback before commit and recover the same result after a lost response. |

Measure these outcomes with defined denominators.

- **Structural correctness** is the share of tasks whose persisted count, placement, hierarchy, and ordered identities match the intended authoring result.
- **Decision coverage** is the share of expected decisions with valid outcomes and explicit valid destinations. Inspect correctness of the selected targets as well as presence.
- **Requirement link precision and recall** track false links and missing links separately. Precision divides correct links by produced links. Recall divides correct links by expected links. Include synthetic and unrelated targets as false links.
- **Preservation and recovery** measure retained identities and links, lost updates, duplicates after replay, unreported partial writes, and successful resolution of uncertain outcomes.
- **Conversation quality** measures clarification frequency and whether questions address a real structure-changing ambiguity. Track unnecessary questions, relevant missing questions, tool selection and argument errors, and completion verified by readback. Compare call volume and latency to see whether a new tool improves the workflow without hiding errors.

Test schema and application invariants deterministically, exercise the persistence boundary with fault injection, validate real MCP wire payloads, and run representative multi-turn conversations against the tools the supported client actually exposes. Use exact expectations for fixed fixtures. Baseline model-dependent rates before setting rollout targets.

## Implementation order and acceptance

| Order | Change to consider | Acceptance evidence |
| --- | --- | --- |
| First | Improve the existing authoring prompt, five tool descriptions, and field descriptions where the authority, granularity, scope, or version is unclear. Add catalogue and trace readback to the workflow. | Exact peer requests yield the expected saved shape using the existing tools. Truly ambiguous requests lead to one useful question. Single edits preserve IDs and links. |
| Next | Add a domain-neutral compound authoring operation if related writes or corrections remain unreliable. Build it on one application command and prove the available persistence boundary. | The input's expected structure is enforced before the first write. A fault rolls back or yields documented recoverable progress. Matching replay produces the same result. |
| When justified | Add direct scenario-level requirement targets for real scenario-wide constraints. | Direct and step-derived applicability appear distinctly in trace. A scenario-wide rule needs no synthetic step. |
| When justified | Add durable decisions and transitions for branch queries, direct branch links, or reliable editable diagrams. | A branched process can be loaded, edited, and saved without losing identities or outcomes. The derived diagram and trace agree with the graph. |

Before implementation, inspect the existing prompt and emitted tool metadata, scenario placement and save contracts, flow reparenting and version handling, canonical requirement uniqueness and wording checks, trace ordering and visibility, and SQLite transaction boundaries across process and requirement writes. Use the existing Designer process and wire tests as starting points. Add a dedicated preservation fixture for the historical correction and a non-release conversation to test transfer across domains. [Designer workflow test](../tests/Epic.Process.Tests/DesignerWorkflowTests.cs) · [Wire payload tests](../tests/Epic.Process.Tests/WirePayloadTests.cs)

## Sources

- Designing Epic Designer MCP Tools for Granular Business Scenarios, deep research report dated 7 December 2026, `deep-research-report - 2026-12-07T232712.048.md`.
- [Epic Designer authoring contracts](../src/Epic.Designer.Contracts/Workflows.cs)
- [Epic Designer requirement contracts](../src/Epic.Designer.Contracts/Requirements.cs)
- [Epic Designer tools and schema descriptions](../src/Epic.Modules.Designer)
- [MCP revision 2026-07-28 tool definitions, results, errors and security](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)
- [MCP revision 2026-07-28 transports](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports)
- [MCP revision 2026-07-28 authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)
- [Official MCP C# SDK 2.4.1 release](https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.4.1)
