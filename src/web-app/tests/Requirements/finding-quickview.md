# Finding quickview

- Keep the comment controls beside the captured code so reviewers can assess placement and text together.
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

- Offer Open issue for a Finding without an opened issue. A Finding with one shows that issue and no form.
- Read the repository before the form appears: name, visibility and whether it takes issues. Show the visibility as text. A repository that takes no issues ends without a form.
- Suggest the title and the text from the selected revision: description, rationale, severity and related code. Quoted code sits in fenced blocks so a mention or an issue number in source text links nothing. Reproduction steps and documentation references are optional.
- Send the exact title and text with the visibility that was shown. A public repository needs an explicit confirmation that everyone can read the issue.
- Keep one operation key for a refused attempt with unchanged content. Changed content is a new operation.
- After a refusal, read the repository again. A changed visibility asks for a new look and a new confirmation.
- An uncertain outcome offers the repository to check and no way to send again. It stays visible as a warning on later attempts.
- The view holds no rules. `createFindingIssueDraft` decides what can be edited and when the issue may be sent; `FindingQuickviewIssue` renders its state. The current markup is a placeholder for the layout.

| Verification | Coverage |
| --- | --- |
| [Issue text tests](../finding-issue.test.ts) | Suggested title and text, fences around quoted code, optional sections and limits |
| [Issue draft tests](../finding-issue-draft.test.ts) | Every phase of the draft: target read, confirmation, sending, refusal and retry, changed visibility, uncertainty and an existing issue |
| [Gateway tests](../mcp-workspace-gateway.test.ts) | Target read and exact issue command, workspace scope and cancellation |
| [Feed tests](../review-feed.test.ts) | Pending intent sharing, immutable receipts and the opened state after stale reads |
| [Issue browser tests](../browser/finding-quickview-issue.spec.ts) | Opening with edited title, public confirmation, refusal and retry, uncertainty, an existing issue and a repository without issues |

## Comment verification

| Verification | Coverage |
| --- | --- |
| [Comment unit tests](../finding-comment.test.ts) | Selected evidence, fallback text, line defaults, continuous placement and provider coordinates |
| [Gateway tests](../mcp-workspace-gateway.test.ts) | Exact comment command, workspace scope and cancellation |
| [Feed tests](../review-feed.test.ts) | Pending intent sharing, immutable receipts and status after stale reads |
| [Finding tests](../findings.test.ts) | Publication filtering independently of draft remarks |
| [Quickview browser tests](../browser/finding-quickview.spec.ts) | Both provider selections, edited text, general and inline posting, failure and retry, real controls, versions, missing evidence, navigation, icon, source fallback, loading, errors, Flags and responsive layout |

## Sources

- [Review gateway](../../src/lib/review-gateway.ts)
- [Review projection](../../src/lib/review-projection.ts)
- [Quickview comment](../../src/components/finding-quickview-comment.tsx)
- [Issue draft](../../src/lib/finding-issue-draft.ts)
- [Issue text](../../src/lib/finding-issue.ts)
- [Quickview issue](../../src/components/finding-quickview-issue.tsx)
