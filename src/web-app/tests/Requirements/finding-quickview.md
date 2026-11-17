# Finding quickview

- Use one Finding sidebar from the list and Finding detail. The list quickview has Overview, PR comment and Issue tabs and starts on Overview; its Comment action starts on PR comment. Finding detail shows only PR comment and Issue because the page already supplies the overview. Keep the comment composer, versions, Advanced details, source links and publication controls in PR comment.
- Keep the comment controls beside the captured code so reviewers can assess placement and text together. Pin the comment action row while scrolling so expanding evidence cannot move its open Include menu outside the sidebar.
- Offer Open finding, supplied initial and current versions, Advanced details, Lines, Include and Post to PR. Omit Side and Reviewed revision.
- Name versions Initial version and Current version because the read contract supplies two snapshots without a complete revision sequence. Disable unavailable version directions.
- Default to the suggested remark, then the selected revision's rationale or description. Include related code by default. Reproduction steps and documentation references are optional. Disable evidence options when their source is absent.
- Validate one captured line or one continuous range. Blank Lines selects a general PR comment. Reject unknown commits, disjoint ranges and coordinates outside the captured excerpt. Reset local comment choices and placement when the reviewer changes findings or versions so drafts cannot cross those boundaries.
- Render Markdown safely. Show retained evidence in Advanced details without adding it to the comment unless selected.
- Pin provider source links to the captured commit when supplied. Fall back to the owner's commit or branch. Use the host link operation and retain a copyable URL when blocked.
- Keep Post to PR green with a paper-plane icon. Allow editing the main comment and publish the exact preview, including selected evidence, to the retained Azure DevOps or GitHub PR. Disable missing PRs, invalid text or placement and pending requests. Show provider rejections and success separately.
- Use a stable operation key for each submitted draft. Lock changes while publication is unconfirmed. A lost browser response may check the saved receipt using the exact same operation. A retained backend `Uncertain` receipt cannot be resolved automatically: disable redispatch, explain that limitation and offer the retained PR through the host with a copyable fallback. Retain posted status across refreshes, late reads and app restarts. The [publication requirement](../../../../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json) owns provider dispatch, durability and scope rules.
- Flag decisions send the identity of the loaded evidence revision. A stale revision must reload evidence before another decision is offered.
- An uncertain Flag write retains its exact verdict and reviewed revision through refresh, feed restart and quickview navigation. Disable both new verdicts and offer Check decision status, which replays only that intent. Clear it on a committed receipt, a durable terminal read or an explicit `writeOutcome: Rejected` server response. Unclassified SDK and transport failures retain the intent.
- Fit the controls and Include menu within desktop and mobile sheets in both themes. Keep Open finding and Close visible while scrolling. Preserve Flag decision controls, evidence loading and read errors.

## Open issue

- Offer Open issue in the Finding detail header and the quickview Overview. Open the shared sidebar directly on Issue and read its target on the first visit. Retain both issue and comment drafts across tab changes; reset them for a different Finding or revision. Cancel returns the issue composer to its closed entry point. Close dismisses the sidebar from a result, unavailable target or failed target read.
- A Finding with an opened issue shows its issue and no form, without reading the target again. Show an issue mark beside comment publication status in the list, and View issue in the detail header. Receipts stay visible when moving between list and detail.
- Read the repository before the form appears: name, visibility and whether it takes issues. Keep a loading skeleton in the editor space. Allow cancellation while reading, and ignore the cancelled response. Show target read failures and unsupported providers as alerts with an explicit retry. A repository that takes no issues ends without a form.
- Show repository visibility as text above the editor and in the action footer. Private repositories show who has access without confirmation; internal repositories name the organization audience.
- Suggest the title and the text from the selected revision: description, rationale, severity and related code. Quoted code sits in fenced blocks so a mention or an issue number in source text links nothing. Reproduction steps and documentation references are optional.
- Label the title and description, connect their character counters and errors with aria-describedby, and disable submit when the draft reports invalid or oversized text. Render the exact body with the shared Markdown component in Preview.
- Evidence switches rewrite the suggested body until it is edited manually. Explain that custom text is retained, and offer Reset to the suggested text. Disable evidence options without retained sources.
- Send the exact title and text with the visibility that was shown. A public repository needs an explicit confirmation that everyone can read the issue, including any code and evidence. Clearing the confirmation disables submission.
- Keep the publish footer and sidebar close control visible while the issue content scrolls. Fit the editor, evidence controls, preview and confirmation without horizontal scroll at desktop, 390px and 320px widths in both themes.
- During opening, lock the editor, evidence, confirmation, preview controls and links, cancellation, tabs, Finding navigation and sidebar dismissal. Duplicate clicks dispatch one command. Restore title focus when drafting starts and focus the result after success. Support entry, editing, confirmation, submission, link navigation and focus restoration using only the keyboard.
- Keep one operation key for a refused attempt with unchanged content. Changed content is a new operation.
- After a refusal, read the repository again. Keep a changed-visibility form locked until Continue reloads its target, retain its text and require a fresh public confirmation. An unchanged refusal keeps the form editable.
- An uncertain outcome offers the repository to check and no way to send again, including after switching tabs. Show any earlier-attempt warning in every phase where the draft supplies it, including loading, drafting, opening, rejection and closed.
- Open issue, repository and Markdown links through the host. A blocked link retains a copyable provider URL and does not navigate the application.
- The view holds no publication rules. `createFindingIssueDraft` decides what can be edited and when the issue may be sent; `FindingQuickviewIssue` renders its state and enables submit exactly when canSubmit is true. `FindingQuickview` shares the existing hook between list and detail.

| Verification | Coverage |
| --- | --- |
| [Issue text tests](../finding-issue.test.ts) | Suggested title and text, fences around quoted code, optional sections and limits |
| [Issue draft tests](../finding-issue-draft.test.ts) | Every phase of the draft: target read, confirmation, sending, refusal and retry, changed visibility, uncertainty and an existing issue |
| [Gateway tests](../mcp-workspace-gateway.test.ts) | Target read and exact issue command, workspace scope and cancellation |
| [Feed tests](../review-feed.test.ts) | Pending intent sharing, immutable receipts and the opened state after stale reads |
| [Issue browser tests](../browser/finding-quickview-issue.spec.ts) | All eleven phases and result dismissal, detail entry with only publication tabs and retained draft, exact edited Markdown, private and internal audiences, public confirmation, cancelled reads, failed and unsupported targets, locked publication, refusal replay, stale visibility, uncertainty, retained warnings, existing and newly shared receipts, unavailable issues, host and Markdown link fallbacks, evidence reset, validation and limits, tab retention, Finding reset, keyboard focus and responsive themes |

## Comment verification

| Verification | Coverage |
| --- | --- |
| [Comment unit tests](../finding-comment.test.ts) | Selected evidence, fallback text, line defaults, continuous placement and provider coordinates |
| [Gateway tests](../mcp-workspace-gateway.test.ts) | Exact comment command, workspace scope and cancellation |
| [Feed tests](../review-feed.test.ts) | Pending intent sharing, immutable receipts and status after stale reads |
| [Finding tests](../findings.test.ts) | Publication filtering independently of draft remarks |
| [Quickview browser tests](../browser/finding-quickview.spec.ts) | Overview retained in list quickview with its issue entry point, PR comment tab entry from Quickview, both provider selections, edited text, general and inline posting, failure and retry, real controls, versions, missing evidence, navigation, icon, source and citation fallbacks, loading, errors, Flags and responsive layout |

## Sources

- [Review gateway](../../src/lib/review-gateway.ts)
- [Review projection](../../src/lib/review-projection.ts)
- [Quickview comment](../../src/components/finding-quickview-comment.tsx)
- [Issue draft](../../src/lib/finding-issue-draft.ts)
- [Issue text](../../src/lib/finding-issue.ts)
- [Quickview issue](../../src/components/finding-quickview-issue.tsx)
- [Shared Finding quickview](../../src/components/finding-quickview.tsx)
- [Finding detail](../../src/components/finding-detail-page.tsx)
