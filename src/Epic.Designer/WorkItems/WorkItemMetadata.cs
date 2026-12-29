using System.Collections.Concurrent;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;

namespace Epic.Designer;

/// <summary>
/// Reads current work-item metadata through the provider connections of a workspace.
/// </summary>
/// <remarks>
/// The provider is asked on every call and nothing is cached. Instances are safe from any thread.
/// </remarks>
/// <param name="connections">The provider connections of the workspace's organization.</param>
/// <param name="providers">The work-item adapters, one per provider connection type.</param>
/// <param name="clock">The clock that bounds one read of several items.</param>
/// <param name="diagnostics">Receives an expired read budget, or null to report nothing.</param>
public sealed class WorkItemMetadata(IWorkspaceProviderConnections connections, IEnumerable<IWorkspaceWorkItemProvider> providers,
    TimeProvider clock, IDesignerDiagnostics? diagnostics = null) : IWorkItemDetails
{
    private readonly Dictionary<string, IWorkspaceWorkItemProvider> _providers = providers.ToDictionary(item => item.Provider, StringComparer.Ordinal);

    /// <summary>
    /// Tells whether work items can be resolved through connections of a provider.
    /// </summary>
    internal bool Supports(string provider) => _providers.ContainsKey(provider);

    /// <summary>
    /// Resolves one work item through its provider connection.
    /// </summary>
    /// <param name="connection">The provider connection of the workspace.</param>
    /// <param name="locator">The provider's ID of the item, or its address at the provider.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="DesignerValidationException">The provider has no work items, or the locator is not one of this connection.</exception>
    /// <exception cref="DesignerNotFoundException">The item does not exist or the connection may not see it.</exception>
    /// <exception cref="DesignerSourceException">The provider could not answer.</exception>
    internal async Task<WorkItemSummary> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(connection.Provider, out IWorkspaceWorkItemProvider? provider))
        {
            throw new DesignerValidationException("This connection does not support work items.");
        }

        try
        {
            WorkspaceWorkItem item = await provider.ResolveAsync(connection, locator, cancellationToken).ConfigureAwait(false);
            return new(item.ExternalId, item.DisplayKey, item.Title, item.Url, item.Organization);
        }
        catch (WorkspaceProviderException error)
        {
            throw ProviderFailures.ToDesigner(error);
        }
    }

    /// <summary>
    /// Reads each identity once with bounded concurrency, leaving failed items available for local unlink.
    /// </summary>
    /// <returns>One entry per distinct reference. An item that could not be read has no metadata.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    public async Task<IReadOnlyDictionary<Guid, WorkItemLinkDetail>> ResolveAsync(Guid workspaceId,
        IEnumerable<WorkItemReference> references, CancellationToken cancellationToken)
    {
        WorkItemReference[] unique = references.DistinctBy(reference => reference.Id).ToArray();
        if (unique.Length == 0)
        {
            return new Dictionary<Guid, WorkItemLinkDetail>();
        }

        Dictionary<Guid, WorkspaceProviderConnection> byConnection = connections.List(workspaceId, cancellationToken).ToDictionary(connection => connection.Id);
        var results = new ConcurrentDictionary<Guid, WorkItemLinkDetail>();
        using var hydration = new CancellationTokenSource(TimeSpan.FromSeconds(10), clock);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, hydration.Token);
        try
        {
            await Parallel.ForEachAsync(unique, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = budget.Token },
                ReadAsync).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (hydration.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Unresolved links still need to be available for local unlink.
            diagnostics?.ProviderBudgetExpired("work-item metadata", results.Count, unique.Length);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return unique.ToDictionary(reference => reference.Id,
            reference => results.GetValueOrDefault(reference.Id) ?? new(reference.Id, null));

        async ValueTask ReadAsync(WorkItemReference reference, CancellationToken token)
        {
            if (!byConnection.TryGetValue(reference.ProviderConnectionId, out WorkspaceProviderConnection? connection)
                || !Supports(connection.Provider))
            {
                return;
            }

            try
            {
                WorkItemSummary resolved = await ResolveAsync(connection, reference.ExternalId, token).ConfigureAwait(false);
                if (resolved.ExternalId == reference.ExternalId)
                {
                    results[reference.Id] = new(reference.Id, resolved);
                }
            }
            catch (Exception error) when (error is DesignerSourceException or DesignerNotFoundException or DesignerValidationException)
            {
                // The local association remains editable through its opaque ID.
            }
        }
    }
}
