# Reviews deletion design

Reviews owns local review data through the repository's durable workspace and organization owner. Assignment controls eligibility for normal work. Retained repository identities let the purge find released history. [Shared design](README.md)

## Data and writes

- Add missing deployment foreign keys for repository-scoped roots and preserve complete repository and child keys. Resolve the actual owner and current eligibility in the write transaction. Flags and comments follow the configured assignment reader within the host's workspace scope. Issue dispatch requires the selected workspace's durable checkout assignment.
- For hosted Flag or Finding verification, revalidate the repository, expected evidence revision, and intended target before saving. Keep provider reads outside SQLite. The database fence rejects local changes during deletion, and ownership constraints prevent writes against a removed root.
- Delete publication and registration receipts, notes and display numbers before their parents. Delete decisions before Flags, review rows before PRs, and revision dependents before content revisions. Resolve descendants through retained repository IDs and use the coordinator's transaction. Provider issues, comments, and shared connections follow provider ownership.

## Provider dispatch

- Reuse the existing issue and comment claim and completion receipts. Acquire the durable owner's shared activity scope just before the claim and hold it through dispatch and local settlement. Resolve owner, eligibility, and pinned provider target before granting the claim. A matching retry reads the same receipt and does not dispatch again.
- A live dispatcher holds the shared scope and confirmation returns busy. If a durable claim remains uncertain after its holder has gone, show it in the preview and allow confirmation of local receipt removal once exclusive scope is acquired. The provider may still settle a request already sent. Preserve existing replay and uncertainty outcomes and never resend to settle deletion.

## Acceptance

- Exercise a custom assignment naming a repository from a different owner. Confirm permitted Flag and comment writes, verify the comment lease covers the durable owner, and reject issue dispatch without the durable checkout assignment.
- Pause hosted verification, delete the workspace, and resume the result. Verify no Flag, Finding, or revision is recreated. After verified restore, verify that a late write still proves its current target and evidence revision.
- Race provider claim and confirmation across processes. Test a live dispatcher, a crashed dispatcher with an uncertain receipt, and an exact replay. Verify no purge invokes a provider and released history is removed.

## Sources

- [Reviews SQL model](../../src/Epic.Reviews.Data.Sql/ReviewsDataModel.cs) and [assignment composition](../../src/Epic.Reviews.Data.Sql/ReviewsPersistence.cs)
- [Flag registration](../../src/Epic.Reviews/FlagRegistrationService.cs) and [Flag storage](../../src/Epic.Reviews.Data.Sql/SqliteFlagStorageService.cs)
- [Issue dispatch](../../src/Epic.Reviews/FindingIssueService.cs) and [comment dispatch](../../src/Epic.Reviews/FindingCommentService.cs)
