# Connected Reviews decisions

16 December 2026

A reviewer should be able to answer three questions before sharing a finding. Which user rule was broken? What evidence rules out a legitimate exception? On which commit did the behavior change?

## Choices made for the pilot

| Decision | Why | Consequence |
| --- | --- | --- |
| Keep the review question, scope and selected Designer, Index and Backlog context immutable after queueing. | A changed requirement would make the comparison with the original defect ambiguous. | Edit a rerun to change intent. Each check of a fix retains the original rule. |
| Let two investigators work independently. Each can report its strongest claim. The owner chooses any flag for verification. | The order in which agents finish says little about user impact. | Two flags may become two findings. A completed scan can still contain unchecked claims. Only one check runs per scan at a time. |
| Give the verifier the same rule, committed files, location hint, two probe inputs and a sorted set of possible outcomes. Withhold the first agent's explanation and conversation. | Shared vocabulary lets the supervisor compare observations. A fresh execution reduces anchoring. | The check is partially blind. The location and cases can still bias the answer. A different model is optional. Independence means a fresh attributable execution. |
| Compare the trigger, control and actual outcomes. Keep the claim, falsifier and original proof immutable. | Agreement about a line can conceal disagreement about behavior. | A mismatched case, failed control, unknown outcome or conflicting measurement stays inconclusive. A counterexample at the original commit can refute the claim without creating a finding. |
| Keep a private local audit trail with a request per attempt and a separate proof for each completed check. | A cancellation, provider failure or dirty checkout is useful history but supplies no result. | Store actor, requested model, attempt time and outcome. Completed proofs add the invocation, model, timing, provider, policy, intent and file digests, branch, head, tree and both observed cases. The CLI supplies the requested model and thread ID. It cannot certify the resolved model version. |
| Distinguish **Corroborated** from **Reproduced**. | A second reading is weaker evidence than an independent result that also agrees with a deterministic probe. | Show the evidence level for each check. An executable result cannot be closed by a later static check alone. |
| Let the reviewer record work, propose a fix or dismiss with a private reason. | A proposal or dismissal does not prove that the defect disappeared. | Only an independent check can confirm the defect or verify a fix. Dismissal is terminal for this record. |
| Approve each public version explicitly. | Sharing a finding should not also share other flags, code excerpts or private decisions. | The enrolled owner signs a preview of the original finding and latest conclusive status. Another member can read the approved history. Retrying identical bytes yields the same receipt. A regression and a later work decision may be shared together. |
| Keep the existing Findings collection and add My findings and Workspace findings as separate views. | A manual or pull request record has different provenance from a verified scan. | The overview and detail use the Scan styling. Existing issue and pull request actions keep their behavior. The two entry points use the same shared history. |

## How to interpret a verified fix

- Approve the branch and full commit shown by the client. A different commit on the same linked repository can be on another branch. The client does not infer a merge or establish ancestry. A verified fix applies only to the recorded commit.
- Review the original trigger and permitted control against the new commit. Expected behavior and an intact control mark the finding **Resolved**. Observing the defect again marks it **Reopened**. An inconclusive check leaves the prior state unchanged. A conclusive commit cannot be reused for another check of that flag.
- A clean checkout is required. The supervisor reads committed Git blobs, checks Git before and after the call and rejects observed edits or watcher errors. File watching is best effort. A signature identifies an enrolled device and cannot establish the integrity of its operating system.
- The executable probe handles a single-line expression-bodied C# Boolean method with Boolean inputs, literals, negation, conjunction and disjunction. It evaluates a restricted expression in memory. It never runs project code, builds the repository or executes a suggested command. A probe proves the expression's behavior for the two inputs. It cannot prove the whole application uses that path.
- A moved line in the original file can be checked. A missing or renamed input file needs a fresh review with the correct scope. Keep original excerpts pinned to the original commit.
- Earlier single-proof records remain readable. They have no structured claim to replay. Rescan to establish one. SQLite refuses rollback when it would erase new audit entries.

## Decisions worth revisiting after the trial

- Sample both promoted and rejected claims. Track false positives, missed defects on known cases, inconclusive checks and time to decision separately by evidence level. Approval rate alone rewards selective promotion.
- Compare the current verifier with one given the rule and files alone. Measure dependence on location hints and shared outcome labels before introducing a setting.
- Collect examples where multiple low-severity claims violate one Designer scenario. Use them to evaluate grouping by rule and decision owner before adding automatic clustering.
- Evaluate broader executable checks against repeatable repository fixtures. Define isolation, permissions and resource limits before allowing builds or tests against a user's repository.
- Keep publication with the initiating owner until co-authors have an explicit agreement on ownership, conflicts and who can share a change.

## Sources

- [Operating the pilot](connected-live-review.md)
- [Claim and lifecycle rules](../src/Epic.Reviews/Live/FlagReview.cs)
- [Verification worker](../src/Epic.Modules.Reviews/Live/VerificationWorker.cs)
- [Boolean probe](../src/Epic.Modules.Reviews/Live/PredicateCheck.cs)
- [SQLite journal](../src/Epic.Reviews.Data.Sql/Live/ScanJournal.cs)
- [Git and database verification tests](../tests/Epic.ContractTests/LiveReviewTests.cs)
- [Browser scenarios](../src/web-app/tests/browser/live-review.spec.ts)
