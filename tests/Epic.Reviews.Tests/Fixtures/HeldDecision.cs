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
            if (held is not null) await held.DisposeAsync();
            else await scenario.DisposeAsync();
            throw;
        }
    }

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

    internal async Task<FlagDecisionReceipt> CompleteAsync()
    {
        _probe.BeforeCommit = null;
        _release.TrySetResult();
        return await _first.WaitAsync(TimeSpan.FromSeconds(10), Scenario.Token);
    }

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
