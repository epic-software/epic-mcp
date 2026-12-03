using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class RecoveryAcceptanceTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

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
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Values))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_SaveRejected_RollsBackAllDecisionWrites(FlagVerdict verdict)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);

        // Act
        Func<Task> act = () => scenario.DecideAsync("failure", verdict);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        DbUpdateException update = (await Assert.That(error.InnerException).IsTypeOf<DbUpdateException>())!;
        SqliteException sqlite = (await Assert.That(update.InnerException).IsTypeOf<SqliteException>())!;
        await Assert.That(sqlite.SqliteExtendedErrorCode).IsEqualTo(1811);
        await Assert.That(sqlite.Message).Contains("injected save failure", StringComparison.Ordinal);
        await Assert.That(error.Message).IsEqualTo("The review store is unavailable or contains invalid data.");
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
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Values))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CommitRejected_ReportsUncertaintyAndRollsBack(FlagVerdict verdict)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("failure");
        await InstallCommitFailureAsync(scenario);

        // Act
        Func<Task> act = () => scenario.DecideAsync("failure", verdict);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<SqliteException>())!).SqliteExtendedErrorCode).IsEqualTo(787);
        await Assert.That(error.Message).Contains("same verdict", StringComparison.Ordinal);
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
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Terminal))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_PreviousSaveRejected_CommitsRetry(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("failure");
        await InstallSaveFailureAsync(scenario);

        // Act
        Func<Task> act = () => scenario.DecideAsync("failure", verdict);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewStorageException>();
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_decision", scenario.Token);
        }

        await scenario.RestartAsync();

        FlagDecisionReceipt receipt = await scenario.DecideAsync("failure", verdict);

        await Assert.That(receipt.Verdict).IsEqualTo(verdict);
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
    /// attempt, zero completed commits. A fresh provider must still read Raised evidence without a
    /// decision or Finding.</para>
    /// <para>The gate sits before the adapter's inner commit method. This checks application awaiting, token
    /// forwarding and disposal of an acquired transaction; it does not inject cancellation inside SQLite
    /// SaveChanges.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Values))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelsPendingCommit_LeavesTheFlagRaised(FlagVerdict verdict, CancellationToken cancellationToken)
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { entered.TrySetResult(); await pending.Task.WaitAsync(token); } };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        await scenario.RaiseAsync("cancelled");
        scenario.Catalog.MembershipReads.Clear();

        // Act
        Task<FlagDecisionReceipt> operation = scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "cancelled", "flag-cancelled", verdict, "First reviewer"), caller.Token));

        // Assert
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            await Assert.That(operation.IsCompleted).IsFalse();
            await Assert.That(probe.CommitToken).IsEqualTo(caller.Token);
            (Guid WorkspaceId, Guid? OrganizationId, CancellationToken Token) read = await Assert.That(scenario.Catalog.MembershipReads).HasSingleItem();
            await Assert.That(read.WorkspaceId).IsEqualTo(ReviewsScenario.Workspace);
            await Assert.That(read.OrganizationId).IsNull();
            await Assert.That(read.Token).IsEqualTo(caller.Token);

            await caller.CancelAsync();
            OperationCanceledException error = (await Assert.That(() => operation.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token)).Throws<OperationCanceledException>())!;

            await Assert.That(error.CancellationToken).IsEqualTo(caller.Token);
            await Assert.That(probe.CommitCalls).IsEqualTo(1);
            await Assert.That(probe.CompletedCommits).IsEqualTo(0);
            await scenario.RestartAsync();
            await DecisionAssertions.RaisedAsync(scenario, "cancelled", "flag-cancelled");
        }
        finally
        {
            await caller.CancelAsync();
            try { await operation.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); }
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
    /// discard its response. Arrangement checks the same exception instance escaped.</para>
    /// <para>After clearing the hook, recreating the provider and advancing the clock, a different reviewer retries
    /// the same verdict. The complete durable receipt, original reviewer/time and Finding inventory must remain
    /// unchanged. A thrown response error is not evidence that the commit rolled back.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Terminal))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_ResponseLostAfterCommit_ReplaysOriginalReceipt(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        // Arrange
        var lost = new IOException("Response channel closed after commit.");
        var probe = new DecisionProbe { AfterCommit = () => throw lost };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("lost");

        // Act
        Func<Task> act = () => scenario.DecideAsync("lost", verdict);

        // Assert
        IOException observed = (await Assert.That(act).ThrowsExactly<IOException>())!;
        await Assert.That(observed).IsSameReferenceAs(lost);
        await Assert.That(probe.CompletedCommits).IsEqualTo(1);
        probe.AfterCommit = null;
        await scenario.RestartAsync();
        FlagDecisionReceipt committed = (await scenario.FlagAsync("lost"))!.Summary.Decision!;
        scenario.Clock.Now = ReviewsScenario.DecidedAt.AddHours(3);

        FlagDecisionReceipt replay = await scenario.DecideAsync("lost", verdict, "Retry reviewer");

        await Assert.That(replay).IsEqualTo(committed);
        await Assert.That(replay.DecidedBy).IsEqualTo("Decision reviewer");
        await Assert.That(replay.DecidedAt).IsEqualTo(ReviewsScenario.DecidedAt);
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
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Terminal))]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_CallerCancelledAfterCommit_PreservesCommittedOutcome(FlagVerdict verdict, FlagStatus status, int findingCount, CancellationToken cancellationToken)
    {
        // Arrange
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var probe = new DecisionProbe { AfterCommit = caller.Cancel };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("late");

        // Act
        FlagDecisionReceipt receipt = await scenario.ExecuteAsync<IFlagDecisionService, FlagDecisionReceipt>((service, _) =>
            service.DecideAsync(new(ReviewsScenario.Workspace, "late", "flag-late", verdict, "Late reviewer"), caller.Token));

        // Assert
        await Assert.That(caller.IsCancellationRequested).IsTrue();
        await Assert.That(probe.CommitToken).IsEqualTo(caller.Token);
        await Assert.That(probe.CompletedCommits).IsEqualTo(1);
        await Assert.That(receipt.DecidedBy).IsEqualTo("Late reviewer");
        await Assert.That(receipt.Verdict).IsEqualTo(verdict);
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
