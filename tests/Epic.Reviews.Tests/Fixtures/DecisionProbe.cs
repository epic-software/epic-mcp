using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests;

/// <summary>
/// Coordinates the real transaction and records exact inputs without replacing its persistence policy.
/// </summary>
internal sealed class DecisionProbe
{
    private int _commitCalls;
    private int _completedCommits;
    private int _disposals;
    internal Func<CancellationToken, Task>? BeforeCommit { get; set; }
    internal Action? AfterCommit { get; set; }
    internal CancellationToken CommitToken { get; private set; }
    internal int CommitCalls => Volatile.Read(ref _commitCalls);
    internal int CompletedCommits => Volatile.Read(ref _completedCommits);
    internal int Disposals => Volatile.Read(ref _disposals);

    internal void Install(IServiceCollection services, string _)
    {
        services.RemoveAll<IFlagDecisionStorageService>();
        services.AddSingleton<IFlagDecisionStorageService>(provider =>
            new ProbedStorage(ActivatorUtilities.CreateInstance<SqliteFlagDecisionStorageService>(provider), this));
    }

    private sealed class ProbedStorage(IFlagDecisionStorageService inner, DecisionProbe probe) : IFlagDecisionStorageService
    {
        public async Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken) =>
            new ProbedTransaction(await inner.BeginAsync(workspaceId, flagId, cancellationToken), probe);
    }

    private sealed class ProbedTransaction(IFlagDecisionTransaction inner, DecisionProbe probe) : IFlagDecisionTransaction
    {
        public Flag Flag => inner.Flag;
        public async Task CommitAsync(Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref probe._commitCalls);
            probe.CommitToken = cancellationToken;
            if (probe.BeforeCommit is { } before) await before(cancellationToken);
            await inner.CommitAsync(decided, finding, cancellationToken);
            Interlocked.Increment(ref probe._completedCommits);
            probe.AfterCommit?.Invoke();
        }

        public async ValueTask DisposeAsync()
        {
            try { await inner.DisposeAsync(); }
            finally { Interlocked.Increment(ref probe._disposals); }
        }
    }
}
