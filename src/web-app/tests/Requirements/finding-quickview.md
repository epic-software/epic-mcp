# Finding quickview

- Keep the comment controls beside the captured code so reviewers can assess placement and text together.
- Offer Open finding, supplied initial and current versions, Advanced details, Lines, Include and Post to PR. Omit Side and Reviewed revision.
- Name versions Initial version and Current version because the read contract supplies two snapshots without a complete revision sequence. Disable unavailable version directions.
- Default to the suggested remark, then the selected revision's rationale or description. Include related code by default. Reproduction steps and documentation references are optional. Disable evidence options when their source is absent.
- Validate one captured line or one continuous range. Blank Lines selects a general PR comment. Reject unknown commits, disjoint ranges and coordinates outside the captured excerpt. Reset local comment choices and placement when the reviewer changes findings or versions so drafts cannot cross those boundaries.
- Render Markdown safely. Show retained evidence in Advanced details without adding it to the comment unless selected.
- Pin provider source links to the captured commit when supplied. Fall back to the owner's commit or branch. Use the host link operation and retain a copyable URL when blocked.
- Keep Post to PR green with a paper-plane icon. Allow editing the main comment and publish the exact preview, including selected evidence, to the retained Azure DevOps or GitHub PR. Disable missing PRs, invalid text or placement and pending requests. Show provider rejections and success separately.
- When comment history is missing or unreadable, keep the evidence and draft editable, show a history retry, and pause new posts. Keep the open Finding selected by ID if its publication status removes it from the filtered list. Starting a quickview detail read cancels the previous one, and closing cancels the active read, so a late history retry cannot replace evidence after reopening. Known receipts and exact-attempt recovery remain available.
- Use a stable operation key for each submitted draft. Lock changes while publication is unconfirmed. A lost browser response checks Finding history for the same operation key using a read. Keep the exact command and operation key when the quickview closes and reopens. A failed or unavailable status read leaves the attempt unresolved and allows another check. When a complete history read finds no receipt for the key, offer an explicit resend of the same command with the same key. A refusal of a resend keeps the original attempt locked and requires another history check. A recorded rejection enables editing and a new explicit send. A confirmed receipt releases a pending check and supersedes its late result. Stale reads cannot replace a rejection recorded after they started. A retained backend `Uncertain` receipt cannot be resolved automatically: disable redispatch, explain that limitation and offer the retained PR through the host with a copyable fallback. Retain posted status across refreshes, late reads and app restarts. The [publication requirement](../../../../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json) owns provider dispatch, durability and scope rules.
- Flag decisions send the identity of the loaded evidence revision. A refreshed or appended Flag summary invalidates cached evidence when its revision differs, unless a newer revision was observed after that overview request began. A verdict on the same revision updates the cached detail's status and decision receipt while keeping its evidence ready.
- Retain unchanged evidence and revision knowledge across overview pages. The Flag page offers Refresh reviews even when the overview is healthy. An explicit refresh reads the open Flag by ID when the overview omits it. Keep decisions disabled until that read succeeds. Pagination preserves unrelated detail reads.
- Show the current Flag title and description as soon as the summary arrives, including while evidence loads or fails. An open Flag page loads missing evidence when its required revision changes. A successful detail that advances beyond the overview remains usable without a redundant read. Reopening fetches current detail once. Disable Accept and Dismiss until current evidence loads. Show the summary while a reload is pending or fails. Keep the assessment rationale, likelihood, and evidence sections hidden until the selected detail is ready.
- A delayed Flag detail cannot restore a revision superseded while its request was pending, even after that Flag leaves the current page. Admit a reply matching the current revision, preserve unrelated reads and allow a fresh detail to advance beyond the overview. A direct Flag link starts its detail read after the startup overview succeeds or fails and captures the revision when the request starts. A refresh can supersede that pending request when it sees a different revision. Retry a selected detail read automatically if a concurrent refresh supersedes it.
- An uncertain Flag write retains its exact verdict and reviewed revision through refresh, feed restart and navigation away from and back to the Flag page. Disable both new verdicts and offer Check decision status, which replays only that intent. Clear it on a committed receipt, a durable terminal read or an explicit `writeOutcome: Rejected` server response. An explicit rejection cancels any in-flight read for that open Flag and starts a fresh read before enabling another verdict. Unclassified SDK and transport failures retain the intent.
- Flag IDs, titles and Details links open a dedicated, bookmarkable page from Flags or Archive. Load the retained record on direct navigation and offer a retry when the read fails. Previous and Next keep the filtered, grouped order of the Flags or Archive list that opened the detail. A verdict keeps the reviewed Flag in that order until the reviewer leaves Flag details. Use the retained PR branch for list location when present and include it in search. Show the reviewed source and raising date in the Flag record. Open a retained verified commit URL through the host using the full SHA as the control label. Keep the control at least 24 CSS pixels tall and wrap the SHA inside its field. If the host refuses the request, show the retained URL in a read-only field for copying. If the URL is absent, show the full SHA as plain text with the existing repository label. Display Unknown for a detached checkout without a known branch and Unrecorded for legacy Flags without provenance. The dark workspace canvas below the breadcrumbs uses a near-black background.
- Fit the controls and Include menu within desktop and mobile sheets in both themes. Keep Open finding and Close visible while scrolling.

| Verification | Coverage |
| --- | --- |
| [Comment unit tests](../finding-comment.test.ts) | Selected evidence, fallback text, line defaults, continuous placement and provider coordinates |
| [Gateway tests](../mcp-workspace-gateway.test.ts) and [payload tests](../gateway-payloads.test.ts) | Exact comment command, workspace scope, cancellation, nullable Flag commit URLs, and independent recovery from missing or unreadable publication histories |
| [Feed tests](../review-feed.test.ts) | Pending intent sharing, immutable receipts, paged Flag revision invalidation, same-revision verdicts from another session, response ordering, off-page refresh, direct-link startup ordering, failure and cancellation, fresh reads after a rejected decision, current evidence eligibility and preservation of unrelated reads and uncertain intent |
| [Flag refresh browser tests](../browser/flag-refresh.spec.ts) | Open Flag page reload, late replies, failed off-page refresh without stale evidence, delayed older overviews, one read for advancing detail, fresh detail across a 50-item page change and current decision revision |
| [Finding tests](../findings.test.ts) | Publication filtering independently of draft remarks |
| [Review projection tests](../review-projection.test.ts) | Retained hosted source in the Flag summary and off-page detail, and legacy PR branch search |
| [Flag detail browser tests](../browser/flag-detail.spec.ts) | List and archive links, filtered and grouped navigation through a verdict, direct reload, verified commit navigation and touch target sizing, copyable URL after host rejection, plain-text SHA with the existing repository label, summary on failure, exact decision replay and responsive theme surfaces |
| [Quickview browser tests](../browser/finding-quickview.spec.ts) | Both provider selections, edited text, general and inline posting, failure, same-key resend on a missing receipt and recovery after a refused resend, real controls, versions, missing evidence, navigation, icon, source fallback, loading, errors and responsive layout |

## Finding detail issue publication

- Open the issue form from full Finding detail after the selected revision loads. Keep issue publication callbacks scoped to Finding detail because Flag details have no issue action.
- Show the provider-confirmed owner, repository, visibility and audience. Internal repositories are visible to enterprise members.
- Suggest the Finding title, description and rationale. The author may edit the exact title and body. Require explicit public audience confirmation.
- When issue history is missing or unreadable, keep the Finding visible and check history before offering a new issue. Keep known linked issues available. The app derives availability from each history and ignores any availability marker supplied in the tool reply.
- Lock the command during dispatch. A lost response retains its key, revision, title, body and audience. Check the recorded attempt with a read.
- A definitive rejection reopens editing after refreshing the target. A successful issue links to GitHub. An uncertain claim blocks another write.
- Return focus to the opener after closing. Focus the title when editing starts and the result after publication.

| Verification | Coverage |
| --- | --- |
| [Draft](../finding-issue-draft.test.ts) and [text](../finding-issue.test.ts) | Confirmation, exact payload, ambiguity, refusal and suggested text |
| [Browser](../browser/finding-quickview-issue.spec.ts) | Detail entry, keyboard, focus, result and lost response |
| [Gateway](../mcp-workspace-gateway.test.ts) and [feed](../review-feed.test.ts) | Scoped reads, exact command and shared in-flight writes |

- A posted comment requires its provider reference. A success reply without that reference leaves the attempt unresolved. The provider owns current thread status. The inventory labels the last observed PR metadata with the observation time.

## Sources

- [Review gateway](../../src/lib/review-gateway.ts)
- [Review projection](../../src/lib/review-projection.ts)
- [Quickview comment](../../src/components/finding-quickview-comment.tsx)
- [Review state](../../src/lib/review-state.ts)
- [Review queries](../../src/lib/review-queries.ts)
- [Quickview detail lifecycle](../../src/hooks/use-quickview-detail.ts)
