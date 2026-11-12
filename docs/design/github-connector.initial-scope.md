# Reviews ports and GitHub connector initial scope

- Status: Module restructuring and contract ownership implemented. PR/comment behavior is outside this delivery's acceptance.
- Scope: Reviews-owned contracts, module composition, retained repository discovery and the PR/comment behavior specification with authentication.
- Contract owner: Reviews. Both connectors implement the same Reviews application ports.
- Consolidation: The former provider contracts now belong to `Epic.Reviews.Contracts`. The provider-contract project is retired.
- Dependency constraint: No Octokit dependency. Use the .NET HTTP and JSON APIs.
- Full proposal: [GitHub connector technical design](github-connector.md), preserved unchanged.
- Precedence: This document replaces the earlier proposal's contract ownership and folder layout. The preserved proposal is a historical reference. This document owns the active contracts.

## Ownership and dependencies

- Reviews owns the capabilities it needs from external PR systems. The connectors implement those capabilities through outbound application ports.
- Define both PR/comment ports in the existing `Epic.Reviews.Contracts` project. Consolidate every existing provider contract into that project too. Cross-module consumption does not transfer ownership to a generic provider layer.
- Put read contracts in `Epic.Reviews.Contracts.PullRequests` and comment contracts in `Epic.Reviews.Contracts.Comments`.
- Keep domain invariants and retained review state in `Epic.Reviews.Domain`. Its aggregates do not perform network calls, request credentials or depend on application DTOs.
- Reviews use cases own workspace access, local review admission and decisions. The adapters validate remote resource identity and translate provider observations. An adapter never admits a local review or decides a Finding or Flag.
- ADO and GitHub own HTTP/SDK calls, provider API DTOs, authentication mechanics, paging and translation into Reviews contracts. These are adapters within this workflow, not independent owners of the Reviews use cases.

| Concern | Before consolidation | Reviews-owned location |
| --- | --- | --- |
| PR read port | `Epic.Providers.Contracts.PullRequests.IPullRequestQueryService` | `Epic.Reviews.Contracts/PullRequests/IPullRequestQueryService.cs` |
| PR read request/response types and access failures | `Epic.Providers.Contracts/PullRequests` | `Epic.Reviews.Contracts/PullRequests` |
| Comment command port | Separate `ICommentService` interfaces in ADO and GitHub | One `Epic.Reviews.Contracts/Comments/IPullRequestCommentService.cs` |
| Comment targets, references and anchors | Separate connector contracts, with different native ID assumptions | `Epic.Reviews.Contracts/Comments`, with provider-neutral scope and opaque native references |
| Provider selection and registration | `Epic.Modules.Reviews` | Keep in `Epic.Modules.Reviews`; apply the same selection to reads and comments |
| Provider SDK and HTTP models | Connector implementation code | Internal connector `Dtos` and client code |
| Repository identity | `Epic.Providers.Contracts.Repositories.ProviderRepositoryDto`, also used by Workspace | `Epic.Reviews.Contracts/Repositories/ProviderRepositoryDto.cs`; Workspace consumes the Reviews-owned contract |
| Git-origin access | `Epic.Providers.Contracts.Git.IGitOriginQueryService` | `Epic.Reviews.Contracts/Git/IGitOriginQueryService.cs`; `Epic.Infra.Git` implements it |
| Work-item report access | `Epic.Providers.Contracts.WorkItems` | `Epic.Reviews.Contracts/WorkItems`; existing ADO and Workspace consumers use this contract |
| App-facing PR response models | Three internal records in Reviews use-case files, plus the existing published PR records | Reviews contracts owns their published shapes; application mapping stays in Reviews use cases |

- Move the complete `PullRequests`, `Git`, `Repositories` and `WorkItems` contract areas into Reviews contracts. Remove the old project, namespace, solution entry and distribution dependency. No residual `Epic.Providers.Contracts` assembly remains in the target.
- Reviews projects use `Epic.Reviews`, `Epic.Reviews.Contracts`, `Epic.Reviews.Domain` and `Epic.Reviews.Data.Sql`. Module composition belongs to `Epic.Modules.Reviews`. All five projects are grouped under `/src/modules/reviews/` in the solution.
- Remove connector-owned copies of the public PR/comment contracts. Provider-specific helper classes may remain internal and concrete; they are not another application-facing service layer.
- Remove `IPullRequestProviderQueryService` when composition takes over origin matching. Both adapters and the read router implement the same `IPullRequestQueryService`; there is no second read-port hierarchy.

The proposed PR/comment dependency slice answers who owns the ports. Arrows point from a project to a dependency. Arrows show verified current project references. Other dependencies are omitted, including Workspace and Git infrastructure consumers that also reference Reviews contracts.

```mermaid
flowchart TB
    USECASES[Reviews use cases] --> PORTS{{Reviews contracts: ports and DTOs}}
    USECASES --> DOMAIN[Reviews domain]
    ADO[ADO adapter] --> PORTS
    GITHUB[GitHub adapter] --> PORTS
```

- `Epic.Reviews` references its contracts and domain projects. It references neither connector.
- Each connector references `Epic.Reviews.Contracts`. Neither connector references Reviews use cases, Reviews persistence or the other connector.
- Reviews contracts reference only framework assemblies after consolidation. They reference no connector, provider SDK, HTTP client, persistence implementation, Workspace contracts or Reviews domain project. Moving contract ownership must not introduce a module reference cycle.
- `Epic.Modules.Reviews` references the use cases, ports and concrete adapters to wire them together. Runtime calls reach adapters through the ports; source dependencies point toward Reviews contracts.

## Existing MCP in-app model consumers

This inventory is checked against the current `src/web-app` gateway and the C# tool serialization paths. It describes the current code, not an implemented consolidation.

| MCP operation | C# response or input model | In-app TypeScript model |
| --- | --- | --- |
| `reviews_catalog` | `{ repositories: RepositoryPullRequestCatalog[] }`, containing `PullRequestSummary` | `RepositoryReviewCatalog[]`, with its inline PR summary shape |
| `reviews_list` | `{ reviews: PullRequestReviewReference[] }` | `PullRequestReviewReference[]` in `review-membership.ts` |
| `reviews_pull_request_review` | Input `PullRequestLocatorDto`; output `PullRequestSummary` | Input `PullRequestIdentity`; output `RepositoryReviewCatalog["pullRequests"][number]` |
| `reviews_pull_request_detail` | Input `PullRequestLocatorDto`; output `RepositoryPullRequestDetail` containing `PullRequestReviewDetails` | `PullRequestIdentity`, `RepositoryPullRequestDetail`, `PullRequestReviewDetails` |
| PR detail collections | `PullRequestCommitDto`, `PullRequestChangeDto`, `PullRequestReviewerDto`, `PullRequestPolicyDto` | Inline `commits`, `changes`, `reviewers` and `policies` shapes in `PullRequestReviewDetails` |
| `workspace_findings_list` | `ReviewSnapshot`, `ReviewPage<T>`, `FindingSummary`, `FlagSummary` | Matching types in `review-contracts.ts`, with `ReviewContinuation` for paging arguments |
| `reviews_finding_detail` and `reviews_flag_detail` | `FindingDetail`, `FlagDetail`, `EvidenceRevision` and nested evidence contracts | Matching detail and evidence models in `review-contracts.ts` |
| `workspace_flag_decide` | `FlagVerdict` input and `FlagDecisionReceipt` output | Matching verdict and receipt types in `review-contracts.ts` |
| `open_work_item` | Selected fields from `WorkItemReportDto` in structured content; `Instructions` becomes text content | No call in the current in-app gateways |
| Comment commands | Connector interfaces exist; no registered Reviews MCP comment operation was found | No comment-command member in the current `WorkspaceGateway` |

- The PR gateway models live in `src/web-app/src/lib/workspace-gateway.ts`. The Reviews tool handlers serialize the corresponding C# responses as MCP `structuredContent`.
- `PullRequestLocatorDto` exposes `ProviderRepositoryDto` as its nested repository identity in MCP input and output. That repository identity is also used in Workspace catalog contracts and retained identity JSON.
- `PullRequestSnapshotDto`, `PullRequestPreviewDto` and `PullRequestEvidenceDto` are used inside the provider-to-use-case path. The app receives summary/detail projections rather than these wrappers directly; the four evidence item DTOs do cross the serialized response boundary.
- `RepositoryPullRequestCatalog`, `RepositoryPullRequestDetail` and `PullRequestReviewDetails` are currently internal records inside use-case files even though their shapes are serialized to the app. Publish those response shapes in Reviews contracts during consolidation, retaining application mapping in the use cases.
- `PullRequestPayload` and `EvidencePayload` serve Finding/Flag authoring and other MCP APIs. They are not the PR screen's response models. Preserve their distinct intent rather than replacing every similarly shaped type with a provider DTO.
- `review-projection.ts` and the viewmodels adapt app contract data for presentation. Presentation models are not additional connector contracts and stay in the frontend.
- The gateway currently casts `structuredContent as T`; it does not validate those types at runtime. Update frontend types, representative payload fixtures and protocol tests together for every changed shape. A namespace move alone should preserve JSON property names and values.
- Existing UI assumptions include a non-null required-reviewer flag, numeric votes, string statuses and nullable line counts. Any semantic change to those facts must update the PR viewmodel and its tests, not only the C# DTO.

## Reviews-owned ports

Use two interfaces because a read consumer should not depend on comment commands. Preserve the existing read vocabulary used by Reviews rather than adding another public `IPullRequestService` with the same purpose.

```csharp
// Epic.Reviews.Contracts.PullRequests
public interface IPullRequestQueryService
{
    Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(
        string origin, CancellationToken cancellationToken);

    Task<PullRequestPreviewDto> GetAsync(
        string origin, PullRequestLocatorDto identity,
        CancellationToken cancellationToken);

    Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(
        string origin, PullRequestLocatorDto identity,
        CancellationToken cancellationToken);
}

// Epic.Reviews.Contracts.Comments
public interface IPullRequestCommentService
{
    Task<CommentReferenceDto> PostAsync(
        string origin, PullRequestLocatorDto identity, string content,
        CommentAnchorDto? anchor, CancellationToken cancellationToken);

    Task<CommentReferenceDto> ReplyAsync(
        string origin, CommentReferenceDto target, string content,
        CancellationToken cancellationToken);

    Task EditAsync(
        string origin, CommentReferenceDto target, string content,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string origin, CommentReferenceDto target,
        CancellationToken cancellationToken);
}
```

These signatures describe the proposed boundary. The excerpt omits XML documentation; implementation must follow the repository's member documentation rules.

| Contract data | Meaning owned by Reviews |
| --- | --- |
| `PullRequestLocatorDto` | Complete provider repository identity and canonical PR reference; never a bare PR number |
| `PullRequestSnapshotDto` and `PullRequestPreviewDto` | Observed PR identity/lifecycle metadata and its description, mergeability and reviewer observations, independent of local membership |
| `PullRequestEvidenceDto` and its item DTOs | The requested commits, changes, reviewer observations, policy observations and conversation counts |
| `CommentReferenceDto` | PR locator, `General` or `File` kind, opaque native comment ID and optional native thread/root ID; no ADO `int` assumption or GitHub null-based kind inference |
| `CommentAnchorDto` | Repository path, positive inclusive source line range and the observed source revision; null anchor means a general comment |
| `PullRequestAccessException` | A safe Reviews-owned boundary failure with a stable failure kind; provider exception types and raw response bodies stay inside the adapter |

- Rehome the existing PR DTOs instead of creating connector-specific equivalents and another mapping between equivalent public models.
- The current `PullRequestPreviewDto` carries only an observation and description. Extend that metadata response with mergeability and reviewer observations to cover ADO's metadata surface; keep those observations outside the retained identity/lifecycle snapshot when the domain does not need them.
- Preserve opaque provider references as strings. Only the selected adapter interprets and validates their native format, scope and thread/root relationship. References do not grant permission.
- Carry rename origin in `PullRequestChangeDto.OriginalPath`; the current shared change DTO lacks the ADO field. Make required-reviewer observations nullable when the provider cannot establish them. Unknown is not `false`.
- Keep behavior changes limited to included PR/comment functionality. Consolidating existing Git, repository and work-item contracts changes ownership and references, not their existing behavior. Add no generic evidence wrapper or framework of capability interfaces.
- Both adapters obey the same success and failure semantics. A successful detail read is complete under the counting definition; an unavailable collection is not an empty collection. Unsupported native behavior fails explicitly and remains a parity gap.

## Composition and authentication boundary

- Construct the ADO and GitHub adapters in `Epic.Modules.Reviews`. Register one router instance through both Reviews ports.
- Give that router explicit ADO and GitHub registrations containing a pure origin matcher and the two port implementations. Reuse the existing repository-address parsers; do not copy origin rules into Reviews use cases.
- Use the existing zero/one/multiple-match rule for every operation. Reject zero or multiple matches before requesting credentials or contacting a provider.
- Use cases receive only the port they need through constructor injection. No provider switch, adapter downcast, service locator, generic client lookup or `CanHandleOrigin` member belongs in the application ports.
- Each provider registration supplies read and comment implementations for the same provider. Validate comment reference and PR identity against that selection before dispatch.
- Authentication is adapter configuration. Reviews needs authenticated operations and safe failures, not an `IAuthenticationService` exposing tokens. Each connector keeps its own credential format and request authentication.

## Functionality baseline

The current ADO interfaces establish the behavior to preserve. Their provider-specific arguments and model types do not define the new application boundary.

| Current ADO operation | Reviews-owned operation | Required behavior for both adapters |
| --- | --- | --- |
| `IPullRequestService.ListAsync` | `IPullRequestQueryService.ListActiveAsync` | List all active/open PRs in one known repository, newest first, including drafts |
| `IPullRequestService.ReadAsync` | `IPullRequestQueryService.GetAsync` | Read one selected PR's metadata without loading its complete evidence |
| `IPullRequestService.GetAsync` | `IPullRequestQueryService.GetDetailsAsync` | Read one selected PR with the complete detail described below |
| `ICommentService.PostAsync`, no anchor | `IPullRequestCommentService.PostAsync`, no anchor | Post a general comment on the PR |
| `ICommentService.PostAsync`, source anchor | `IPullRequestCommentService.PostAsync`, source anchor | Post a comment on the PR's source-side file lines |
| `ICommentService.ReplyAsync` | `IPullRequestCommentService.ReplyAsync` | Reply to an existing comment thread, subject to the explicit GitHub constraint below |
| `ICommentService.EditAsync` | `IPullRequestCommentService.EditAsync` | Replace the content of an existing PR comment |
| `ICommentService.DeleteAsync` | `IPullRequestCommentService.DeleteAsync` | Delete an existing PR comment |
| Authenticated connection | Adapter configuration | Authenticate the preceding operations and report missing, expired or insufficient credentials safely |

- Every operation accepts and propagates cancellation, as the ADO interfaces do.
- List, metadata and detail reads do not create local review membership or write to GitHub.
- Comment commands use the separate Reviews comment port. Reviews use cases own access and intent before dispatching a command; adapters own remote validation and execution.

## Pull request metadata

Return the same kinds of information that ADO's `PullRequestInfo` exposes:

- PR number, title, description, author and lifecycle status.
- Draft state and provider creation/closure times.
- Source and target branches.
- Target repository identity and separate fork/source repository identity when available.
- Current reviewer observations and mergeability status, with provider limitations made explicit.
- The canonical PR URL for the existing provider observation adapter.

Read metadata independently because review admission and selection do not require commits, changed files or policy access. A pending GitHub merge calculation remains pending; it must not become a conflict or successful merge result by default.

- If REST metadata omits current reviewer observations, obtain only the missing summary facts. Requested reviewers alone are not the complete review history or current verdicts.

## Pull request detail

`IPullRequestQueryService.GetDetailsAsync` covers ADO's existing `PullRequestDetail` surface:

| Detail | Required behavior |
| --- | --- |
| Summary | The selected PR metadata, including reviewer observations |
| Commits | Commit identity, author and message for the PR |
| Changed files | Current path, original path for a rename, change kind and available line counts |
| Conversations | Native active/resolved review-thread counts and visible comment/reply counts with a stated counting definition |
| Policy evaluations | Applicable approval, check and conversation requirements with their observed outcome and blocking status |
| Required approvals | The known applicable minimum approval count, or an explicit unknown/absent value |

- Page every collection that can continue. Follow REST next links and GraphQL cursors rather than inferring completion from page length.
- Preserve check context and app identity internally so same-named checks cannot satisfy each other's requirements.
- Use current provider review observations and approval decisions. Numeric review IDs do not establish submission order or reviewer eligibility.
- Validate PR and repository identity, and check the source and target revision around detail retrieval so observations from a moving PR are not silently combined.
- The first scope follows ADO's complete-detail contract: return complete detail or a clear failure. It does not introduce a generic partial-evidence response framework.
- Missing optional provider facts remain unknown through supported nullable fields. A failed collection read is not a successful empty collection.
- Handle the PR commit endpoint's documented 250-commit limit with a validated, pinned comparison fallback. If complete membership cannot be established, fail explicitly.
- Above the documented 3,000-file limit, report that complete file detail is unavailable. Do not claim that an API cap has been bypassed or silently return a complete-looking prefix.
- Define any derived line-count convention against ADO's existing counting semantics before implementing it. Native GitHub additions/deletions must not change meaning when a patch appears. If the required representation cannot be established, retain unknown counts instead of fabricating replacements.

- The current Reviews line-count fields represent inserted-only, replaced and removed-only lines. Whole-file additions and deletions establish their own counts. Other changes require a patch whose totals match the provider totals; missing or incomplete patches leave all three counts unknown because native totals alone cannot establish replacements.
- [Detail requirement tests](../../tests/Epic.UnitTests/GitHubPullRequestTests.cs) preserve this distinction in `Files_CountsReplacementsOnlyWhenPatchTotalsAreComplete` and `Details_CombinesCommitsFilesVotesPoliciesAndPagedConversations`, including an incomplete patch and a missing patch.

## Comment operations

- General comments use the PR's issue-comment API. Source-side file comments use the review-comment API.
- A file anchor includes path, start line, end line and the observed source revision. Validate the range and reject a changed revision before creating the comment.
- GitHub requires a commentable diff location; a positive source line number alone does not establish one.
- A comment reference has an explicit general or file kind. Use the native root identity for a GitHub review-thread reply.
- Verify repository, PR membership and applicable root identity before reply, edit or delete. Validate owner and repository as path segments before URI construction.
- Accept a successful deletion without a response body.
- Do not automatically replay a write after an uncertain transport result. Cancellation or a lost response must not imply that GitHub rolled back a dispatched command.

- [Comment requirement tests](../../tests/Epic.UnitTests/GitHubCommentTests.cs) exercise general and file writes, native thread replies, rejection of unsupported general replies, repository/PR/thread scope, stale revisions, uncommentable diffs, bodyless deletion and uncertain writes without replay.
- Comment fixtures include the required native file status and addition/deletion totals so the anchor tests reach diff validation without weakening provider-response validation. `Comments_PostsEditsAndDeletesBothKindsWithinTheSelectedPullRequest`, `Comments_SingleLineAnchorsOmitRangeFields` and `Comments_RejectsStaleOrUncommentableSourceLinesWithoutWriting` cover valid ranges, omitted range fields, absent patches, outside-diff lines and revision changes without unintended writes.
- [Routing requirement tests](../../tests/Epic.ContractTests/PullRequestQueryServiceTests.cs) exercise one provider for reads and comments, rejection of zero or multiple matches before dispatch, GitHub isolation from ADO settings, and Workspace's exclusion of PR services.

## Authentication

- GitHub uses a caller-supplied token, with `EPIC_GITHUB_TOKEN` as the existing host configuration source. ADO retains its PAT and configured organization. Tokens never pass through a Reviews port.
- Validate the supported GitHub origin, repository arguments and locator before reading credentials.
- Share one authenticated API connection between PR reads and comment commands. Supply credentials per request; store no token in returned models, URLs, diagnostics or error text.
- Keep credentials scoped to the trusted GitHub API origin. Follow only validated, bounded redirects and verify the resulting resource identity.
- Surface authentication and permission failures separately from rate limits, validation errors and unavailable resources. A private resource may be hidden behind a 404.
- Use the permissions needed by the selected PR and comment endpoints. Read access does not imply comment write access.
- Token provisioning, token refresh services, a login screen, account discovery and settings-page redesign are outside this scope.

## Provider constraints that remain parity gaps

These constraints do not silently remove operations from the target. They must be represented honestly before claiming complete parity.

| ADO behavior | GitHub constraint | Design requirement |
| --- | --- | --- |
| Reply inside a general PR comment thread | GitHub issue comments have no equivalent native reply/thread API | Keep this as an unresolved parity gap. Do not present a new linked top-level comment as a native reply without an explicit product decision |
| Anchor arbitrary source-side lines | GitHub review comments target commentable diff locations | Report the limitation explicitly; do not post at another line or revision |
| Individually required reviewers | GitHub requirements can apply to code-owner groups or eligible approvals | Do not infer individual requirement flags or eligibility from a review request alone |
| ADO replacement-line counts | GitHub supplies different native diff statistics | Agree and test a valid counting representation, or preserve unknown values; do not relabel different statistics |
| Complete changed-file detail | GitHub documents a maximum PR file response size | Fail honestly beyond the limit; a passing truncated response is not parity |

## Target folder structure

The contracts have one home in Reviews. The connector folders contain their implementations. `Dtos` inside a connector holds internal provider API models; it does not hold copies of Reviews contract types. The tree shows the consolidated contract areas and affected PR/comment implementations. Existing Finding/Flag contracts remain in this project too.

```text
src/Epic.Reviews.Contracts/
|-- Git/
|   `-- IGitOriginQueryService.cs
|-- Repositories/
|   |-- IRepositoryService.cs
|   `-- ProviderRepositoryDto.cs
|-- WorkItems/
|   |-- IWorkItemReportService.cs
|   |-- WorkItemReportDto.cs
|   `-- WorkItemReportAccessException.cs
|-- PullRequests/
|   |-- IPullRequestQueryService.cs
|   |-- PullRequestSnapshotDto.cs
|   |-- PullRequestEvidenceDto.cs
|   |-- PullRequestViews.cs
|   `-- PullRequestAccessException.cs
`-- Comments/
    |-- IPullRequestCommentService.cs
    |-- CommentReferenceDto.cs
    `-- CommentAnchorDto.cs

src/Epic.Connectors.Ado/
|-- AdoConnection.cs
|-- Repositories/
|   `-- RepositoryService.cs
|-- PullRequests/
|   |-- AdoPullRequestQueryService.cs
|   `-- PullRequestMapping.cs
`-- Comments/
    `-- AdoPullRequestCommentService.cs

src/Epic.Connectors.GitHub/
|-- Epic.Connectors.GitHub.csproj
|-- GitHubRepositoryAddress.cs
|-- GitHubJsonContext.cs
|-- Repositories/
|   |-- RepositoryService.cs
|   `-- Dtos/
|-- Transport/
|   |-- GitHubApiConnection.cs
|   |-- GitHubAuthentication.cs
|   |-- RestPager.cs
|   `-- GraphQlPager.cs
|-- PullRequests/
|   |-- GitHubPullRequestQueryService.cs
|   |-- PullRequestEvidenceReader.cs
|   |-- PullRequestCommitReader.cs
|   |-- PullRequestReviewReader.cs
|   |-- PullRequestReviewObservation.cs
|   |-- PullRequestPolicyMapping.cs
|   |-- PullRequestQueries.cs
|   |-- PullRequestMapping.cs
|   `-- Dtos/
`-- Comments/
    |-- GitHubPullRequestCommentService.cs
    `-- Dtos/

src/Epic.Modules.Reviews/
|-- ReviewsModule.cs
`-- RoutingPullRequestServices.cs
```

- Keep the two port interfaces with their Reviews-owned contract types. Adapters implement them directly. Internal SDK helpers and API DTOs do not become another public contract surface.
- Keep transport classes internal and concrete. Substitute `HttpMessageHandler` in tests; add no connection interface solely to mirror one concrete class.
- Transport owns HTTP execution, authentication headers, response metadata, safe failures and continuation rules. Feature adapters translate provider semantics into the meanings defined by Reviews.
- Use fixed, typed GraphQL operations only where the PR detail requires native review, check or conversation information.
- Each adapter translates provider facts into the same Reviews vocabulary. Keep different ADO and GitHub protocol code separate; similar HTTP/SDK steps alone do not justify a cross-provider base class.
- The preserved proposal remains a reference for protocol correctness. Its broader feature surface, generic infrastructure and connector-owned public services are not requirements of this scope.

## Design rules applied

| Principle | Concrete design decision |
| --- | --- |
| Single responsibility | Reviews owns workflow and access policy; adapters own provider translation; composition owns selection |
| Open/closed | Another adapter implements the existing ports and is registered in composition; Reviews use cases stay unchanged |
| Liskov substitution | The same contract suite checks both adapters' identity, ordering, completeness and command results; unsupported provider behavior never reports successful equivalent behavior |
| Interface segregation | Read-only consumers receive `IPullRequestQueryService`; comment consumers receive `IPullRequestCommentService` |
| Dependency inversion and Clean Architecture | The consumer owns the ports and boundary data; both connectors depend on Reviews contracts |
| DDD | Reviews retains its aggregate and admission rules; external PR facts are mapped observations, and no transport type crosses into an aggregate |
| DRY | One application contract and one routing rule; provider-specific protocol implementations stay distinct |
| KISS | Two ports in an existing project, direct implementations, explicit registrations and ordinary DTOs |
| YAGNI | No generic connector framework, client factory API, base connector, new auth port, new contracts project or speculative capabilities hierarchy |

The general-comment reply gap in the provider constraints above still prevents an unconditional exact-parity claim. Adding an unsupported failure to a shared interface does not remove that gap.

## Implementation sequence and breaking changes

1. Consolidate all `Epic.Providers.Contracts` types into the matching `PullRequests`, `Git`, `Repositories` and `WorkItems` areas in Reviews contracts. Remove the obsolete provider-specific read interface and add the common comment port. Publish the existing app-facing PR response shapes there too.
2. Make both adapters implement the two Reviews ports. Remove the connector-owned `IPullRequestService` and `ICommentService` boundaries; internalize or simplify SDK helper models still needed by ADO.
3. Replace the provider-specific read interface with explicit adapter registrations in `Epic.Modules.Reviews`. Route reads and comments through one selection rule, with no credential access during matching.
4. Replace every old namespace and project reference in production and test consumers. Update Reviews and Workspace projections, persistence mappings, Git infrastructure, both package composition roots and MCP serialization/schema references. Keep local review admission in the existing use cases.
5. Update the affected architecture, adapter, contract, persistence and unit suites together with canonical requirements. Remove stale interface registrations and duplicate contracts. Run the affected suites before claiming implementation complete.

- This is a breaking namespace and connector API change. Update current consumers directly; add no obsolete aliases, compatibility shims or parallel contract copies.
- Moving a DTO does not require changing its serialized shape or retained data. Verify this; any necessary shape or storage change must identify its concrete reason and affected consumers.
- Remove `Epic.Providers.Contracts.csproj` and its solution entry after its consumers move. Remove Reviews contracts' reference to the old project; never replace it with a self-reference or a dependency on Workspace contracts.
- Update `ModuleLoadContext`, `ModuleCatalog` and `Publish-Epic.ps1` to share and distribute the consolidated Reviews contract assembly once. The current host explicitly shares both contract assemblies, so source namespace edits alone are insufficient.
- Update the architectural dependency rules, module composition/load-context checks and `ProviderContractsTests`. The latter currently asserts that all provider contracts belong to `Epic.Providers.Contracts`; replace that assertion with Reviews ownership and framework-only dependencies.
- Contract consolidation, project/module names and solution grouping are implemented. The PR/comment behavior and complete test migration are not accepted by this delivery.

## Retained discovery and scope limits

- Repository discovery is retained and included. Both connectors implement the Reviews-owned `IRepositoryService`; module composition exposes provider-keyed services. Adding a discovery screen is outside this implementation.
- New GitHub work-item retrieval, related items, test cases, shared steps and report generation. Moving existing ADO work-item report contracts into Reviews is included in consolidation; adding GitHub implementations is not.
- Creating, editing, closing or merging PRs; submitting review votes; assigning reviewers; resolving threads.
- A new MCP tool surface, review-screen redesign or settings UI.
- A generic evidence-section framework, unrelated behavior redesign, persistence redesign, background polling, webhooks and persistent caching. Consolidating all existing provider contracts into Reviews is required in this scope.
- Enterprise endpoints, anonymous mode, OAuth/token provisioning and account management.

Existing implementation files are not removed by this scope document. The implementation sequence identifies the contract changes required by the included PR/comment operations.

## Acceptance

- Cover the three read-port methods and four comment-port methods, including both `PostAsync` targets, against the ADO functionality baseline.
- Cover missing credentials, rejected credentials, insufficient read/write permissions, credential-safe redirects and cancellation before and during requests.
- Cover all requested detail data, pagination, identity mismatch, source/target revision drift, API limits and unavailable optional facts.
- Use typed endpoint fixtures and schema-checked GraphQL operations. Include app-specific checks, submission times, nulls and response headers.
- Verify no ADO or Octokit implementation dependency is introduced.
- Run a common behavior contract against both adapters with provider-specific fixtures. Cover ordering, scoped identity, complete reads, unknown observations, comment targeting, unsupported operations and safe failures. Keep HTTP/SDK fixture tests in each adapter's suite.
- Add architecture checks that the two ports and their PR/comment DTOs belong to Reviews contracts, connector-owned duplicates are absent, both adapters implement those exact interfaces and no reverse reference reaches either connector from Reviews use cases, domain or contracts.
- Verify every former provider-contract type is Reviews-owned or explicitly removed as redundant. Verify the old project, namespace, assembly-sharing entry and distribution dependency are gone from executable code and build configuration. Preserved design snapshots retain historical names.
- Extend composition tests to verify read and comment routing share the same provider, reject zero/multiple matches and do not read credentials during selection. Preserve cancellation and constructor injection.
- Cover the moved types in all affected PR query, Reviews contract, review persistence, Workspace catalog, work-item, package/composition and MCP protocol suites, with corresponding canonical requirements. Include frontend PR routing, membership, viewmodel and gateway tests when payload types change. Verify retained repository identity and serialized contracts after the namespace move.
- Keep the broader proposal and its backup unchanged. Mark native provider gaps as unresolved rather than declaring exact parity complete.
- Keep implementation, affected tests and [canonical requirements](../requirements/reviews-connectors.md) synchronized. PR acceptance remains open.

## Design validation

- Checked the model inventory against the current C# serialization paths, MCP gateway calls and TypeScript definitions. Checked dependency arrows against project references; the two connector-to-Reviews references are proposed, not implemented.
- Verified local document links, the ADO method mapping and CRLF line endings. The original full proposal and backup retain matching SHA-256 hashes.
- Rendered the one dependency diagram with Mermaid 12.2.0 through CLI 12.0.0. Inspected it in an 800 CSS pixel container; all five labels are visible, with a smallest fitted font of 14 pixels. Rendering in the eventual documentation host remains unverified.
- [Reviews requirements](../requirements/reviews-connectors.md) define module ownership, retained discovery and verification coverage. The behavior sections here remain the PR implementation specification.

## Sources

- [ADO PR service](../../src/Epic.Reviews.Contracts/PullRequests/IPullRequestQueryService.cs)
- [ADO comment service](../../src/Epic.Reviews.Contracts/Comments/IPullRequestCommentService.cs)
- [ADO PR data](../../src/Epic.Connectors.Ado/PullRequests/PullRequestInfo.cs)
- [ADO comment references and anchors](../../src/Epic.Reviews.Contracts/Comments/CommentReferenceDto.cs)
- [ADO authenticated connection](../../src/Epic.Connectors.Ado/AdoConnection.cs)
- [ADO detail implementation and counting semantics](../../src/Epic.Connectors.Ado/PullRequests/PullRequestService.cs)
- [Existing provider integration contract](../../src/Epic.Reviews.Contracts/PullRequests/IPullRequestQueryService.cs)
- [Current GitHub comment contract](../../src/Epic.Connectors.GitHub/Comments/GitHubPullRequestCommentService.cs)
- [Reviews contracts project](../../src/Epic.Reviews.Contracts/Epic.Reviews.Contracts.csproj)
- [Reviews PR admission and detail use cases](../../src/Epic.Reviews/PullRequestReviews.cs)
- [Reviews composition and registration](../../src/Epic.Modules.Reviews/ReviewsModule.cs)
- [Current provider routing](../../src/Epic.Modules.Reviews/RoutingPullRequestServices.cs)
- [Current repository identity contract](../../src/Epic.Reviews.Contracts/Repositories/ProviderRepositoryDto.cs)
- [Workspace consumer of repository identity](../../src/Epic.Workspace.Contracts/CatalogRecords.cs)
- [Current Git-origin port](../../src/Epic.Reviews.Contracts/Git/IGitOriginQueryService.cs)
- [Current work-item report port](../../src/Epic.Reviews.Contracts/WorkItems/IWorkItemReportService.cs)
- [MCP in-app gateway models](../../src/web-app/src/lib/workspace-gateway.ts)
- [MCP in-app tool calls and structured-content handling](../../src/web-app/src/lib/mcp-workspace-gateway.ts)
- [MCP in-app review membership model](../../src/web-app/src/lib/review-membership.ts)
- [MCP in-app Finding/Flag models](../../src/web-app/src/lib/review-contracts.ts)
- [PR presentation assumptions](../../src/web-app/src/viewmodels/pull-request-detail.ts)
- [PR tool serialization](../../src/Epic.Reviews/PullRequestReviewTools.cs)
- [Finding/Flag app tool serialization](../../src/Epic.Reviews/ReviewTools.cs)
- [Work-item tool projection](../../src/Epic.Modules.Workspace/WorkItemTools.cs)
- [Current assembly sharing](../../src/Epic.Mcp.Host/ModuleLoadContext.cs)
- [Current module catalog](../../src/Epic.Mcp.Host/ModuleCatalog.cs)
- [Current publication dependencies](../../scripts/Publish-Epic.ps1)
- [Current provider-contract ownership assertions](../../tests/Epic.ContractTests/ReviewsBoundaryTests.cs)
- [Existing layering checks](../../tests/Epic.Architecture.Tests/LayeringTests.cs)
- [Existing provider composition tests](../../tests/Epic.ContractTests/PullRequestQueryServiceTests.cs)
- [Ports and adapters, Alistair Cockburn](https://alistair.cockburn.us/hexagonal-architecture)
- [Clean Architecture and dependency inversion, Robert C. Martin](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html)
- [Single responsibility, Robert C. Martin](https://blog.cleancoder.com/uncle-bob/2014/05/08/SingleReponsibilityPrinciple.html)
- [Open/closed principle, Robert C. Martin](https://blog.cleancoder.com/uncle-bob/2014/05/12/TheOpenClosedPrinciple.html)
- [Bounded contexts, Martin Fowler](https://www.martinfowler.com/bliki/BoundedContext.html)
- [DRY, Dave Thomas and Andy Hunt](https://media.pragprog.com/titles/tpp20/dry.pdf)
- [Simple design, Kent Beck's rules discussed with Martin Fowler](https://martinfowler.com/bliki/BeckDesignRules.html)
- [YAGNI, Martin Fowler](https://martinfowler.com/bliki/Yagni.html)
- [GitHub PR API](https://docs.github.com/en/rest/pulls/pulls)
- [GitHub review comments](https://docs.github.com/en/rest/pulls/comments)
- [GitHub discussion comments](https://docs.github.com/en/rest/issues/comments)
- [GitHub commit comparisons](https://docs.github.com/en/rest/commits/commits#compare-two-commits)
- [GitHub native review and thread schema](https://docs.github.com/en/graphql/reference/pulls)
