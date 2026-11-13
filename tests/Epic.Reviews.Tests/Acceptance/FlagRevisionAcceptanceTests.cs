using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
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
    /// Accepting an edited Flag must pin revision B in the decision and both Finding pointers while retaining A unchanged.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_EvidenceRevisedFromAToB_PinsReviewedRevisionB()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        FlagDecisionReceipt receipt = await scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U");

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
        await using (var db = scenario.OpenContext())
        {
            Flag retained = await db.Set<Flag>().Include(item => item.Decision).Include(item => item.DraftContentRevision).SingleAsync(scenario.Token);
            DomainFinding concern = await SqliteFindingStorageService.WithDetails(db).SingleAsync(scenario.Token);
            Assert.Equal(ReviewsScenario.Workspace.ToString("D"), retained.Owner.Value);
            Assert.Equal(retained.Owner, concern.Owner);
            Assert.Equal("accepted_flag", (await scenario.ExecuteAsync<FindingService, Reviews.Finding?>(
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
    [Fact]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_CommitPending_DelaysAcknowledgement()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await release.Task.WaitAsync(token); } };
        await using var scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await RetryEvidence.ArrangeRevisedAsync(scenario);

        Task<FlagDecisionReceipt> operation = scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U");

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            Assert.False(operation.IsCompleted);
            Assert.Equal(0, probe.CompletedCommits);
            await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
            release.TrySetResult();
            FlagDecisionReceipt receipt = await operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            Assert.Equal(1, probe.CompletedCommits);
            Assert.Equal(1, probe.Disposals);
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
    [Fact]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    public async Task DecideAsync_RevisedEvidenceCommitFails_RetainsUnchangedAAndB()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.ArrangeRevisedAsync(scenario);
        await RecoveryAcceptanceTests.InstallCommitFailureAsync(scenario);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            scenario.DecideAsync(RetryEvidence.FlagId, FlagVerdict.Accepted, "Reviewer U"));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
        await using var db = scenario.OpenContext();
        Assert.Empty(await db.Set<FlagDecision>().ToArrayAsync(scenario.Token));
        Assert.Empty(await db.Set<DomainFinding>().ToArrayAsync(scenario.Token));
    }

    /// <summary>
    /// Creation must commit a Raised Flag with supplied identity, ownership and attribution before returning its receipt.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_NewFlag_RetainsRaisedIdentityAndAttribution()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();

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
        await using var db = scenario.OpenContext();
        Assert.Equal(ReviewsScenario.Workspace.ToString("D"), (await db.Set<Flag>().SingleAsync(scenario.Token)).Owner.Value);
    }

    /// <summary>
    /// Enrichment must commit all three ordered causal steps and the supplied plan without inventing execution evidence.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_RaisedFlag_CommitsCoherentCallChainAndPlan()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);

        RegisteredFlag receipt = await RetryEvidence.ReviseAsync(scenario);

        Assert.Equal(RetryEvidence.RevisionB, receipt.RevisionId);
        Assert.Equal("High", receipt.Severity);
        Assert.Equal("Raised", receipt.Status);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionB);
        FlagDetail retained = Assert.IsType<FlagDetail>(await scenario.FlagAsync(RetryEvidence.FlagId));
        Assert.Equal("Flag raiser", retained.Summary.RaisedBy.Name);
        Assert.Equal(ReviewsScenario.RaisedAt, retained.Summary.RaisedBy.RaisedAt);
        Assert.Equal(ReviewsScenario.Repository, retained.Summary.Scope.RepositoryId);
        RetryEvidence.AssertComplete(retained.Revision.Evidence);
        await RetryEvidence.AssertRetainedRevisionsAsync(scenario);
    }

    /// <summary>
    /// Creation with the complete package must retain the same causal evidence directly in revision A.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task RegisterAsync_CompleteEvidence_RetainsCallChainAndPlanInA()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();

        RegisteredFlag receipt = await RetryEvidence.RaiseAsync(scenario, RetryEvidence.Complete);

        Assert.Equal(RetryEvidence.RevisionA, receipt.RevisionId);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        RetryEvidence.AssertComplete((await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Evidence);
    }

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
    [Theory]
    [MemberData(nameof(InvalidEvidence), DisableDiscoveryEnumeration = true)]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_IncoherentEvidence_RejectsWithoutPartialRevision(EvidencePayload evidence, string parameter)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            RetryEvidence.ReviseAsync(scenario, RetryEvidence.Revision(evidence)));

        Assert.Equal(parameter, error.ParamName);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using var db = scenario.OpenContext();
        ConcernContentRevision original = Assert.Single(await db.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token));
        Assert.Equal(RetryEvidence.RevisionA, original.Reference.RevisionId.Value);
        Assert.Equal("Retry drops its payload", original.Content.Title);
    }

    /// <summary>
    /// Evidence edits after either terminal verdict must retain the committed decision and original pinned revision.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <param name="status">The retained status.</param>
    /// <param name="findingCount">The retained Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-TERMINAL")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_TerminalFlag_RejectsEvidenceChange(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        FlagDecisionReceipt decision = await scenario.DecideAsync(RetryEvidence.FlagId, verdict);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Contains("Terminal Flag", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, decision, status, findingCount);
        Assert.Equal(RetryEvidence.RevisionA, (await scenario.FlagAsync(RetryEvidence.FlagId))!.Revision.Id);
        await using var db = scenario.OpenContext();
        Assert.Single(await db.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token));
    }

    /// <summary>
    /// A deliberate update failure after inserting B must roll back both B and the pointer change.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_WriteFails_RetainsOnlyPreviousRevisionA()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        await using (var db = scenario.OpenContext())
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_revision BEFORE UPDATE ON Flags
                BEGIN SELECT RAISE(ABORT, 'injected revision failure'); END;
                """, scenario.Token);

        FindingStorageException error = await Assert.ThrowsAsync<FindingStorageException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Equal(FindingStorageFailure.Unavailable, error.Failure);
        Assert.Equal(1811, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using var retained = scenario.OpenContext();
        Assert.Equal(RetryEvidence.RevisionA, Assert.Single(await retained.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token)).Reference.RevisionId.Value);
    }

    /// <summary>
    /// Retrying the same revision must return the committed receipt without admitting another artifact.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task ReviseAsync_IdenticalRevisionRetry_ReturnsRetainedReceipt()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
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
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task ReviseAsync_RewrittenRevisionIdentity_RetainsOriginalEvidence()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag rewritten = RetryEvidence.Revision() with { RevisionId = RetryEvidence.RevisionA };

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => RetryEvidence.ReviseAsync(scenario, rewritten));

        Assert.Equal("content", error.ParamName);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using var db = scenario.OpenContext();
        Assert.Single(await db.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token));
    }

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
    [Theory]
    [MemberData(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task ReviseAsync_UnavailableFlag_RejectsWithoutWrites(Guid workspace, string id)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        ReviseFlag request = RetryEvidence.Revision() with { WorkspaceId = workspace, FlagId = id };

        FlagNotFoundException error = await Assert.ThrowsAsync<FlagNotFoundException>(() => RetryEvidence.ReviseAsync(scenario, request));

        Assert.Contains("'" + id + "'", error.Message, StringComparison.Ordinal);
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using var db = scenario.OpenContext();
        Assert.Single(await db.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token));
    }

    /// <summary>
    /// A forced registration commit failure must acknowledge no success and roll back the Flag and its initial artifact.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task RegisterAsync_CommitFails_LeavesNoFlagOrEvidence()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await using (var db = scenario.OpenContext())
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE registration_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_registration AFTER INSERT ON Flags
                BEGIN INSERT INTO registration_commit_probe VALUES ('absent'); END;
                """, scenario.Token);

        FindingStorageException error = await Assert.ThrowsAsync<FindingStorageException>(() => RetryEvidence.RaiseAsync(scenario));

        Assert.Equal(FindingStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        Assert.Empty(snapshot.Flags.Items);
        Assert.Empty(snapshot.Findings.Items);
        await using var retained = scenario.OpenContext();
        Assert.Empty(await retained.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token));
    }

    /// <summary>
    /// A forced revision commit failure must report uncertainty and roll back the new artifact and pointer together.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task ReviseAsync_CommitFails_RetainsPreviousArtifactAndPointer()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await RetryEvidence.RaiseAsync(scenario);
        await using (var db = scenario.OpenContext())
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE revision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_revision_commit AFTER UPDATE ON Flags
                BEGIN INSERT INTO revision_commit_probe VALUES ('absent'); END;
                """, scenario.Token);

        FindingStorageException error = await Assert.ThrowsAsync<FindingStorageException>(() => RetryEvidence.ReviseAsync(scenario));

        Assert.Equal(FindingStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, RetryEvidence.FlagId, RetryEvidence.RevisionA);
        await using var retained = scenario.OpenContext();
        Assert.Equal(RetryEvidence.RevisionA, Assert.Single(await retained.Set<ConcernContentRevision>().ToArrayAsync(scenario.Token)).Reference.RevisionId.Value);
    }
}
