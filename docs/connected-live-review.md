# Live review in connected Epic

Use a review to challenge a rule that matters to users. For example, can any entry point cancel a dispatched order? Give one investigator the normal command and a second one the batch path. Include a legitimate exception so the verifier can distinguish an error from allowed behavior.

## Run the pilot

- Use the Windows MCP host and the matching platform release with Reviews API v1 and its signed updates endpoint. The original host cannot accept per-flag publications. The platform reuses its existing review ledger.
- Back up SQLite and apply the matching migration program through `FlagVerificationHistory`. It preserves the previous proof and finding links. Old reports lack the structured claim required for rechecking. Start a new scan to verify a fix for one of those reports. Manual Flags and Findings keep their existing meaning.
- Keep the existing connected settings `EPIC_HOSTED_URL` and `EPIC_HOSTED_CLIENT_ID`. Sign in with the normal Epic command. Enable `workspace,workspace-catalog,reviews,designer,index,backlog` in `MCP_MODULES` to use all three pickers. A connected module cannot start when `MCP_ALLOWED_WORKSPACES` is set. Use an MCP client with app tools enabled.
- Set `EPIC_REVIEW_MODEL` to an accessible model. To use the signed-in Codex CLI, set `EPIC_REVIEW_CODEX` to its absolute executable path and verify `codex login status` under the same Windows account. Each check starts a separate ephemeral read-only turn with user configuration, shell tools, apps, hooks and web search disabled. Source travels over standard input. A CLI failure stops the check without retrying through an API key.
- The CLI reports a thread ID. Epic records it with the requested model because the CLI stream does not certify the resolved model version. For direct Responses API use, leave `EPIC_REVIEW_CODEX` unset and supply `OPENAI_API_KEY` to the process. That route records the returned model and response ID. The default request is `gpt-4.1`.
- The [browser launcher](../scripts/browser/start-mcp-app.mts) forwards only the chosen access setting and requested model to a connected Reviews process. Its [environment tests](../src/web-app/tests/browser-launcher.test.ts) cover both routes. There is no model key on the platform.
- Map a clean local branch with an HTTPS or SSH origin to a repository in the selected workspace. Open **Scan** in Workspace. Choose **New scan** and enter a question, up to 12 relative tracked paths and one or two distinct checks.
- Select optional Designer scenarios, connected Index pages and Backlog obligations. Read the resulting text under **Preview intent**. A stale selection needs to be selected again. Review the connected destination and the selected files before sharing any code with the provider.
- Expand **Device and repository enrollment**. Ask the platform operator to confirm and allow the displayed account, device and repository pairing for the configured workspace. Copy the entire displayed setting. The short label identifies the configuration entry. Its value must retain all three complete identifiers. Keep the private signing key in the Windows account that runs Epic. Replacing the key requires new enrollment.
- Choose **Queue scan**. The first accepted manifest locks the brief. **Stop** cancels remaining work and cannot undo a request already sent. **Re-run** copies the question and references into an editable child. **Frozen intent** shows the original input even after a source changes.
- Select a flag in the live queue or under **Findings** and **My findings**. Read its claim, expected result and allowed control. Choose **Verify flag** and confirm the independent check. An investigation can finish while its flags still await verification.
- Inspect the confirmed finding under **Preview promotion**. Review the destination, exact fields and proof identity before approval. **Keep private** makes no publication request. A second admitted person reads approved results under **Workspace findings** without needing the original checkout.
- Use **Start work** or **Propose fix** to record progress. Dismissal requires a private reason. To verify a fix, check out a clean new commit on the same mapped repository. Choose **Verify resolution**, review the branch and commit and confirm. For a resolved finding choose **Check for regression** on a later commit. Each new public version requires its own preview and approval.

## Data boundaries

| Destination | Data | Why |
| --- | --- | --- |
| Local SQLite database | Frozen brief, source versions, scan and assignment history, model attribution, execution IDs, checks, controls and decisions | A reviewer can reconstruct a decision and compare reruns. Only the authenticated owner’s partition of a local workspace is selected. |
| Model provider | Question, one check, approved context text and selected Git blobs. A verifier also sees the location hint, two probe inputs and possible outcome labels. | An isolated request can evaluate the same behavior without the prior diagnosis or conversation. Budget one call per assignment plus one for each requested verification that passes preflight. |
| Connected queue | Owner, repository and input fingerprints, branch, head, requested model, device public key, timestamps, progress and optional projection hash | The host can freeze a scan and reject conflicting retries without receiving the private brief or Flags. |
| Connected workspace | Signed versions per approved finding with original owner, location, impact, target, model attribution, proof digests, status, checked target, evidence level and times. Beside each version the place of the finding: commit, path, line and the SHA-256 of the committed file | Other reviewers can act on the decision, and a program that holds the same file finds the code without a clone. Private traces, dismissal reasons, unselected observations and source stay on the PC. |

## The place of a finding

The location of a finding is text for a reader. The place says the same for a program. Epic reads it from the checked commit when an independent check completes, so a later version of a finding has the place at its own commit.

| Member | Value |
| --- | --- |
| `commit` | The full ID of the checked commit, which is the `head` of the update |
| `path` | The file relative to the root of the Git repository, as Git spells it, in a worktree too |
| `firstLine`, `lastLine` | The reported line, counted from 1. Epic reports one line, so both are the same |
| `fileHash` | SHA-256 of the bytes that the commit holds for the file, in lowercase hexadecimal digits. No line ending is converted and no filter runs, so it can differ from the hash of the working file |
| `artifact` | The declaration at the place, as a code catalogue names it. Nothing supplies one to Epic yet, so it is `null` |

- Epic leaves the place out when the commit does not hold the reported line of a regular file, or when no checkout on this PC holds the commit. The check and the publication go on without it. Checks that were stored before this version have no place.
- The place is in the preview under **All fields sent to Epic** and the approval covers it.
- A request to `updates` carries it as `place`, beside `update` and `signature`. The signed text of Reviews API v1 does not change. A host that does not know `place` ignores it and accepts the update. `placeSignature` covers the web JSON of the update with `place` as its last member, so a host can tell that the enrolled device approved this place for this version. Both members are absent when the place is not known.
- The [fixture of a placed update](../tests/Contracts/reviews-api/placed-update.json) holds the exact texts and both signatures. The [place tests](../tests/Epic.ContractTests/ConnectedMode/FindingPlaceTests.cs) cover line endings, worktrees and locations without a place. The [wire tests](../tests/Epic.ContractTests/ConnectedMode/ReviewWireFixtureTests.cs) cover an earlier host and an earlier stored check.

## Reading the monitor

- The visible Scan page checks for new scans on this PC every 12 seconds. While any scan is active it checks every 1.5 seconds. Moving back to the page refreshes it. Pause following freezes the display without stopping the worker.
- Each line tracks one assignment. The steps count the start, the agent report and, when selected, the independent result. The horizontal axis shows elapsed time. The feed uses UTC. Earlier scans use their recorded provider times when server phase timestamps are absent.
- Checked counts agent reports. Open flags exclude confirmed or refuted observations. An inconclusive result stays open. The [timeline tests](../src/web-app/tests/live-timeline.test.ts) cover both outcomes, parallel checks and a stopped worker. Selecting a feed entry or queue row opens its evidence.
- Replay updates and the arrow keys on the chart move through recorded checkpoints. They never queue a scan. The review queue keeps its current state. Re-run opens a new brief.

## Inspecting a review

- Run details shows a UTC timeline with icons for each event. Completed and Failed have distinct icons in both the sheet and the live feed. The sheet keeps the original branch name and full, selectable commit SHA visible at narrow widths. Inspect immutable intent shows the question, checks, files, commit and frozen source revisions. Prepare a rerun copies them into an editable draft.
- The sheet follows the selected scan even when a different scan starts. Escape closes it. Stop needs a separate confirmation so a misclick cannot cancel a worker.
- The queue shows the requested model while a check is pending. A flag shows the model from the agent report. Run details retains assignments that raised no flag.
- Review evidence quotes the frozen question. Expand Investigator evidence or Verification record for the reports, control and checkout facts. Verified means an independent check confirmed the flag. Promoted means the workspace accepted the approved record.
- Scan and Findings open the same Workspace findings list. My findings groups private scan records. The existing list retains manual and pull request records. Approved history uses the name supplied by the platform or a membership label. Local detail retains the revision location when the full evidence provides no excerpt.
- Where a mapped repository matches the approved repository fingerprint, the MCP reads up to five lines from the recorded Git commit on this PC. An unavailable file leaves the location visible. The excerpt is never added to the shared record.
- The pilot uses recorded agent models, checks and selected files in place of the prototype's example agent names, policy and scope. The audit record and enrollment details remain available in the private views.

## Acceptance and limits

- **connected-review-execution** requires an app-only tool surface, an authenticated queue receipt, one frozen target and at most two concurrent assignments. The owner selects which flag to verify. One independent verification can run per scan at a time. Dirty or changed checkouts create no proof. See [client contract tests](../tests/Epic.ContractTests/LiveReviewTests.cs) and [published host checks](../tests/Epic.Process.Tests/CompositionTests.cs).
- **connected-live-review** covers the [browser workflow](../tests/Epic.ContractTests/Requirements/epic-shell-browser-acceptance.json). Desktop and narrow layouts use the same commands.
- The [Designer tests](../tests/Epic.ContractTests/DesignerTests.cs) pin a scenario without a flow. The [connected Index tests](../tests/Epic.ContractTests/ConnectedMode/ConnectedDossierToolTests.cs) resolve a selected subpage. Backlog choices, empty scans, rejected claims, inconclusive checks and a reused response ID are covered by the client contract tests.
- The verifier reads committed UTF-8 blobs, up to 96 KB total. The supervisor checks status, branch, HEAD and tree before and after the call. A filesystem watcher also rejects observed changes during execution. Only committed blobs supply input. See the [verification decisions](review-decisions.md) for proof levels, refusal and regression rules.
- The host trusts the enrolled supervisor. A signature binds the approved bytes to a device. It cannot establish that the PC or its operator is trustworthy.
- Show the latest 20 private scans. Workspace findings use the paged host contract. Upgrade the host and PC together because a legacy array response cannot supply continuation cursors.
- The `shared` read returns at most 25 summaries and an optional `next` cursor. Load more with `cursor`. Opening a row sends `detail` with its scan and finding IDs. Fetch older audit entries with the returned `before` version. The original projection appears once per detail page.
- Exact publication retries keep the signed timestamp offset. A removed pairing requires re-enrollment. A stale version requires a refresh.
- Scans live in a separate set of relational tables to isolate the older manual acceptance and direct registration paths. They cannot confer connected verification status.
- The process owns the running tasks. Closing the page preserves progress while the process runs. A terminated process does not automatically retry paid work. Reopen, inspect progress and stop an interrupted scan before a fresh run. During an outage, the host may lack the final checkpoint.
- Co-authoring, hosted workers, repository-wide discovery, automatic issue creation and global context search are outside this pilot.

## Sources

- [Connected setup](security-configuration.md#connected-mode)
- [Live commands](../src/Epic.Modules.Reviews/Live/LiveReviewTools.cs)
- [Execution and verification](../src/Epic.Modules.Reviews/Live/LiveReviews.cs)
- [Flag history](../src/Epic.Reviews/Live/FlagReview.cs)
- [Place of a finding](../src/Epic.Reviews/Live/FindingPlace.cs)
- [Independent checks](../src/Epic.Modules.Reviews/Live/VerificationWorker.cs)
- [Local storage](../src/Epic.Reviews.Data.Sql/Live/ScanJournal.cs)
- [Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create)
- [Structured outputs](https://developers.openai.com/api/docs/guides/structured-outputs)
