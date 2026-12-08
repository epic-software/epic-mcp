using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Executes the two pinned Epic Index scenarios through real application ports and owner persistence.
/// </summary>
public sealed class FlagRevisionAcceptanceTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

    /// <summary>
    /// A decision cannot silently apply to evidence changed after the reviewer opened the Flag.
    /// </summary>
    [Test]
    [Arguments(FlagVerdict.Accepted)]
    [Arguments(FlagVerdict.Dismissed)]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_EvidenceChangesAfterReview_RejectsStaleRevisionWithoutWrites(FlagVerdict verdict)
    {
        // Arrange
        var probe = new DecisionProbe();
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await RetryEvidence.RaiseAsync(scenario);

        // Act
        FlagDetail? actual = await scenario.FlagAsync(RetryEvidence.FlagId);

        // Assert
        FlagDetail reviewed = (await Assert.That(actual).IsTypeOf<FlagDetail>())!;
        probe.BeforeCommit = async _ =>
        {
            probe.BeforeCommit = null;
            await RetryEvidence.ReviseAsync(scenario);
        };

        ReviewConflictException error = (await Assert.That(() =>
            scenario.DecideAsync(RetryEvidence.FlagId, verdict, expectedRevisionId: reviewed.Revision.Id)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("evidence changed", StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        await Assert.That((await scenario.SnapshotAsync()).Findings.Items).IsEmpty();
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FlagDecisions").SingleAsync(scenario.Token)).IsEqualTo(0);
        }

        FlagDetail refreshed = (await Assert.That(await scenario.FlagAsync(RetryEvidence.FlagId)).IsTypeOf<FlagDetail>())!;
        FlagDecisionReceipt receipt = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: refreshed.Revision.Id);
        await Assert.That(receipt.Verdict).IsEqualTo(verdict);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// Matching a terminal verdict cannot turn an unreviewed revision into a successful replay.
    /// </summary>
    [Test]
    [Arguments(FlagVerdict.Accepted)]
    [Arguments(FlagVerdict.Dismissed)]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_TerminalVerdictWithAnotherReviewedRevision_RejectsReplay(FlagVerdict verdict)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.ArrangeRevisedAsync(scenario);
        FlagDecisionReceipt retained = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionB);

        // Act
        Func<Task> act = () => scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionA);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();

        FlagDecisionReceipt replay = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionB);
        await Assert.That(replay).IsEqualTo(retained);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// A caller must identify reviewed evidence before storage can admit a decision.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_MissingReviewedRevision_RejectsCommand(string? expectedRevisionId)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);

        // Act
        Func<Task> act = () =>
            scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, token) =>
                service.DecideAsync(new(ReviewsScenario.Workspace, RetryEvidence.FlagId, expectedRevisionId!,
                    FlagVerdict.Accepted, "Reviewer"), token));

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();

        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
    }

    /// <summary>
    /// Accepting an edited Flag must pin revision B in the decision and both Finding pointers while retaining A unchanged.
    /// </summary>
    /// <remarks>
    /// <para>Given a persisted Raised Flag with revision A replaced by B, acceptance by <c>Reviewer U</c> uses the
    /// fixed decision clock. Independent reads must agree on the returned Finding identity, accepted B revision,
    /// owner and source Flag.</para>
    /// <para>Both Finding pointers are checked through the complete B evidence projection.
    /// <see cref="RetryEvidence.AssertRetainedRevisionsAsync"/> checks that A and B remain separately retained with
    /// their supplied titles and report bytes. A successful return alone is not the persistence oracle.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_EvidenceRevisedFromAToB_PinsReviewedRevisionB()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        // Act
        FlagDecisionReceipt receipt = await scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB);

        // Assert
        await Assert.That(receipt.FlagId).IsEqualTo(RetryEvidence.FlagId);
        await Assert.That(receipt.Verdict).IsEqualTo(FlagVerdict.Accepted);
        await Assert.That(receipt.DecidedBy).IsEqualTo("Reviewer U");
        await Assert.That(receipt.DecidedAt).IsEqualTo(ReviewsScenario.DecidedAt);
        await Assert.That(receipt.FindingId).IsNotNull();
        await Assert.That(receipt.FindingId).IsNotEqualTo(RetryEvidence.FlagId);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, receipt, FlagStatus.Accepted, 1);
        FlagDetail flag = (await Assert.That(await scenario.FlagAsync(RetryEvidence.FlagId)).IsTypeOf<FlagDetail>())!;
        await Assert.That(flag.Revision.Id).IsEqualTo(RetryEvidence.RevisionB);
        Contracts.FindingDetail finding = (await Assert.That(await scenario.FindingAsync(receipt.FindingId)).IsTypeOf<Contracts.FindingDetail>())!;
        await Assert.That(finding.Summary.SourceFlagId).IsEqualTo(RetryEvidence.FlagId);
        await Assert.That(finding.InitialRevision.Id).IsEqualTo(RetryEvidence.RevisionB);
        await Assert.That(finding.CurrentRevision.Id).IsEqualTo(RetryEvidence.RevisionB);
        await RetryEvidence.AssertComplete(finding.InitialRevision.Evidence);
        await RetryEvidence.AssertComplete(finding.CurrentRevision.Evidence);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            Flag retained = await scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) => ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(RetryEvidence.FlagId), token));
            DomainFinding concern = (await scenario.ExecuteAsync<IFindingStorageService, RetainedFinding?>((storage, token) => storage.FindAsync(receipt.FindingId!, token)))!.Finding;
            await Assert.That(retained.Owner.Value).IsEqualTo(ReviewsScenario.Workspace.ToString("D"));
            await Assert.That(concern.Owner).IsEqualTo(retained.Owner);
            await Assert.That((await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse>(
                (service, token) => service.GetAsync(receipt.FindingId, token).AsTask())).Detail!.Origin).IsEqualTo("accepted_flag");
            await Assert.That(concern.Origin.FlagId!.Value).IsEqualTo(RetryEvidence.FlagId);
            await Assert.That(retained.Decision!.AcceptedContentRevisionId!.RevisionId.Value).IsEqualTo(RetryEvidence.RevisionB);
            await Assert.That(retained.Decision.FindingId!.Value).IsEqualTo(receipt.FindingId);
        }
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// Acceptance must await the transaction contract; a held commit cannot produce an early acknowledgement.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised B, <see cref="DecisionProbe.BeforeCommit"/> holds the save operation after
    /// acquisition and before its inner commit method starts. The acceptance task must remain pending,
    /// completed-commit count must remain zero, and another read must still observe Raised B.</para>
    /// <para>Releasing the gate must allow one committed decision before the returned receipt matches the
    /// terminal snapshot. This covers application awaiting and acknowledgement ordering; it does not pause SQLite
    /// inside its native COMMIT instruction.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_CommitPending_DelaysAcknowledgement()
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await release.Task.WaitAsync(token); } };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        // Act
        Task<FlagDecisionReceipt> operation = scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB);

        // Assert
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            await Assert.That(operation.IsCompleted).IsFalse();
            await Assert.That(probe.CompletedCommits).IsEqualTo(0);
            await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
            release.TrySetResult();
            FlagDecisionReceipt receipt = await operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            await Assert.That(probe.CompletedCommits).IsEqualTo(1);
            await Assert.That(receipt.DecidedBy).IsEqualTo("Reviewer U");
            await DecisionAssertions.TerminalAsync(scenario, receipt, FlagStatus.Accepted, 1);
        }
        finally
        {
            release.TrySetResult();
            await operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
        }
    }

    /// <summary>
    /// A forced deferred-constraint failure after writes begin must retain Raised B, no decision and no Finding.
    /// </summary>
    /// <remarks>
    /// <para>Given persisted A and current B, a deferred foreign-key trigger allows decision writes to begin but
    /// rejects commit. The command must throw <c>ReviewStorageException</c> with <c>OutcomeUnknown</c> and SQLite
    /// extended code <c>787</c>.</para>
    /// <para>Fresh reads must show Raised B, no decision, no Finding, and the retained A/B titles and reports. The
    /// injected constraint produces a rollback; the adapter's conservative uncertainty classification is checked
    /// separately from that observed durable state.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_RevisedEvidenceCommitFails_RetainsUnchangedAAndB()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.ArrangeRevisedAsync(scenario);
        await RecoveryAcceptanceTests.InstallCommitFailureAsync(scenario);

        // Act
        Func<Task> act = () =>
            scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<SqliteException>())!).SqliteExtendedErrorCode).IsEqualTo(787);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FlagDecisions").SingleAsync(scenario.Token)).IsEqualTo(0);
        await Assert.That((await scenario.SnapshotAsync()).Findings.Items).IsEmpty();
    }

    /// <summary>
    /// Creation must commit a Raised Flag with supplied identity, ownership and attribution before returning its receipt.
    /// </summary>
    /// <remarks>
    /// <para>Given a registered workspace/repository in the controlled catalog, raising the fictional retry concern
    /// supplies its own Flag identity, raiser, fixed raising time and independent reporter. The returned receipt
    /// must identify Raised revision A with Medium severity.</para>
    /// <para>A new provider and owner context verify visibility, display identity, repository/owner scope and the
    /// separate raising/reporter facts. No decision or Finding may appear as a side effect of raising.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_NewFlag_RetainsRaisedIdentityAndAttribution()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;

        // Act
        RegisteredFlag receipt = await RetryEvidence.RaiseAsync(scenario);

        // Assert
        await Assert.That(receipt.Id).IsEqualTo(RetryEvidence.FlagId);
        await Assert.That(receipt.Status).IsEqualTo("Raised");
        await Assert.That(receipt.Severity).IsEqualTo("Medium");
        await Assert.That(receipt.RevisionId).IsEqualTo(RetryEvidence.RevisionA);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        FlagDetail detail = (await Assert.That(await scenario.FlagAsync(RetryEvidence.FlagId)).IsTypeOf<FlagDetail>())!;
        await Assert.That(detail.Summary.DisplayId).IsEqualTo(receipt.DisplayId);
        await Assert.That(detail.Summary.RaisedBy.Name).IsEqualTo("Flag raiser");
        await Assert.That(detail.Summary.RaisedBy.RaisedAt).IsEqualTo(ReviewsScenario.RaisedAt);
        await Assert.That(detail.Revision.Evidence.Reporter!.DisplayName).IsEqualTo("Original author");
        await Assert.That(detail.Summary.Scope.RepositoryId).IsEqualTo(ReviewsScenario.Repository);
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That((await scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) => ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(RetryEvidence.FlagId), token))).Owner.Value).IsEqualTo(ReviewsScenario.Workspace.ToString("D"));
    }

    /// <summary>
    /// Enrichment must commit all three ordered causal steps and the supplied plan without inventing execution evidence.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised A without the complete package, the replacement supplies B with High severity, excerpts
    /// E1/E2/E3, the ordered retry explanation and the invoice-42 plan. The save receipt and a fresh read must
    /// identify Raised B.</para>
    /// <para>Identity, repository scope and raising attribution must survive the edit. The complete projected
    /// package retains its authored order and pins; run and verification inventories stay absent. The retained A/B
    /// title and report checks guard against overwriting the earlier artifact.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_RaisedFlag_CommitsCoherentCallChainAndPlan()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        RegisteredFlag original = await RetryEvidence.RaiseAsync(scenario);

        // Act
        RegisteredFlag receipt = await RetryEvidence.ReviseAsync(scenario);

        // Assert
        await Assert.That(receipt.RevisionId).IsEqualTo(RetryEvidence.RevisionB);
        await Assert.That(receipt.Severity).IsEqualTo("High");
        await Assert.That(receipt.Status).IsEqualTo("Raised");
        await scenario.RestartAsync();
        await Assert.That(await RetryEvidence.RaiseAsync(scenario)).IsEqualTo(original);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        FlagDetail retained = (await Assert.That(await scenario.FlagAsync(RetryEvidence.FlagId)).IsTypeOf<FlagDetail>())!;
        await Assert.That(retained.Summary.RaisedBy.Name).IsEqualTo("Flag raiser");
        await Assert.That(retained.Summary.Source).IsEqualTo(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, CommitUrl: null));
        await Assert.That(retained.Summary.RaisedBy.RaisedAt).IsEqualTo(ReviewsScenario.RaisedAt);
        await Assert.That(retained.Summary.Scope.RepositoryId).IsEqualTo(ReviewsScenario.Repository);
        await RetryEvidence.AssertComplete(retained.Revision.Evidence);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// Creation with the complete package must retain the same causal evidence directly in revision A.
    /// </summary>
    /// <remarks>
    /// <para>Given the complete retry package at creation, one registration must retain that package directly in A.
    /// This variant has no preceding enrichment operation.</para>
    /// <para>After recreating the provider, the Flag must still be Raised A with no decision or Finding.
    /// <see cref="RetryEvidence.AssertComplete"/> checks the supplied reporter, ordered chain, excerpt fields, plan
    /// and absent execution/verification inventories.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_CompleteEvidence_RetainsCallChainAndPlanInA()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;

        // Act
        RegisteredFlag receipt = await RetryEvidence.RaiseAsync(scenario, RetryEvidence.Complete);

        // Assert
        await Assert.That(receipt.RevisionId).IsEqualTo(RetryEvidence.RevisionA);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await RetryEvidence.AssertComplete((await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Evidence);
    }

    /// <summary>
    /// Keeps each incoherent replacement package separate so it has an independent diagnostic expectation.
    /// </summary>
    /// <value>Rows contain an invalid package and the member the rule names, when there is one.</value>
    public static IEnumerable<Func<(EvidencePayload, string?)>> InvalidEvidence() =>
    [
        () => (RetryEvidence.Complete with { ChainOfEvents = [new("Missing excerpt", "absent-E")] }, "chainOfEvents"),
        () => (RetryEvidence.Complete with { CodeExcerpts = [RetryEvidence.Complete.CodeExcerpts![0], RetryEvidence.Complete.CodeExcerpts![0]] }, "codeExcerpts"),
        () => (RetryEvidence.Complete with { ReproductionReport = new(" ") }, "plan"),
        () => (RetryEvidence.Complete with { CodeExcerpts = [new CodeExcerptPayload(null!, "retry();")] }, "Reference"),
        () => (RetryEvidence.Complete with { Citations = [null!] }, null),
        () => (RetryEvidence.Complete with { ReproductionReport = new("Run the queue test.", [new ExecutionPayload("Passed")]) }, "Outcome")
    ];

    /// <summary>
    /// An incoherent evidence package must leave the current revision unchanged.
    /// </summary>
    /// <param name="evidence">One incoherent replacement package.</param>
    /// <param name="parameter">The field identified by the admission diagnostic, when there is one.</param>
    /// <remarks>
    /// <para>Given Raised A, each row supplies one incoherent B package, including absent evidence entries,
    /// unrecognized outcomes and invalid references. A member-specific diagnostic identifies the failed rule.</para>
    /// <para>The edit must report a validation failure. A fresh provider must still read Raised A without a
    /// decision or Finding; an owner-context read must find only the original revision and title. These are
    /// rejected inputs, not successful wire fixtures.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(InvalidEvidence))]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_IncoherentEvidence_RejectsWithoutPartialRevision(EvidencePayload evidence, string? parameter)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);

        // Act
        Func<Task> act = () =>
            RetryEvidence.ReviseAsync(scenario, RetryEvidence.Revision(evidence));

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>())!).Member).IsEqualTo(parameter);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        ReviewTestData.StoredRevision original = await Assert.That(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token)).HasSingleItem();
        await Assert.That(original.RevisionId).IsEqualTo(RetryEvidence.RevisionA);
        await Assert.That(original.Title).IsEqualTo("Retry drops its payload");
    }

    /// <summary>
    /// Evidence edits after either terminal verdict must retain the committed decision and original pinned revision.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <param name="status">The retained status.</param>
    /// <param name="findingCount">The retained Finding count.</param>
    /// <remarks>
    /// <para>Given A has already been accepted or dismissed, a coherent B request must fail with
    /// <c>InvalidOperationException</c> and terminal-Flag diagnostic context.</para>
    /// <para>The original complete decision receipt, status, Finding count and A pointer must remain visible. The
    /// owner store must still contain one revision. The theory obtains the verdict/status/count expectations from
    /// <see cref="VerdictCases.Terminal"/>.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Terminal))]
    [EpicRequirement("BR-REVIEW-TERMINAL")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_TerminalFlag_RejectsEvidenceChange(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        FlagDecisionReceipt decision = await scenario.DecideAsync(RetryEvidence.FlagId, verdict);

        // Act
        Func<Task> act = () => RetryEvidence.ReviseAsync(scenario);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).IsEqualTo("Terminal Flag content cannot change.");
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, decision, status, findingCount);
        await Assert.That((await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Id).IsEqualTo(RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token)).HasSingleItem();
    }

    /// <summary>
    /// A deliberate update failure after inserting B must roll back both B and the pointer change.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised A, a trigger rejects the Flags UPDATE after B has been staged and saved inside the same
    /// transaction. The revision request must fail as <c>ReviewStorageFailure.Unavailable</c>, retaining the
    /// SQLite exception with extended code <c>1811</c>.</para>
    /// <para>Provider recreation and an owner-context read must show Raised A and exactly its original artifact.
    /// This checks rollback of the inserted B and pointer update together, before a successful commit can be
    /// acknowledged.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_WriteFails_RetainsOnlyPreviousRevisionA()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_revision BEFORE UPDATE ON Flags
                BEGIN SELECT RAISE(ABORT, 'injected revision failure'); END;
                """, scenario.Token);
        }

        // Act
        Func<Task> act = () => RetryEvidence.ReviseAsync(scenario);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<SqliteException>())!).SqliteExtendedErrorCode).IsEqualTo(1811);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext retained = scenario.OpenContext();
        await Assert.That(((await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token)).Single()).RevisionId).IsEqualTo(RetryEvidence.RevisionA);
    }

    /// <summary>
    /// Retrying the same revision must return the committed receipt without admitting another artifact.
    /// </summary>
    /// <remarks>
    /// <para>Given B has committed and its receipt was retained, recreate the provider and submit the same revision
    /// identity and payload again. The second return must equal the first complete receipt.</para>
    /// <para>The store must still contain only the expected A/B artifacts with their supplied titles and reports.
    /// This checks revision replay across composition recreation, rather than only reuse of an in-memory
    /// object.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task ReviseAsync_IdenticalRevisionRetry_ReturnsRetainedReceipt()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        RegisteredFlag original = await RetryEvidence.ReviseAsync(scenario);
        await scenario.RestartAsync();

        // Act
        RegisteredFlag replay = await RetryEvidence.ReviseAsync(scenario);

        // Assert
        await Assert.That(replay).IsEqualTo(original);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// A changed payload cannot reuse the current immutable revision identity.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised A, submit B's different content under A's current identity. Admission must reject the
    /// attempted immutable-identity rewrite with a rule failure naming <c>content</c>.</para>
    /// <para>The original Raised A snapshot and single retained revision must remain. This case rejects conflicting
    /// content under an existing identity; identical current-revision replay is covered by
    /// <see cref="ReviseAsync_IdenticalRevisionRetry_ReturnsRetainedReceipt"/>.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_RewrittenRevisionIdentity_RetainsOriginalEvidence()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag rewritten = RetryEvidence.Revision() with { RevisionId = RetryEvidence.RevisionA };

        // Act
        Func<Task> act = () => RetryEvidence.ReviseAsync(scenario, rewritten);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        // The caller reads the rule; the member the domain check names stays on the inner exception.
        await Assert.That(error.Message).IsEqualTo("A revision identity cannot be rewritten.");
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>())!).Member).IsEqualTo("content");
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token)).HasSingleItem();
    }

    /// <summary>
    /// Supplies the foreign-workspace and absent-identity variants of revision admission.
    /// </summary>
    /// <value>Rows contain selected workspace and requested Flag identity; the valid original Flag remains in its owning workspace.</value>
    public static IEnumerable<(Guid, string)> UnavailableFlags() =>
    [
        (ReviewsScenario.ForeignWorkspace, RetryEvidence.FlagId),
        (ReviewsScenario.Workspace, "missing-revision-flag")
    ];

    /// <summary>
    /// Revision admission must enforce the same workspace boundary as decision admission.
    /// </summary>
    /// <param name="workspace">A foreign or selected workspace.</param>
    /// <param name="id">The retained foreign Flag or a missing identity.</param>
    /// <remarks>
    /// <para>Given the retry Flag belongs to the selected workspace, the rows instead request that Flag through a
    /// foreign workspace or request an absent Flag in the owning workspace.</para>
    /// <para>The revision port must throw <c>FlagNotFoundException</c> containing the requested identity. The
    /// owning workspace must retain Raised A and one artifact. Workspace membership comes from a controlled
    /// published port; real catalog persistence belongs to the separate contract suite.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task ReviseAsync_UnavailableFlag_RejectsWithoutWrites(Guid workspace, string id)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag request = RetryEvidence.Revision() with { WorkspaceId = workspace, FlagId = id };

        // Act
        Func<Task> act = () => RetryEvidence.ReviseAsync(scenario, request);

        // Assert
        FlagNotFoundException error = (await Assert.That(act).ThrowsExactly<FlagNotFoundException>())!;

        await Assert.That(error.Message).Contains("'" + id + "'", StringComparison.Ordinal);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token)).HasSingleItem();
    }

    /// <summary>
    /// A forced registration commit failure must acknowledge no success and roll back the Flag and its initial artifact.
    /// </summary>
    /// <remarks>
    /// <para>Given no retained review state, a deferred foreign-key trigger rejects registration commit after
    /// insertion work begins. Raising must fail with <c>ReviewStorageFailure.OutcomeUnknown</c> and SQLite
    /// extended code <c>787</c>.</para>
    /// <para>A new provider must read empty Flag/Finding pages, and the owner context must contain no revision.
    /// This guards against a successful creation acknowledgement or an orphan initial artifact after the forced
    /// rollback.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task RegisterAsync_CommitFails_LeavesNoFlagOrEvidence()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE registration_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_registration AFTER INSERT ON Flags
                BEGIN INSERT INTO registration_commit_probe VALUES ('absent'); END;
                """, scenario.Token);
        }

        // Act
        Func<Task> act = () => RetryEvidence.RaiseAsync(scenario);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<SqliteException>())!).SqliteExtendedErrorCode).IsEqualTo(787);
        await scenario.RestartAsync();
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        await Assert.That(snapshot.Flags.Items).IsEmpty();
        await Assert.That(snapshot.Findings.Items).IsEmpty();
        await using ReviewsDbContext retained = scenario.OpenContext();
        await Assert.That(await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token)).IsEmpty();
    }

    /// <summary>
    /// A forced revision commit failure must report uncertainty and roll back the new artifact and pointer together.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised A, a deferred constraint rejects commit after the Flags UPDATE. The revision call must
    /// fail with <c>ReviewStorageFailure.OutcomeUnknown</c> and SQLite extended code <c>787</c>.</para>
    /// <para>Fresh reads must still identify Raised A and its sole artifact. This exercises the commit-failure
    /// branch, separately from <see cref="ReviseAsync_WriteFails_RetainsOnlyPreviousRevisionA"/>, which rejects the
    /// update itself.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task ReviseAsync_CommitFails_RetainsPreviousArtifactAndPointer()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await RetryEvidence.RaiseAsync(scenario);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE revision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_revision_commit AFTER UPDATE ON Flags
                BEGIN INSERT INTO revision_commit_probe VALUES ('absent'); END;
                """, scenario.Token);
        }

        // Act
        Func<Task> act = () => RetryEvidence.ReviseAsync(scenario);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<SqliteException>())!).SqliteExtendedErrorCode).IsEqualTo(787);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext retained = scenario.OpenContext();
        await Assert.That(((await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token)).Single()).RevisionId).IsEqualTo(RetryEvidence.RevisionA);
    }
}
