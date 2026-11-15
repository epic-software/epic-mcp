using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Epic.Reviews.Tests;

/// <summary>
/// Establishes actual lock contention before a case tests reconciliation of the winning decision.
/// </summary>
internal sealed class HeldDecision : IAsyncDisposable
{
    private readonly TaskCompletionSource _release;
    private readonly DecisionProbe _probe;
    private readonly Task<FlagDecisionReceipt> _first;
    private Task<FlagDecisionReceipt>? _contender;
    private HeldDecision(ReviewsScenario scenario, DecisionProbe probe, TaskCompletionSource release, Task<FlagDecisionReceipt> first)
    {
        Scenario = scenario; _probe = probe; _release = release; _first = first;
    }

    internal ReviewsScenario Scenario { get; }

    /// <summary>
    /// Acquires the first real writer and waits for its commit gate before a contender is permitted to start.
    /// </summary>
    /// <param name="verdict">The first writer's production verdict.</param>
    /// <returns>An asynchronously disposable owner of the scenario, writer task and release signal.</returns>
    /// <remarks>The scenario keeps the real SQLite file/provider topology and uses a one-second connection timeout for this lock probe. The acquisition signal has a bounded wait.</remarks>
    internal static async Task<HeldDecision> CreateAsync(FlagVerdict verdict)
    {
        var acquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { acquired.TrySetResult(); await release.Task.WaitAsync(token); } };
        ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, path) =>
        {
            probe.Install(services, path);
            services.RemoveAll<IDbContextFactory<ReviewsDbContext>>();
            services.AddSingleton<IDbContextFactory<ReviewsDbContext>>(_ => new ShortWaitContextFactory(path));
        });
        HeldDecision? held = null;
        try
        {
            await scenario.RaiseAsync("contended");
            Task<FlagDecisionReceipt> first = Task.Run(() => scenario.DecideAsync("contended", verdict), scenario.Token);
            held = new HeldDecision(scenario, probe, release, first);
            await acquired.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            return held;
        }
        catch
        {
            if (held is not null)
            {
                await held.DisposeAsync();
            }
            else
            {
                await scenario.DisposeAsync();
            }

            throw;
        }
    }

    /// <summary>
    /// Requires a second connection to observe a real busy result while the first writer still owns its transaction.
    /// </summary>
    /// <param name="contender">The verdict attempted by the competing caller before reconciliation.</param>
    /// <remarks>The helper asserts Unavailable, SQLite code 5 and an incomplete first task. A timeout or any different result fails the test. Use one coordinated contender at a time.</remarks>
    internal async Task ObserveBusyAsync(FlagVerdict contender)
    {
        Task<FlagDecisionReceipt> operation = Task.Run(() => Scenario.DecideAsync("contended", contender, "Contender"), Scenario.Token);
        _contender = operation;
        ReviewStorageException busy = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            operation.WaitAsync(TimeSpan.FromSeconds(10), Scenario.Token));
        Assert.Equal(ReviewStorageFailure.Unavailable, busy.Failure);
        Assert.Equal(5, Assert.IsType<SqliteException>(busy.InnerException).SqliteErrorCode);
        Assert.Contains("review store", busy.Message, StringComparison.Ordinal);
        Assert.False(_first.IsCompleted);
    }

    /// <summary>
    /// Releases the held writer and awaits its real committed receipt before a case retries the contender.
    /// </summary>
    /// <returns>The first writer's receipt, awaited with the fixture coordination bound.</returns>
    /// <remarks>The precommit hook is cleared before release so subsequent retry operations cannot enter the same gate.</remarks>
    internal async Task<FlagDecisionReceipt> CompleteAsync()
    {
        _probe.BeforeCommit = null;
        _release.TrySetResult();
        return await _first.WaitAsync(TimeSpan.FromSeconds(10), Scenario.Token);
    }

    /// <summary>
    /// Releases the gate and drains both owned tasks before disposing the database scenario.
    /// </summary>
    /// <remarks>The case owns contender outcome assertions. Cleanup observes completed contender failures without replacing that earlier assertion, and retains bounded waits for unfinished work.</remarks>
    public async ValueTask DisposeAsync()
    {
        _release.TrySetResult();
        try { await _first.WaitAsync(TimeSpan.FromSeconds(10), Scenario.Token); }
        finally
        {
            try
            {
                if (_contender is { } contender)
                {
                    // The case owns outcome assertions. Cleanup still observes every completed contender.
                    try { await contender.WaitAsync(TimeSpan.FromSeconds(10), Scenario.Token); }
                    catch (Exception) when (contender.IsCompleted) { }
                }
            }
            finally { await Scenario.DisposeAsync(); }
        }
    }

    private sealed class ShortWaitContextFactory(string path) : IDbContextFactory<ReviewsDbContext>
    {
        public ReviewsDbContext CreateDbContext()
        {
            var connection = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadWrite)) { DefaultTimeout = 1 };
            return new(new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(connection.ToString()).Options);
        }
    }
}
