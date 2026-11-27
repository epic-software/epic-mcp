using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Executes the two pinned Epic Index scenarios through real application ports and owner persistence.
/// </summary>
public sealed class FlagRevisionAcceptanceTests
{
    /// <summary>
    /// A decision cannot silently apply to evidence changed after the reviewer opened the Flag.
    /// </summary>
    [Theory]
    [InlineData(FlagVerdict.Accepted)]
    [InlineData(FlagVerdict.Dismissed)]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_EvidenceChangesAfterReview_RejectsStaleRevisionWithoutWrites(FlagVerdict verdict)
    {
        var probe = new DecisionProbe();
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await RetryEvidence.RaiseAsync(scenario);
        FlagDetail reviewed = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        probe.BeforeCommit = async _ =>
        {
            probe.BeforeCommit = null;
            await RetryEvidence.ReviseAsync(scenario);
        };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            scenario.DecideAsync(RetryEvidence.FlagId, verdict, expectedRevisionId: reviewed.Revision.Id));

        Assert.Contains("evidence changed", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        Assert.Empty((await scenario.SnapshotAsync()).Findings.Items);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FlagDecisions").SingleAsync(scenario.Token));
        }

        FlagDetail refreshed = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        FlagDecisionReceipt receipt = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: refreshed.Revision.Id);
        Assert.Equal(verdict, receipt.Verdict);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// Matching a terminal verdict cannot turn an unreviewed revision into a successful replay.
    /// </summary>
    [Theory]
    [InlineData(FlagVerdict.Accepted)]
    [InlineData(FlagVerdict.Dismissed)]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_TerminalVerdictWithAnotherReviewedRevision_RejectsReplay(FlagVerdict verdict)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.ArrangeRevisedAsync(scenario);
        FlagDecisionReceipt retained = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionB);

        await Assert.ThrowsAsync<ReviewConflictException>(() => scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionA));

        FlagDecisionReceipt replay = await scenario.DecideAsync(RetryEvidence.FlagId, verdict,
            expectedRevisionId: RetryEvidence.RevisionB);
        Assert.Equal(retained, replay);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// A caller must identify reviewed evidence before storage can admit a decision.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_MissingReviewedRevision_RejectsCommand(string? expectedRevisionId)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);

        await Assert.ThrowsAsync<ReviewValidationException>(() =>
            scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, token) =>
                service.DecideAsync(new(ReviewsScenario.Workspace, RetryEvidence.FlagId, expectedRevisionId!,
                    FlagVerdict.Accepted, "Reviewer"), token)));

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
    [Fact]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_EvidenceRevisedFromAToB_PinsReviewedRevisionB()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        FlagDecisionReceipt receipt = await scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB);

        Assert.Equal(RetryEvidence.FlagId, receipt.FlagId);
        Assert.Equal(FlagVerdict.Accepted, receipt.Verdict);
        Assert.Equal("Reviewer U", receipt.DecidedBy);
        Assert.Equal(ReviewsScenario.DecidedAt, receipt.DecidedAt);
        Assert.NotNull(receipt.FindingId);
        Assert.NotEqual(RetryEvidence.FlagId, receipt.FindingId);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, receipt, FlagStatus.Accepted, 1);
        FlagDetail flag = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        Assert.Equal(RetryEvidence.RevisionB, flag.Revision.Id);
        Contracts.FindingDetail finding = Assert.IsType<Contracts.FindingDetail>(await scenario.FindingAsync(receipt.FindingId));
        Assert.Equal(RetryEvidence.FlagId, finding.Summary.SourceFlagId);
        Assert.Equal(RetryEvidence.RevisionB, finding.InitialRevision.Id);
        Assert.Equal(RetryEvidence.RevisionB, finding.CurrentRevision.Id);
        RetryEvidence.AssertComplete(finding.InitialRevision.Evidence);
        RetryEvidence.AssertComplete(finding.CurrentRevision.Evidence);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            Flag retained = await scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) => ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(RetryEvidence.FlagId), token));
            DomainFinding concern = (await scenario.ExecuteAsync<IFindingStorageService, RetainedFinding?>((storage, token) => storage.FindAsync(receipt.FindingId!, token)))!.Finding;
            Assert.Equal(ReviewsScenario.Workspace.ToString("D"), retained.Owner.Value);
            Assert.Equal(retained.Owner, concern.Owner);
            Assert.Equal("accepted_flag", (await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse?>(
                (service, token) => service.GetAsync(receipt.FindingId, token).AsTask()))!.Detail!.Origin);
            Assert.Equal(RetryEvidence.FlagId, concern.Origin.FlagId!.Value);
            Assert.Equal(RetryEvidence.RevisionB, retained.Decision!.AcceptedContentRevisionId!.RevisionId.Value);
            Assert.Equal(receipt.FindingId, retained.Decision.FindingId!.Value);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_CommitPending_DelaysAcknowledgement()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await release.Task.WaitAsync(token); } };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        Task<FlagDecisionReceipt> operation = scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB);

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            Assert.False(operation.IsCompleted);
            Assert.Equal(0, probe.CompletedCommits);
            await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
            release.TrySetResult();
            FlagDecisionReceipt receipt = await operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            Assert.Equal(1, probe.CompletedCommits);
            Assert.Equal("Reviewer U", receipt.DecidedBy);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_RevisedEvidenceCommitFails_RetainsUnchangedAAndB()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.ArrangeRevisedAsync(scenario);
        await RecoveryAcceptanceTests.InstallCommitFailureAsync(scenario);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U", expectedRevisionId: RetryEvidence.RevisionB));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FlagDecisions").SingleAsync(scenario.Token));
        Assert.Empty((await scenario.SnapshotAsync()).Findings.Items);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_NewFlag_RetainsRaisedIdentityAndAttribution()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();

        RegisteredFlag receipt = await RetryEvidence.RaiseAsync(scenario);

        Assert.Equal(RetryEvidence.FlagId, receipt.Id);
        Assert.Equal("Raised", receipt.Status);
        Assert.Equal("Medium", receipt.Severity);
        Assert.Equal(RetryEvidence.RevisionA, receipt.RevisionId);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        FlagDetail detail = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        Assert.Equal(receipt.DisplayId, detail.Summary.DisplayId);
        Assert.Equal("Flag raiser", detail.Summary.RaisedBy.Name);
        Assert.Equal(ReviewsScenario.RaisedAt, detail.Summary.RaisedBy.RaisedAt);
        Assert.Equal("Original author", detail.Revision.Evidence.Reporter!.DisplayName);
        Assert.Equal(ReviewsScenario.Repository, detail.Summary.Scope.RepositoryId);
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Equal(ReviewsScenario.Workspace.ToString("D"), (await scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) => ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(RetryEvidence.FlagId), token))).Owner.Value);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_RaisedFlag_CommitsCoherentCallChainAndPlan()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);

        RegisteredFlag receipt = await RetryEvidence.ReviseAsync(scenario);

        Assert.Equal(RetryEvidence.RevisionB, receipt.RevisionId);
        Assert.Equal("High", receipt.Severity);
        Assert.Equal("Raised", receipt.Status);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        FlagDetail retained = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        Assert.Equal("Flag raiser", retained.Summary.RaisedBy.Name);
        Assert.Equal(ReviewTestData.Source.Branch, retained.Summary.Branch);
        Assert.Equal(ReviewTestData.Source.Commit, retained.Summary.Commit);
        Assert.Equal(ReviewsScenario.RaisedAt, retained.Summary.RaisedBy.RaisedAt);
        Assert.Equal(ReviewsScenario.Repository, retained.Summary.Scope.RepositoryId);
        RetryEvidence.AssertComplete(retained.Revision.Evidence);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_CompleteEvidence_RetainsCallChainAndPlanInA()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();

        RegisteredFlag receipt = await RetryEvidence.RaiseAsync(scenario, RetryEvidence.Complete);

        Assert.Equal(RetryEvidence.RevisionA, receipt.RevisionId);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        RetryEvidence.AssertComplete((await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Evidence);
    }

    /// <summary>
    /// Keeps the three incoherent replacement packages separate so each admission failure has an independent diagnostic expectation.
    /// </summary>
    /// <value>Rows contain an invalid package and the expected ArgumentException parameter: chainOfEvents, codeExcerpts or plan.</value>
    public static TheoryData<EvidencePayload, string> InvalidEvidence => new()
    {
        { RetryEvidence.Complete with { ChainOfEvents = [new("Missing excerpt", "absent-E")] }, "chainOfEvents" },
        { RetryEvidence.Complete with { CodeExcerpts = [RetryEvidence.Complete.CodeExcerpts![0], RetryEvidence.Complete.CodeExcerpts![0]] }, "codeExcerpts" },
        { RetryEvidence.Complete with { ReproductionReport = new(" ") }, "plan" }
    };

    /// <summary>
    /// Deliberately invalid chain links, duplicate excerpts or a blank plan must leave current A and its evidence unchanged.
    /// </summary>
    /// <param name="evidence">One incoherent replacement package.</param>
    /// <param name="parameter">The stable admission diagnostic identifying the rejected field.</param>
    /// <remarks>
    /// <para>Given Raised A, each row supplies one deliberately invalid B package: an unresolved excerpt link, a
    /// duplicate excerpt identity, or a blank reproduction plan. The expected parameter identifies the specific
    /// admission failure.</para>
    /// <para>The edit must throw <c>ArgumentException</c>. A fresh provider must still read Raised A without a
    /// decision or Finding; an owner-context read must find only the original revision and title. These are
    /// rejected inputs, not successful wire fixtures.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(InvalidEvidence), DisableDiscoveryEnumeration = true)]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_IncoherentEvidence_RejectsWithoutPartialRevision(EvidencePayload evidence, string parameter)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            RetryEvidence.ReviseAsync(scenario, RetryEvidence.Revision(evidence)));

        Assert.Equal(parameter, Assert.IsAssignableFrom<ArgumentException>(error.InnerException).ParamName);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        ReviewTestData.StoredRevision original = Assert.Single(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token));
        Assert.Equal(RetryEvidence.RevisionA, original.RevisionId);
        Assert.Equal("Retry drops its payload", original.Title);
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
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-TERMINAL")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_TerminalFlag_RejectsEvidenceChange(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        FlagDecisionReceipt decision = await scenario.DecideAsync(RetryEvidence.FlagId, verdict);

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Equal("Terminal Flag content cannot change.", error.Message);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, decision, status, findingCount);
        Assert.Equal(RetryEvidence.RevisionA, (await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Id);
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Single(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token));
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
    [Fact]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_WriteFails_RetainsOnlyPreviousRevisionA()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_revision BEFORE UPDATE ON Flags
                BEGIN SELECT RAISE(ABORT, 'injected revision failure'); END;
                """, scenario.Token);
        }

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.Equal(1811, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext retained = scenario.OpenContext();
        Assert.Equal(RetryEvidence.RevisionA, Assert.Single(await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token)).RevisionId);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task ReviseAsync_IdenticalRevisionRetry_ReturnsRetainedReceipt()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        RegisteredFlag original = await RetryEvidence.ReviseAsync(scenario);
        await scenario.RestartAsync();

        RegisteredFlag replay = await RetryEvidence.ReviseAsync(scenario);

        Assert.Equal(original, replay);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// A changed payload cannot reuse the current immutable revision identity.
    /// </summary>
    /// <remarks>
    /// <para>Given Raised A, submit B's different content under A's current identity. Admission must reject the
    /// attempted immutable-identity rewrite with an <c>ArgumentException</c> naming <c>content</c>.</para>
    /// <para>The original Raised A snapshot and single retained revision must remain. This case rejects conflicting
    /// content under an existing identity; identical current-revision replay is covered by
    /// <see cref="ReviseAsync_IdenticalRevisionRetry_ReturnsRetainedReceipt"/>.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_RewrittenRevisionIdentity_RetainsOriginalEvidence()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag rewritten = RetryEvidence.Revision() with { RevisionId = RetryEvidence.RevisionA };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => RetryEvidence.ReviseAsync(scenario, rewritten));

        // The caller reads the rule; the parameter name of the domain check stays on the inner exception.
        Assert.Equal("A revision identity cannot be rewritten.", error.Message);
        Assert.Equal("content", Assert.IsAssignableFrom<ArgumentException>(error.InnerException).ParamName);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Single(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token));
    }

    /// <summary>
    /// Supplies the foreign-workspace and absent-identity variants of revision admission.
    /// </summary>
    /// <value>Rows contain selected workspace and requested Flag identity; the valid original Flag remains in its owning workspace.</value>
    public static TheoryData<Guid, string> UnavailableFlags => new()
    {
        { ReviewsScenario.ForeignWorkspace, RetryEvidence.FlagId },
        { ReviewsScenario.Workspace, "missing-revision-flag" }
    };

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
    [Theory]
    [MemberData(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task ReviseAsync_UnavailableFlag_RejectsWithoutWrites(Guid workspace, string id)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag request = RetryEvidence.Revision() with { WorkspaceId = workspace, FlagId = id };

        FlagNotFoundException error = await Assert.ThrowsAsync<FlagNotFoundException>(() => RetryEvidence.ReviseAsync(scenario, request));

        Assert.Contains("'" + id + "'", error.Message, StringComparison.Ordinal);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Single(await ReviewTestData.ReadRevisionsAsync(db, scenario.Token));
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task RegisterAsync_CommitFails_LeavesNoFlagOrEvidence()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE registration_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_registration AFTER INSERT ON Flags
                BEGIN INSERT INTO registration_commit_probe VALUES ('absent'); END;
                """, scenario.Token);
        }

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => RetryEvidence.RaiseAsync(scenario));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        Assert.Empty(snapshot.Flags.Items);
        Assert.Empty(snapshot.Findings.Items);
        await using ReviewsDbContext retained = scenario.OpenContext();
        Assert.Empty(await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token));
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task ReviseAsync_CommitFails_RetainsPreviousArtifactAndPointer()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE revision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_revision_commit AFTER UPDATE ON Flags
                BEGIN INSERT INTO revision_commit_probe VALUES ('absent'); END;
                """, scenario.Token);
        }

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using ReviewsDbContext retained = scenario.OpenContext();
        Assert.Equal(RetryEvidence.RevisionA, Assert.Single(await ReviewTestData.ReadRevisionsAsync(retained, scenario.Token)).RevisionId);
    }
}
