namespace Epic.Index;

/// <summary>
/// Checks whether the caller can reach an index without loading its contents.
/// </summary>
public interface IIndexAccess
{
    /// <summary>
    /// Requires an index in a workspace that the caller may use.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>A task that completes when the caller may reach the index.</returns>
    /// <exception cref="IndexNotFoundException">The caller may not use the workspace, or it holds no index with that key.</exception>
    Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);
}
