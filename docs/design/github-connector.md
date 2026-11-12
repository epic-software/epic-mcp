# GitHub connector technical design

- Status: Proposed.
- Scope: GitHub pull request access and the corresponding Azure DevOps repository, evidence and comment capabilities.
- Dependency decision: Use the .NET framework and `Epic.Providers.Contracts`. Add no Octokit package, source dependency or copied client implementation.
- Architecture reference: Adopt typed operations, an injected API connection, shared protocol handling and focused feature services. GitHub documentation defines protocol behavior. [Octokit client][octokit-client] [GitHub pull requests][github-pulls]
- Delivery boundary: This design changes no runtime behavior. [Current onboarding](../../ONBOARDING.md#github-connector) remains the description of the current implementation until implementation and verification replace it.

## Outcome and boundaries

- A registered GitHub checkout can list open pull requests, admit one for local review and retrieve its evidence.
- External observations remain provider facts. Reviews owns local admission, membership, Findings and Flags. The connector creates no domain aggregates and makes no local review decisions.
- List and metadata operations stay independent of detail enrichment. A missing check permission must not prevent a metadata read.
- Evidence distinguishes complete, truncated, unavailable and unsupported results. An empty successful collection means zero items; it never means permission denied or retrieval failed.
- Readiness comes from explicit observed requirements. Missing evidence and unsupported requirements cannot imply success.
- Keep GitHub cloud origins and `EPIC_GITHUB_TOKEN` as the initial host scope. Enterprise endpoints, anonymous mode, token provisioning, webhooks, PR creation, merging and review submission are outside this change.
- ADO work items, test cases, shared test steps and Markdown reports are separate capabilities. This PR design does not invent GitHub equivalents for them.

## Current implementation and required changes

| Current code | Current behavior | Proposed change and reason |
| --- | --- | --- |
| [GitHubConnection](../../src/Epic.Connectors.GitHub/GitHubConnection.cs) | Combines HTTP, credentials, REST pagination, GraphQL envelopes and undifferentiated errors | Separate transport policy from typed feature operations so protocol fixes have one home |
| [GitHubPullRequestQueryService](../../src/Epic.Connectors.GitHub/PullRequests/GitHubPullRequestQueryService.cs) | Reads JSON fields directly and constructs its evidence reader | Delegate provider operations to an injected feature service; keep identity checks and shared-contract mapping at this boundary |
| [PullRequestEvidenceReader](../../src/Epic.Connectors.GitHub/PullRequests/PullRequestEvidenceReader.cs) | Starts five reads together, collapses check identity to a name and folds review history by ID | Coordinate requests, retain app-specific requirements and use the provider's current review observation |
| [PullRequestReviewReader](../../src/Epic.Connectors.GitHub/PullRequests/PullRequestReviewReader.cs) | Combines independent cursors and counts top-level comments as active threads | Page typed connections independently and preserve native conversation semantics |
| [PullRequestFileChange](../../src/Epic.Connectors.GitHub/PullRequests/PullRequestFileChange.cs) | Changes addition and deletion meanings when a text patch is present | Preserve native diff statistics; expose replacement counts only when separately available |
| [CommentService](../../src/Epic.Connectors.GitHub/PullRequests/CommentService.cs) | Normalizes owner arguments through a URI and simulates discussion replies | Validate path segments before URI construction and expose native operation capabilities |
| [Provider evidence DTOs](../../src/Epic.Providers.Contracts/PullRequests/PullRequestEvidenceDto.cs) | Use flat arrays, numeric votes and non-null counts without availability | Introduce explicit evidence sections, requirement outcomes and typed reviewer participation |
| [Review view model](../../src/web-app/src/viewmodels/pull-request-detail.ts) | Recomputes approval gates from reviewer votes and ADO-shaped strings | Display the provider requirement outcome and section availability without reconstructing eligibility |

## Capability parity

Parity means the same requested operation or an explicit provider limitation. It does not mean assigning ADO terminology to facts GitHub does not supply.

| ADO capability | GitHub operation | Result or explicit limitation |
| --- | --- | --- |
| List active PRs | List open PRs, including drafts, in provider creation order | Complete list or structured failure; no silently partial catalog |
| Read selected metadata | Get one PR by repository and number | Description, lifecycle, author, branches, fork identity, timestamps and canonical link |
| Read commits | PR commits endpoint, then pinned comparison fallback when required | Complete membership or an explicitly incomplete section |
| Read changed files | PR files endpoint | Current and previous paths, change kind, native statistics and separate content and review links |
| Read replacement counts | No native equivalent in the selected GitHub API | Unsupported replacement-count capability; native additions and deletions remain available |
| Read reviewers and votes | Current review decision, latest per-user reviews and requested reviewers | Typed verdicts and participation; no ADO numeric vote scale on the shared boundary |
| Read minimum approvals | Active rulesets and classic branch protection | Strictest known applicable count, with explicit availability |
| Read policy evaluations | Required checks, approval decision, conversation resolution and other observed rules | Requirement identity, blocking status, outcome and coverage; unimplemented rule evaluation stays unknown |
| Read threads and comments | Native review threads, submitted inline comments, discussion comments and submitted review bodies | Separate counts and native resolution; no synthetic active-thread count |
| List repositories | Authenticated repository-owner query | All visible repositories owned by the account, including private and empty repositories |
| Post general comment | Issue-comment API for the PR | Native discussion comment |
| Post source-line comment | Review-comment API with a valid right-side diff anchor | Source-side diff capability; an arbitrary source line is not sufficient |
| Reply within a thread | Review-comment reply API using the root comment | Native inline reply; general discussion replies are Unsupported |
| Edit or delete a comment | API selected by explicit comment kind | Membership checked before the write |

- GitHub REST documents a maximum of 250 PR commits and 3,000 PR files. These are separate limits and require separate handling. [PR endpoint limits][github-pulls]
- Right-side diff comments preserve the existing ADO source-side scope. Deleted-side and whole-file annotations can be added only with an explicit capability and request contract. [Review-comment parameters][github-comments]

## Architecture and project ownership

The proposed dependency view answers which boundary each component consumes. Solid arrows point from consumer to dependency. Dotted arrows identify implementation of an interface. Rectangles are components, hexagons are ports and the stadium is the external provider.

<!-- diagram: github-connector-dependencies -->
```mermaid
flowchart TB
    REVIEWS["Reviews use cases"] --> PORT{{"Provider query port"}}
    ADAPTER["GitHub query adapter"] -. implements .-> PORT
    ADAPTER --> SERVICES["Typed feature services"]
    SERVICES --> CONNECTION{{"HTTP connection port"}}
    TRANSPORT["HTTP transport"] -. implements .-> CONNECTION
    TRANSPORT --> GITHUB(["GitHub APIs"])
```

- [Epic.Connectors.GitHub.csproj](../../src/Epic.Connectors.GitHub/Epic.Connectors.GitHub.csproj) keeps its single production project reference to `Epic.Providers.Contracts`. Framework HTTP, JSON, cancellation, timing and diagnostics supply infrastructure primitives.
- [Epic.Reviews.Package](../../src/Epic.Reviews.Package/ReviewsPackage.cs) owns composition, HTTP-client lifetime, credential access and provider registration. The provider router remains in that package.
- Reviews use cases consume shared ports. They do not reference GitHub endpoint classes, API request and response models, HTTP status codes or GraphQL documents.
- The connector references no ADO implementation, domain project, SQL adapter, MCP host or web application. Its public facts cannot mutate local aggregates.
- Shared DTO changes affect both providers and their consumers. ADO-specific vote numbers and policy statuses remain inside the ADO adapter.

| Component | Responsibility and reason for the boundary |
| --- | --- |
| `GitHubPullRequestQueryService` | Implements `IPullRequestProviderQueryService`; validates origin and selected identity, delegates reads and maps provider observations |
| `IPullRequestService` and `PullRequestService` | Typed provider feature facade for list, metadata and detail; keeps HTTP response shapes out of the shared adapter |
| `PullRequestEvidenceClient` | Fixed, typed GraphQL operations for current review state, checks and native conversations |
| `IRepositoryService` and `RepositoryService` | Account-owned repository visibility; one authenticated owner query avoids separate personal-account and organization algorithms |
| `ICommentService` and `CommentService` | Native discussion and review-comment commands, anchors and membership checks |
| `IGitHubApiConnection` and `GitHubApiConnection` | Typed request execution, response metadata, safe redirects and transport failure classification |
| `GitHubRequestCoordinator` | One cancellation-aware request gate and rate-limit schedule per connection, shared by all feature services |
| `RestPager` and `GraphQlPager` | Internal helpers for distinct continuation protocols; neither infers continuation from item counts |
| `GitHubJsonContext` and API request and response models | Source-generated serialization of the operations actually used; required-field validation and forward-compatible unknown enum values |
| `PullRequestMapping` | Pure mappings with explicit meanings for states, counts, identities and availability |

- API request and response models are internal and have no fetching behavior. Public feature models exist where aggregation or ownership changes the data shape; avoid duplicate classes that only rename identical fields.
- Keep mappers and pagers as internal helpers. Interfaces are needed at the feature and transport substitution boundaries, not around every function.
- There is no base-client hierarchy, generic endpoint registry, GraphQL query builder, retry framework or abstraction for unrelated providers.

## Proposed folder structure

Group code by provider capability. Share transport policy once because every capability uses the same connection, continuation rules and request budget. The connector is already an infrastructure adapter; extra Domain, Application and Infrastructure folders would introduce boundaries with no separate responsibility.

```text
src/Epic.Connectors.GitHub/
|-- Epic.Connectors.GitHub.csproj
|-- GitHubRepositoryAddress.cs
|-- GitHubJsonContext.cs
|-- Transport/
|   |-- IGitHubApiConnection.cs
|   |-- GitHubApiConnection.cs
|   |-- GitHubApiRequest.cs
|   |-- GitHubApiResponse.cs
|   |-- GitHubApiFailure.cs
|   |-- GitHubApiOptions.cs
|   |-- GitHubRequestCoordinator.cs
|   |-- RestPager.cs
|   `-- GraphQlPager.cs
|-- PullRequests/
|   |-- IPullRequestService.cs
|   |-- PullRequestService.cs
|   |-- GitHubPullRequestQueryService.cs
|   |-- PullRequestEvidenceClient.cs
|   |-- PullRequestQueries.cs
|   |-- PullRequestMapping.cs
|   |-- PullRequestInfo.cs
|   |-- PullRequestDetail.cs
|   `-- Dtos/
|-- Repositories/
|   |-- IRepositoryService.cs
|   |-- RepositoryService.cs
|   |-- RepositoryInfo.cs
|   |-- RepositoryQueries.cs
|   `-- Dtos/
`-- Comments/
    |-- ICommentService.cs
    |-- CommentService.cs
    |-- CommentReference.cs
    |-- CommentAnchor.cs
    |-- PostCommentRequest.cs
    |-- ReplyCommentRequest.cs
    |-- EditCommentRequest.cs
    `-- Dtos/
```

| Location | Ownership rule |
| --- | --- |
| Project root | Repository-address validation and the source-generated JSON context are shared by the capabilities; keep these few entry types visible |
| `Transport` | HTTP execution, response metadata, failure classification, scheduling and both continuation protocols; this folder references no feature model or shared review DTO |
| `PullRequests` | Public PR feature models, the provider query adapter, evidence orchestration, fixed query text and mappings to provider contracts |
| `Repositories` | Account-owned repository discovery and its feature models and fixed query text |
| `Comments` | Native comment commands, explicit comment kinds, references, anchors and command request models |
| Each feature's `Dtos` folder | Internal GitHub request and response DTOs owned by that feature; JSON names, envelopes and nullable fields stay here |

- Keep each interface beside its implementation so a capability can be read and changed in one place. Do not introduce global Interfaces, Services, Models, Helpers or Utils folders.
- `GitHubApiConnection` accepts typed serialization metadata supplied by the caller. It does not reach into `PullRequests.Dtos`, `Repositories.Dtos` or `Comments.Dtos` to choose a response type.
- `GitHubJsonContext` registers the API models needed by the fixed operations. It owns serialization metadata, not provider calls or mapping decisions.
- `PullRequestQueries` and `RepositoryQueries` hold fixed GraphQL documents near their typed callers. Keep the documents as named constants initially; a query builder or resource-loading framework is unnecessary.
- Add API records only when an implemented endpoint needs them. Examples are a PR response, comparison response, review-thread connection and distinct discussion/review comment bodies. The tree is an ownership plan, not a requirement to create empty folders or unused placeholder types.
- Public command models describe caller intent, including target identity and revision. API models describe the API body. Keep both only when those shapes differ; avoid a second model that merely copies identical fields.
- Shared query interfaces, evidence sections, provider repository identities and normalized review DTOs remain in `Epic.Providers.Contracts`. Do not duplicate them under a connector Contracts folder.
- Composition, token lookup and HTTP-client lifetime remain in `Epic.Reviews.Package`; this library gains no module registration or settings persistence folder.
- Move the existing repository and comment types out of the `PullRequests` namespace when implementing this layout. Their target namespaces are `Epic.Connectors.GitHub.Repositories` and `Epic.Connectors.GitHub.Comments`. This is a public namespace break; update callers and affected tests in the same change, without aliases.
- Exercise these responsibilities through the existing unit, contract and architecture suites. A folder reorganization does not require a new test project.

## Contract changes

Keep the existing list and metadata signatures. Replace the detail tuple with a named result so observation, revision and evidence completeness travel together.

```csharp
Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(
    string origin, CancellationToken cancellationToken);

Task<PullRequestPreviewDto> GetAsync(
    string origin, PullRequestLocatorDto identity,
    CancellationToken cancellationToken);

Task<PullRequestDetailsDto> GetDetailsAsync(
    string origin, PullRequestLocatorDto identity,
    CancellationToken cancellationToken);
```

| Proposed shared type | Meaning |
| --- | --- |
| `PullRequestDetailsDto` | Existing snapshot identity, revision stamp, observation window and evidence sections |
| `PullRequestRevisionDto` | Target repository identity, PR number, head SHA, base SHA and target ref name |
| `EvidenceSectionDto<T>` | Availability, typed data, observation time, optional expected count and optional structured failure |
| `EvidenceAvailability` | `Complete`, `Truncated`, `Unavailable`, `Unsupported` |
| `ProviderFailureDto` | Safe failure code, safe message, optional retry time and provider request ID |
| `MergeabilityDto` | `Mergeable`, `Conflicting`, `Checking` or `Unknown`, independently of review approval |
| `ReviewObservationDto` | Current provider review decision, current reviewer observations and known approval requirement |
| `ReviewerObservationDto` | Actor kind and identity, typed verdict, relevant submitted time and commit, and `Required`, `Optional` or `Unknown` participation |
| `RequirementObservationDto` | Stable provider requirement key, kind, name, required/advisory/unknown status and explicit outcome |
| `RequirementOutcome` | `Satisfied`, `Unsatisfied`, `Pending`, `NotRequired` or `Unknown` |
| `ConversationObservationDto` | Native open/resolved review-thread counts and separately identified discussion, inline-comment and review-body counts |
| `DiffStatisticsDto` | Unified-diff additions and deletions with invariant meanings |
| `ReplacementLineCountsDto` | Optional inserted, replaced and removed line counts when the adapter has evidence for that separate representation |

- `Complete` requires data, including an empty array when the result is genuinely empty.
- `Truncated` requires the retrieved data and a reason. A provider total is retained when available; it is not invented from the page size.
- `Unavailable` and `Unsupported` contain no data. A section failure cannot be represented by a successful empty array.
- A pending merge calculation is an available observation with `Checking` state, not a failed HTTP request.
- A truncated reviewer or check collection cannot establish a satisfied aggregate requirement unless a separate authoritative provider observation supplies that particular outcome.
- Section construction validates these combinations. No generic reflection or inferred collection counting is required.
- `PullRequestAccessException` gains a structured failure. Replace its message-only construction at the affected boundary so callers can distinguish recovery actions.
- This breaks the detail C# contract and its MCP/web projection. Update both provider adapters, Reviews DTOs, the gateway and view models together. Provide no compatibility aliases or automatic stored-data migration.
- Existing snapshot and locator identity formats remain unchanged. No SQL schema change is expected because the new evidence sections describe transient provider observations.

## Origin, credentials and identity

- Accept `https://github.com/owner/repository`, SCP-style `git@github.com:owner/repository` and `ssh://git@github.com/owner/repository`, with the established optional `.git` suffix and standard ports.
- Parse origins as clone locations. Validate public owner and repository parameters as individual segments before constructing a URI; reject separators, dot segments, query or fragment syntax, controls and empty segments.
- Reject unsupported origins and invalid locators before obtaining a token. Do not turn a malformed segment into another account through URI normalization.
- Require a host token for the initial supported feature set, including GraphQL evidence. This is a product scope decision, not a claim that GitHub requires authentication for public REST reads.
- Send credentials only to `https://api.github.com`. Set authentication per request and never retain token values in DTOs, URI queries, telemetry or error text.
- Use the existing target identity: provider `github`, normalized owner URL as organization and numeric repository ID as native identity. Repository display names do not identify a PR.
- Preserve fork repository identity separately. A deleted fork may have no source repository while its source SHA remains observable.
- A rename within the same owner can follow a safe API redirect, followed by numeric repository identity validation. A transfer changes the owner scope and requires explicit readmission; do not silently relink retained reviews.
- Validate selected repository identity and PR number before accepting provider evidence. A valid GitHub host alone does not prove that the returned PR is the selected one.
- Use endpoint-specific permissions in setup documentation. A 404 can conceal an inaccessible private repository; classify it as unavailable/not found without claiming the repository does not exist.

## API operations and serialization

| Feature | API operation | Completeness rule |
| --- | --- | --- |
| Open PR catalog | REST `GET /repos/{owner}/{repo}/pulls`, open state, creation sort descending | Follow every next link and preserve provider order |
| Selected metadata | REST `GET /repos/{owner}/{repo}/pulls/{number}` | Validate required fields, identity and revision |
| Normal commit list | REST PR commits | Deduplicate by SHA and compare retrieved membership count with metadata |
| Large commit list | REST comparison of pinned base and head | Page comparison commits; verify counts and revision; never use comparison files as the PR file list |
| Changed files | REST PR files | Retain rename source; report the documented cap as truncation |
| Historical submitted reviews | REST PR reviews | Keep submitted time and commit; exclude pending review bodies from posted-comment counts |
| Review decision and current reviewers | GraphQL `reviewDecision`, `latestOpinionatedReviews` and paged review requests | Preserve current provider state without reducing numeric IDs into chronology |
| Required checks and classic rules | Typed GraphQL check contexts and branch protection | Retain context, app identity and provider check identity |
| Rulesets | REST active rules for the target branch | Page all active applicable rules and retain unevaluated kinds as unknown |
| Native conversations | GraphQL review threads and their comments | Independently page threads and comment connections; count submitted comments |
| Repository discovery | GraphQL `repositoryOwner.repositories`, owner affiliation | Page visible owned repositories; preserve empty default branch and full numeric ID |
| Discussion comments | REST issue-comment endpoints | Explicit comment kind and PR membership |
| Inline comments and replies | REST review-comment endpoints | Explicit root identity, revision and valid source-side diff anchor |

- Use named, source-generated JSON request and response types. No feature service takes `object` request bodies, constructs dictionaries for JSON payloads or navigates `JsonElement` trees.
- Nullable API fields represent documented absence. Missing required fields produce `InvalidResponse`. Unknown enum strings remain observable as `Unknown` with a safe raw value; they do not become `Edit`, `Abandoned` or `false` by default.
- Keep GraphQL documents fixed and variables serialized. Validate documents against a pinned schema fixture and verify supported fields against official documentation.
- Each GraphQL operation selects its connection's own cursor and page information. Nested comment pagination cannot be replaced by a first-page total when filtering submitted comments.
- GraphQL HTTP 200 with errors is not success. A core-query error fails that operation. Enrichment errors mark the affected section unavailable; missing or error-bearing fields do not become complete data.
- Use GraphQL for native evidence and unified repository visibility. Do not reproduce the whole GitHub API or build an arbitrary query service. [GraphQL PR schema][github-graphql-pulls] [Repository owner schema][github-graphql-repos]

## Request policy

The values below are proposed operational defaults, not measured performance guarantees.

| Policy | Default | Reason |
| --- | --- | --- |
| Concurrent HTTP requests per connection | 1 | Avoid bursts from detail aggregation and shared callers |
| REST and GraphQL connection page size | 100 where supported | Reduce request count without changing completion semantics |
| Detail operation budget | 30 seconds, configurable | Bound interactive retrieval and all its retries |
| Reserved final revision budget | 5 seconds within the operation budget | Stop enrichment early enough to validate a partial result |
| Per-attempt timeout | 15 seconds, bounded by remaining operation time | Prevent one endpoint consuming the whole operation indefinitely |
| Additional safe-read attempts | At most 2 | Bound recovery from transient transport and server failures |
| Transient retry delay | 250 ms, then 1 second, with bounded jitter | Avoid an immediate synchronized replay |
| Redirect hops | At most 3 | Follow legitimate relocation while bounding loops |
| Revision restart | At most 1, within the original operation budget | Detect a moving PR without an unbounded retry loop |
| Mergeability refresh | At most 1 after 1 second, within budget | Allow a pending calculation to resolve; otherwise return Checking |
| Minimum interval between mutative requests | 1 second per connection | Avoid write bursts |

- `GitHubRequestCoordinator` is shared by reads and writes using the connection. Caller cancellation also cancels queue waits, delays, page reads and body reads.
- Evidence reads use the operation budget minus the final-revision reserve. At that boundary, stop enrichment and mark unfinished sections Truncated or Unavailable as appropriate, then use the reserve for final metadata validation.
- REST GET and fixed read-only GraphQL queries may retry connection failures and 502, 503 or 504 responses. A GraphQL query uses HTTP POST but remains a declared read operation; retry eligibility comes from the typed operation, not the HTTP verb alone.
- Do not retry authentication, ordinary authorization, not-found, validation or schema failures.
- Honor rate-limit headers before the generic retry schedule. If the required delay exceeds the remaining budget, return `RateLimited` with a retry time and hold the shared gate until that time.
- With no retry header or exhausted primary limit information, a secondary-limit response sets a gate of at least 60 seconds. The interactive caller returns rather than sleeping beyond its budget.
- Do not automatically replay POST, PATCH or DELETE comment commands after an uncertain transport failure. Report `WriteOutcomeUnknown` when the request may have reached GitHub.
- Disable automatic handler redirects. Follow validated HTTPS next locations explicitly, reject untrusted origins, discard credentials for every untrusted destination by refusing that hop, and validate the final resource identity.
- Follow trusted 301, 302, 307 and 308 API redirects with the original method and serialized body. A GET may also follow 303 as GET. A 303 for a command or GraphQL POST is not converted into a successful typed operation; report an uncertain write or invalid read response and retain a safe inspection link when available.
- Pin REST requests to API version `2026-03-10`. GraphQL documents use their separately versioned schema fixture. A version update requires the corresponding protocol contract checks.
- Dispose each response and attempt body. The composition root owns the injected HTTP client; disposing a feature service must not dispose a caller-owned client.
- Use `TimeProvider` for budgets and backoff tests. Timing behavior must not require real sleeps in unit tests.
- Retain response status, continuation links, request ID and retry metadata in the internal response envelope. No raw provider body or credential is needed for diagnostics.
- Persistent caching, ETag storage and webhook infrastructure are deferred. The response envelope preserves the metadata needed for a later conditional-read requirement. [GitHub API practices][github-practices]

## Pagination, limits and consistency

- REST follows `Link: rel="next"` until absent, including when the current page is short. Validate continuation origin and detect repeated or cyclic next URLs.
- GraphQL follows `pageInfo.hasNextPage` and requires a new, nonempty `endCursor`. Track visited cursors, including cycles longer than one page.
- Both pagers honor the same operation budget and cancellation. Preserve native IDs for duplicate detection. Conflicting observations for one item are an invalid or unstable result, not silently merged data. [REST pagination][github-pagination]
- Catalogs and repository lists return a complete collection or a structured failure. Detail collections may carry explicit truncation, because the result has a section-level completeness contract.
- For more than 250 commits, use a comparison pinned to the observed base and head, which provides the commits reachable from head but not base. Verify PR membership and counts before marking the fallback complete. An inaccessible fork commit or disagreement returns an incomplete section; do not return an unrelated branch history. [Commit comparison][github-commits]
- The comparison file list has a different limit and is not a fallback for the PR file list. A PR above 3,000 files has a Truncated files section with the known provider total and available entries. Do not fetch or mutate the local checkout to conceal an API limit.
- Read the revision stamp before detail retrieval and again afterward. A changed target repository, number, head SHA, base SHA or target ref discards the assembled detail and allows one restart.
- If the final revision read fails, return a core failure because the result cannot meet the consistency contract. If the second attempt still moves, return `ChangedDuringRead`.
- Stable code revisions do not make comments and approvals atomic. Record the observation window and section times; the UI presents observations, not a transactionally consistent GitHub snapshot.
- Freeze one validated origin and selected identity for the operation. The registered checkout and retained local review remain owned by Reviews.

## Evidence meanings

### Reviews and requirements

- Use GitHub's `reviewDecision` for the aggregate code-review outcome. Read current per-user verdicts from `latestOpinionatedReviews`; historical reviews remain evidence rather than the approval algorithm.
- A null provider decision is Unknown unless complete applicable rule evidence establishes that approval is not required. Only that evidence can establish NotRequired.
- Requested users and teams are separate actor kinds. A request does not make every listed actor an individually required approver. Unknown participation remains Unknown.
- Identify a required status check by context and required app identity, scoped to the repository. Retain each native check run or status identity separately. Two required apps with one context cannot collapse into one requirement.
- Use structured classic `requiredStatusChecks` and ruleset `integration_id` information. Name-only legacy contexts cannot prove which producer satisfies an app-specific requirement.
- A required check with no matching observation is Pending. An ambiguous match is Unknown. A successful advisory namesake satisfies neither case.
- Preserve stricter approval counts across applicable active rules. Code-owner and last-push approval semantics come from the provider's decision, not a count of displayed approving users.
- Other active rule kinds remain visible as unknown requirements when this connector does not evaluate them. Requirement coverage stays Partial; unsupported policy evaluation cannot produce an all-requirements-satisfied result.
- Separate provider requirement outcome from local review decisions. The connector never accepts a Finding or resolves a Flag because GitHub reports an approval. [Active rules][github-rules] [Classic rules][github-branches]

### Mergeability

- Map documented `mergeable = true` to Mergeable, `false` to Conflicting and `null` to Checking. Preserve `mergeable_state` as supplemental provider information.
- A malformed mergeability response makes the section Unavailable with InvalidResponse. A valid provider state that has no mapping remains Unknown, not Conflicting.
- Mergeability does not establish approval, required-check success or permission to merge. The UI must not recreate an overall merge decision from a string such as `Succeeded`. [Mergeability][github-pulls]

### Files and statistics

- GitHub additions and deletions retain unified-diff meanings whether a patch is present, absent, binary or truncated.
- Do not infer a replacement count by pairing arbitrary contiguous added and deleted lines. GitHub replacement counts are Unsupported in this design.
- For ADO, preserve its observed replacement representation separately. Uniform diff additions equal inserted plus replaced lines, and diff deletions equal removed plus replaced lines, only when those source counts are all known.
- Preserve `previous_filename`, current filename and an explicit change kind. Unknown change kinds remain Unknown.
- `ContentUrl` is the provider blob link. `ReviewUrl` is the canonical PR link; a deeper file-review link is populated only from a supported provider relation. Do not manufacture an undocumented file anchor or label file content as a diff.
- The UI sums only complete, comparable statistics. A truncated file collection has partial totals clearly identified as partial.

### Comments and conversations

- Count published discussion comments, submitted inline comments and nonempty submitted review bodies separately. Pending drafts and provider timeline/system events do not enter those counts.
- Count open and resolved native review threads with submitted content. A top-level discussion comment or review body is not added to an active-thread total.
- Page comment connections when submission state is needed. A provider `totalCount` covering pending comments cannot substitute for a filtered submitted count.
- An incomplete comment or thread section cannot produce an exact total. Use Unknown rather than zero.
- Required conversation resolution depends on unresolved native review threads. General discussion counts do not independently block that requirement. [Review states and threads][github-graphql-pulls]

## Comment command contract

- Replace the nullable-thread sentinel with explicit `Discussion` and `Review` comment kinds. A reference carries repository identity, PR number, native comment ID and, for a review comment, its native root ID.
- Separate body text, target identity and optional diff anchor in typed request records. Validate body, positive identifiers, owner and repository segments before credential access.
- A source-side anchor carries path, start line, end line and observed head SHA. Before a write, verify the PR still has that head; return `ChangedDuringRead` if it changed rather than attaching the comment to a different revision.
- Positive line numbers alone are insufficient. Validate the anchor against the observed diff where available, and translate GitHub's typed 422 response when the location is not commentable.
- `ReplyAsync` accepts a native Review thread reference. Discussion replies return `UnsupportedOperation`; do not post a linked top-level comment under the same operation name.
- Verify comment repository, PR membership and native root before reply, edit or delete. Compare validated identities rather than relying solely on constructed URL strings. When only a canonical membership URL is supplied, parse it against the trusted API origin and explicit PR identity.
- Keep the normal permission check at GitHub. A prior membership read does not make a later write atomic or guarantee authorization.
- Successful deletion accepts 204 without a JSON body. A second delete returning 404 remains NotFound unless an explicit idempotent-delete contract is added later.
- An uncertain write outcome provides a safe message and request ID when known. The UI offers inspection of the provider state before a manual retry. [Review comments][github-comments] [Discussion comments][github-issue-comments]
- Caller cancellation still propagates. If it occurs after command dispatch, the command UI records that the outcome is uncertain; cancellation does not imply that GitHub rolled back the write.

## Detail flow and failure behavior

This proposed sequence starts inside Reviews and shows one detail attempt. The adapter lifeline includes its typed feature services. The retry policy permits one full restart after revision drift. The final metadata read is part of the loop; its failure is a core failure. Caller cancellation aborts the operation and propagates instead of returning partial success.

<!-- diagram: github-detail-read -->
```mermaid
sequenceDiagram
    participant REVIEWS as Reviews
    participant ADAPTER as GitHub connector
    participant TRANSPORT as HTTP transport
    participant GITHUB as GitHub APIs
    REVIEWS->>ADAPTER: Read retained PR detail
    ADAPTER->>TRANSPORT: Read initial metadata
    TRANSPORT->>GITHUB: Get PR
    GITHUB-->>TRANSPORT: Metadata or failure
    TRANSPORT-->>ADAPTER: Snapshot or failure
    alt Initial metadata fails
        ADAPTER-->>REVIEWS: Core failure
    else Initial metadata is valid
        loop Evidence sections and final metadata
            ADAPTER->>TRANSPORT: Read typed operation
            TRANSPORT->>GITHUB: REST or GraphQL request
            GITHUB-->>TRANSPORT: Page result or error
            TRANSPORT-->>ADAPTER: Typed result or failure
        end
        alt Final metadata fails or revision changes
            ADAPTER-->>REVIEWS: Core or revision failure
        else Revision is stable
            ADAPTER-->>REVIEWS: Observation and sections
        end
    end
    Note over REVIEWS,GITHUB: Cancellation stops requests pages and retries
```

| Failure | Observable behavior |
| --- | --- |
| Invalid input, unsupported origin or mismatched selected identity | Fail before credentials when locally decidable; never accept another PR |
| Missing or rejected credential | Structured authentication failure with setup guidance |
| Permission, SSO or hidden private-resource failure | Safe AccessDenied or NotFound classification; no raw response text |
| Rate limit or recoverable server failure | Shared scheduling and bounded safe-read recovery; expose retry time when the budget prevents waiting |
| Invalid JSON, missing required fields or invalid pagination | InvalidResponse for the affected operation; no framework exception escapes the provider boundary |
| Enrichment unavailable or provider limit reached | Explicit section state; keep valid core metadata and other valid sections |
| Unknown required policy or incomplete requirement evidence | Unknown outcome and partial coverage; never show global success |
| Moving code revision or failed final revision read | Discard assembled detail; bounded restart or structured core failure |
| Caller cancellation | Propagate cancellation and stop further provider work; existing local review retention is not rolled back |
| Uncertain comment write | WriteOutcomeUnknown; no automatic replay |

## Consumer and composition changes

- Retain current provider selection before settings or credential access. Register one GitHub connection, coordinator and typed service set in Reviews; Workspace registers none of them.
- Supply the HTTP client from the composition root with automatic redirects disabled. Keep ADO and GitHub credentials and request schedules separate.
- Update `PullRequestReviews.DetailAsync`, its detail projection and the corresponding MCP response schema for evidence sections. Keep admission, workspace containment and retained identity checks in their existing use cases.
- Update the web gateway and review view model atomically with the provider DTO change. Show section-specific retry guidance, provider review outcome, native thread counts and explicit truncation.
- A Checking mergeability state offers an explicit refresh action within the normal request budget. It does not start a background poller or leave a permanent loading skeleton.
- Remove numeric-vote eligibility reconstruction from the GitHub view. Map ADO votes internally into the shared verdict and requirement meanings.
- ADO complete evidence maps to Complete sections. Missing ADO data maps to the same explicit availability rules; preserve existing provider observations rather than declaring completeness by default.
- Keep existing MCP operation names and permission ownership. The response shape changes and requires the host, selected packages and web assets to be rebuilt together.
- Replace superseded onboarding behavior only after implementation. Link to this proposal meanwhile so current and proposed behavior remain separate.

## Verification and acceptance

These are proposed acceptance criteria. Implemented requirements remain in onboarding until the implementation, tests and documentation change together.

| Requirement area | Required verification | Affected suites |
| --- | --- | --- |
| `github-pull-requests` | Provider order, metadata-only reads, fork/deleted-fork identity, drafts, closed/merged states and mismatched identities | GitHub unit tests; provider query contracts; Reviews workflow contracts |
| `github-repositories` | User and organization ownership, visible private repositories, empty repositories, full numeric IDs and every cursor page | Repository unit tests; endpoint contracts |
| `github-comments` | Native discussion and inline CRUD, native replies, unsupported discussion replies, source revision drift, membership and 204 deletion | Comment unit tests; transport contracts; app command behavior where exposed |
| Input containment | Owner `team/../other`, encoded separators, blank segments, malformed IDs and lookalike origins fail before credentials or writes | GitHub unit tests; provider composition contracts |
| Pagination | Short REST page with next link, multiple GraphQL connections, nested comment pages, repeated and cyclic continuations, cancellation and conflicting duplicates | Transport and feature unit tests; schema-backed GraphQL contracts |
| Requirement identity | Two apps requiring the same check context, advisory namesakes, missing checks, stricter approval counts and unevaluated rule kinds | Evidence unit tests; review view-model tests |
| Review meaning | Current decision, submitted chronology, comment-only and dismissed reviews, requested teams, unknown eligibility and disagreement between history and current provider state | Evidence unit tests; UI contract tests |
| Counts and limits | Identical additions/deletions with and without patches, absent replacement capability, 250/251 commits, 3,000/3,001 files and incomplete counts | Evidence unit tests; endpoint contracts; UI aggregate tests |
| Failure semantics | Authentication, authorization, hidden 404, validation 422, throttling, server errors, malformed shapes, unknown enum values and GraphQL partial errors | Transport unit tests; provider contracts; UI failure tests |
| Timing and lifetime | Queue cancellation, in-flight body cancellation, retry budget, rate-limit gate, mutative spacing and HTTP-client ownership | Deterministic timing tests; cancellation and composition suites |
| Revision consistency | Head change, base-only change, retargeting, failed final read and exhausted restart | Detail unit tests; Reviews workflow contracts |
| `project-boundaries` | Only framework and provider-contract dependencies; no Octokit references or source dependency; native clients stay private to Reviews composition | Architecture project guards; package and module-loading tests |

- API response fixtures must follow documented GitHub payloads and include app IDs, submission times, nullability and response headers. Keep schema fixtures versioned with the queries.
- Separate mapping tests, protocol tests and module tests. A canned response that ignores the outgoing GraphQL document does not validate the query.
- Assert observable outcomes rather than endorsing implementation details such as rejecting every redirect or inferring the last page from item count.
- Run every affected existing suite and changed test, including ADO mappings and web consumers. A selected passing subset does not establish parity.
- Keep builds and deterministic tests independent of live credentials. Record an authenticated smoke test separately when a token and approved repository are available; do not make ordinary builds depend on it.
- Before delivery, reconcile the parity matrix, canonical onboarding and all affected tests. Verify CRLF for every created or edited text file.

## Implementation order and acceptance gates

| Order | Deliverable | Acceptance gate |
| --- | --- | --- |
| 1 | Finalize shared meanings and section DTOs | ADO and GitHub mappings, MCP projection and web contract tests agree on the breaking shape |
| 2 | Typed connection, request coordinator and pagers | Cancellation, redirect, rate-limit, failure and continuation tests pass independently |
| 3 | Repository and PR metadata facades | Catalog and selected metadata flow works without evidence enrichment |
| 4 | Detail sections and revision checks | Rules, reviewers, conversations, file statistics and large-PR limits meet their explicit completeness contracts |
| 5 | Native comment commands | Segment validation, anchors, membership and uncertain writes meet the command contract |
| 6 | Package and UI integration | Existing review admission and local ownership remain intact; partial evidence is visible and cannot imply success |
| 7 | Documentation reconciliation and full verification | All affected suites, the parity matrix and current onboarding describe the implemented behavior |

## Decisions and deferred scope

| Decision | Reason |
| --- | --- |
| Framework HTTP and JSON; no Octokit dependency | Keeps ownership of the required subset while adopting useful client boundaries |
| REST plus fixed typed GraphQL operations | Native conversation and review semantics require fields beyond the chosen REST detail reads |
| Authenticated GitHub cloud scope | Matches current host configuration and keeps endpoint trust and permissions explicit |
| Breaking detail contract | Availability and provider semantics cannot be represented honestly by the current flat arrays and numeric votes |
| Native additions/deletions; unsupported GitHub replacement counts | Keeps one stable meaning without a custom heuristic patch parser |
| Native inline replies only | Avoids presenting a new top-level comment as a provider thread reply |
| Visible partial evidence | Preserves valid observations while making omissions and API limits explicit |
| No new persistence or domain aggregate | Provider evidence remains transient; local review consistency already has an owner |
| No generic SDK, persistent cache, webhook service, local Git fallback or new PR write features | These do not follow from the requested PR access and ADO capability scope |

## Sources

- [Current provider query contract](../../src/Epic.Providers.Contracts/PullRequests/IPullRequestQueryService.cs)
- [Current evidence contract](../../src/Epic.Providers.Contracts/PullRequests/PullRequestEvidenceDto.cs)
- [ADO pull request service contract](../../src/Epic.Connectors.Ado/PullRequests/IPullRequestService.cs)
- [ADO repository service contract](../../src/Epic.Connectors.Ado/PullRequests/IRepositoryService.cs)
- [ADO comment service contract](../../src/Epic.Connectors.Ado/PullRequests/ICommentService.cs)
- [Reviews composition](../../src/Epic.Reviews.Package/ReviewsPackage.cs)
- [Reviews admission and detail ownership](../../src/Epic.Labs.Reviews/PullRequestReviews.cs)
- [Current review view model](../../src/web-app/src/viewmodels/pull-request-detail.ts)
- [Octokit pull request client][octokit-client]
- [Octokit pull request composition example][octokit-demo]
- [GitHub REST pull requests][github-pulls]
- [GitHub commit comparison][github-commits]
- [GitHub REST pagination][github-pagination]
- [GitHub REST practices][github-practices]
- [GitHub review comments][github-comments]
- [GitHub discussion comments][github-issue-comments]
- [GitHub PR reviews][github-reviews]
- [GitHub active rules][github-rules]
- [GitHub GraphQL pull requests][github-graphql-pulls]
- [GitHub GraphQL repositories][github-graphql-repos]
- [GitHub GraphQL checks][github-checks]
- [GitHub GraphQL classic branch rules][github-branches]

[octokit-client]: https://github.com/octokit/octokit.net/blob/main/Octokit/Clients/PullRequestsClient.cs
[octokit-demo]: https://octokitnet.readthedocs.io/en/latest/demos/exploring-pull-requests/
[github-pulls]: https://docs.github.com/en/rest/pulls/pulls
[github-commits]: https://docs.github.com/en/rest/commits/commits#compare-two-commits
[github-pagination]: https://docs.github.com/en/rest/using-the-rest-api/using-pagination-in-the-rest-api
[github-practices]: https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api
[github-comments]: https://docs.github.com/en/rest/pulls/comments
[github-issue-comments]: https://docs.github.com/en/rest/issues/comments
[github-reviews]: https://docs.github.com/en/rest/pulls/reviews
[github-rules]: https://docs.github.com/en/rest/repos/rules
[github-graphql-pulls]: https://docs.github.com/en/graphql/reference/pulls
[github-graphql-repos]: https://docs.github.com/en/graphql/reference/repos
[github-checks]: https://docs.github.com/en/graphql/reference/checks
[github-branches]: https://docs.github.com/en/graphql/reference/branches
