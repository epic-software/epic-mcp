using Epic.Index;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Allows scripted publish workflows to pass the local reachability check without opening a database.
/// </summary>
internal sealed class ReachableIndex : IIndexAccess
{
    /// <inheritdoc/>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
