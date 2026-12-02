# Reviews contracts

- Keep published request and response records here so callers can use Reviews without referencing its workflows, domain or storage.
- Give each public Finding contract its own file. Reserve the unqualified `Finding` type name for the domain aggregate.
- Keep request admission and domain conversion in `Epic.Reviews`. Contracts carry supplied data, including invalid input, until the application admits it through domain invariants.
- Keep the tool response and workspace detail projections separate because they expose different fields and serve different reads.

| Namespace | Boundary | Reason |
| --- | --- | --- |
| `Epic.Reviews.Contracts.Findings` | `IFindingService`, `RegisterFindingRequest` and the `FindingResponse` family | Consumers need the use-case boundary without application implementation types. |
| `Epic.Reviews.Contracts.Evidence` | Authored evidence payloads shared by Finding and Flag inputs | Both inputs must preserve the same source pins, inventory states and provenance. |
| `Epic.Reviews.Contracts.PullRequests` | Provider observations and pull request payloads | Provider identity crosses the boundary without exposing the aggregate that validates it. |
| `Epic.Reviews.Contracts.Issues` | `IRepositoryIssueService` and its target, draft and reference records | A provider opens an issue behind one port; the caller names the repository and the visibility it confirmed. |

- `FindingRegistration` stays in the application project because its admitted facts contain domain value objects and a validated revision.
- `FindingRequestMapper`, `EvidencePayloadMapper` and `PullRequestPayloadMapper` perform domain conversion. `FindingResponseMapper` projects retained Finding state.
- The previous application `Finding`, `FindingDetail`, `NoteDetail`, `RevisionDetail` and `RegisterFinding` contracts are replaced by explicit response and request names. No aliases retain the previous C# API.

## Finding issue recovery

- If the response is lost, use **Check attempt** or **Retry same attempt** in the Finding issue dialog. The retry sends the saved repository visibility, title, text, revision and operation key without asking you to author the issue again.
- A request that never reached the server can be sent with that same key. If the provider might already have created the issue, Epic keeps the attempt reserved and will not send a second request to create it. Check the recorded attempt or the repository rather than opening a new attempt.
- Once Epic records an opened issue, the same command can return its saved receipt even after the Finding advances to newer evidence. A different command cannot reuse that operation key.

## Sources

- [Finding service contract](Findings/IFindingService.cs)
- [Finding admission](../Epic.Reviews/Findings/FindingRequestMapper.cs)
- [Finding response mapping](../Epic.Reviews/Findings/FindingResponseMapper.cs)
- [Evidence mapping](../Epic.Reviews/EvidencePayloadMapper.cs)
- [Finding admission and replay checks](../../tests/Epic.UnitTests/FindingTests.cs)
- [MCP wire checks](../../tests/Epic.ContractTests/McpWireTests.cs)
- [Business acceptance requirements](../../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json)
- [Layer boundaries](../../tests/Epic.Architecture.Tests/LayeringTests.cs)
- [Reviews ownership checks](../../tests/Epic.Architecture.Tests/ReviewsModuleStructureTests.cs)
