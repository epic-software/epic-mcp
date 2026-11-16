using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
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
    /// <remarks>
    /// <para>Given a valid Raised Flag, a deliberate SQLite trigger aborts insertion of its decision during
    /// SaveChanges. Each defined verdict must fail as <c>ReviewStorageFailure.Unavailable</c>.</para>
    /// <para>The asserted exception chain is ReviewStorageException to DbUpdateException to SqliteException,
    /// including extended code 1811 and stable save-failure context. Provider recreation must still expose Raised
    /// evidence with no decision or Finding. This case rejects saving, before commit success.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_SaveRejected_RollsBackAllDecisionWrites(FlagVerdict verdict)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.DecideAsync("failure", verdict));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        DbUpdateException update = Assert.IsType<DbUpdateException>(error.InnerException);
        SqliteException sqlite = Assert.IsType<SqliteException>(update.InnerException);
        Assert.Equal(1811, sqlite.SqliteExtendedErrorCode);
        Assert.Contains("injected save failure", sqlite.Message, StringComparison.Ordinal);
        Assert.Equal("The review store is unavailable or contains invalid data.", error.Message);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, "failure", "flag-failure");
    }

    /// <summary>
    /// A deferred constraint failure at commit must expose uncertainty and leave no committed half-result.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <remarks>
    /// <para>Given a valid Raised Flag, a deferred foreign-key trigger permits save work but rejects transaction
    /// commit. Each verdict must report OutcomeUnknown with the retained SQLite cause and the same-verdict
    /// reconciliation instruction.</para>
    /// <para>Fresh state must still be Raised with no decision or Finding. The trigger forces a rollback in this
    /// fixture; the test does not infer durable state solely from the adapter's uncertainty classification.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CommitRejected_ReportsUncertaintyAndRollsBack(FlagVerdict verdict)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
    /// <remarks>
    /// <para>Given an earlier decision attempt failed because of the save trigger, remove that transient fault and
    /// recreate the provider. Retry the same Flag identity and verdict.</para>
    /// <para>The retry must commit the expected terminal status and Finding count. The rejected attempt is
    /// arrangement for the recovery outcome; original failure classification is covered by
    /// <see cref="DecideAsync_SaveRejected_RollsBackAllDecisionWrites"/>.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_PreviousSaveRejected_CommitsRetry(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);
        await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.DecideAsync("failure", verdict));
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_decision", scenario.Token);
        }

        await scenario.RestartAsync();

        FlagDecisionReceipt receipt = await scenario.DecideAsync("failure", verdict);

        Assert.Equal(verdict, receipt.Verdict);
        await DecisionAssertions.TerminalAsync(scenario, receipt, status, findingCount);
    }

    /// <summary>
    /// A blocked transaction must receive the exact caller token, remain pending and roll back on cooperative cancellation.
    /// </summary>
    /// <param name="verdict">Each terminal verdict.</param>
    /// <remarks>
    /// <para>Given a real acquired transaction, a cancellable gate holds the decorated commit contract. Before
    /// cancellation, the command must remain pending and the exact linked caller token must reach both membership
    /// admission and commit.</para>
    /// <para>Cancelling that caller must produce an OperationCanceledException carrying its token, one commit
    /// attempt, zero completed commits and one disposal. A fresh provider must still read Raised evidence without a
    /// decision or Finding.</para>
    /// <para>The gate sits before the adapter's inner commit method. This checks application awaiting, token
    /// forwarding and disposal of an acquired transaction; it does not inject cancellation inside SQLite
    /// SaveChanges.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Values), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelsPendingCommit_RollsBackAndDisposes(FlagVerdict verdict)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await pending.Task.WaitAsync(token); } };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        await scenario.RaiseAsync("cancelled");
        scenario.Catalog.MembershipReads.Clear();
        Task<FlagDecisionReceipt> operation = scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "cancelled", "flag-cancelled", verdict, "First reviewer"), caller.Token));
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
    /// <remarks>
    /// <para>Given the real storage commit succeeds, the post-commit hook throws one specific IOException to
    /// discard its response. Arrangement checks the same exception instance escaped and the committed transaction
    /// was disposed.</para>
    /// <para>After clearing the hook, recreating the provider and advancing the clock, a different reviewer retries
    /// the same verdict. The complete durable receipt, original reviewer/time and Finding inventory must remain
    /// unchanged. A thrown response error is not evidence that the commit rolled back.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_ResponseLostAfterCommit_ReplaysOriginalReceipt(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        var lost = new IOException("Response channel closed after commit.");
        var probe = new DecisionProbe { AfterCommit = () => throw lost };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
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
    /// <remarks>
    /// <para>Given the post-commit hook cancels the exact caller only after storage commit succeeds, await the
    /// decision service's return.</para>
    /// <para>The caller must be cancelled while the receipt still identifies the committed verdict and Late
    /// reviewer. A fresh provider must retain the terminal state and expected Finding count. This covers the
    /// current application's late-cancellation ordering, not cancellation during native commit.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelledAfterCommit_PreservesCommittedOutcome(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = new DecisionProbe { AfterCommit = caller.Cancel };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("late");

        FlagDecisionReceipt receipt = await scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "late", "flag-late", verdict, "Late reviewer"), caller.Token));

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
        await using ReviewsDbContext db = scenario.OpenContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_decision BEFORE INSERT ON FlagDecisions
            BEGIN SELECT RAISE(ABORT, 'injected save failure'); END;
            """, scenario.Token);
    }

    internal static async Task InstallCommitFailureAsync(ReviewsScenario scenario)
    {
        await using ReviewsDbContext db = scenario.OpenContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE decision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_decision AFTER INSERT ON FlagDecisions
            BEGIN INSERT INTO decision_commit_probe VALUES ('absent'); END;
            """, scenario.Token);
    }
}
