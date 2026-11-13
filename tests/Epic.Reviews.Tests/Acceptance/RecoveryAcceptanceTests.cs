using Epic.Reviews.Contracts;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class RecoveryAcceptanceTests
{
    /// <summary>
    /// A rejected SaveChanges must roll back its staged Finding and retain the provider diagnostic.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_SaveRejected_RollsBackAllDecisionWrites(FlagVerdict verdict)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.DecideAsync("failure", verdict));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        var update = Assert.IsType<DbUpdateException>(error.InnerException);
        var sqlite = Assert.IsType<SqliteException>(update.InnerException);
        Assert.Equal(1811, sqlite.SqliteExtendedErrorCode);
        Assert.Contains("injected save failure", sqlite.Message, StringComparison.Ordinal);
        Assert.Contains("review decision", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, "failure", "flag-failure");
    }

    /// <summary>
    /// A deferred constraint failure at commit must expose uncertainty and leave no committed half-result.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CommitRejected_ReportsUncertaintyAndRollsBack(FlagVerdict verdict)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("failure");
        await InstallCommitFailureAsync(scenario);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.DecideAsync("failure", verdict));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
        Assert.Contains("same verdict", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, "failure", "flag-failure");
    }

    /// <summary>
    /// Removing a known transient write fault must allow the same decision to commit exactly once.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <param name="status">The required retained status.</param>
    /// <param name="findingCount">The required Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_PreviousSaveRejected_CommitsRetry(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);
        await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.DecideAsync("failure", verdict));
        await using (var db = scenario.OpenContext())
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_decision", scenario.Token);
        await scenario.RestartAsync();

        FlagDecisionReceipt receipt = await scenario.DecideAsync("failure", verdict);

        Assert.Equal(verdict, receipt.Verdict);
        await DecisionAssertions.TerminalAsync(scenario, receipt, status, findingCount);
    }

    /// <summary>
    /// A blocked transaction must receive the exact caller token, remain pending and roll back on cooperative cancellation.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelsPendingCommit_RollsBackAndDisposes(FlagVerdict verdict)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await pending.Task.WaitAsync(token); } };
        await using var scenario = await ReviewsScenario.CreateAsync(probe.Install);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        await scenario.RaiseAsync("cancelled");
        scenario.Catalog.MembershipReads.Clear();
        Task<FlagDecisionReceipt> operation = scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "cancelled", verdict, "First reviewer"), caller.Token));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            Assert.False(operation.IsCompleted);
            Assert.Equal(caller.Token, probe.CommitToken);
            Assert.Collection(scenario.Catalog.MembershipReads, read =>
            {
                Assert.Equal(ReviewsScenario.Workspace, read.WorkspaceId);
                Assert.Null(read.OrganizationId);
                Assert.Equal(caller.Token, read.Token);
            });

            await caller.CancelAsync();
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token));

            Assert.Equal(caller.Token, error.CancellationToken);
            Assert.Equal(1, probe.CommitCalls);
            Assert.Equal(0, probe.CompletedCommits);
            Assert.Equal(1, probe.Disposals);
            await scenario.RestartAsync();
            await DecisionAssertions.RaisedAsync(scenario, "cancelled", "flag-cancelled");
        }
        finally
        {
            await caller.CancelAsync();
            try { await operation.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken); }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>
    /// A deliberately discarded successful response must preserve the exact injected exception and reconcile the committed receipt.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <param name="status">The retained status.</param>
    /// <param name="findingCount">The retained Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_ResponseLostAfterCommit_ReplaysOriginalReceipt(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        var lost = new IOException("Response channel closed after commit.");
        var probe = new DecisionProbe { AfterCommit = () => throw lost };
        await using var scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("lost");
        IOException observed = await Assert.ThrowsAsync<IOException>(() => scenario.DecideAsync("lost", verdict));
        Assert.Same(lost, observed);
        Assert.Equal(1, probe.CompletedCommits);
        Assert.Equal(1, probe.Disposals);
        probe.AfterCommit = null;
        await scenario.RestartAsync();
        FlagDecisionReceipt committed = (await scenario.FlagAsync("lost"))!.Summary.Decision!;
        scenario.Clock.Now = ReviewsScenario.DecidedAt.AddHours(3);

        FlagDecisionReceipt replay = await scenario.DecideAsync("lost", verdict, "Retry reviewer");

        Assert.Equal(committed, replay);
        Assert.Equal("Decision reviewer", replay.DecidedBy);
        Assert.Equal(ReviewsScenario.DecidedAt, replay.DecidedAt);
        await DecisionAssertions.TerminalAsync(scenario, replay, status, findingCount);
    }

    /// <summary>
    /// Cancellation observed only after the real commit must not undo the durable decision or its receipt.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <param name="status">The retained status.</param>
    /// <param name="findingCount">The retained Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelledAfterCommit_PreservesCommittedOutcome(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = new DecisionProbe { AfterCommit = caller.Cancel };
        await using var scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("late");

        FlagDecisionReceipt receipt = await scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "late", verdict, "Late reviewer"), caller.Token));

        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(caller.Token, probe.CommitToken);
        Assert.Equal(1, probe.CompletedCommits);
        Assert.Equal("Late reviewer", receipt.DecidedBy);
        Assert.Equal(verdict, receipt.Verdict);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, receipt, status, findingCount);
    }

    internal static async Task InstallSaveFailureAsync(ReviewsScenario scenario)
    {
        await using var db = scenario.OpenContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_decision BEFORE INSERT ON FlagDecisions
            BEGIN SELECT RAISE(ABORT, 'injected save failure'); END;
            """, scenario.Token);
    }

    internal static async Task InstallCommitFailureAsync(ReviewsScenario scenario)
    {
        await using var db = scenario.OpenContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE decision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_decision AFTER INSERT ON FlagDecisions
            BEGIN INSERT INTO decision_commit_probe VALUES ('absent'); END;
            """, scenario.Token);
    }
}
