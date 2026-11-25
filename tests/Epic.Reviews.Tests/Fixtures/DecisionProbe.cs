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
    /// <summary>
    /// Optionally holds or faults the transaction contract after acquisition and before the real adapter commit method starts.
    /// </summary>
    /// <remarks>Null forwards immediately. The hook runs before the adapter stages decision outputs, so it is an application-awaiting gate rather than a native COMMIT interceptor.</remarks>
    internal Func<CancellationToken, Task>? BeforeCommit { get; set; }
    /// <summary>
    /// Optionally discards or cancels a response after the real storage commit succeeds.
    /// </summary>
    /// <remarks>Throwing here cannot roll back the completed commit. The caller must reconcile through a fresh read and the same verdict.</remarks>
    internal Action? AfterCommit { get; set; }
    internal CancellationToken CommitToken { get; private set; }
    internal int CommitCalls => Volatile.Read(ref _commitCalls);
    internal int CompletedCommits => Volatile.Read(ref _completedCommits);

    /// <summary>
    /// Decorates the real decision store while preserving its database transaction and failure policy.
    /// </summary>
    /// <param name="services">Scenario registrations whose decision-store port will be replaced by the decorator.</param>
    /// <param name="_">Unused path supplied by the scenario composition callback contract.</param>
    /// <remarks>Install during arrangement. Change mutable hooks only at a coordinated boundary; the probe is not a substitute for the domain decision policy.</remarks>
    internal void Install(IServiceCollection services, string _)
    {
        services.RemoveAll<IFlagDecisionStorageService>();
        services.AddSingleton<IFlagDecisionStorageService>(provider =>
            new ProbedStorage(ActivatorUtilities.CreateInstance<SqliteFlagDecisionStorageService>(provider), this));
    }

    private sealed class ProbedStorage(IFlagDecisionStorageService inner, DecisionProbe probe) : IFlagDecisionStorageService
    {
        public Task<Flag> LoadAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken) =>
            inner.LoadAsync(workspaceId, flagId, cancellationToken);

        public async Task<bool> TryCommitAsync(Guid workspaceId, Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref probe._commitCalls);
            probe.CommitToken = cancellationToken;
            if (probe.BeforeCommit is { } before)
            {
                await before(cancellationToken);
            }

            bool won = await inner.TryCommitAsync(workspaceId, decided, finding, cancellationToken);
            if (!won)
            {
                return false;
            }
            Interlocked.Increment(ref probe._completedCommits);
            probe.AfterCommit?.Invoke();
            return true;
        }
    }
}
