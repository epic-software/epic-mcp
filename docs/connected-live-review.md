# Live review in connected Epic

Use a review to challenge a rule that matters to users. For example, can any entry point cancel a dispatched order? Give one investigator the normal command and a second one the batch path. Include a legitimate exception so the verifier can distinguish an error from allowed behavior.

## Run the pilot

- Use the Windows MCP host and the matching platform release with Reviews API v1. The platform operator applies its SQL migration before deployment.
- Prepare the local database with the matching migration program. Back up the database before upgrading. The Reviews module now requires the `ConnectedReviewScans` migration, including when opening an existing installation. Existing manual Flags and Findings keep their old meaning.
- Keep the existing connected settings `EPIC_HOSTED_URL` and `EPIC_HOSTED_CLIENT_ID`. Sign in with the normal Epic command. Enable `workspace,workspace-catalog,reviews,designer,index,backlog` in `MCP_MODULES` to use all three pickers. A connected module cannot start when `MCP_ALLOWED_WORKSPACES` is set. Use an MCP client with app tools enabled.
- Set `EPIC_REVIEW_MODEL` to an accessible model. To use the signed-in Codex CLI, set `EPIC_REVIEW_CODEX` to its absolute executable path and verify `codex login status` under the same Windows account. Each check starts a separate ephemeral read-only turn with user configuration, shell tools, apps, hooks and web search disabled. Source travels over standard input. A CLI failure stops the check without retrying through an API key.
- The CLI reports a thread ID. Epic records it with the requested model because the CLI stream does not certify the resolved model version. For direct Responses API use, leave `EPIC_REVIEW_CODEX` unset and supply `OPENAI_API_KEY` to the process. That route records the returned model and response ID. The default request is `gpt-4.1`.
- The [browser launcher](../scripts/browser/start-mcp-app.mts) forwards only the chosen access setting and requested model to a connected Reviews process. Its [environment tests](../src/web-app/tests/browser-launcher.test.ts) cover both routes. There is no model key on the platform.
- Map a clean local branch with an HTTPS or SSH origin to a repository in the selected workspace. Open **Scan** in Workspace. Choose **New scan** and enter a question, up to 12 relative tracked paths and one or two distinct checks.
- Select optional Designer scenarios, connected Index pages and Backlog obligations. Read the resulting text under **Preview intent**. A stale selection needs to be selected again. Review the connected destination and the selected files before sharing any code with the provider.
- Expand **Device and repository enrollment**. Ask the platform operator to confirm and allow the displayed account, device and repository pairing for the configured workspace. Copy the entire displayed setting. The short label identifies the configuration entry. Its value must retain all three complete identifiers. Keep the private signing key in the Windows account that runs Epic. Replacing the key requires new enrollment.
- Choose **Queue scan**. The first accepted manifest locks the brief. **Stop** cancels remaining work and cannot undo a request already sent. **Re-run** copies the question and references into an editable child. **Frozen intent** shows the original input even after a source changes.
- Inspect a confirmed Finding under **Preview promotion**. Check **All fields sent to Epic**, including the destination and provenance, and approve only material safe for all admitted users. **Keep private** makes no publication request. A second signed-in person reads approved results under **Workspace findings** without needing the original checkout.

## Data boundaries

| Destination | Data | Why |
| --- | --- | --- |
| Local SQLite database | Frozen brief, source versions, scan and assignment history, actual model and response IDs, observations, verification evidence and Finding | A reviewer can reconstruct a decision and compare reruns. Only the authenticated owner's partition of a local workspace is selected. |
| Model provider | Question, one check, approved context text and selected Git blobs. The verifier also receives the disputed file and line. | A fresh tool-free request has no access to the prior conversation or a working tree. Each scan costs up to three requests. The client requests `store=false`. |
| Connected queue | Owner, repository and input fingerprints, branch, head, requested model, device public key, timestamps, progress and optional projection hash | The host can freeze a scan and reject conflicting retries without receiving the private brief or Flags. |
| Connected workspace | One approved projection per scan, with owner, location, impact, target, resolved model identities, proof digest and timestamps | Other reviewers can act on the decision. Private traces and unselected observations stay on the PC. |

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
- Preview promotion shows the exact shared fields. Keep private dismisses it. Scan and Findings open the same Workspace findings list. Local flags and pull request findings stay separate. The receipt uses You or Workspace member because the shared record stores the initiator ID without a display name.
- Where a mapped repository matches the approved repository fingerprint, the MCP reads up to five lines from the recorded Git commit on this PC. An unavailable file leaves the location visible. The excerpt is never added to the shared record.
- The pilot uses recorded agent models, checks and selected files in place of the prototype's example agent names, policy and scope. The audit record and enrollment details remain available in the private views.

## Acceptance and limits

- **connected-review-execution** requires an app-only tool surface, an authenticated queue receipt, one frozen target and at most two concurrent assignments. Only a fresh independent response for the same location with evidence and a control can confirm the first Flag in assignment order. A dirty or changed checkout creates no verification row. Each promotion must match the exact preview. See [client contract tests](../tests/Epic.ContractTests/LiveReviewTests.cs) and [published host checks](../tests/Epic.Process.Tests/CompositionTests.cs).
- **connected-live-review** covers the [browser workflow](../tests/Epic.ContractTests/Requirements/epic-shell-browser-acceptance.json). Desktop and narrow layouts use the same commands.
- The [Designer tests](../tests/Epic.ContractTests/DesignerTests.cs) pin a scenario without a flow. The [connected Index tests](../tests/Epic.ContractTests/ConnectedMode/ConnectedDossierToolTests.cs) resolve a selected subpage. Backlog choices, empty scans, rejected claims, inconclusive checks and a reused response ID are covered by the client contract tests.
- The verifier reviews code statically against the frozen intent. It receives committed UTF-8 blobs, up to 96 KB total. It cannot run the repository's tests. The supervisor reads status, branch, HEAD and tree before and after the call. Only the immutable commit supplies input. There is no continuous filesystem monitor.
- The host trusts the enrolled supervisor. A signature binds the approved bytes to a device. It cannot establish that the PC or its operator is trustworthy.
- The latest 20 private scans and 100 shared results are listed. Scans live in a separate set of relational tables to isolate the older manual acceptance and direct registration paths. They cannot confer connected verification status.
- The process owns the running tasks. Closing the page preserves progress while the process runs. A terminated process does not automatically retry paid work. Reopen, inspect progress and stop an interrupted scan before a fresh run. During an outage, the host may lack the final checkpoint.
- Co-authoring, hosted workers, repository-wide discovery, automatic issue creation and global context search are outside this pilot.

## Sources

- [Connected setup](security-configuration.md#connected-mode)
- [Live commands](../src/Epic.Modules.Reviews/Live/LiveReviewTools.cs)
- [Execution and verification](../src/Epic.Modules.Reviews/Live/LiveReviews.cs)
- [Local storage](../src/Epic.Reviews.Data.Sql/Live/ScanJournal.cs)
- [Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create)
- [Structured outputs](https://developers.openai.com/api/docs/guides/structured-outputs)
